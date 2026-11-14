using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using IServices;
using Models;
using Models.Booking;

namespace Services
{
    public class BookingService : IBookingService
    {
        private readonly HttpClient _http;
        private readonly IAuthService _authService;

        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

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

            var payload = new
            {
                p_google_user_id = user.GoogleUserId,
                p_schedule_id = request.ScheduleId,
                p_total_amount = request.TotalAmount,
                p_addon_ids = request.AddonIds ?? new List<int>()
            };

            var response = await _http.PostAsJsonAsync("rpc/sp_api_tourist_createbooking", payload);
            return response.IsSuccessStatusCode;
        }

        public async Task<List<BookingResponseModel>> GetMyBookingsAsync(string googleUserId)
        {
            if (string.IsNullOrWhiteSpace(googleUserId))
                return new List<BookingResponseModel>();

            try
            {
                var url = $"bookings?googleuserid=eq.{Uri.EscapeDataString(googleUserId)}&select=*,googleusers(fullname,emailaddress,tourists(phonenumber)),packageschedules(scheduleid,packageid,agencyid,startdate,starttime,completedat,packages(title,days,packageimages(imageurl,isthumbnail)))&order=createdat.desc";
                var rows = await _http.GetFromJsonAsync<List<BookingJoinedRow>>(url, _jsonOptions) ?? new List<BookingJoinedRow>();
                return rows.Select(MapBookingRow).ToList();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching user bookings: {ex.Message}");
                return new List<BookingResponseModel>();
            }
        }

        public async Task<List<BookingResponseModel>> GetAgencyScheduleBookingsAsync(string agencyId, int scheduleId)
        {
            try
            {
                var url = $"bookings?scheduleid=eq.{scheduleId}&select=*,googleusers(fullname,emailaddress,tourists(phonenumber)),packageschedules(scheduleid,packageid,agencyid,startdate,starttime,completedat,packages(title,days,packageimages(imageurl,isthumbnail)))&order=createdat.desc";
                var rows = await _http.GetFromJsonAsync<List<BookingJoinedRow>>(url, _jsonOptions) ?? new List<BookingJoinedRow>();

                return rows
                    .Where(r => r.PackageSchedules == null || string.IsNullOrEmpty(agencyId) || string.Equals(r.PackageSchedules.AgencyId, agencyId, StringComparison.OrdinalIgnoreCase))
                    .Select(MapBookingRow)
                    .ToList();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching agency schedule bookings: {ex.Message}");
                return new List<BookingResponseModel>();
            }
        }

        public async Task<bool> UpdateBookingStatusAsync(string agencyId, long bookingId, string status, string? paymentStatus = null)
        {
            var resolvedPayment = paymentStatus ?? (string.Equals(status, "Confirmed", StringComparison.OrdinalIgnoreCase) ? "Paid" : status);

            try
            {
                var payload = new
                {
                    p_booking_id = bookingId,
                    p_agency_id = agencyId,
                    p_status = status,
                    p_payment_status = resolvedPayment
                };

                var response = await _http.PostAsJsonAsync("rpc/sp_api_agency_updatebookingstatus", payload);
                if (response.IsSuccessStatusCode)
                    return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"RPC sp_api_agency_updatebookingstatus failed, falling back to PATCH: {ex.Message}");
            }

            try
            {
                var req = new HttpRequestMessage(HttpMethod.Patch, $"bookings?bookingid=eq.{bookingId}")
                {
                    Content = JsonContent.Create(new { status = status, paymentstatus = resolvedPayment })
                };
                var patchRes = await _http.SendAsync(req);
                return patchRes.IsSuccessStatusCode;
            }
            catch
            {
                return false;
            }
        }

        private static BookingResponseModel MapBookingRow(BookingJoinedRow r)
        {
            var sched = r.PackageSchedules;
            var pkg = sched?.Packages;
            var coverImg = pkg?.PackageImages?.FirstOrDefault(i => i.IsThumbnail)?.ImageUrl
                        ?? pkg?.PackageImages?.FirstOrDefault()?.ImageUrl;
            var phone = r.GoogleUsers?.Tourists?.FirstOrDefault()?.PhoneNumber;

            var status = r.Status ?? "Pending";
            if (string.Equals(status, "Confirmed", StringComparison.OrdinalIgnoreCase) && sched != null)
            {
                var days = pkg?.Days ?? 1;
                var endDateTime = sched.StartDate.Date.Add(sched.StartTime ?? TimeSpan.Zero).AddDays(days);
                if (sched.CompletedAt.HasValue || DateTime.UtcNow > endDateTime)
                {
                    status = "Completed";
                }
            }

            return new BookingResponseModel
            {
                BookingId = r.BookingId,
                TotalAmount = r.TotalAmount,
                Status = status,
                PaymentStatus = r.PaymentStatus ?? "Pending",
                CreatedAt = r.CreatedAt,
                ScheduleId = r.ScheduleId,
                StartDate = sched?.StartDate,
                StartTime = sched?.StartTime,
                PackageId = sched?.PackageId,
                Title = pkg?.Title,
                CoverImage = coverImg,
                FullName = r.GoogleUsers?.FullName,
                EmailAddress = r.GoogleUsers?.EmailAddress,
                PhoneNumber = phone
            };
        }

        private class BookingJoinedRow
        {
            public long BookingId { get; set; }
            public string? GoogleUserId { get; set; }
            public int? ScheduleId { get; set; }
            public decimal TotalAmount { get; set; }
            public string? Status { get; set; }
            public string? PaymentStatus { get; set; }
            public DateTime CreatedAt { get; set; }
            public BookingUserDto? GoogleUsers { get; set; }
            public BookingScheduleDto? PackageSchedules { get; set; }
        }

        private class BookingUserDto
        {
            public string? FullName { get; set; }
            public string? EmailAddress { get; set; }
            public List<BookingTouristPhoneDto>? Tourists { get; set; }
        }

        private class BookingTouristPhoneDto
        {
            public string? PhoneNumber { get; set; }
        }

        private class BookingScheduleDto
        {
            public int ScheduleId { get; set; }
            public string? PackageId { get; set; }
            public string? AgencyId { get; set; }
            public DateTime StartDate { get; set; }
            public TimeSpan? StartTime { get; set; }
            public DateTime? CompletedAt { get; set; }
            public BookingPackageDto? Packages { get; set; }
        }

        private class BookingPackageDto
        {
            public string? Title { get; set; }
            public int Days { get; set; }
            public List<BookingImageDto>? PackageImages { get; set; }
        }

        private class BookingImageDto
        {
            public string? ImageUrl { get; set; }
            public bool IsThumbnail { get; set; }
        }
    }
}
