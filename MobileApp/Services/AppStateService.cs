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
        private readonly IServices.IConnectivityService _connectivityService;

        public AppStateService(IServices.IAuthService authService, IServices.IConnectivityService connectivityService)
        {
            _authService = authService;
            _connectivityService = connectivityService;
            _connectivityService.ConnectivityChanged += HandleConnectivityChanged;
            LoadLastOfflineSync();
            LoadSavedMode();
        }

        private const string FavoritesPrefKey = "ecoconnect_favorite_schedules";
        private const string FavoritePackagesPrefKey = "ecoconnect_favorite_packages";
        private const string LastOfflineSyncPrefKey = "ecoconnect_last_offline_sync_utc";
        private const string ActiveModePrefKey = "ecoconnect_active_mode";
        private readonly HashSet<int> _favoriteScheduleIds = new();
        private readonly HashSet<string> _favoritePackageIds = new(StringComparer.OrdinalIgnoreCase);
        private bool _favoritesLoaded;

        public bool IsOnline => _connectivityService.IsOnline;
        public DateTime? LastOfflineSyncUtc { get; private set; }
        public int PendingOutboxCount { get; private set; }
        public bool IsSyncingOutbox { get; private set; }
        public string? OutboxSyncNotice { get; private set; }

        public AppMode CurrentMode { get; private set; } = AppMode.Tourist;
        public string CurrentRoute { get; set; } = string.Empty;
        public Func<bool>? HardwareBackHandler { get; set; }

        public bool HasCheckedInitialSession { get; private set; }
        public void MarkInitialSessionChecked() => HasCheckedInitialSession = true;

        public bool CanSwitchToAgency => _authService.CurrentUser?.HasAgency == true;
        public bool CanSwitchToTourist => _authService.CurrentUser?.HasTourist == true;

        public bool TryHandleHardwareBack() => HardwareBackHandler?.Invoke() ?? false;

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
        public event Action? OnConnectivityChanged;
        public event Action? OnOutboxStateChanged;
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
            SaveMode();
            OnModeChanged?.Invoke();
        }

        public void SwitchToTouristMode()
        {
            if (!CanSwitchToTourist) return;
            CurrentMode = AppMode.Tourist;
            SaveMode();
            OnModeChanged?.Invoke();
        }

        public void ResetModeOnLogout()
        {
            CurrentMode = AppMode.Tourist;
            try
            {
                Microsoft.Maui.Storage.Preferences.Default.Remove(ActiveModePrefKey);
            }
            catch { }
            OnModeChanged?.Invoke();
        }

        public string ResolveAllowedLandingRoute(Models.Auth.AuthResponseModel? user)
        {
            if (user == null || string.IsNullOrWhiteSpace(user.GoogleUserId))
                return "/";

            if (user.HasTourist && user.HasAgency)
            {
                if (CurrentMode == AppMode.Agency)
                {
                    SwitchToAgencyMode();
                    return "/agency";
                }
                SwitchToTouristMode();
                return "/home";
            }

            if (!user.HasTourist && user.HasAgency)
            {
                SwitchToAgencyMode();
                return "/agency";
            }

            if (user.HasTourist && !user.HasAgency)
            {
                SwitchToTouristMode();
                return "/home";
            }

            CurrentMode = AppMode.Tourist;
            return "/onboarding/step1";
        }

        private void LoadSavedMode()
        {
            try
            {
                var raw = Microsoft.Maui.Storage.Preferences.Default.Get(ActiveModePrefKey, string.Empty);
                if (Enum.TryParse<AppMode>(raw, ignoreCase: true, out var saved))
                {
                    CurrentMode = saved;
                }
            }
            catch { }
        }

        private void SaveMode()
        {
            try
            {
                Microsoft.Maui.Storage.Preferences.Default.Set(ActiveModePrefKey, CurrentMode.ToString());
            }
            catch { }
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

        private void HandleConnectivityChanged(bool isOnline)
        {
            OnConnectivityChanged?.Invoke();
            if (isOnline)
            {
                _ = TriggerRefreshAsync();
            }
        }

        private void LoadLastOfflineSync()
        {
            try
            {
                var raw = Microsoft.Maui.Storage.Preferences.Default.Get(LastOfflineSyncPrefKey, string.Empty);
                if (!string.IsNullOrWhiteSpace(raw) &&
                    DateTime.TryParse(raw, null, System.Globalization.DateTimeStyles.RoundtripKind, out var parsed))
                {
                    LastOfflineSyncUtc = parsed.Kind == DateTimeKind.Utc ? parsed : parsed.ToUniversalTime();
                }
            }
            catch { }
        }

        public void RecordOfflineSync(DateTime? utcNow = null)
        {
            var stamp = utcNow ?? DateTime.UtcNow;
            if (stamp.Kind != DateTimeKind.Utc)
                stamp = stamp.ToUniversalTime();

            LastOfflineSyncUtc = stamp;
            try
            {
                Microsoft.Maui.Storage.Preferences.Default.Set(LastOfflineSyncPrefKey, stamp.ToString("o"));
            }
            catch { }

            OnConnectivityChanged?.Invoke();
        }

        public void UpdateOutboxState(int pendingCount, bool isSyncing, string? notice = null)
        {
            PendingOutboxCount = Math.Max(0, pendingCount);
            IsSyncingOutbox = isSyncing;
            if (notice != null)
            {
                OutboxSyncNotice = notice;
            }
            OnOutboxStateChanged?.Invoke();
        }

        public void ClearOutboxNotice()
        {
            OutboxSyncNotice = null;
            OnOutboxStateChanged?.Invoke();
        }

        public static string FormatRelativeSyncTime(DateTime? utcTime)
        {
            if (!utcTime.HasValue) return string.Empty;
            var utc = utcTime.Value.Kind == DateTimeKind.Utc ? utcTime.Value : utcTime.Value.ToUniversalTime();
            var diff = DateTime.UtcNow - utc;
            if (diff.TotalSeconds < 60) return "just now";
            if (diff.TotalMinutes < 60) return $"{Math.Max(1, (int)diff.TotalMinutes)}m ago";
            if (diff.TotalHours < 24) return $"{Math.Max(1, (int)diff.TotalHours)}h ago";
            return utc.ToLocalTime().ToString("MMM dd, hh:mm tt");
        }

        public static string BuildInitialsAvatarDataUri(string? displayName)
        {
            var initials = "EC";
            if (!string.IsNullOrWhiteSpace(displayName))
            {
                var parts = displayName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2)
                {
                    initials = $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[1][0])}";
                }
                else if (parts[0].Length >= 2)
                {
                    initials = parts[0][..2].ToUpperInvariant();
                }
                else
                {
                    initials = parts[0].ToUpperInvariant();
                }
            }

            var svg = $"<svg xmlns='http://www.w3.org/2000/svg' width='96' height='96' viewBox='0 0 96 96'>" +
                      $"<rect width='96' height='96' rx='48' fill='#ccebc7'/>" +
                      $"<text x='50%' y='53%' dominant-baseline='middle' text-anchor='middle' font-family='sans-serif' font-size='34' font-weight='700' fill='#07251a'>{System.Net.WebUtility.HtmlEncode(initials)}</text>" +
                      $"</svg>";
            return $"data:image/svg+xml;utf8,{Uri.EscapeDataString(svg)}";
        }
    }
}
