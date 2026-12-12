using System.Threading.Tasks;
using Models;
using Models.Booking;

namespace IServices
{
    public interface IBookingService
    {
        Task<bool> CreateBookingAsync(BookingRequestModel request);
        Task<BookingSubmitResultModel> CreateBookingWithResultAsync(BookingRequestModel request);
        Task<System.Collections.Generic.List<BookingResponseModel>> GetMyBookingsAsync(string googleUserId);
        Task<System.Collections.Generic.List<BookingResponseModel>> GetAgencyScheduleBookingsAsync(string agencyId, int scheduleId);
        Task<bool> UpdateBookingStatusAsync(string agencyId, long bookingId, string status, string? paymentStatus = null);
        Task<bool> CancelMyBookingAsync(long bookingId, string googleUserId);
        Task<System.Collections.Generic.List<TripWallMediaModel>> GetTripWallMediaAsync(System.Collections.Generic.IEnumerable<int> scheduleIds);
        Task<TripWallMediaModel?> UploadTripWallMediaAsync(int scheduleId, string googleUserId, System.IO.Stream fileStream, string fileName, string contentType, string? caption = null);
        Task<OfflinePhotoQueueItemModel?> EnqueueOfflineTripWallPhotoAsync(int scheduleId, string googleUserId, string? tripTitle, System.IO.Stream fileStream, string fileName, string contentType, string? caption = null);
        Task<System.Collections.Generic.List<OfflinePhotoQueueItemModel>> GetQueuedTripWallPhotosAsync(string googleUserId, bool includePreview = true);
        Task RemoveQueuedTripWallPhotoAsync(long queueId);
        Task<int> FlushOfflinePhotoQueueAsync();
        Task<bool> SetPassengerCheckInAsync(long bookingId, bool isCheckedIn);
        Task<int> FlushPendingCheckInsAsync();
    }
}
