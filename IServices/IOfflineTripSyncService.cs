using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Models;
using Models.Booking;

namespace IServices
{
    public interface IOfflineTripSyncService
    {
        Task<Dictionary<int, DateTime>> GetCachedScheduleTimestampsAsync(IEnumerable<int> scheduleIds);
        Task<Dictionary<int, DateTime>> SyncConfirmedTripsAsync(string googleUserId, IEnumerable<BookingResponseModel> bookings, bool forceRefresh = false);
        Task<DateTime?> SyncSingleScheduleAsync(string googleUserId, int scheduleId);
        Task ClearUserOfflineCacheAsync(string googleUserId);
        Task<OfflineOutboxSummaryModel> GetPendingOutboxCountsAsync();
        Task<OfflineOutboxSummaryModel> FlushAllPendingOutboxAsync();
        Task<int> SyncAgencyRosterOfflineAsync(string agencyId);
    }
}
