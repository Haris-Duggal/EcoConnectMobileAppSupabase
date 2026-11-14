using System.Collections.Generic;
using System.Threading.Tasks;
using Models;
using Models.Package;

namespace IServices
{
    public interface IAgencyDashboardService
    {
        Task<AgencyDashboardStatsModel> GetDashboardStatsAsync(string agencyId, string googleUserId);
        Task<List<PackageImageResponseModel>> GetPackageImagesAsync(string packageId);
    }
}
