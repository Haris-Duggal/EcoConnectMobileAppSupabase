using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using IServices;
using Models;

namespace Services
{
    public class TouristService : ITouristService
    {
        private readonly HttpClient _httpClient;

        public TouristService(HttpClient httpClient)
        {
            _httpClient = httpClient;
        }

        public async Task<TouristProfileModel?> GetProfileAsync(string googleUserId)
        {
            var response = await _httpClient.GetAsync($"api/Tourists/user/{googleUserId}");
            if (response.IsSuccessStatusCode)
            {
                return await response.Content.ReadFromJsonAsync<TouristProfileModel>();
            }
            return null;
        }

        public async Task<TouristProfileModel?> CreateProfileAsync(string googleUserId, TouristRequestModel model)
        {
            var response = await _httpClient.PostAsJsonAsync($"api/Tourists/user/{googleUserId}", model);
            if (response.IsSuccessStatusCode)
            {
                return await response.Content.ReadFromJsonAsync<TouristProfileModel>();
            }
            return null;
        }

        public async Task<TouristProfileModel?> UpdateProfileAsync(string googleUserId, TouristRequestModel model)
        {
            var response = await _httpClient.PutAsJsonAsync($"api/Tourists/user/{googleUserId}", model);
            if (response.IsSuccessStatusCode)
            {
                return await response.Content.ReadFromJsonAsync<TouristProfileModel>();
            }
            return null;
        }

        public async Task<TouristProfileModel?> UploadProfileImageAsync(string googleUserId, System.IO.Stream fileStream, string fileName, string contentType)
        {
            return await UploadImageAsync(googleUserId, fileStream, fileName, contentType, "profile-image");
        }

        public async Task<TouristProfileModel?> UploadCoverImageAsync(string googleUserId, System.IO.Stream fileStream, string fileName, string contentType)
        {
            return await UploadImageAsync(googleUserId, fileStream, fileName, contentType, "cover-image");
        }

        private async Task<TouristProfileModel?> UploadImageAsync(string googleUserId, System.IO.Stream fileStream, string fileName, string contentType, string endpoint)
        {
            try
            {
                using var content = new MultipartFormDataContent();
                using var streamContent = new StreamContent(fileStream);
                streamContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
                content.Add(streamContent, "file", fileName);

                var response = await _httpClient.PostAsync($"api/Tourists/user/{googleUserId}/{endpoint}", content);

                if (response.IsSuccessStatusCode)
                {
                    return await response.Content.ReadFromJsonAsync<TouristProfileModel>();
                }
                return null;
            }
            catch
            {
                return null;
            }
        }
    }
}
