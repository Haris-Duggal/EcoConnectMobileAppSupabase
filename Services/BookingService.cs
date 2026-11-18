using System;
using System.Collections.Generic;
using System.IO;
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
        private readonly IR2StorageService? _r2Storage;

        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public BookingService(HttpClient http, IAuthService authService, IR2StorageService? r2Storage = null)
        {
            _http = http;
            _authService = authService;
            _r2Storage = r2Storage;
        }

        public async Task<bool> CreateBookingAsync(BookingRequestModel request)
        {
            var user = _authService.CurrentUser;
            if (user == null || string.IsNullOrEmpty(user.GoogleUserId))
                return false;

            var addonIdsCsv = (request.AddonIds != null && request.AddonIds.Count > 0)
                ? string.Join(",", request.AddonIds)
                : null;

            var payload = new
            {
                p_google_user_id = user.GoogleUserId,
                p_schedule_id = request.ScheduleId,
                p_total_amount = request.TotalAmount,
                p_addon_ids = addonIdsCsv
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
            var updated = false;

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
                    updated = true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"RPC sp_api_agency_updatebookingstatus failed, falling back to PATCH: {ex.Message}");
            }

            if (!updated)
            {
                try
                {
                    var req = new HttpRequestMessage(HttpMethod.Patch, $"bookings?bookingid=eq.{bookingId}")
                    {
                        Content = JsonContent.Create(new { status = status, paymentstatus = resolvedPayment })
                    };
                    var patchRes = await _http.SendAsync(req);
                    updated = patchRes.IsSuccessStatusCode;
                }
                catch
                {
                    return false;
                }
            }

            if (updated)
            {
                await SyncBookingConversationMembershipAsync(bookingId, status);
            }

            return updated;
        }

        private async Task SyncBookingConversationMembershipAsync(long bookingId, string status)
        {
            try
            {
                var url = $"bookings?bookingid=eq.{bookingId}&select=bookingid,googleuserid,scheduleid,packageschedules(scheduleid,packageid,agencyid,startdate,packages(title),agencies(googleuserid))";
                var rows = await _http.GetFromJsonAsync<List<BookingJoinedRow>>(url, _jsonOptions);
                var booking = rows?.FirstOrDefault();
                if (booking == null || !booking.ScheduleId.HasValue || string.IsNullOrWhiteSpace(booking.GoogleUserId))
                    return;

                var scheduleId = booking.ScheduleId.Value;
                var sched = booking.PackageSchedules;
                var agencyUserId = sched?.Agencies?.GoogleUserId ?? _authService.CurrentUser?.GoogleUserId ?? string.Empty;

                var convRows = await _http.GetFromJsonAsync<List<ConversationSimpleDto>>(
                    $"conversations?scheduleid=eq.{scheduleId}&select=conversationid,scheduleid,agencyid,agencyuserid",
                    _jsonOptions);
                var conv = convRows?.FirstOrDefault();

                if (string.Equals(status, "Confirmed", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(status, "Paid", StringComparison.OrdinalIgnoreCase))
                {
                    if (conv == null && sched != null && !string.IsNullOrWhiteSpace(agencyUserId))
                    {
                        var insertReq = new HttpRequestMessage(HttpMethod.Post, "conversations")
                        {
                            Content = JsonContent.Create(new
                            {
                                scheduleid = scheduleId,
                                agencyid = sched.AgencyId,
                                agencyuserid = agencyUserId,
                                groupname = $"{sched.Packages?.Title ?? "Expedition"} ({sched.StartDate:MMM dd})",
                                status = "Active"
                            })
                        };
                        insertReq.Headers.Add("Prefer", "return=representation");

                        var insertRes = await _http.SendAsync(insertReq);
                        if (insertRes.IsSuccessStatusCode)
                        {
                            var created = await insertRes.Content.ReadFromJsonAsync<List<ConversationSimpleDto>>(_jsonOptions);
                            conv = created?.FirstOrDefault();
                        }
                    }

                    if (conv != null && conv.ConversationId > 0)
                    {
                        var existingMembers = await _http.GetFromJsonAsync<List<ConversationMemberSimpleDto>>(
                            $"conversationmembers?conversationid=eq.{conv.ConversationId}&select=conversationid,googleuserid,role",
                            _jsonOptions) ?? new List<ConversationMemberSimpleDto>();

                        if (!string.IsNullOrWhiteSpace(agencyUserId) &&
                            !existingMembers.Any(m => string.Equals(m.GoogleUserId, agencyUserId, StringComparison.OrdinalIgnoreCase)))
                        {
                            await _http.PostAsJsonAsync("conversationmembers", new
                            {
                                conversationid = conv.ConversationId,
                                googleuserid = agencyUserId,
                                role = "Admin"
                            });
                        }

                        if (!existingMembers.Any(m => string.Equals(m.GoogleUserId, booking.GoogleUserId, StringComparison.OrdinalIgnoreCase)))
                        {
                            await _http.PostAsJsonAsync("conversationmembers", new
                            {
                                conversationid = conv.ConversationId,
                                googleuserid = booking.GoogleUserId,
                                role = "Member"
                            });
                        }
                    }
                }
                else if (string.Equals(status, "Cancelled", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(status, "Rejected", StringComparison.OrdinalIgnoreCase))
                {
                    if (conv != null && conv.ConversationId > 0)
                    {
                        await _http.DeleteAsync(
                            $"conversationmembers?conversationid=eq.{conv.ConversationId}&googleuserid=eq.{Uri.EscapeDataString(booking.GoogleUserId)}&role=neq.Admin");
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error syncing booking conversation membership: {ex.Message}");
            }
        }

        public async Task<List<TripWallMediaModel>> GetTripWallMediaAsync(IEnumerable<int> scheduleIds)
        {
            var ids = scheduleIds?.Distinct().ToList() ?? new List<int>();
            if (ids.Count == 0)
                return new List<TripWallMediaModel>();

            try
            {
                var csv = string.Join(",", ids);
                return await _http.GetFromJsonAsync<List<TripWallMediaModel>>(
                    $"tripwallmedia?scheduleid=in.({csv})&order=createdat.desc",
                    _jsonOptions) ?? new List<TripWallMediaModel>();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching trip wall media: {ex.Message}");
                return new List<TripWallMediaModel>();
            }
        }

        public async Task<TripWallMediaModel?> UploadTripWallMediaAsync(
            int scheduleId,
            string googleUserId,
            Stream fileStream,
            string fileName,
            string contentType,
            string? caption = null)
        {
            if (_r2Storage == null || scheduleId <= 0 || string.IsNullOrWhiteSpace(googleUserId))
                return null;

            try
            {
                var imageUrl = await _r2Storage.UploadImageAsync(fileStream, fileName, contentType, $"tripwall/{scheduleId}");
                var req = new HttpRequestMessage(HttpMethod.Post, "tripwallmedia")
                {
                    Content = JsonContent.Create(new
                    {
                        scheduleid = scheduleId,
                        googleuserid = googleUserId,
                        imageurl = imageUrl,
                        caption = caption,
                        isapproved = true
                    })
                };
                req.Headers.Add("Prefer", "return=representation");

                var res = await _http.SendAsync(req);
                if (res.IsSuccessStatusCode)
                {
                    var inserted = await res.Content.ReadFromJsonAsync<List<TripWallMediaModel>>(_jsonOptions);
                    return inserted?.FirstOrDefault();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error uploading trip wall memory: {ex.Message}");
            }
            return null;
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
            public BookingAgencyDto? Agencies { get; set; }
        }

        private class BookingAgencyDto
        {
            public string? GoogleUserId { get; set; }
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

        private class ConversationSimpleDto
        {
            public long ConversationId { get; set; }
            public int ScheduleId { get; set; }
            public string? AgencyId { get; set; }
            public string? AgencyUserId { get; set; }
        }

        private class ConversationMemberSimpleDto
        {
            public long ConversationId { get; set; }
            public string? GoogleUserId { get; set; }
            public string? Role { get; set; }
        }
    }
}
