using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using IServices;
using Models.Package;

namespace Services
{
    public class ScheduleService : IScheduleService
    {
        private readonly HttpClient _http;

        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public ScheduleService(HttpClient http)
        {
            _http = http;
        }

        public async Task<List<ScheduleResponseModel>> GetAgencySchedulesAsync(string agencyId)
        {
            try
            {
                var response = await _http.PostAsJsonAsync(
                    "rpc/sp_api_package_getschedulesbyagencyid",
                    new { p_agency_id = agencyId });

                if (response.IsSuccessStatusCode)
                {
                    return await response.Content.ReadFromJsonAsync<List<ScheduleResponseModel>>(_jsonOptions) ?? new List<ScheduleResponseModel>();
                }
            }
            catch
            {
                // Ignore API errors
            }
            
            return new List<ScheduleResponseModel>();
        }
    }
}
