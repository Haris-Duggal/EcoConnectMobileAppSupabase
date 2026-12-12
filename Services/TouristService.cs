using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using IServices;
using Models;

namespace Services
{
    public class TouristService : ITouristService
    {
        private readonly HttpClient _httpClient;
        private readonly IR2StorageService _r2Storage;
        private readonly LocalOfflineDbService? _offlineDb;
        private readonly IConnectivityService? _connectivity;

        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public TouristService(
            HttpClient httpClient,
            IR2StorageService r2Storage,
            LocalOfflineDbService? offlineDb = null,
            IConnectivityService? connectivity = null)
        {
            _httpClient = httpClient;
            _r2Storage = r2Storage;
            _offlineDb = offlineDb;
            _connectivity = connectivity;
        }

        public async Task<TouristProfileModel?> GetProfileAsync(string googleUserId)
        {
            if (string.IsNullOrWhiteSpace(googleUserId))
                return null;

            if (_connectivity != null && !_connectivity.IsOnline)
            {
                return _offlineDb != null
                    ? await _offlineDb.GetTouristProfileAsync(googleUserId)
                    : null;
            }

            try
            {
                var url = $"tourists?googleuserid=eq.{Uri.EscapeDataString(googleUserId)}&select=*,googleusers(fullname,emailaddress),cities(cityname)";
                var response = await _httpClient.GetAsync(url);
                if (!response.IsSuccessStatusCode)
                {
                    return _offlineDb != null
                        ? await _offlineDb.GetTouristProfileAsync(googleUserId)
                        : null;
                }

                var rows = await response.Content.ReadFromJsonAsync<List<TouristRowDto>>(_jsonOptions);
                var row = rows?.FirstOrDefault();
                if (row == null)
                    return null;

                var profile = new TouristProfileModel
                {
                    TouristId = row.TouristId ?? string.Empty,
                    GoogleUserId = row.GoogleUserId ?? googleUserId,
                    FullName = row.GoogleUsers?.FullName ?? string.Empty,
                    EmailAddress = row.GoogleUsers?.EmailAddress ?? string.Empty,
                    PhoneNumber = row.PhoneNumber ?? string.Empty,
                    CNIC = row.Cnic ?? string.Empty,
                    CityId = row.CityId,
                    CityName = row.Cities?.CityName ?? string.Empty,
                    CompleteAddress = row.CompleteAddress ?? string.Empty,
                    Bio = row.Bio,
                    ProfileImageUrl = row.ProfileImageUrl,
                    CoverUrl = row.CoverUrl,
                    IsVerified = row.IsVerified,
                    CreatedAt = row.CreatedAt
                };

                if (_offlineDb != null)
                {
                    await _offlineDb.SaveTouristProfileAsync(googleUserId, profile);
                }

                return profile;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching tourist profile: {ex.Message}");
                if (_offlineDb != null)
                {
                    return await _offlineDb.GetTouristProfileAsync(googleUserId);
                }
                return null;
            }
        }

        public async Task<TouristProfileModel?> CreateProfileAsync(string googleUserId, TouristRequestModel model)
        {
            try
            {
                var existing = await GetProfileAsync(googleUserId);
                if (existing != null)
                {
                    return await UpdateProfileAsync(googleUserId, model);
                }

                var payload = new
                {
                    googleuserid = googleUserId,
                    phonenumber = model.PhoneNumber?.Trim() ?? string.Empty,
                    cnic = model.CNIC?.Trim() ?? string.Empty,
                    cityid = model.CityId,
                    completeaddress = model.CompleteAddress?.Trim() ?? string.Empty,
                    bio = model.Bio,
                    profileimageurl = model.ProfileImageUrl,
                    coverurl = model.CoverUrl
                };

                var req = new HttpRequestMessage(HttpMethod.Post, "tourists")
                {
                    Content = JsonContent.Create(payload)
                };
                return await SendProfileSaveAsync(req, googleUserId, model.FullName);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error creating tourist profile: {ex.Message}");
            }
            return null;
        }

        public async Task<TouristProfileModel?> UpdateProfileAsync(string googleUserId, TouristRequestModel model)
        {
            try
            {
                var payload = new
                {
                    phonenumber = model.PhoneNumber?.Trim() ?? string.Empty,
                    cnic = model.CNIC?.Trim() ?? string.Empty,
                    cityid = model.CityId,
                    completeaddress = model.CompleteAddress?.Trim() ?? string.Empty,
                    bio = model.Bio
                };

                var req = new HttpRequestMessage(HttpMethod.Patch, $"tourists?googleuserid=eq.{Uri.EscapeDataString(googleUserId)}")
                {
                    Content = JsonContent.Create(payload)
                };
                return await SendProfileSaveAsync(req, googleUserId, model.FullName);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error updating tourist profile: {ex.Message}");
            }
            return null;
        }

        private async Task<TouristProfileModel?> SendProfileSaveAsync(HttpRequestMessage req, string googleUserId, string? fullName)
        {
            req.Headers.Add("Prefer", "return=representation");
            var response = await _httpClient.SendAsync(req);
            if (!response.IsSuccessStatusCode)
                return null;

            if (!string.IsNullOrWhiteSpace(fullName) && !string.IsNullOrWhiteSpace(googleUserId))
            {
                try
                {
                    var nameReq = new HttpRequestMessage(HttpMethod.Patch, $"googleusers?googleuserid=eq.{Uri.EscapeDataString(googleUserId)}")
                    {
                        Content = JsonContent.Create(new { fullname = fullName.Trim() })
                    };
                    await _httpClient.SendAsync(nameReq);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error updating user full name: {ex.Message}");
                }
            }

            return await GetProfileAsync(googleUserId);
        }

        public async Task<TouristProfileModel?> UploadProfileImageAsync(string googleUserId, Stream fileStream, string fileName, string contentType)
        {
            return await UploadImageInternalAsync(googleUserId, fileStream, fileName, contentType, isProfileImage: true);
        }

        public async Task<TouristProfileModel?> UploadCoverImageAsync(string googleUserId, Stream fileStream, string fileName, string contentType)
        {
            return await UploadImageInternalAsync(googleUserId, fileStream, fileName, contentType, isProfileImage: false);
        }

        public async Task<List<CityLookupModel>> GetCitiesAsync()
        {
            try
            {
                return await _httpClient.GetFromJsonAsync<List<CityLookupModel>>(
                    "cities?select=cityid,cityname&order=cityname.asc",
                    _jsonOptions) ?? new List<CityLookupModel>();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching cities: {ex.Message}");
                return new List<CityLookupModel>();
            }
        }

        private async Task<TouristProfileModel?> UploadImageInternalAsync(
            string googleUserId,
            Stream fileStream,
            string fileName,
            string contentType,
            bool isProfileImage)
        {
            try
            {
                var folder = isProfileImage
                    ? $"tourists/{googleUserId}/profiles"
                    : $"tourists/{googleUserId}/covers";

                var existing = await GetProfileAsync(googleUserId);
                var oldUrl = isProfileImage ? existing?.ProfileImageUrl : existing?.CoverUrl;

                var imageUrl = await _r2Storage.UploadImageAsync(fileStream, fileName, contentType, folder);

                if (!string.IsNullOrWhiteSpace(oldUrl))
                {
                    try
                    {
                        await _httpClient.PostAsJsonAsync("archivedmedia", new
                        {
                            sourcetype = isProfileImage ? "TouristProfile" : "TouristCover",
                            referenceid = googleUserId,
                            imageurl = oldUrl,
                            purgeafter = DateTime.UtcNow.AddDays(30)
                        });
                    }
                    catch { }
                }

                object patchPayload = isProfileImage
                    ? new { profileimageurl = imageUrl }
                    : new { coverurl = imageUrl };

                var req = new HttpRequestMessage(HttpMethod.Patch, $"tourists?googleuserid=eq.{Uri.EscapeDataString(googleUserId)}")
                {
                    Content = JsonContent.Create(patchPayload)
                };
                req.Headers.Add("Prefer", "return=representation");

                var response = await _httpClient.SendAsync(req);
                if (response.IsSuccessStatusCode)
                {
                    return await GetProfileAsync(googleUserId);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error uploading tourist image: {ex.Message}");
            }
            return null;
        }

        private class TouristRowDto
        {
            public string? TouristId { get; set; }
            public string? GoogleUserId { get; set; }
            public string? PhoneNumber { get; set; }
            public string? Cnic { get; set; }
            public int CityId { get; set; }
            public string? CompleteAddress { get; set; }
            public string? Bio { get; set; }
            public string? ProfileImageUrl { get; set; }
            public string? CoverUrl { get; set; }
            public bool IsVerified { get; set; }
            public DateTime CreatedAt { get; set; }
            public GoogleUserNestedDto? GoogleUsers { get; set; }
            public CityNestedDto? Cities { get; set; }
        }

        private class GoogleUserNestedDto
        {
            public string? FullName { get; set; }
            public string? EmailAddress { get; set; }
        }

        private class CityNestedDto
        {
            public string? CityName { get; set; }
        }
    }
}
