using System;

namespace MPAC.Middleware.Models
{
    public class Machine
    {
        public int MachineID { get; set; }

        public string MachineName { get; set; }

        public string IPAddress { get; set; }

        public int PortNumber { get; set; }

        public bool IsActive { get; set; }
    }
}