using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IServices;
using Models;
using Models.Booking;

namespace Services
{
    public class OfflineTripSyncService : IOfflineTripSyncService
    {
        private readonly ITourService _tourService;
        private readonly IChatService _chatService;
        private readonly IBookingService _bookingService;
        private readonly IScheduleService _scheduleService;
        private readonly LocalOfflineDbService _offlineDb;
        private readonly LocalChatDbService _localChatDb;
        private readonly IConnectivityService _connectivity;

        private static readonly TimeSpan CacheFreshnessWindow = TimeSpan.FromMinutes(15);
        private static readonly SemaphoreSlim _outboxLock = new(1, 1);

        public OfflineTripSyncService(
            ITourService tourService,
            IChatService chatService,
            IBookingService bookingService,
            IScheduleService scheduleService,
            LocalOfflineDbService offlineDb,
            LocalChatDbService localChatDb,
            IConnectivityService connectivity)
        {
            _tourService = tourService;
            _chatService = chatService;
            _bookingService = bookingService;
            _scheduleService = scheduleService;
            _offlineDb = offlineDb;
            _localChatDb = localChatDb;
            _connectivity = connectivity;
        }

        public Task<Dictionary<int, DateTime>> GetCachedScheduleTimestampsAsync(IEnumerable<int> scheduleIds) =>
            _offlineDb.GetCachedItineraryTimestampsAsync(scheduleIds);

        public async Task<Dictionary<int, DateTime>> SyncConfirmedTripsAsync(
            string googleUserId,
            IEnumerable<BookingResponseModel> bookings,
            bool forceRefresh = false)
        {
            var bookingList = bookings?.ToList() ?? new List<BookingResponseModel>();
            var allScheduleIds = bookingList
                .Where(b => b.ScheduleId.HasValue && b.ScheduleId.Value > 0)
                .Select(b => b.ScheduleId!.Value)
                .Distinct()
                .ToList();

            if (allScheduleIds.Count == 0)
                return new Dictionary<int, DateTime>();

            var existingTimestamps = await _offlineDb.GetCachedItineraryTimestampsAsync(allScheduleIds);
            if (!_connectivity.IsOnline || string.IsNullOrWhiteSpace(googleUserId))
                return existingTimestamps;

            // Prioritize active Confirmed/Paid trips first, then Completed trips
            var targetScheduleIds = bookingList
                .Where(b => b.ScheduleId.HasValue && b.ScheduleId.Value > 0 && IsOfflineEligibleStatus(b.Status))
                .OrderBy(b => IsActiveConfirmedStatus(b.Status) ? 0 : 1)
                .Select(b => b.ScheduleId!.Value)
                .Distinct()
                .ToList();

            if (targetScheduleIds.Count == 0)
                return existingTimestamps;

            List<Models.Chat.TripConversationModel> conversations;
            try
            {
                conversations = await _chatService.GetMyTripConversationsAsync(googleUserId);
            }
            catch
            {
                conversations = new List<Models.Chat.TripConversationModel>();
            }

            var convBySchedule = conversations
                .GroupBy(c => c.ScheduleId)
                .ToDictionary(g => g.Key, g => g.First());

            var nowUtc = DateTime.UtcNow;
            foreach (var scheduleId in targetScheduleIds)
            {
                var isFresh = !forceRefresh &&
                              existingTimestamps.TryGetValue(scheduleId, out var syncedAt) &&
                              (nowUtc - syncedAt) <= CacheFreshnessWindow;

                if (isFresh)
                    continue;

                try
                {
                    await _tourService.GetTourDetailsAsync(scheduleId);

                    if (convBySchedule.TryGetValue(scheduleId, out var conv) && conv.ConversationId > 0)
                    {
                        await _chatService.GetTripMembersAsync(conv.ConversationId);
                        await _chatService.GetLocalMessagesAsync(conv.ConversationId, googleUserId);
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Offline pre-sync failed for schedule {scheduleId}: {ex.Message}");
                }
            }

            return await _offlineDb.GetCachedItineraryTimestampsAsync(allScheduleIds);
        }

        public async Task<DateTime?> SyncSingleScheduleAsync(string googleUserId, int scheduleId)
        {
            if (scheduleId <= 0 || !_connectivity.IsOnline)
                return null;

            var details = await _tourService.GetTourDetailsAsync(scheduleId);

            if (!string.IsNullOrWhiteSpace(googleUserId))
            {
                try
                {
                    var conversations = await _chatService.GetMyTripConversationsAsync(googleUserId);
                    var conv = conversations.FirstOrDefault(c => c.ScheduleId == scheduleId);
                    if (conv != null && conv.ConversationId > 0)
                    {
                        await _chatService.GetTripMembersAsync(conv.ConversationId);
                        await _chatService.GetLocalMessagesAsync(conv.ConversationId, googleUserId);
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Offline single chat sync failed for schedule {scheduleId}: {ex.Message}");
                }
            }

            return details != null ? DateTime.UtcNow : null;
        }

        public Task ClearUserOfflineCacheAsync(string googleUserId) =>
            _offlineDb.ClearUserOfflineDataAsync(googleUserId);

        public async Task<OfflineOutboxSummaryModel> GetPendingOutboxCountsAsync()
        {
            var chatCount = await _localChatDb.GetPendingMessageCountAsync();
            var photoCount = await _offlineDb.GetPendingPhotoQueueCountAsync();
            var checkInCount = await _offlineDb.GetPendingCheckInCountAsync();

            return new OfflineOutboxSummaryModel
            {
                PendingChatMessages = chatCount,
                PendingPhotos = photoCount,
                PendingCheckIns = checkInCount
            };
        }

        public async Task<OfflineOutboxSummaryModel> FlushAllPendingOutboxAsync()
        {
            if (!_connectivity.IsOnline)
            {
                return await GetPendingOutboxCountsAsync();
            }

            await _outboxLock.WaitAsync();
            try
            {
                // Flush in strict order: 1) Chat messages, 2) Trip Wall photos, 3) Agency check-ins
                var flushedChat = await _chatService.FlushPendingMessagesAsync();
                var flushedPhotos = await _bookingService.FlushOfflinePhotoQueueAsync();
                var flushedCheckIns = await _bookingService.FlushPendingCheckInsAsync();

                var remaining = await GetPendingOutboxCountsAsync();
                remaining.FlushedChatMessages = flushedChat;
                remaining.FlushedPhotos = flushedPhotos;
                remaining.FlushedCheckIns = flushedCheckIns;
                return remaining;
            }
            finally
            {
                _outboxLock.Release();
            }
        }

        public async Task<int> SyncAgencyRosterOfflineAsync(string agencyId)
        {
            if (string.IsNullOrWhiteSpace(agencyId) || !_connectivity.IsOnline)
                return 0;

            try
            {
                var schedules = await _scheduleService.GetAgencySchedulesAsync(agencyId);
                var activeSchedules = schedules.Where(s => !s.IsCancelled).ToList();
                if (activeSchedules.Count == 0)
                    return 0;

                int totalConfirmed = 0;
                foreach (var sched in activeSchedules)
                {
                    if (!_connectivity.IsOnline) break;

                    var bookings = await _bookingService.GetAgencyScheduleBookingsAsync(agencyId, sched.ScheduleId);
                    totalConfirmed += bookings.Count(b =>
                        string.Equals(b.Status, "Confirmed", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(b.Status, "Paid", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(b.Status, "Completed", StringComparison.OrdinalIgnoreCase));
                }

                return totalConfirmed;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error warming agency offline roster: {ex.Message}");
                return 0;
            }
        }

        private static bool IsActiveConfirmedStatus(string? status) =>
            string.Equals(status, "Confirmed", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(status, "Paid", StringComparison.OrdinalIgnoreCase);

        private static bool IsOfflineEligibleStatus(string? status) =>
            IsActiveConfirmedStatus(status) ||
            string.Equals(status, "Completed", StringComparison.OrdinalIgnoreCase);
    }
}
