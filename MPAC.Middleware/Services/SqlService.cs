using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using MPAC.Middleware.Models;

namespace MPAC.Middleware.Services
{
    /// <summary>Satu perubahan Standard (old -> new) untuk SaveStandard.</summary>
    public class StandardChange
    {
        public string Id;      // parameter.id
        public int? Old;
        public int New;
    }

    /// <summary>Semua akses database MySQL (schema: machine_master, process, parameter, parameter_machine, machine_log, history_parameter).</summary>
    public class SqlService
    {
        private readonly string _cs;

        public SqlService(string connectionString) { _cs = connectionString; }

        public string ConnectionString { get { return _cs; } }

        /// <summary>machine_master milik aplikasi ini (model/line/process dari Settings). Semua query cell/parameter/log di-scope ke id ini.</summary>
        public string MasterId { get; set; }

        // ---------- helpers ----------
        // parameter (pa) 1:1 parameter_machine (pm). Id yang dipakai di seluruh aplikasi = pa.id.
        private const string ParamCols =
            @"pa.id, pa.id_process, pm.dm_address, pa.`name`, pa.unit, pm.data_type,
              pm.write_value, pm.write_time, pm.read_value, pm.read_time, pm.verification_time,
              pm.lower_limit, pm.lower_tolerance, pm.upper_limit, pm.upper_tolerance,
              pm.sync_status, pa.is_active";

        private const string ParamFrom =
            @"FROM `parameter` pa
              JOIN parameter_machine pm ON pm.id_parameter = pa.id";

        private static int? NInt(object o) { return o == null || o == DBNull.Value ? (int?)null : Convert.ToInt32(o); }
        private static DateTime? NDate(object o) { return o == null || o == DBNull.Value ? (DateTime?)null : Convert.ToDateTime(o); }
        private static string Str(object o) { return o == null || o == DBNull.Value ? "" : o.ToString(); }
        public static string NewId() { return Guid.NewGuid().ToString(); }

        private int Exec(string sql, params object[] kv)
        {
            using (DbConnection c = Db.Connect(_cs))
            using (DbCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = sql;
                Db.AddParams(cmd, kv);
                return cmd.ExecuteNonQuery();
            }
        }

        private List<T> Query<T>(string sql, Func<IDataRecord, T> map, params object[] kv)
        {
            var list = new List<T>();
            using (DbConnection c = Db.Connect(_cs))
            using (DbCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = sql;
                Db.AddParams(cmd, kv);
                using (IDataReader r = cmd.ExecuteReader())
                    while (r.Read()) list.Add(map(r));
            }
            return list;
        }

        private DataTable Table(string sql, params object[] kv)
        {
            var dt = new DataTable();
            using (DbConnection c = Db.Connect(_cs))
            using (DbCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = sql;
                Db.AddParams(cmd, kv);
                DbDataAdapter da = Db.Factory.CreateDataAdapter();
                da.SelectCommand = cmd;
                da.Fill(dt);
            }
            return dt;
        }

        /// <summary>Editor grid untuk satu tabel. selectSql WAJIB memuat kolom id.</summary>
        public TableEditor Editor(string tableName, string selectSql, params object[] kv)
        {
            return new TableEditor(_cs, tableName, selectSql, kv);
        }

        public static bool TestConnection(string connectionString, out string error)
        {
            try
            {
                using (DbConnection c = Db.Connect(connectionString)) { }
                error = null;
                return true;
            }
            catch (Exception ex) { error = Db.Describe(ex); return false; }
        }

        public DateTime ServerNow()
        {
            using (DbConnection c = Db.Connect(_cs))
            using (DbCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = "SELECT NOW()";
                return Convert.ToDateTime(cmd.ExecuteScalar());
            }
        }

        private static MachineParameter MapParameter(IDataRecord r)
        {
            return new MachineParameter
            {
                Id = Str(r["id"]),
                ProcessId = Str(r["id_process"]),
                DmAddress = Str(r["dm_address"]),
                Name = Str(r["name"]),
                Unit = Str(r["unit"]),
                DataType = Str(r["data_type"]),
                WriteValue = NInt(r["write_value"]),
                WriteTime = NDate(r["write_time"]),
                ReadValue = NInt(r["read_value"]),
                ReadTime = NDate(r["read_time"]),
                VerificationTime = NDate(r["verification_time"]),
                LowerLimit = NInt(r["lower_limit"]) ?? 0,
                LowerTolerance = NInt(r["lower_tolerance"]) ?? 0,
                UpperLimit = NInt(r["upper_limit"]) ?? 65535,
                UpperTolerance = NInt(r["upper_tolerance"]) ?? 0,
                SyncStatus = Str(r["sync_status"]),
                IsActive = Convert.ToBoolean(r["is_active"])
            };
        }

        // ---------- machine master / process (cell) ----------
        public string FindMasterId(string model, string line, string process)
        {
            List<string> l = Query(
                "SELECT id FROM machine_master WHERE model=@m AND line=@l AND `process`=@p ORDER BY created_at LIMIT 1",
                r => Str(r["id"]), "@m", model, "@l", line, "@p", process);
            return l.Count > 0 ? l[0] : null;
        }

        public string CreateMaster(string model, string line, string process, string user)
        {
            string id = NewId();
            Exec(@"INSERT INTO machine_master (id, model, line, `process`, created_by, created_at, updated_by, updated_at)
                   VALUES (@id, @m, @l, @p, @u, NOW(), @u, NOW())",
                "@id", id, "@m", model, "@l", line, "@p", process, "@u", user);
            return id;
        }

        public DataTable GetMasterLabels()
        {
            return Table("SELECT id, CONCAT(COALESCE(model,''),' | ',COALESCE(line,''),' | ',COALESCE(`process`,'')) AS label " +
                         "FROM machine_master ORDER BY label");
        }

        public List<ProcessUnit> GetProcesses()
        {
            return Query(
                "SELECT p.id, p.cell, p.ip_address, p.port_number, p.is_active, p.id_machine_master FROM `process` p WHERE p.id_machine_master = @m ORDER BY p.cell",
                r => new ProcessUnit
                {
                    Id = Str(r["id"]),
                    Cell = Str(r["cell"]),
                    IpAddress = Str(r["ip_address"]),
                    PortNumber = NInt(r["port_number"]) ?? 8501,
                    IsActive = Convert.ToBoolean(r["is_active"]),
                    MachineMasterId = Str(r["id_machine_master"])
                }, "@m", MasterId);
        }

        public List<MachineSummary> GetMachineSummaries()
        {
            // Parameter yang sudah di-soft-delete (deleted_at terisi) tidak ikut dihitung.
            const string sql = @"
            SELECT p.id, m.model, m.line, m.`process` AS process_name, p.cell, p.ip_address, p.port_number, p.is_active,
                COUNT(pa.id) AS total,
                COALESCE(SUM(CASE WHEN pm.sync_status = 'SYNC'     THEN 1 ELSE 0 END),0) AS sync_cnt,
                COALESCE(SUM(CASE WHEN pm.sync_status = 'PENDING'  THEN 1 ELSE 0 END),0) AS pending_cnt,
                COALESCE(SUM(CASE WHEN pm.sync_status = 'ERROR'    THEN 1 ELSE 0 END),0) AS error_cnt,
                COALESCE(SUM(CASE WHEN pm.sync_status = 'ABNORMAL' THEN 1 ELSE 0 END),0) AS abnormal_cnt,
                COALESCE(SUM(CASE WHEN pm.sync_status = 'OUT_OF_SPEC' THEN 1 ELSE 0 END),0) AS oos_cnt,
                COALESCE(SUM(CASE WHEN pa.id IS NOT NULL AND (pm.sync_status IS NULL OR pm.sync_status = 'UNSET') THEN 1 ELSE 0 END),0) AS unset_cnt,
                MAX(pm.read_time) AS last_update
            FROM `process` p
            LEFT JOIN machine_master m ON m.id = p.id_machine_master
            LEFT JOIN `parameter` pa ON pa.id_process = p.id AND pa.is_active = 1 AND pa.deleted_at IS NULL
            LEFT JOIN parameter_machine pm ON pm.id_parameter = pa.id
            WHERE p.id_machine_master = @m
            GROUP BY p.id, m.model, m.line, m.`process`, p.cell, p.ip_address, p.port_number, p.is_active
            ORDER BY m.model, m.line, p.cell";

            return Query(sql, r => new MachineSummary
            {
                ProcessId = Str(r["id"]),
                Model = Str(r["model"]),
                Line = Str(r["line"]),
                ProcessName = Str(r["process_name"]),
                Cell = Str(r["cell"]),
                IpAddress = Str(r["ip_address"]),
                PortNumber = NInt(r["port_number"]) ?? 0,
                IsActive = Convert.ToBoolean(r["is_active"]),
                Total = Convert.ToInt32(r["total"]),
                Sync = Convert.ToInt32(r["sync_cnt"]),
                Pending = Convert.ToInt32(r["pending_cnt"]),
                Error = Convert.ToInt32(r["error_cnt"]),
                Abnormal = Convert.ToInt32(r["abnormal_cnt"]),
                OutOfSpec = Convert.ToInt32(r["oos_cnt"]),
                Unset = Convert.ToInt32(r["unset_cnt"]),
                LastUpdate = NDate(r["last_update"])
            }, "@m", MasterId);
        }

        // ---------- parameters ----------
        // Semua query parameter di bawah memfilter deleted_at IS NULL (soft delete):
        // parameter yang sudah dihapus tidak tampil, tidak diverifikasi, dan tidak ditulis ke PLC.
        public List<MachineParameter> GetParameters(string processId)
        {
            return Query("SELECT " + ParamCols + " " + ParamFrom + " WHERE pa.id_process = @p AND pa.deleted_at IS NULL ORDER BY pm.dm_address",
                MapParameter, "@p", processId);
        }

        public MachineParameter GetParameterById(string id)
        {
            List<MachineParameter> l = Query("SELECT " + ParamCols + " " + ParamFrom + " WHERE pa.id = @id AND pa.deleted_at IS NULL",
                MapParameter, "@id", id);
            return l.Count > 0 ? l[0] : null;
        }

        /// <summary>
        /// Parameter yang perlu di-push ke PLC:
        /// - sync_status = PENDING, atau belum pernah dibaca, atau
        /// - write_value != read_value DAN write_time lebih baru dari read_time.
        /// Kondisi terakhir sengaja begitu supaya ABNORMAL (PLC diubah manual, read_time lebih baru)
        /// TIDAK otomatis ditimpa; harus lewat "Push Standard" (set PENDING).
        /// </summary>
        public List<MachineParameter> GetPendingParameters()
        {
            return Query(@"
            SELECT " + ParamCols + @"
            " + ParamFrom + @"
            JOIN `process` p ON p.id = pa.id_process
            WHERE p.id_machine_master = @m AND p.is_active = 1 AND pa.is_active = 1 AND pa.deleted_at IS NULL
            AND pm.write_value IS NOT NULL
            AND ( pm.sync_status = 'PENDING'
                    OR pm.read_value IS NULL
                    OR (pm.write_value <> pm.read_value AND (pm.read_time IS NULL OR pm.write_time > pm.read_time)) )
            ORDER BY pa.id_process, pm.dm_address", MapParameter, "@m", MasterId);
        }

        /// <summary>Standard diubah manusia (UI/website): tandai PENDING + audit updated_by.</summary>
        public void UpdateWriteValue(string id, int value, string user)
        {
            Exec(@"UPDATE parameter_machine
                   SET write_value=@v, write_time=NOW(), sync_status='PENDING', updated_by=@u, updated_at=NOW()
                   WHERE id_parameter=@id", "@v", value, "@u", user, "@id", id);
        }

        /// <summary>
        /// Simpan perubahan Standard secara ATOMIK (satu transaksi): write_value + write_time + PENDING + updated_by
        /// dan history_parameter. Salah satu gagal = rollback semua, jadi tidak ada perubahan yang diam-diam tidak ter-push.
        /// </summary>
        public void SaveStandard(List<StandardChange> changes, string reason, string user)
        {
            if (changes == null || changes.Count == 0) return;
            if (reason != null && reason.Length > 200)
                throw new Exception("Alasan maksimal 200 karakter.");

            using (DbConnection c = Db.Connect(_cs))
            {
                // START TRANSACTION lewat SQL biasa (bukan MySqlTransaction): hindari bug driver 6.x, sama seperti TableEditor.
                RunOn(c, "START TRANSACTION");
                try
                {
                    foreach (StandardChange ch in changes)
                    {
                        int n = RunOn(c,
                            @"UPDATE parameter_machine pm
                              JOIN `parameter` pa ON pa.id = pm.id_parameter
                              SET pm.write_value=@v, pm.write_time=NOW(), pm.sync_status='PENDING',
                                  pm.updated_by=@u, pm.updated_at=NOW()
                              WHERE pm.id_parameter=@id AND pa.deleted_at IS NULL",
                            "@v", ch.New, "@u", user, "@id", ch.Id);
                        if (n == 0)
                            throw new Exception("Parameter tidak ditemukan atau sudah dihapus (id " + ch.Id + "). Tidak ada perubahan yang disimpan.");

                        RunOn(c,
                            @"INSERT INTO history_parameter (id, reason, field_name, old_value, new_value, id_parameter, created_by, created_at)
                              VALUES (@hid, @r, 'write_value', @o, @n, @p, @u, NOW())",
                            "@hid", NewId(), "@r", reason, "@o", ch.Old, "@n", ch.New, "@p", ch.Id, "@u", user);
                    }
                    RunOn(c, "COMMIT");
                }
                catch
                {
                    try { RunOn(c, "ROLLBACK"); } catch { }
                    throw;
                }
            }
        }

        private static int RunOn(DbConnection c, string sql, params object[] kv)
        {
            using (DbCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = sql;
                Db.AddParams(cmd, kv);
                return cmd.ExecuteNonQuery();
            }
        }

        // Update oleh engine: tidak menyentuh updated_by / updated_at (itu jejak perubahan manusia).
        public void UpdateReadValue(string id, int readValue, string status)
        {
            Exec("UPDATE parameter_machine SET read_value=@v, read_time=NOW(), sync_status=@s WHERE id_parameter=@id",
                "@v", readValue, "@s", status, "@id", id);
        }

        public void UpdateVerification(string id, int readValue, string status)
        {
            Exec("UPDATE parameter_machine SET read_value=@v, read_time=NOW(), verification_time=NOW(), sync_status=@s WHERE id_parameter=@id",
                "@v", readValue, "@s", status, "@id", id);
        }

        public void SetStatus(string id, string status)
        {
            Exec("UPDATE parameter_machine SET sync_status=@s WHERE id_parameter=@id", "@s", status, "@id", id);
        }

        /// <summary>Paksa engine menulis ulang standard ke PLC (restore dari ABNORMAL/ERROR).</summary>
        public void MarkPending(string id, string user)
        {
            Exec(@"UPDATE parameter_machine pm
                   JOIN `parameter` pa ON pa.id = pm.id_parameter
                   SET pm.sync_status='PENDING', pm.write_time=NOW(), pm.updated_by=@u, pm.updated_at=NOW()
                   WHERE pm.id_parameter=@id AND pm.write_value IS NOT NULL AND pa.deleted_at IS NULL", "@u", user, "@id", id);
        }

        /// <summary>Jadikan nilai aktual PLC sebagai standard (onboarding parameter lama) + catat history.</summary>
        public void AcceptActualAsStandard(string id, string user)
        {
            MachineParameter p = GetParameterById(id);
            if (p == null || p.ReadValue == null) return;

            Exec(@"UPDATE parameter_machine
                   SET write_value=read_value, write_time=NOW(), sync_status='SYNC', updated_by=@u, updated_at=NOW()
                   WHERE id_parameter=@id", "@u", user, "@id", id);
            InsertHistory(id, p.WriteValue, p.ReadValue, "Nilai aktual PLC dijadikan standard", user);
        }

        // ---------- history & log ----------
        public void InsertHistory(string parameterId, int? oldValue, int? newValue, string reason, string user)
        {
            Exec(@"INSERT INTO history_parameter (id, reason, field_name, old_value, new_value, id_parameter, created_by, created_at)
                   VALUES (@id, @r, 'write_value', @o, @n, @p, @u, NOW())",
                "@id", NewId(), "@r", reason, "@o", oldValue, "@n", newValue, "@p", parameterId, "@u", user);
        }

        public void InsertMachineLog(MachineLog l)
        {
            string msg = l.Message;
            if (msg != null && msg.Length > 180) msg = msg.Substring(0, 180);

            Exec(@"INSERT INTO machine_log (id, log_type, message, dc_date, old_value, new_value, id_machine_master, id_parameter)
                   VALUES (@id, @t, @m, NOW(), @o, @n, @mm, @p)",
                "@id", NewId(), "@t", l.LogType, "@m", msg, "@o", l.OldValue, "@n", l.NewValue,
                "@mm", string.IsNullOrEmpty(l.MachineMasterId) ? null : l.MachineMasterId,
                "@p", string.IsNullOrEmpty(l.ParameterId) ? null : l.ParameterId);
        }

        // Gabungan machine_log (kejadian engine) + history_parameter (perubahan oleh user, log_type = CHANGE).
        // Sengaja TIDAK memfilter deleted_at: log lama parameter yang sudah dihapus tetap terbaca.
        public DataTable GetLogs(string masterId, string logType, int top)
        {
            return Table(@"
            SELECT * FROM (
                SELECT l.dc_date, m.model, m.line, pm.dm_address, pa.`name` AS parameter_name,
                       l.log_type, NULL AS field_name, l.old_value, l.new_value, l.message,
                       NULL AS changed_by
                FROM machine_log l
                LEFT JOIN machine_master m ON m.id = l.id_machine_master
                LEFT JOIN `parameter` pa ON pa.id = l.id_parameter
                LEFT JOIN parameter_machine pm ON pm.id_parameter = pa.id
                WHERE (@mid IS NULL OR l.id_machine_master = @mid)
                  AND (@type IS NULL OR l.log_type = @type)

                UNION ALL

                SELECT h.created_at AS dc_date, m.model, m.line, pm.dm_address, pa.`name` AS parameter_name,
                       'CHANGE' AS log_type, h.field_name, h.old_value, h.new_value, h.reason AS message,
                       h.created_by AS changed_by
                FROM history_parameter h
                JOIN `parameter` pa ON pa.id = h.id_parameter
                JOIN `process` p ON p.id = pa.id_process
                LEFT JOIN machine_master m ON m.id = p.id_machine_master
                LEFT JOIN parameter_machine pm ON pm.id_parameter = pa.id
                WHERE (@mid IS NULL OR p.id_machine_master = @mid)
                  AND (@type IS NULL OR @type = 'CHANGE')
            ) x
            ORDER BY x.dc_date DESC
            LIMIT " + top, "@mid", masterId, "@type", logType);
        }

        public void CleanupLogs(int retentionDays)
        {
            if (retentionDays <= 0) return;
            Exec("DELETE FROM machine_log WHERE dc_date < DATE_SUB(NOW(), INTERVAL @d DAY)", "@d", retentionDays);
        }

        /// <summary>Heartbeat: tandai aplikasi (machine_master milik aplikasi ini) masih hidup.
        /// Sengaja tidak menyentuh updated_by / updated_at.</summary>
        public void UpdateLastSeen()
        {
            if (string.IsNullOrEmpty(MasterId)) return;
            Exec("UPDATE machine_master SET last_seen=NOW() WHERE id=@id", "@id", MasterId);
        }
    }
}