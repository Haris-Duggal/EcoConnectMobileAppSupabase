using System.Threading.Tasks;
using Models;

namespace IServices
{
    public interface IAgencyDashboardService
    {
        Task<AgencyDashboardStatsModel> GetDashboardStatsAsync(string agencyId, string googleUserId);
    }
}
