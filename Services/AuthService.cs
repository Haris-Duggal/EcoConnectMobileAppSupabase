using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Json;
using System.Text.Json;
using IServices;
using Models;

namespace Services
{
    public class AuthService : IServices.IAuthService
    {
        private const string SessionKey = "eco_connect_session";
        private readonly HttpClient _httpClient;
        private readonly ISecureStorageService? _secureStorage;

        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public AuthService(HttpClient httpClient, ISecureStorageService? secureStorage = null)
        {
            _httpClient = httpClient;
            _secureStorage = secureStorage;
        }

        public AuthResponseModel? CurrentUser { get; private set; }

        public bool IsLoggedIn => CurrentUser != null;

        public async Task<AuthResponseModel> SignInWithGoogleAsync(string idToken)
        {
            if (string.IsNullOrEmpty(idToken))
                throw new ArgumentException("idToken cannot be empty.");

            var handler = new JwtSecurityTokenHandler();
            var jwt = handler.ReadJwtToken(idToken);

            var googleUserId = jwt.Claims.FirstOrDefault(c => c.Type == "sub")?.Value
                ?? throw new Exception("Invalid Google token: missing 'sub' claim.");
            var email = jwt.Claims.FirstOrDefault(c => c.Type == "email")?.Value ?? "";
            var googleName = jwt.Claims.FirstOrDefault(c => c.Type == "name")?.Value ?? email;

            var payload = new
            {
                p_google_user_id = googleUserId,
                p_email_address = email,
                p_google_name = googleName
            };

            var response = await _httpClient.PostAsJsonAsync("rpc/sp_api_auth_resolve_session", payload);

            if (response.IsSuccessStatusCode)
            {
                var resolved = await response.Content.ReadFromJsonAsync<AuthResponseModel>(_jsonOptions);
                CurrentUser = resolved ?? throw new Exception("Failed to deserialize AuthResponseModel.");
                await PersistCurrentUserAsync();
                return CurrentUser;
            }
            else
            {
                var error = await response.Content.ReadAsStringAsync();
                throw new Exception($"Backend authentication failed: {error}");
            }
        }

        public async Task<AuthResponseModel?> RefreshSessionFromServerAsync()
        {
            if (CurrentUser == null || string.IsNullOrWhiteSpace(CurrentUser.GoogleUserId))
                return null;

            try
            {
                var response = await _httpClient.PostAsJsonAsync(
                    "rpc/sp_api_auth_get_session",
                    new { p_google_user_id = CurrentUser.GoogleUserId });

                if (!response.IsSuccessStatusCode)
                    return CurrentUser;

                var raw = (await response.Content.ReadAsStringAsync())?.Trim();
                if (string.IsNullOrEmpty(raw) || string.Equals(raw, "null", StringComparison.OrdinalIgnoreCase))
                {
                    Logout();
                    return null;
                }

                var refreshed = JsonSerializer.Deserialize<AuthResponseModel>(raw, _jsonOptions);
                if (refreshed == null || string.IsNullOrWhiteSpace(refreshed.GoogleUserId))
                {
                    Logout();
                    return null;
                }

                CurrentUser = refreshed;
                await PersistCurrentUserAsync();
                return CurrentUser;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Session refresh failed: {ex.Message}");
                return CurrentUser;
            }
        }

        public async Task UpdateTouristSessionAsync(TouristProfileModel profile)
        {
            if (CurrentUser == null || profile == null)
                return;

            CurrentUser.HasTourist = !string.IsNullOrWhiteSpace(profile.TouristId);
            CurrentUser.TouristId = profile.TouristId;
            CurrentUser.TouristFullName = profile.FullName;
            CurrentUser.TouristUsername = profile.Username;
            CurrentUser.TouristAvatarUrl = profile.ProfileImageUrl;
            if (!string.IsNullOrWhiteSpace(profile.FullName))
                CurrentUser.FullName = profile.FullName;

            await PersistCurrentUserAsync();
        }

        private async Task PersistCurrentUserAsync()
        {
            if (CurrentUser != null && _secureStorage != null)
            {
                try
                {
                    var json = JsonSerializer.Serialize(CurrentUser);
                    await _secureStorage.SetAsync(SessionKey, json);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Failed to persist session: {ex.Message}");
                }
            }
        }

        public async Task<bool> TryRestoreSessionAsync()
        {
            if (_secureStorage == null) return false;
            try
            {
                var json = await _secureStorage.GetAsync(SessionKey);
                if (!string.IsNullOrEmpty(json))
                {
                    CurrentUser = JsonSerializer.Deserialize<AuthResponseModel>(json, _jsonOptions);
                    return CurrentUser != null;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Session restore failed: {ex.Message}");
            }
            return false;
        }

        public void Logout()
        {
            CurrentUser = null;
            try
            {
                _secureStorage?.Remove(SessionKey);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Session cleanup failed: {ex.Message}");
            }
        }
    }
}
