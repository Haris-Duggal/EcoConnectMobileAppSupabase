using System.Threading.Tasks;
using Models;

namespace IServices
{
    public interface IAgencyService
    {
        Task<AgencyResponseModel?> GetAgencyProfileAsync(string googleUserId);
        Task<AgencyResponseModel?> UpdateAgencyProfileAsync(string googleUserId, AgencyRequestModel request);
    }
}
