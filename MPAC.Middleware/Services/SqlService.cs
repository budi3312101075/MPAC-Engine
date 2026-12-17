using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using MPAC.Middleware.Models;

namespace MPAC.Middleware.Services
{
    /// <summary>Semua akses database MySQL (schema: machine_master, process, parameter, machine_log, history_parameter).</summary>
    public class SqlService
    {
        private readonly string _cs;

        public SqlService(string connectionString) { _cs = connectionString; }

        public string ConnectionString { get { return _cs; } }

        /// <summary>machine_master milik aplikasi ini (model/line/process dari Settings). Semua query cell/parameter/log di-scope ke id ini.</summary>
        public string MasterId { get; set; }

        // ---------- helpers ----------
        private const string ParamCols =
            @"pa.id, pa.id_process, pa.dm_address, pa.`name`, pa.data_type,
              pa.write_value, pa.write_time, pa.read_value, pa.read_time, pa.verification_time,
              pa.lower_limit, pa.upper_limit, pa.sync_status, pa.is_active";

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
                DataType = Str(r["data_type"]),
                WriteValue = NInt(r["write_value"]),
                WriteTime = NDate(r["write_time"]),
                ReadValue = NInt(r["read_value"]),
                ReadTime = NDate(r["read_time"]),
                VerificationTime = NDate(r["verification_time"]),
                LowerLimit = NInt(r["lower_limit"]) ?? 0,
                UpperLimit = NInt(r["upper_limit"]) ?? 65535,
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
                COALESCE(SUM(CASE WHEN pa.sync_status = 'SYNC'     THEN 1 ELSE 0 END),0) AS sync_cnt,
                COALESCE(SUM(CASE WHEN pa.sync_status = 'PENDING'  THEN 1 ELSE 0 END),0) AS pending_cnt,
                COALESCE(SUM(CASE WHEN pa.sync_status = 'ERROR'    THEN 1 ELSE 0 END),0) AS error_cnt,
                COALESCE(SUM(CASE WHEN pa.sync_status = 'ABNORMAL' THEN 1 ELSE 0 END),0) AS abnormal_cnt,
                COALESCE(SUM(CASE WHEN pa.sync_status = 'OUT_OF_SPEC' THEN 1 ELSE 0 END),0) AS oos_cnt,
                COALESCE(SUM(CASE WHEN pa.id IS NOT NULL AND (pa.sync_status IS NULL OR pa.sync_status = 'UNSET') THEN 1 ELSE 0 END),0) AS unset_cnt,
                MAX(pa.read_time) AS last_update
            FROM `process` p
            LEFT JOIN machine_master m ON m.id = p.id_machine_master
            LEFT JOIN `parameter` pa ON pa.id_process = p.id AND pa.is_active = 1 AND pa.deleted_at IS NULL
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
            return Query("SELECT " + ParamCols + " FROM `parameter` pa WHERE pa.id_process = @p AND pa.deleted_at IS NULL ORDER BY pa.dm_address",
                MapParameter, "@p", processId);
        }

        public MachineParameter GetParameterById(string id)
        {
            List<MachineParameter> l = Query("SELECT " + ParamCols + " FROM `parameter` pa WHERE pa.id = @id AND pa.deleted_at IS NULL",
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
            FROM `parameter` pa
            JOIN `process` p ON p.id = pa.id_process
            WHERE p.id_machine_master = @m AND p.is_active = 1 AND pa.is_active = 1 AND pa.deleted_at IS NULL
            AND pa.write_value IS NOT NULL
            AND ( pa.sync_status = 'PENDING'
                    OR pa.read_value IS NULL
                    OR (pa.write_value <> pa.read_value AND (pa.read_time IS NULL OR pa.write_time > pa.read_time)) )
            ORDER BY pa.id_process, pa.dm_address", MapParameter, "@m", MasterId);
        }

        /// <summary>Standard diubah manusia (UI/website): tandai PENDING + audit updated_by.</summary>
        public void UpdateWriteValue(string id, int value, string user)
        {
            Exec(@"UPDATE `parameter`
                   SET write_value=@v, write_time=NOW(), sync_status='PENDING', updated_by=@u, updated_at=NOW()
                   WHERE id=@id", "@v", value, "@u", user, "@id", id);
        }

        // Update oleh engine: tidak menyentuh updated_by / updated_at (itu jejak perubahan manusia).
        public void UpdateReadValue(string id, int readValue, string status)
        {
            Exec("UPDATE `parameter` SET read_value=@v, read_time=NOW(), sync_status=@s WHERE id=@id",
                "@v", readValue, "@s", status, "@id", id);
        }

        public void UpdateVerification(string id, int readValue, string status)
        {
            Exec("UPDATE `parameter` SET read_value=@v, read_time=NOW(), verification_time=NOW(), sync_status=@s WHERE id=@id",
                "@v", readValue, "@s", status, "@id", id);
        }

        public void SetStatus(string id, string status)
        {
            Exec("UPDATE `parameter` SET sync_status=@s WHERE id=@id", "@s", status, "@id", id);
        }

        /// <summary>Paksa engine menulis ulang standard ke PLC (restore dari ABNORMAL/ERROR).</summary>
        public void MarkPending(string id, string user)
        {
            Exec(@"UPDATE `parameter` SET sync_status='PENDING', write_time=NOW(), updated_by=@u, updated_at=NOW()
                   WHERE id=@id AND write_value IS NOT NULL AND deleted_at IS NULL", "@u", user, "@id", id);
        }

        /// <summary>Jadikan nilai aktual PLC sebagai standard (onboarding parameter lama) + catat history.</summary>
        public void AcceptActualAsStandard(string id, string user)
        {
            MachineParameter p = GetParameterById(id);
            if (p == null || p.ReadValue == null) return;

            Exec(@"UPDATE `parameter`
                   SET write_value=read_value, write_time=NOW(), sync_status='SYNC', updated_by=@u, updated_at=NOW()
                   WHERE id=@id", "@u", user, "@id", id);
            InsertHistory(id, p.WriteValue, p.ReadValue, "Nilai aktual PLC dijadikan standard", user);
        }

        // ---------- history & log ----------
        public void InsertHistory(string parameterId, int? oldValue, int? newValue, string reason, string user)
        {
            Exec(@"INSERT INTO history_parameter (id, reason, old_value, new_value, id_parameter, created_by, created_at)
                   VALUES (@id, @r, @o, @n, @p, @u, NOW())",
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

        // Sengaja TIDAK memfilter deleted_at: log lama parameter yang sudah dihapus tetap terbaca.
        public DataTable GetLogs(string masterId, string logType, int top)
        {
            return Table(@"
            SELECT l.dc_date, m.model, m.line, pa.dm_address, l.log_type, l.old_value, l.new_value, l.message
            FROM machine_log l
            LEFT JOIN machine_master m ON m.id = l.id_machine_master
            LEFT JOIN `parameter` pa ON pa.id = l.id_parameter
            WHERE (@mid IS NULL OR l.id_machine_master = @mid) AND (@type IS NULL OR l.log_type = @type)
            ORDER BY l.dc_date DESC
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