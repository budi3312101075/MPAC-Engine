using System;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using MPAC.Middleware.Engine;
using MPAC.Middleware.Services;

namespace MPAC.Middleware.Forms
{
    internal static class Ui
    {
        public static DataGridView Grid(bool readOnly)
        {
            return new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = readOnly,
                AllowUserToAddRows = !readOnly,
                AllowUserToDeleteRows = !readOnly,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                BackgroundColor = SystemColors.Window,
                BorderStyle = BorderStyle.None,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                SelectionMode = readOnly ? DataGridViewSelectionMode.FullRowSelect : DataGridViewSelectionMode.CellSelect
            };
        }

        public static Button Button(string text, EventHandler onClick, int width = 110)
        {
            var b = new Button { Text = text, Width = width, Height = 28, Margin = new Padding(4) };
            b.Click += onClick;
            return b;
        }

        public static FlowLayoutPanel ButtonBar()
        {
            return new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(4) };
        }

        /// <summary>
        /// Tampilkan error. Error tak terduga (NullReference dst) ditampilkan lengkap dengan stack trace
        /// dan ditulis ke MPAC.error.log (folder exe) supaya lokasi kodenya bisa dilacak.
        /// </summary>
        public static void Error(IWin32Window owner, Exception ex)
        {
            string text = ex.Message;
            if (ex is NullReferenceException || ex is InvalidCastException || ex is ArgumentException || ex is IndexOutOfRangeException)
            {
                string full = ex.ToString();
                try
                {
                    System.IO.File.AppendAllText(
                        System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "MPAC.error.log"),
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\r\n" + full + "\r\n\r\n");
                }
                catch { }
                text = full.Length > 1500 ? full.Substring(0, 1500) + "..." : full;
            }
            MessageBox.Show(owner, text, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        public static Color StatusColor(string status)
        {
            switch ((status ?? "").ToUpperInvariant())
            {
                case "SYNC": case "SUCCESS": case "ONLINE": return Color.FromArgb(198, 239, 206);
                case "PENDING": case "INFO": return Color.FromArgb(255, 235, 156);
                case "ERROR": case "OFFLINE": return Color.FromArgb(255, 199, 206);
                case "ABNORMAL": return Color.FromArgb(255, 192, 128);
                case "OUT_OF_SPEC": return Color.FromArgb(255, 230, 153);
                default: return Color.FromArgb(230, 230, 230);
            }
        }

        /// <summary>
        /// Commit edit grid ke DataTable sebelum Save: tutup edit cell DAN edit baris yang sedang berjalan
        /// (tanpa ini perubahan di baris terakhir / baris baru belum terbaca sebagai Modified/Added).
        /// Baris-baru "placeholder" yang belum diketik apa pun TIDAK di-commit (kalau di-commit jadi baris kosong
        /// dan Save menolak dengan "wajib diisi" padahal user tidak mengisi baris itu).
        /// </summary>
        public static void Commit(Control owner, DataGridView grid, DataTable table)
        {
            grid.EndEdit();
            BindingManagerBase bm = owner.BindingContext[table];
            if (bm != null)
            {
                bool untouchedNewRow = grid.CurrentRow != null && grid.CurrentRow.IsNewRow && !grid.IsCurrentRowDirty;
                if (untouchedNewRow) bm.CancelCurrentEdit(); else bm.EndCurrentEdit();
            }
        }

        /// <summary>
        /// Kosongkan grid sebelum dibind ulang (Reload / setelah Save): lepas sel aktif, lepas data, baru hapus kolom.
        /// Menghapus kolom saat masih ada sel aktif + data terikat bisa melempar exception di DataGridView.
        /// </summary>
        public static void ResetGrid(DataGridView grid)
        {
            try { grid.EndEdit(); } catch { }
            try { grid.CurrentCell = null; } catch { }
            grid.DataSource = null;
            grid.Columns.Clear();
        }

        /// <summary>
        /// Buang baris BARU yang semua kolom isiannya kosong (sisa baris-baru grid yang tidak sengaja ter-commit).
        /// Panggil setelah Commit dan sebelum validasi.
        /// </summary>
        public static void DropBlankNewRows(DataTable table, params string[] userColumns)
        {
            foreach (DataRow r in table.Rows.Cast<DataRow>().ToList())
            {
                if (r.RowState != DataRowState.Added) continue;
                bool blank = true;
                foreach (string c in userColumns)
                    if (table.Columns.Contains(c) && !r.IsNull(c) && r[c].ToString().Trim().Length > 0) { blank = false; break; }
                if (blank) r.Delete();                  // baris Added yang di-Delete langsung hilang (tidak ikut disimpan)
            }
        }

        // ---------- login / audit ----------
        /// <summary>Pastikan ada user login (token belum kadaluarsa); kalau belum, tampilkan form login.</summary>
        public static bool RequireLogin(IWin32Window owner)
        {
            if (Session.IsLoggedIn) return true;
            using (var f = new LoginForm()) return f.ShowDialog(owner) == DialogResult.OK && Session.IsLoggedIn;
        }

        /// <summary>Isi created_by/created_at (baris baru) dan updated_by/updated_at (baru + berubah). Kolom yang tidak ada dilewati.</summary>
        public static void StampAudit(DataTable t, string user, DateTime now)
        {
            foreach (DataRow r in t.Rows)
            {
                if (r.RowState == DataRowState.Added)
                {
                    Put(r, "created_by", user); Put(r, "created_at", now);
                    Put(r, "updated_by", user); Put(r, "updated_at", now);
                }
                else if (r.RowState == DataRowState.Modified)
                {
                    Put(r, "updated_by", user); Put(r, "updated_at", now);
                }
            }
        }

        /// <summary>Set nilai dengan konversi ke tipe kolom (mis. 1 -> bool/sbyte untuk is_active).</summary>
        public static void Put(DataRow r, string column, object value)
        {
            if (!r.Table.Columns.Contains(column)) return;
            Type t = r.Table.Columns[column].DataType;
            if (value == null) r[column] = DBNull.Value;
            else if (t == typeof(string)) r[column] = value.ToString();
            else if (t == typeof(Guid)) r[column] = new Guid(value.ToString());   // kolom CHAR(36) terbaca sebagai Guid
            else r[column] = Convert.ChangeType(value, t);
        }

        public static int? ToInt(object o)
        {
            return o == null || o == DBNull.Value ? (int?)null : Convert.ToInt32(o);
        }

        /// <summary>Dialog input teks sederhana. Return null jika dibatalkan.</summary>
        public static string Prompt(IWin32Window owner, string title, string label)
        {
            using (var f = new Form())
            {
                f.Text = title; f.Width = 440; f.Height = 170;
                f.FormBorderStyle = FormBorderStyle.FixedDialog; f.MaximizeBox = false; f.MinimizeBox = false;
                f.StartPosition = FormStartPosition.CenterParent;

                var lbl = new Label { Text = label, Left = 12, Top = 14, Width = 400 };
                var txt = new TextBox { Left = 12, Top = 38, Width = 400 };
                var ok = new Button { Text = "OK", Left = 236, Top = 78, Width = 84, DialogResult = DialogResult.OK };
                var cancel = new Button { Text = "Batal", Left = 328, Top = 78, Width = 84, DialogResult = DialogResult.Cancel };
                f.Controls.AddRange(new Control[] { lbl, txt, ok, cancel });
                f.AcceptButton = ok; f.CancelButton = cancel;

                return f.ShowDialog(owner) == DialogResult.OK ? txt.Text.Trim() : null;
            }
        }
    }
}
