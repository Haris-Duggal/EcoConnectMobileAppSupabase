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

        private const string FavoritesPrefKey = "ecoconnect_favorite_schedules";
        private readonly HashSet<int> _favoriteScheduleIds = new();
        private bool _favoritesLoaded;

        public AppMode CurrentMode { get; private set; } = AppMode.Tourist;

        public bool CanSwitchToAgency => _authService.CurrentUser?.HasAgency == true;

        public string? TouristAvatarUrl { get; set; }
        public string? AgencyLogoUrl { get; set; }
        public string? UserDisplayName { get; set; }

        public event Action? OnModeChanged;
        public event Action? OnProfileMenuClicked;
        public event Action? OnCreatePostClicked;
        public event Action? OnUserDataUpdated;
        public event Action? OnFavoritesChanged;

        private void EnsureFavoritesLoaded()
        {
            if (_favoritesLoaded) return;
            _favoritesLoaded = true;
            try
            {
                var raw = Microsoft.Maui.Storage.Preferences.Default.Get(FavoritesPrefKey, string.Empty);
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (int.TryParse(part, out var id) && id > 0)
                            _favoriteScheduleIds.Add(id);
                    }
                }
            }
            catch { }
        }

        public bool IsFavoriteSchedule(int scheduleId)
        {
            EnsureFavoritesLoaded();
            return _favoriteScheduleIds.Contains(scheduleId);
        }

        public int FavoriteCount
        {
            get
            {
                EnsureFavoritesLoaded();
                return _favoriteScheduleIds.Count;
            }
        }

        public void ToggleFavoriteSchedule(int scheduleId)
        {
            if (scheduleId <= 0) return;
            EnsureFavoritesLoaded();

            if (!_favoriteScheduleIds.Remove(scheduleId))
                _favoriteScheduleIds.Add(scheduleId);

            try
            {
                Microsoft.Maui.Storage.Preferences.Default.Set(FavoritesPrefKey, string.Join(",", _favoriteScheduleIds));
            }
            catch { }

            OnFavoritesChanged?.Invoke();
        }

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
