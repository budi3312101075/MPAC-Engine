using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;

namespace MPAC.Middleware.Services
{
    /// <summary>
    /// DataTable editable untuk grid CRUD generik. Isi tabel dibaca lewat SELECT, perubahan disimpan dengan
    /// INSERT / UPDATE / DELETE eksplisit (parameter @, dalam SATU transaksi: gagal = rollback semua).
    ///  - Kolom kunci = "id" (wajib ada di SELECT). UPDATE tidak pernah menyentuh kolom id.
    ///  - Hanya kolom yang ada di SELECT yang ditulis, jadi kolom milik engine (read_value, sync_status, dst) tidak tertimpa.
    ///  - Baris baru dijamin punya id unik (PrepareIds) sehingga "Duplicate entry ... PRIMARY" tidak mungkin terjadi.
    ///  - Soft delete: isi SoftDeleteBy (username) -> baris yang dihapus di grid TIDAK di-DELETE,
    ///    tapi diberi tanda delated_by / delated_at (+ is_active = 0 kalau SoftDeleteSetsInactive).
    /// </summary>
    public class TableEditor
    {
        private const string KeyColumn = "id";
        private const string DeletedByColumn = "deleted_by";   // ejaan sesuai kolom di database
        private const string DeletedAtColumn = "deleted_at";
        private const string ActiveColumn = "is_active";

        public DataTable Table = new DataTable();

        /// <summary>Kolom tambahan yang HANYA diisi saat INSERT (tidak ada di SELECT, mis. status awal). Kolom di SELECT tidak ditimpa.</summary>
        public readonly Dictionary<string, object> InsertDefaults = new Dictionary<string, object>();

        /// <summary>Kalau diisi (username), penghapusan baris = soft delete. Kalau null/kosong = DELETE fisik seperti biasa.</summary>
        public string SoftDeleteBy;

        /// <summary>Saat soft delete, ikut set is_active = 0 (hanya kalau tabelnya punya kolom is_active).</summary>
        public bool SoftDeleteSetsInactive = true;

        private readonly string _cs;
        private readonly string _tableName;

        internal TableEditor(string connectionString, string tableName, string sql, object[] kv)
        {
            _cs = connectionString;
            _tableName = tableName;

            using (DbConnection c = Db.Connect(connectionString))
            using (DbCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = sql;
                Db.AddParams(cmd, kv);

                DbDataAdapter da = Db.Factory.CreateDataAdapter();
                da.SelectCommand = cmd;
                // Tanpa AddWithKey: kunci memakai kolom "id" secara eksplisit, jadi tidak perlu introspeksi skema
                // lewat driver (GetSchemaTable driver 6.x rawan NullReference / KeyNotFound di MySQL baru).
                da.Fill(Table);
            }

            if (!Table.Columns.Contains(KeyColumn))
                throw new InvalidOperationException("SELECT untuk tabel " + tableName + " harus menyertakan kolom '" + KeyColumn + "'.");
        }

        /// <summary>
        /// Pastikan semua baris baru punya id unik (tidak kosong, tidak kembar, tidak sudah ada di database).
        /// Panggil sebelum memakai r["id"] baris baru (mis. untuk history). Aman dipanggil berulang.
        /// </summary>
        public void PrepareIds()
        {
            var used = new Dictionary<string, bool>();
            foreach (DataRow r in Table.Rows)
                if (r.RowState != DataRowState.Added && r.RowState != DataRowState.Deleted && !r.IsNull(KeyColumn))
                    used[r[KeyColumn].ToString()] = true;

            DbConnection c = null;
            try
            {
                foreach (DataRow r in Table.Rows)
                {
                    if (r.RowState != DataRowState.Added) continue;

                    string id = r.IsNull(KeyColumn) ? "" : r[KeyColumn].ToString();
                    bool clash = id.Length == 0 || used.ContainsKey(id);
                    if (!clash)
                    {
                        if (c == null) c = Db.Connect(_cs);
                        clash = Exists(c, id);
                    }

                    if (clash)
                    {
                        object fresh = Table.Columns[KeyColumn].DataType == typeof(Guid)
                            ? (object)Guid.NewGuid() : Guid.NewGuid().ToString();
                        r[KeyColumn] = fresh;
                        id = fresh.ToString();
                    }
                    used[id] = true;
                }
            }
            finally { if (c != null) c.Dispose(); }
        }

        /// <summary>Simpan semua perubahan (baris baru / berubah / dihapus) dalam satu transaksi.</summary>
        public int Save()
        {
            PrepareIds();
            int n = 0;

            using (DbConnection c = Db.Connect(_cs))
            {
                // Transaksi dijalankan lewat SQL biasa (START TRANSACTION / COMMIT / ROLLBACK), BUKAN objek
                // MySqlTransaction: MySql.Data 6.x melempar NullReferenceException saat Dispose/Close setelah
                // Commit (data sudah tersimpan, tapi aplikasi mengira gagal).
                Run(c, "START TRANSACTION", new List<object>());
                try
                {
                    foreach (DataRow r in Table.Rows)
                    {
                        switch (r.RowState)
                        {
                            case DataRowState.Added: n += Insert(c, r); break;
                            case DataRowState.Modified: n += Update(c, r); break;
                            case DataRowState.Deleted: n += Delete(c, r); break;
                        }
                    }
                    Run(c, "COMMIT", new List<object>());
                }
                catch (Exception ex)
                {
                    try { Run(c, "ROLLBACK", new List<object>()); } catch { }

                    // Jangan "throw Friendly(ex)" kalau hasilnya objek yang sama,
                    // karena stack trace asli jadi hilang (ke-reset ke baris throw ini).
                    Exception friendly = Friendly(ex);
                    if (ReferenceEquals(friendly, ex)) throw;
                    throw friendly;
                }
            }

            Table.AcceptChanges();
            return n;
        }

        // ---------- SQL ----------
        private int Insert(DbConnection c, DataRow r)
        {
            var cols = new List<string>();
            var ph = new List<string>();
            var kv = new List<object>();
            for (int i = 0; i < Table.Columns.Count; i++)
            {
                cols.Add(Q(Table.Columns[i].ColumnName));
                ph.Add("@c" + i);
                kv.Add("@c" + i); kv.Add(r[i]);
            }
            int extra = 0;
            foreach (KeyValuePair<string, object> d in InsertDefaults)
            {
                if (Table.Columns.Contains(d.Key)) continue;
                cols.Add(Q(d.Key)); ph.Add("@d" + extra);
                kv.Add("@d" + extra); kv.Add(d.Value ?? DBNull.Value);
                extra++;
            }
            return Run(c, "INSERT INTO " + Q(_tableName) + " (" + string.Join(", ", cols.ToArray()) +
                              ") VALUES (" + string.Join(", ", ph.ToArray()) + ")", kv);
        }

        private int Update(DbConnection c, DataRow r)
        {
            var sets = new List<string>();
            var kv = new List<object>();
            for (int i = 0; i < Table.Columns.Count; i++)
            {
                string name = Table.Columns[i].ColumnName;
                if (name == KeyColumn) continue;           // id tidak pernah di-update
                sets.Add(Q(name) + "=@c" + i);
                kv.Add("@c" + i); kv.Add(r[i]);
            }
            if (sets.Count == 0) return 0;

            kv.Add("@key"); kv.Add(r[KeyColumn, DataRowVersion.Original]);
            return Run(c, "UPDATE " + Q(_tableName) + " SET " + string.Join(", ", sets.ToArray()) +
                              " WHERE " + Q(KeyColumn) + "=@key", kv);
        }

        private int Delete(DbConnection c, DataRow r)
        {
            var kv = new List<object>();

            if (!string.IsNullOrEmpty(SoftDeleteBy))
            {
                // Soft delete: tandai, jangan hapus baris (FK history/log tetap aman)
                string set = Q(DeletedByColumn) + "=@by, " + Q(DeletedAtColumn) + "=@at";
                if (SoftDeleteSetsInactive) set += ", " + Q(ActiveColumn) + "=0";
                kv.Add("@by"); kv.Add(SoftDeleteBy);
                kv.Add("@at"); kv.Add(DateTime.Now);
                kv.Add("@key"); kv.Add(r[KeyColumn, DataRowVersion.Original]);
                return Run(c, "UPDATE " + Q(_tableName) + " SET " + set +
                                  " WHERE " + Q(KeyColumn) + "=@key", kv);
            }

            kv.Add("@key"); kv.Add(r[KeyColumn, DataRowVersion.Original]);
            return Run(c, "DELETE FROM " + Q(_tableName) + " WHERE " + Q(KeyColumn) + "=@key", kv);
        }

        private bool Exists(DbConnection c, string id)
        {
            using (DbCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = "SELECT COUNT(*) FROM " + Q(_tableName) + " WHERE " + Q(KeyColumn) + "=@id";
                Db.AddParams(cmd, new object[] { "@id", id });
                return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
            }
        }

        private static int Run(DbConnection c, string sql, List<object> kv)
        {
            using (DbCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = sql;
                Db.AddParams(cmd, kv.ToArray());
                try
                {
                    return cmd.ExecuteNonQuery();
                }
                catch (NullReferenceException ex)
                {
                    var sb = new System.Text.StringBuilder();
                    sb.AppendLine("Driver MySQL NRE saat menjalankan SQL:");
                    sb.AppendLine(sql);
                    for (int i = 0; i + 1 < kv.Count; i += 2)
                    {
                        object v = kv[i + 1];
                        sb.AppendLine("  " + kv[i] + " = " +
                            (v == null || v is DBNull ? "NULL" : v.GetType().Name + ": " + v));
                    }
                    throw new Exception(sb.ToString(), ex);
                }
            }
        }

        private static string Q(string name) { return "`" + name.Replace("`", "``") + "`"; }

        private static Exception Friendly(Exception ex)
        {
            string m = ex.Message ?? "";
            if (m.IndexOf("parent row", StringComparison.OrdinalIgnoreCase) >= 0)
                return new Exception("Data ini masih dipakai data lain (mis. cell masih punya parameter, atau parameter punya history). " +
                                     "Hapus data turunannya dulu, atau nonaktifkan lewat kolom Active.\r\n\r\n" + m, ex);
            return ex;
        }
    }
}