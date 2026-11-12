using System;

namespace MobileApp.Services
{
    public enum AppMode
    {
        Tourist,
        Agency
    }

    public class AppStateService
    {
        private readonly IServices.IAuthService _authService;

        public AppStateService(IServices.IAuthService authService)
        {
            _authService = authService;
        }

        public AppMode CurrentMode { get; private set; } = AppMode.Tourist;

        public bool CanSwitchToAgency => _authService.CurrentUser?.HasAgency == true;

        public string? TouristAvatarUrl { get; set; }
        public string? AgencyLogoUrl { get; set; }
        public string? UserDisplayName { get; set; }

        public event Action? OnModeChanged;
        public event Action? OnProfileMenuClicked;
        public event Action? OnCreatePostClicked;
        public event Action? OnUserDataUpdated;

        public void SwitchToAgencyMode()
        {
            if (!CanSwitchToAgency) return;
            CurrentMode = AppMode.Agency;
            OnModeChanged?.Invoke();
        }

        public void SwitchToTouristMode()
        {
            CurrentMode = AppMode.Tourist;
            OnModeChanged?.Invoke();
        }

        public void TriggerProfileMenuClick()
        {
            OnProfileMenuClicked?.Invoke();
        }

        public void TriggerCreatePostClick()
        {
            OnCreatePostClicked?.Invoke();
        }

        public void SetTouristInfo(string? avatarUrl, string? displayName)
        {
            TouristAvatarUrl = avatarUrl;
            if (!string.IsNullOrWhiteSpace(displayName))
                UserDisplayName = displayName;
            OnUserDataUpdated?.Invoke();
        }

        public void SetAgencyInfo(string? logoUrl, string? agencyName)
        {
            AgencyLogoUrl = logoUrl;
            if (!string.IsNullOrWhiteSpace(agencyName))
                UserDisplayName = agencyName;
            OnUserDataUpdated?.Invoke();
        }
    }
}
