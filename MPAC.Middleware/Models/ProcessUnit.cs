namespace MPAC.Middleware.Models
{
    /// <summary>Tabel process: satu cell = satu PLC (IP + port Host-Link).</summary>
    public class ProcessUnit
    {
        public string Id { get; set; }
        public string Cell { get; set; }
        public string IpAddress { get; set; }
        public int PortNumber { get; set; }
        public bool IsActive { get; set; }
        public string MachineMasterId { get; set; }
    }
}
