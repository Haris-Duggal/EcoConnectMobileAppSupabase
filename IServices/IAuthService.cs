using Models;

namespace IServices
{
    public interface IAuthService
    {
        /// <summary>
        /// The currently authenticated user, or null if not logged in.
        /// </summary>
        AuthResponseModel? CurrentUser { get; }

        /// <summary>
        /// True when a user session is active.
        /// </summary>
        bool IsLoggedIn { get; }

        /// <summary>
        /// Sends the Google ID token to the API for server-side validation
        /// and returns the authenticated user profile.
        /// </summary>
        Task<AuthResponseModel> SignInWithGoogleAsync(string idToken);

        /// <summary>
        /// Attempts to restore a previously saved session from device secure storage.
        /// Returns true if a valid session was restored.
        /// </summary>
        Task<bool> TryRestoreSessionAsync();

        /// <summary>
        /// Clears the current session.
        /// </summary>
        void Logout();
    }
}
