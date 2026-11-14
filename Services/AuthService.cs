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
            var fullName = jwt.Claims.FirstOrDefault(c => c.Type == "name")?.Value ?? email;

            var payload = new
            {
                p_google_user_id = googleUserId,
                p_full_name = fullName,
                p_email_address = email
            };

            var response = await _httpClient.PostAsJsonAsync("rpc/sp_api_auth_googlelogin", payload);

            if (response.IsSuccessStatusCode)
            {
                var rows = await response.Content.ReadFromJsonAsync<List<AuthResponseModel>>(_jsonOptions);
                CurrentUser = rows?.FirstOrDefault();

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
                return CurrentUser ?? throw new Exception("Failed to deserialize AuthResponseModel.");
            }
            else
            {
                var error = await response.Content.ReadAsStringAsync();
                throw new Exception($"Backend authentication failed: {error}");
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
