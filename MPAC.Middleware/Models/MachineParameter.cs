using System;

namespace MPAC.Middleware.Models
{
    /// <summary>Tabel parameter.</summary>
    public class MachineParameter
    {
        public string Id { get; set; }
        public string ProcessId { get; set; }
        public string DmAddress { get; set; }
        public string Name { get; set; }
        public string DataType { get; set; }

        public int? WriteValue { get; set; }
        public DateTime? WriteTime { get; set; }

        public int? ReadValue { get; set; }
        public DateTime? ReadTime { get; set; }

        public DateTime? VerificationTime { get; set; }

        public int LowerLimit { get; set; }
        public int UpperLimit { get; set; }

        public string SyncStatus { get; set; }
        public bool IsActive { get; set; }
    }
}
