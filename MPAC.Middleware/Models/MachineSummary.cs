using System;

namespace MPAC.Middleware.Models
{
    /// <summary>Satu baris layar utama = satu process (cell/PLC) + hitungan status parameternya.</summary>
    public class MachineSummary
    {
        public string ProcessId { get; set; }
        public string Model { get; set; }
        public string Line { get; set; }
        public string ProcessName { get; set; }
        public string Cell { get; set; }
        public string IpAddress { get; set; }
        public int PortNumber { get; set; }
        public bool IsActive { get; set; }

        public int Total { get; set; }
        public int Sync { get; set; }
        public int Pending { get; set; }
        public int Error { get; set; }
        public int Abnormal { get; set; }
        public int OutOfSpec { get; set; }
        public int Unset { get; set; }
        public DateTime? LastUpdate { get; set; }
    }
}