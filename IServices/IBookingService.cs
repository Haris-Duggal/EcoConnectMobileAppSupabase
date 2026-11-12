using System.Threading.Tasks;
using Models;

namespace IServices
{
    public interface IBookingService
    {
        Task<bool> CreateBookingAsync(BookingRequestModel request);
        Task<System.Collections.Generic.List<BookingResponseModel>> GetMyBookingsAsync(string googleUserId);
        Task<System.Collections.Generic.List<BookingResponseModel>> GetAgencyScheduleBookingsAsync(string agencyId, int scheduleId);
        Task<bool> UpdateBookingStatusAsync(string agencyId, long bookingId, string status, string? paymentStatus = null);
    }
}
