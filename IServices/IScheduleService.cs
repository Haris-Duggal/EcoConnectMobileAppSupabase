using System.Collections.Generic;
using System.Threading.Tasks;
using Models.Package;

namespace IServices
{
    public interface IScheduleService
    {
        Task<List<ScheduleResponseModel>> GetAgencySchedulesAsync(string agencyId);
    }
}
