using Models;
using System.Threading.Tasks;

namespace IServices
{
    public interface ITouristService
    {
        Task<TouristProfileModel?> GetProfileAsync(string googleUserId);
        Task<TouristProfileModel?> CreateProfileAsync(string googleUserId, TouristRequestModel model);
        Task<TouristProfileModel?> UpdateProfileAsync(string googleUserId, TouristRequestModel model);
        Task<TouristProfileModel?> UploadProfileImageAsync(string googleUserId, System.IO.Stream fileStream, string fileName, string contentType);
        Task<TouristProfileModel?> UploadCoverImageAsync(string googleUserId, System.IO.Stream fileStream, string fileName, string contentType);
        Task<System.Collections.Generic.List<CityLookupModel>> GetCitiesAsync();
    }
}
