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

            var response = await _httpClient.PostAsJsonAsync("api/auth/google", new { idToken = idToken });
            
            if (response.IsSuccessStatusCode)
            {
                CurrentUser = await response.Content.ReadFromJsonAsync<AuthResponseModel>();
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
                    CurrentUser = JsonSerializer.Deserialize<AuthResponseModel>(json);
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
