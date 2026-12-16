using System.Collections.Generic;

using MPAC.Middleware.Models;

namespace MPAC.Middleware.Services
{
    public class MachineService
    {
        private readonly SqlService _sqlService;

        public MachineService(
            SqlService sqlService)
        {
            _sqlService = sqlService;
        }

        public List<Machine> GetAllMachines()
        {
            return _sqlService.GetMachines();
        }

        public List<MachineParameter> GetMachineParameters(
            int machineId)
        {
            return _sqlService.GetMachineParameters(
                machineId);
        }
    }
}