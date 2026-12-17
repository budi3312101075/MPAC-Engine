using System;

namespace MPAC.Middleware.Models
{
    /// <summary>
    /// Gabungan tabel parameter (name, unit, is_active) + parameter_machine (relasi 1:1: dm_address, write/read value, limit, status).
    /// Id = parameter.id (dipakai history_parameter dan machine_log); parameter_machine dicari lewat id_parameter.
    /// </summary>
    public class MachineParameter
    {
        public string Id { get; set; }
        public string ProcessId { get; set; }
        public string DmAddress { get; set; }
        public string Name { get; set; }
        public string Unit { get; set; }
        public string DataType { get; set; }

        public int? WriteValue { get; set; }
        public DateTime? WriteTime { get; set; }

        public int? ReadValue { get; set; }
        public DateTime? ReadTime { get; set; }

        public DateTime? VerificationTime { get; set; }

        public int LowerLimit { get; set; }
        public int LowerTolerance { get; set; }
        public int UpperLimit { get; set; }
        public int UpperTolerance { get; set; }

        /// <summary>Batas bawah efektif = lower_limit - lower_tolerance.</summary>
        public int MinAllowed { get { return LowerLimit - Math.Abs(LowerTolerance); } }

        /// <summary>Batas atas efektif = upper_limit + upper_tolerance.</summary>
        public int MaxAllowed { get { return UpperLimit + Math.Abs(UpperTolerance); } }

        public string SyncStatus { get; set; }
        public bool IsActive { get; set; }
    }
}