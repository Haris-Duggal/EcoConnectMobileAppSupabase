using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using IServices;
using Models;
using Models.Booking;
using Services.Serialization;

namespace Services
{
    public class BookingService : IBookingService
    {
        private readonly HttpClient _http;
        private readonly IAuthService _authService;
        private readonly IR2StorageService? _r2Storage;
        private readonly LocalOfflineDbService? _offlineDb;
        private readonly IConnectivityService? _connectivity;

        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public BookingService(
            HttpClient http,
            IAuthService authService,
            IR2StorageService? r2Storage = null,
            LocalOfflineDbService? offlineDb = null,
            IConnectivityService? connectivity = null)
        {
            _http = http;
            _authService = authService;
            _r2Storage = r2Storage;
            _offlineDb = offlineDb;
            _connectivity = connectivity;
        }

        private const string BookingSelectQuery =
            "*,bookingaddons(price,packageaddons(addons(addonname))),tourists(touristid,fullname,username,phonenumber,googleusers(emailaddress)),packageschedules(scheduleid,packageid,agencyid,startdate,starttime,completedat,tripcode,agencies(agencyid,agencyname,phonenumber,logourl,isverified),packages(title,days,nights,packageimages(imageurl,isthumbnail)))";

        private string? ResolveTouristId(string? suppliedId)
        {
            if (!string.IsNullOrWhiteSpace(suppliedId) && suppliedId.StartsWith("TR", StringComparison.OrdinalIgnoreCase))
                return suppliedId;
            return _authService.CurrentUser?.TouristId;
        }

        public async Task<bool> CreateBookingAsync(BookingRequestModel request)
        {
            var result = await CreateBookingWithResultAsync(request);
            return result.Success;
        }

        public async Task<BookingSubmitResultModel> CreateBookingWithResultAsync(BookingRequestModel request)
        {
            var user = _authService.CurrentUser;
            if (user == null || !user.HasTourist || string.IsNullOrWhiteSpace(user.TouristId))
                return new BookingSubmitResultModel { Success = false, ErrorMessage = "Please complete your tourist profile before booking." };

            var seatCount = Math.Max(1, request.ParticipantCount);
            var addonIdsCsv = (request.AddonIds != null && request.AddonIds.Count > 0)
                ? string.Join(",", request.AddonIds)
                : null;

            decimal perAdditionalSeatAmount = seatCount == 1
                ? request.TotalAmount
                : (request.BasePricePerPerson > 0 && request.TotalAmount >= request.BasePricePerPerson * (seatCount - 1)
                    ? request.BasePricePerPerson
                    : Math.Round(request.TotalAmount / seatCount, 2));

            decimal firstSeatAmount = seatCount == 1
                ? request.TotalAmount
                : request.TotalAmount - (perAdditionalSeatAmount * (seatCount - 1));

            bool autoApproved = false;
            long? conversationId = null;
            string finalStatus = "Pending";

            for (int i = 0; i < seatCount; i++)
            {
                var payload = new
                {
                    p_tourist_id = user.TouristId,
                    p_schedule_id = request.ScheduleId,
                    p_total_amount = i == 0 ? firstSeatAmount : perAdditionalSeatAmount,
                    p_addon_ids = i == 0 ? addonIdsCsv : null,
                    p_trip_code = request.TripCode
                };

                var response = await _http.PostAsJsonAsync("rpc/sp_api_tourist_create_booking_v2", payload);
                if (!response.IsSuccessStatusCode)
                {
                    var errText = await response.Content.ReadAsStringAsync();
                    return new BookingSubmitResultModel
                    {
                        Success = i > 0,
                        ErrorMessage = string.IsNullOrWhiteSpace(errText) ? "Booking failed." : errText
                    };
                }

                try
                {
                    var rpcResult = await response.Content.ReadFromJsonAsync<BookingRpcResultDto>(_jsonOptions);
                    if (rpcResult != null)
                    {
                        if (rpcResult.AutoApproved) autoApproved = true;
                        if (rpcResult.ConversationId.HasValue) conversationId = rpcResult.ConversationId;
                        if (!string.IsNullOrWhiteSpace(rpcResult.Status)) finalStatus = rpcResult.Status!;
                    }
                }
                catch { }
            }

            return new BookingSubmitResultModel
            {
                Success = true,
                AutoApproved = autoApproved,
                ConversationId = conversationId,
                Status = finalStatus
            };
        }

        private class BookingRpcResultDto
        {
            public long BookingId { get; set; }
            public string? Status { get; set; }
            public string? PaymentStatus { get; set; }
            public bool AutoApproved { get; set; }
            public long? ConversationId { get; set; }
        }

        public async Task<List<BookingResponseModel>> GetMyBookingsAsync(string touristOrUserId)
        {
            var touristId = ResolveTouristId(touristOrUserId);
            if (string.IsNullOrWhiteSpace(touristId))
                return new List<BookingResponseModel>();

            if (_connectivity != null && !_connectivity.IsOnline)
            {
                return _offlineDb != null
                    ? await _offlineDb.GetUserBookingsAsync(touristId)
                    : new List<BookingResponseModel>();
            }

            try
            {
                var url = $"bookings?touristid=eq.{Uri.EscapeDataString(touristId)}&select={BookingSelectQuery}&order=createdat.desc";
                var response = await _http.GetAsync(url);
                response.EnsureSuccessStatusCode();

                var rows = await response.Content.ReadFromJsonAsync<List<BookingJoinedRow>>(_jsonOptions) ?? new List<BookingJoinedRow>();
                var mapped = rows.Select(MapBookingRow).ToList();

                if (_offlineDb != null)
                {
                    await _offlineDb.SaveUserBookingsAsync(touristId, mapped);
                }

                return mapped;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching user bookings: {ex.Message}");
                if (_offlineDb != null)
                {
                    return await _offlineDb.GetUserBookingsAsync(touristId);
                }
                return new List<BookingResponseModel>();
            }
        }

        public async Task<List<BookingResponseModel>> GetAgencyScheduleBookingsAsync(string agencyId, int scheduleId)
        {
            if (scheduleId <= 0)
                return new List<BookingResponseModel>();

            if (_connectivity != null && !_connectivity.IsOnline)
            {
                return _offlineDb != null
                    ? await _offlineDb.GetAgencyScheduleRosterAsync(agencyId, scheduleId)
                    : new List<BookingResponseModel>();
            }

            try
            {
                var url = $"bookings?scheduleid=eq.{scheduleId}&select={BookingSelectQuery}&order=createdat.desc";
                var response = await _http.GetAsync(url);
                response.EnsureSuccessStatusCode();

                var rows = await response.Content.ReadFromJsonAsync<List<BookingJoinedRow>>(_jsonOptions) ?? new List<BookingJoinedRow>();
                var mapped = rows
                    .Where(r => r.PackageSchedules == null || string.IsNullOrEmpty(agencyId) || string.Equals(r.PackageSchedules.AgencyId, agencyId, StringComparison.OrdinalIgnoreCase))
                    .Select(MapBookingRow)
                    .ToList();

                if (_offlineDb != null)
                {
                    mapped = await _offlineDb.SaveAgencyScheduleRosterAsync(agencyId, scheduleId, mapped);
                }

                return mapped;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching agency schedule bookings: {ex.Message}");
                if (_offlineDb != null)
                {
                    return await _offlineDb.GetAgencyScheduleRosterAsync(agencyId, scheduleId);
                }
                return new List<BookingResponseModel>();
            }
        }

        public async Task<bool> CancelMyBookingAsync(long bookingId, string touristOrUserId)
        {
            var touristId = ResolveTouristId(touristOrUserId);
            if (bookingId <= 0 || string.IsNullOrWhiteSpace(touristId))
                return false;

            try
            {
                var req = new HttpRequestMessage(
                    HttpMethod.Patch,
                    $"bookings?bookingid=eq.{bookingId}&touristid=eq.{Uri.EscapeDataString(touristId)}")
                {
                    Content = JsonContent.Create(new { status = "Cancelled", paymentstatus = "Cancelled" })
                };
                var res = await _http.SendAsync(req);
                if (res.IsSuccessStatusCode)
                {
                    await SyncBookingConversationMembershipAsync(bookingId, "Cancelled");
                    return true;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error cancelling booking {bookingId}: {ex.Message}");
            }
            return false;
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
                var url = $"bookings?bookingid=eq.{bookingId}&select=bookingid,touristid,scheduleid,packageschedules(scheduleid,packageid,agencyid,startdate,packages(title),agencies(agencyid,googleuserid))";
                var rows = await _http.GetFromJsonAsync<List<BookingJoinedRow>>(url, _jsonOptions);
                var booking = rows?.FirstOrDefault();
                if (booking == null || !booking.ScheduleId.HasValue || string.IsNullOrWhiteSpace(booking.TouristId))
                    return;

                var scheduleId = booking.ScheduleId.Value;
                var sched = booking.PackageSchedules;
                var agencyId = sched?.AgencyId ?? sched?.Agencies?.AgencyId ?? string.Empty;
                var agencyUserId = sched?.Agencies?.GoogleUserId ?? string.Empty;

                var convRows = await _http.GetFromJsonAsync<List<ConversationSimpleDto>>(
                    $"conversations?scheduleid=eq.{scheduleId}&select=conversationid,scheduleid,agencyid,agencyuserid",
                    _jsonOptions);
                var conv = convRows?.FirstOrDefault();

                if (string.Equals(status, "Confirmed", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(status, "Paid", StringComparison.OrdinalIgnoreCase))
                {
                    if (conv == null && sched != null && !string.IsNullOrWhiteSpace(agencyId))
                    {
                        var insertReq = new HttpRequestMessage(HttpMethod.Post, "conversations")
                        {
                            Content = JsonContent.Create(new
                            {
                                scheduleid = scheduleId,
                                agencyid = agencyId,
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
                            $"conversationmembers?conversationid=eq.{conv.ConversationId}&select=conversationid,touristid,agencyid,role",
                            _jsonOptions) ?? new List<ConversationMemberSimpleDto>();

                        if (!string.IsNullOrWhiteSpace(agencyId) &&
                            !existingMembers.Any(m => string.Equals(m.AgencyId, agencyId, StringComparison.OrdinalIgnoreCase)))
                        {
                            await _http.PostAsJsonAsync("conversationmembers", new
                            {
                                conversationid = conv.ConversationId,
                                agencyid = agencyId,
                                role = "Admin"
                            });
                        }

                        if (!existingMembers.Any(m => string.Equals(m.TouristId, booking.TouristId, StringComparison.OrdinalIgnoreCase)))
                        {
                            await _http.PostAsJsonAsync("conversationmembers", new
                            {
                                conversationid = conv.ConversationId,
                                touristid = booking.TouristId,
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
                            $"conversationmembers?conversationid=eq.{conv.ConversationId}&touristid=eq.{Uri.EscapeDataString(booking.TouristId)}&role=neq.Admin");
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
            var ids = scheduleIds?.Where(id => id > 0).Distinct().ToList() ?? new List<int>();
            if (ids.Count == 0)
                return new List<TripWallMediaModel>();

            if (_connectivity != null && !_connectivity.IsOnline)
            {
                return _offlineDb != null
                    ? await _offlineDb.GetTripWallMediaAsync(ids)
                    : new List<TripWallMediaModel>();
            }

            try
            {
                var csv = string.Join(",", ids);
                var response = await _http.GetAsync($"tripwallmedia?scheduleid=in.({csv})&order=createdat.desc");
                response.EnsureSuccessStatusCode();

                var media = await response.Content.ReadFromJsonAsync<List<TripWallMediaModel>>(_jsonOptions) ?? new List<TripWallMediaModel>();
                if (_offlineDb != null)
                {
                    await _offlineDb.SaveTripWallMediaAsync(ids, media);
                }
                return media;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching trip wall media: {ex.Message}");
                if (_offlineDb != null)
                {
                    return await _offlineDb.GetTripWallMediaAsync(ids);
                }
                return new List<TripWallMediaModel>();
            }
        }

        public async Task<TripWallMediaModel?> UploadTripWallMediaAsync(
            int scheduleId,
            string touristOrUserId,
            Stream fileStream,
            string fileName,
            string contentType,
            string? caption = null)
        {
            var touristId = ResolveTouristId(touristOrUserId);
            if (_r2Storage == null || scheduleId <= 0 || string.IsNullOrWhiteSpace(touristId))
                return null;

            try
            {
                var imageUrl = await _r2Storage.UploadImageAsync(fileStream, fileName, contentType, $"tripwall/{scheduleId}");
                var req = new HttpRequestMessage(HttpMethod.Post, "tripwallmedia")
                {
                    Content = JsonContent.Create(new
                    {
                        scheduleid = scheduleId,
                        touristid = touristId,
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
                    var created = inserted?.FirstOrDefault();
                    if (created != null && _offlineDb != null)
                    {
                        await _offlineDb.UpsertSingleTripWallMediaAsync(created);
                    }
                    return created;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error uploading trip wall memory: {ex.Message}");
            }
            return null;
        }

        public async Task<OfflinePhotoQueueItemModel?> EnqueueOfflineTripWallPhotoAsync(
            int scheduleId,
            string googleUserId,
            string? tripTitle,
            Stream fileStream,
            string fileName,
            string contentType,
            string? caption = null)
        {
            if (_offlineDb == null || scheduleId <= 0 || string.IsNullOrWhiteSpace(googleUserId) || fileStream == null)
                return null;

            try
            {
                var queueFolder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "offline_tripwall_queue");
                Directory.CreateDirectory(queueFolder);

                var safeFileName = SanitizeFileName(string.IsNullOrWhiteSpace(fileName) ? "memory.jpg" : fileName);
                var destPath = Path.Combine(queueFolder, $"{Guid.NewGuid():N}_{safeFileName}");

                if (fileStream.CanSeek)
                    fileStream.Position = 0;

                using (var dest = File.Create(destPath))
                {
                    await fileStream.CopyToAsync(dest);
                }

                var resolvedType = string.IsNullOrWhiteSpace(contentType) ? "image/jpeg" : contentType;
                var item = new OfflinePhotoQueueItemModel
                {
                    UserId = googleUserId,
                    ScheduleId = scheduleId,
                    TripTitle = tripTitle,
                    LocalFilePath = destPath,
                    FileName = safeFileName,
                    ContentType = resolvedType,
                    Caption = string.IsNullOrWhiteSpace(caption) ? null : caption.Trim(),
                    CreatedAtUtc = DateTime.UtcNow,
                    SyncStatus = "Pending"
                };

                await _offlineDb.EnqueueOfflinePhotoAsync(item);

                try
                {
                    var info = new FileInfo(destPath);
                    if (info.Length > 0 && info.Length <= 8 * 1024 * 1024)
                    {
                        var bytes = await File.ReadAllBytesAsync(destPath);
                        item.PreviewDataUri = $"data:{resolvedType};base64,{Convert.ToBase64String(bytes)}";
                    }
                }
                catch { }

                return item;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error staging offline Trip Wall photo: {ex.Message}");
                return null;
            }
        }

        public async Task<List<OfflinePhotoQueueItemModel>> GetQueuedTripWallPhotosAsync(string googleUserId, bool includePreview = true)
        {
            if (_offlineDb == null || string.IsNullOrWhiteSpace(googleUserId))
                return new List<OfflinePhotoQueueItemModel>();

            return await _offlineDb.GetOfflinePhotoQueueAsync(googleUserId, includePreviewDataUri: includePreview, oldestFirst: false);
        }

        public async Task RemoveQueuedTripWallPhotoAsync(long queueId)
        {
            if (_offlineDb == null || queueId <= 0)
                return;

            await _offlineDb.DeleteOfflinePhotoQueueItemAsync(queueId, deleteLocalFile: true);
        }

        public async Task<int> FlushOfflinePhotoQueueAsync()
        {
            if (_offlineDb == null || (_connectivity != null && !_connectivity.IsOnline))
                return 0;

            var queued = await _offlineDb.GetOfflinePhotoQueueAsync(userId: null, includePreviewDataUri: false, oldestFirst: true);
            if (queued.Count == 0)
                return 0;

            int flushed = 0;
            foreach (var item in queued)
            {
                if (_connectivity != null && !_connectivity.IsOnline)
                    break;

                if (string.IsNullOrWhiteSpace(item.LocalFilePath) || !File.Exists(item.LocalFilePath))
                {
                    await _offlineDb.DeleteOfflinePhotoQueueItemAsync(item.QueueId, deleteLocalFile: false);
                    continue;
                }

                try
                {
                    using var fs = File.OpenRead(item.LocalFilePath);
                    var uploaded = await UploadTripWallMediaAsync(
                        item.ScheduleId,
                        item.UserId,
                        fs,
                        item.FileName,
                        item.ContentType,
                        item.Caption);

                    if (uploaded != null)
                    {
                        await _offlineDb.DeleteOfflinePhotoQueueItemAsync(item.QueueId, deleteLocalFile: true);
                        flushed++;
                    }
                    else
                    {
                        await _offlineDb.UpdateOfflinePhotoErrorAsync(item.QueueId, "Upload deferred until stable connection");
                    }
                }
                catch (Exception ex)
                {
                    await _offlineDb.UpdateOfflinePhotoErrorAsync(item.QueueId, ex.Message);
                }
            }

            return flushed;
        }

        public async Task<bool> SetPassengerCheckInAsync(long bookingId, bool isCheckedIn)
        {
            if (bookingId <= 0) return false;

            var nowUtc = isCheckedIn ? DateTime.UtcNow : (DateTime?)null;

            if (_offlineDb != null)
            {
                await _offlineDb.UpdatePassengerCheckInLocalAsync(bookingId, isCheckedIn, nowUtc, pendingSync: true);
            }

            if (_connectivity == null || _connectivity.IsOnline)
            {
                try
                {
                    var req = new HttpRequestMessage(HttpMethod.Patch, $"bookings?bookingid=eq.{bookingId}")
                    {
                        Content = JsonContent.Create(new { ischeckedin = isCheckedIn, checkedinat = nowUtc })
                    };
                    var res = await _http.SendAsync(req);
                    if (res.IsSuccessStatusCode && _offlineDb != null)
                    {
                        await _offlineDb.MarkPassengerCheckInSyncedAsync(bookingId);
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Passenger check-in saved offline for booking {bookingId}: {ex.Message}");
                }
            }

            return true;
        }

        public async Task<int> FlushPendingCheckInsAsync()
        {
            if (_offlineDb == null || (_connectivity != null && !_connectivity.IsOnline))
                return 0;

            var pending = await _offlineDb.GetPendingCheckInUpdatesAsync();
            if (pending.Count == 0)
                return 0;

            int flushed = 0;
            foreach (var item in pending)
            {
                if (_connectivity != null && !_connectivity.IsOnline)
                    break;

                try
                {
                    var req = new HttpRequestMessage(HttpMethod.Patch, $"bookings?bookingid=eq.{item.BookingId}")
                    {
                        Content = JsonContent.Create(new { ischeckedin = item.IsCheckedIn, checkedinat = item.CheckedInAtUtc })
                    };
                    var res = await _http.SendAsync(req);
                    if (res.IsSuccessStatusCode)
                    {
                        await _offlineDb.MarkPassengerCheckInSyncedAsync(item.BookingId);
                        flushed++;
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Deferred check-in sync for booking {item.BookingId}: {ex.Message}");
                    break;
                }
            }

            return flushed;
        }

        private static string SanitizeFileName(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
            return string.IsNullOrWhiteSpace(cleaned) ? "memory.jpg" : cleaned;
        }

        private static BookingResponseModel MapBookingRow(BookingJoinedRow r)
        {
            var sched = r.PackageSchedules;
            var pkg = sched?.Packages;
            var coverImg = pkg?.PackageImages?.FirstOrDefault(i => i.IsThumbnail)?.ImageUrl
                        ?? pkg?.PackageImages?.FirstOrDefault()?.ImageUrl;
            var tourist = r.Tourists;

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

            var selectedAddons = r.BookingAddons?
                .Where(ba => !string.IsNullOrWhiteSpace(ba.PackageAddons?.Addons?.AddonName))
                .Select(ba => ba.Price > 0
                    ? $"{ba.PackageAddons!.Addons!.AddonName} (+PKR {ba.Price:N0})"
                    : ba.PackageAddons!.Addons!.AddonName!)
                .ToList() ?? new List<string>();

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
                Days = pkg?.Days,
                Nights = pkg?.Nights,
                AgencyName = sched?.Agencies?.AgencyName,
                TripCode = sched?.TripCode,
                AgencyPhone = sched?.Agencies?.PhoneNumber,
                AgencyLogoUrl = sched?.Agencies?.LogoUrl,
                IsAgencyVerified = sched?.Agencies?.IsVerified ?? false,
                SelectedAddons = selectedAddons,
                IsCheckedIn = r.IsCheckedIn,
                CheckedInAtUtc = r.CheckedInAt,
                TouristId = r.TouristId ?? tourist?.TouristId,
                TouristUsername = tourist?.Username,
                FullName = tourist?.FullName,
                EmailAddress = tourist?.GoogleUsers?.EmailAddress,
                PhoneNumber = tourist?.PhoneNumber
            };
        }

        private class BookingJoinedRow
        {
            public long BookingId { get; set; }
            public string? TouristId { get; set; }
            public string? GoogleUserId { get; set; }
            public int? ScheduleId { get; set; }
            public decimal TotalAmount { get; set; }
            public string? Status { get; set; }
            public string? PaymentStatus { get; set; }
            public DateTime CreatedAt { get; set; }
            public bool IsCheckedIn { get; set; }
            public DateTime? CheckedInAt { get; set; }
            public List<BookingAddonRowDto>? BookingAddons { get; set; }
            public BookingTouristDto? Tourists { get; set; }
            public BookingScheduleDto? PackageSchedules { get; set; }
        }

        private class BookingAddonRowDto
        {
            public decimal Price { get; set; }
            public BookingPackageAddonDto? PackageAddons { get; set; }
        }

        private class BookingPackageAddonDto
        {
            public BookingAddonNameDto? Addons { get; set; }
        }

        private class BookingAddonNameDto
        {
            public string? AddonName { get; set; }
        }

        private class BookingTouristDto
        {
            public string? TouristId { get; set; }
            public string? FullName { get; set; }
            public string? Username { get; set; }
            public string? PhoneNumber { get; set; }
            public BookingUserEmailDto? GoogleUsers { get; set; }
        }

        private class BookingUserEmailDto
        {
            public string? EmailAddress { get; set; }
        }

        private class BookingScheduleDto
        {
            public int ScheduleId { get; set; }
            public string? PackageId { get; set; }
            public string? AgencyId { get; set; }
            public DateTime StartDate { get; set; }
            public TimeSpan? StartTime { get; set; }
            public DateTime? CompletedAt { get; set; }
            public string? TripCode { get; set; }
            public BookingPackageDto? Packages { get; set; }
            public BookingAgencyDto? Agencies { get; set; }
        }

        private class BookingAgencyDto
        {
            public string? AgencyId { get; set; }
            public string? GoogleUserId { get; set; }
            public string? AgencyName { get; set; }
            public string? PhoneNumber { get; set; }
            public string? LogoUrl { get; set; }
            public bool IsVerified { get; set; }
        }

        private class BookingPackageDto
        {
            public string? Title { get; set; }
            public int Days { get; set; }
            public int Nights { get; set; }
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
            public string? TouristId { get; set; }
            public string? AgencyId { get; set; }
            public string? Role { get; set; }
        }
    }
}
