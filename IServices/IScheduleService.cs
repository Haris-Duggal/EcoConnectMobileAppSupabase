using System.Collections.Generic;
using System.Threading.Tasks;
using Models.Package;

namespace IServices
{
    public interface IScheduleService
    {
        Task<List<ScheduleResponseModel>> GetAgencySchedulesAsync(string agencyId);
        Task<string?> RegenerateTripCodeAsync(int scheduleId, string agencyId);
        Task<bool> UpdateScheduleAccessAsync(int scheduleId, string agencyId, bool isPrivate, bool autoApproveWithCode);
    }
}
