using System;

namespace MPAC.Middleware.Models
{
    public static class LogType
    {
        public const string Success = "SUCCESS";
        public const string Error = "ERROR";
        public const string Abnormal = "ABNORMAL";
        public const string Info = "INFO";
    }

    public static class SyncStatus
    {
        public const string Sync = "SYNC";
        public const string Pending = "PENDING";
        public const string Error = "ERROR";
        public const string Abnormal = "ABNORMAL";
        public const string Unset = "UNSET";
        public const string OutOfSpec = "OUT_OF_SPEC";
    }

    /// <summary>Tabel machine_log.</summary>
    public class MachineLog
    {
        public string LogType { get; set; }
        public string Message { get; set; }
        public int? OldValue { get; set; }
        public int? NewValue { get; set; }
        public string MachineMasterId { get; set; }
        public string ParameterId { get; set; }
    }
}
