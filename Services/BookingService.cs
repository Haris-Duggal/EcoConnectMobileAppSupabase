using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using IServices;
using Models;

namespace Services
{
    public class BookingService : IBookingService
    {
        private readonly HttpClient _http;
        private readonly IAuthService _authService;

        public BookingService(HttpClient http, IAuthService authService)
        {
            _http = http;
            _authService = authService;
        }

        public async Task<bool> CreateBookingAsync(BookingRequestModel request)
        {
            var user = _authService.CurrentUser;
            if (user == null || string.IsNullOrEmpty(user.GoogleUserId))
                return false;

            var response = await _http.PostAsJsonAsync($"api/Bookings/user/{user.GoogleUserId}", request);
            return response.IsSuccessStatusCode;
        }

        public async Task<List<BookingResponseModel>> GetMyBookingsAsync(string googleUserId)
        {
            var response = await _http.GetAsync($"api/Bookings/user/{googleUserId}");
            if (response.IsSuccessStatusCode)
            {
                return await response.Content.ReadFromJsonAsync<List<BookingResponseModel>>() ?? new List<BookingResponseModel>();
            }
            return new List<BookingResponseModel>();
        }

        public async Task<List<BookingResponseModel>> GetAgencyScheduleBookingsAsync(string agencyId, int scheduleId)
        {
            var response = await _http.GetAsync($"api/Bookings/agency/{agencyId}/schedule/{scheduleId}");
            if (response.IsSuccessStatusCode)
            {
                return await response.Content.ReadFromJsonAsync<List<BookingResponseModel>>() ?? new List<BookingResponseModel>();
            }
            return new List<BookingResponseModel>();
        }

        public async Task<bool> UpdateBookingStatusAsync(string agencyId, long bookingId, string status, string? paymentStatus = null)
        {
            var payload = new { status, paymentStatus };
            var response = await _http.PutAsJsonAsync($"api/Bookings/agency/{agencyId}/booking/{bookingId}/status", payload);
            return response.IsSuccessStatusCode;
        }
    }
}
