using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Models.Agency;
using Models.Booking;
using Models.Chat;
using Models.Feed;
using Models.Package;
using Models.Tour;
using Models.Tourist;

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
        private const string FavoritePackagesPrefKey = "ecoconnect_favorite_packages";
        private readonly HashSet<int> _favoriteScheduleIds = new();
        private readonly HashSet<string> _favoritePackageIds = new(StringComparer.OrdinalIgnoreCase);
        private bool _favoritesLoaded;

        public AppMode CurrentMode { get; private set; } = AppMode.Tourist;

        public bool HasCheckedInitialSession { get; private set; }
        public void MarkInitialSessionChecked() => HasCheckedInitialSession = true;

        public bool CanSwitchToAgency => _authService.CurrentUser?.HasAgency == true;

        public string? TouristAvatarUrl { get; set; }
        public string? AgencyLogoUrl { get; set; }
        public string? UserDisplayName { get; set; }

        public bool IsJoinCodeModalOpen { get; private set; }
        public string? JoinCodePrefill { get; private set; }

        public event Action? OnModeChanged;
        public event Action? OnProfileMenuClicked;
        public event Action? OnCreatePostClicked;
        public event Action? OnUserDataUpdated;
        public event Action? OnFavoritesChanged;
        public event Action? OnJoinCodeModalChanged;
        public event Func<Task>? OnRefreshRequested;

        // ── Page Data Caches (prevent reload on simple tab navigation) ──
        public List<StoryModel>? CachedStories { get; set; }
        public List<PostModel>? CachedTimeline { get; set; }
        public string? CachedFeedUserId { get; set; }

        public List<TourPackageModel>? CachedTours { get; set; }

        public List<TripConversationModel>? CachedConversations { get; set; }
        public string? CachedConversationsUserId { get; set; }

        public TouristProfileModel? CachedTouristProfile { get; set; }
        public string? CachedProfileUserId { get; set; }

        public List<BookingResponseModel>? CachedMyBookings { get; set; }
        public string? CachedBookingsUserId { get; set; }

        public List<TripWallMediaModel>? CachedTripWallMedia { get; set; }

        public AgencyDashboardStatsModel? CachedAgencyStats { get; set; }
        public string? CachedAgencyStatsUserId { get; set; }

        public List<PostModel>? CachedAgencyPosts { get; set; }
        public List<StoryModel>? CachedAgencyStories { get; set; }
        public string? CachedAgencyFeedAgencyId { get; set; }

        public List<BookingResponseModel>? CachedAgencyBookings { get; set; }
        public string? CachedAgencyBookingsAgencyId { get; set; }

        public AgencyResponseModel? CachedAgencyProfile { get; set; }
        public string? CachedAgencyProfileUserId { get; set; }

        public Dictionary<string, List<ScheduleResponseModel>> CachedAgencySchedules { get; } = new(StringComparer.OrdinalIgnoreCase);

        public async Task TriggerRefreshAsync()
        {
            var handlers = OnRefreshRequested;
            if (handlers == null) return;

            var tasks = handlers
                .GetInvocationList()
                .OfType<Func<Task>>()
                .Select(handler => handler());

            await Task.WhenAll(tasks);
        }

        public void InvalidateFeedCache()
        {
            CachedStories = null;
            CachedTimeline = null;
            CachedFeedUserId = null;
        }

        public void InvalidateToursCache() => CachedTours = null;

        public void InvalidateBookingsCache()
        {
            CachedMyBookings = null;
            CachedBookingsUserId = null;
            CachedTripWallMedia = null;
        }

        public void InvalidateChatsCache()
        {
            CachedConversations = null;
            CachedConversationsUserId = null;
        }

        public void InvalidateProfileCache()
        {
            CachedTouristProfile = null;
            CachedProfileUserId = null;
        }

        public void InvalidateAgencyCache()
        {
            CachedAgencyStats = null;
            CachedAgencyStatsUserId = null;
            CachedAgencyPosts = null;
            CachedAgencyStories = null;
            CachedAgencyFeedAgencyId = null;
            CachedAgencyBookings = null;
            CachedAgencyBookingsAgencyId = null;
            CachedAgencyProfile = null;
            CachedAgencyProfileUserId = null;
            CachedAgencySchedules.Clear();
        }

        public void ClearAllCaches()
        {
            InvalidateFeedCache();
            InvalidateToursCache();
            InvalidateBookingsCache();
            InvalidateChatsCache();
            InvalidateProfileCache();
            InvalidateAgencyCache();
            TouristAvatarUrl = null;
            AgencyLogoUrl = null;
            UserDisplayName = null;
        }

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

                var rawPackages = Microsoft.Maui.Storage.Preferences.Default.Get(FavoritePackagesPrefKey, string.Empty);
                if (!string.IsNullOrWhiteSpace(rawPackages))
                {
                    foreach (var part in rawPackages.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var trimmed = part.Trim();
                        if (!string.IsNullOrEmpty(trimmed))
                            _favoritePackageIds.Add(trimmed);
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

        public bool IsFavoritePackage(string? packageId, int scheduleId = 0, IEnumerable<int>? allScheduleIds = null)
        {
            EnsureFavoritesLoaded();
            if (!string.IsNullOrWhiteSpace(packageId) && _favoritePackageIds.Contains(packageId.Trim()))
                return true;
            if (scheduleId > 0 && _favoriteScheduleIds.Contains(scheduleId))
                return true;
            if (allScheduleIds != null && allScheduleIds.Any(id => id > 0 && _favoriteScheduleIds.Contains(id)))
                return true;
            return false;
        }

        public int FavoriteCount
        {
            get
            {
                EnsureFavoritesLoaded();
                return _favoriteScheduleIds.Count + _favoritePackageIds.Count;
            }
        }

        public void ToggleFavoriteSchedule(int scheduleId)
        {
            if (scheduleId <= 0) return;
            EnsureFavoritesLoaded();

            if (!_favoriteScheduleIds.Remove(scheduleId))
                _favoriteScheduleIds.Add(scheduleId);

            SaveFavorites();
            OnFavoritesChanged?.Invoke();
        }

        public void ToggleFavoritePackage(string? packageId, int scheduleId = 0, IEnumerable<int>? allScheduleIds = null)
        {
            EnsureFavoritesLoaded();
            var normalizedPkg = string.IsNullOrWhiteSpace(packageId) ? null : packageId.Trim();

            if (IsFavoritePackage(normalizedPkg, scheduleId, allScheduleIds))
            {
                if (normalizedPkg != null)
                    _favoritePackageIds.Remove(normalizedPkg);
                if (scheduleId > 0)
                    _favoriteScheduleIds.Remove(scheduleId);
                if (allScheduleIds != null)
                {
                    foreach (var id in allScheduleIds)
                        _favoriteScheduleIds.Remove(id);
                }
            }
            else
            {
                if (normalizedPkg != null)
                    _favoritePackageIds.Add(normalizedPkg);
                else if (scheduleId > 0)
                    _favoriteScheduleIds.Add(scheduleId);
            }

            SaveFavorites();
            OnFavoritesChanged?.Invoke();
        }

        private void SaveFavorites()
        {
            try
            {
                Microsoft.Maui.Storage.Preferences.Default.Set(FavoritesPrefKey, string.Join(",", _favoriteScheduleIds));
                Microsoft.Maui.Storage.Preferences.Default.Set(FavoritePackagesPrefKey, string.Join(",", _favoritePackageIds));
            }
            catch { }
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

        public void OpenJoinCodeModal(string? prefillCode = null)
        {
            JoinCodePrefill = prefillCode;
            IsJoinCodeModalOpen = true;
            OnJoinCodeModalChanged?.Invoke();
        }

        public void CloseJoinCodeModal()
        {
            IsJoinCodeModalOpen = false;
            JoinCodePrefill = null;
            OnJoinCodeModalChanged?.Invoke();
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
