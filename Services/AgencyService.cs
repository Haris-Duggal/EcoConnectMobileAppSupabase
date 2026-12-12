using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using IServices;
using Models;
using Models.Agency;

namespace Services
{
    public class AgencyService : IAgencyService
    {
        private readonly HttpClient _httpClient;
        private readonly LocalOfflineDbService? _offlineDb;
        private readonly IConnectivityService? _connectivity;

        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public AgencyService(
            HttpClient httpClient,
            LocalOfflineDbService? offlineDb = null,
            IConnectivityService? connectivity = null)
        {
            _httpClient = httpClient;
            _offlineDb = offlineDb;
            _connectivity = connectivity;
        }

        public async Task<AgencyResponseModel?> GetAgencyProfileAsync(string googleUserId)
        {
            if (string.IsNullOrWhiteSpace(googleUserId))
                return null;

            if (_connectivity != null && !_connectivity.IsOnline)
            {
                return _offlineDb != null
                    ? await _offlineDb.GetAgencyProfileAsync(googleUserId)
                    : null;
            }

            try
            {
                var response = await _httpClient.PostAsJsonAsync(
                    "rpc/sp_api_getagencybygoogleuserid",
                    new { p_google_user_id = googleUserId });

                if (response.IsSuccessStatusCode)
                {
                    var rows = await response.Content.ReadFromJsonAsync<List<AgencyResponseModel>>(_jsonOptions);
                    var agency = rows?.FirstOrDefault();
                    if (agency != null && _offlineDb != null)
                    {
                        await _offlineDb.SaveAgencyProfileAsync(googleUserId, agency);
                    }
                    return agency;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching agency profile: {ex.Message}");
            }

            if (_offlineDb != null)
            {
                return await _offlineDb.GetAgencyProfileAsync(googleUserId);
            }
            return null;
        }

        public async Task<AgencyResponseModel?> UpdateAgencyProfileAsync(string googleUserId, AgencyRequestModel request)
        {
            try
            {
                var payload = new
                {
                    agencyname = request.AgencyName,
                    cityid = request.CityId,
                    completeaddress = request.CompleteAddress
                };

                var req = new HttpRequestMessage(HttpMethod.Patch, $"agencies?googleuserid=eq.{Uri.EscapeDataString(googleUserId)}")
                {
                    Content = JsonContent.Create(payload)
                };
                req.Headers.Add("Prefer", "return=representation");

                var response = await _httpClient.SendAsync(req);
                if (response.IsSuccessStatusCode)
                {
                    return await GetAgencyProfileAsync(googleUserId);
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
