using System;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Maui.Authentication;
using IServices;

namespace MobileApp.Services
{
    public class GoogleAuthService : IGoogleAuthService
    {
        private readonly string ClientId;
        private readonly string ClientSecret; 
        private readonly string RedirectUri;

        public GoogleAuthService(Microsoft.Extensions.Configuration.IConfiguration config)
        {
            ClientId = config["GoogleAuth:ClientId"] ?? "";
            ClientSecret = config["GoogleAuth:ClientSecret"] ?? "";
            RedirectUri = $"com.googleusercontent.apps.{ClientId.Replace(".apps.googleusercontent.com", "")}:/oauth2redirect";
        }

        public async Task<string?> GetIdTokenAsync()
        {
            try
            {
                var authUrl = new Uri($"https://accounts.google.com/o/oauth2/v2/auth?" +
                                      $"client_id={ClientId}&" +
                                      $"response_type=code&" +
                                      $"scope=openid%20email%20profile&" +
                                      $"redirect_uri={RedirectUri}&" +
                                      $"prompt=select_account");

                var callbackUrl = new Uri(RedirectUri);

                // This triggers the native browser to pop up
                var authResult = await WebAuthenticator.Default.AuthenticateAsync(authUrl, callbackUrl);
                
                var code = authResult.Properties["code"];
                if (string.IsNullOrEmpty(code))
                {
                    throw new Exception("Authorization code was not returned.");
                }

                return await ExchangeCodeForIdTokenAsync(code);
            }
            catch (TaskCanceledException)
            {
                // User cancelled the login flow
                throw;
            }
            catch (Exception ex)
            {
                throw new Exception($"Google Auth Failed: {ex.Message}", ex);
            }
        }

        private async Task<string?> ExchangeCodeForIdTokenAsync(string code)
        {
            using var client = new System.Net.Http.HttpClient();
            
            var requestContent = new System.Net.Http.FormUrlEncodedContent(new[]
            {
                new System.Collections.Generic.KeyValuePair<string, string>("client_id", ClientId),
                new System.Collections.Generic.KeyValuePair<string, string>("client_secret", ClientSecret),
                new System.Collections.Generic.KeyValuePair<string, string>("code", code),
                new System.Collections.Generic.KeyValuePair<string, string>("redirect_uri", RedirectUri),
                new System.Collections.Generic.KeyValuePair<string, string>("grant_type", "authorization_code")
            });

            var response = await client.PostAsync("https://oauth2.googleapis.com/token", requestContent);
            
            if (!response.IsSuccessStatusCode)
            {
                var errorResponse = await response.Content.ReadAsStringAsync();
                throw new Exception($"Failed to exchange token. Status: {response.StatusCode}. Details: {errorResponse}");
            }

            var json = await response.Content.ReadAsStringAsync();
            var doc = JsonDocument.Parse(json);
            return doc.RootElement.GetProperty("id_token").GetString();
        }
    }
}
