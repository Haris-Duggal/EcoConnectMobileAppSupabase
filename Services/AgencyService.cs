using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using IServices;
using Models;

namespace Services
{
    public class AgencyService : IAgencyService
    {
        private readonly HttpClient _httpClient;

        public AgencyService(HttpClient httpClient)
        {
            _httpClient = httpClient;
        }

        public async Task<AgencyResponseModel?> GetAgencyProfileAsync(string googleUserId)
        {
            try
            {
                var response = await _httpClient.GetAsync($"api/Agencies/user/{googleUserId}");
                if (response.IsSuccessStatusCode)
                {
                    return await response.Content.ReadFromJsonAsync<AgencyResponseModel>();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching agency profile: {ex.Message}");
            }
            return null;
        }

        public async Task<AgencyResponseModel?> UpdateAgencyProfileAsync(string googleUserId, AgencyRequestModel request)
        {
            try
            {
                var response = await _httpClient.PutAsJsonAsync($"api/Agencies/user/{googleUserId}", request);
                if (response.IsSuccessStatusCode)
                {
                    return await response.Content.ReadFromJsonAsync<AgencyResponseModel>();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error updating agency profile: {ex.Message}");
            }
            return null;
        }
    }
}
