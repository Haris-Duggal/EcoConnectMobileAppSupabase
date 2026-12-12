using IServices;
using Models.Chat;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Services.Serialization;

namespace Services
{
    public class ChatService : IChatService
    {
        private readonly HttpClient _http;
        private readonly LocalChatDbService _localDb;
        private readonly LocalOfflineDbService? _offlineDb;
        private readonly IConnectivityService? _connectivity;
        private readonly IChatHubClient? _hubClient;

        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public ChatService(
            HttpClient http,
            LocalChatDbService localDb,
            LocalOfflineDbService? offlineDb = null,
            IConnectivityService? connectivity = null,
            IChatHubClient? hubClient = null)
        {
            _http = http;
            _localDb = localDb;
            _offlineDb = offlineDb;
            _connectivity = connectivity;
            _hubClient = hubClient;
        }

        public async Task<List<TripConversationModel>> GetMyTripConversationsAsync(string googleUserId)
        {
            if (string.IsNullOrWhiteSpace(googleUserId))
                return new List<TripConversationModel>();

            if (_connectivity != null && !_connectivity.IsOnline)
            {
                return _offlineDb != null
                    ? await _offlineDb.GetUserConversationsAsync(googleUserId)
                    : new List<TripConversationModel>();
            }

            try
            {
                // Fetch confirmed/completed booking schedule IDs for this user so historical confirmed bookings also appear
                var confirmedScheduleIds = new HashSet<int>();
                try
                {
                    var userBookings = await _http.GetFromJsonAsync<List<ConfirmedBookingScheduleDto>>(
                        $"bookings?googleuserid=eq.{Uri.EscapeDataString(googleUserId)}&status=in.(Confirmed,Paid,Completed)&select=scheduleid",
                        _jsonOptions);
                    if (userBookings != null)
                    {
                        foreach (var b in userBookings.Where(b => b.ScheduleId.HasValue))
                        {
                            confirmedScheduleIds.Add(b.ScheduleId!.Value);
                        }
                    }
                }
                catch { }

                var url = "conversations?select=*,packageschedules(scheduleid,packageid,agencyid,startdate,starttime,iscancelled,completedat,tripcode,isprivate,packages(title,days,packageimages(imageurl,isthumbnail)),agencies(googleuserid)),conversationmembers(googleuserid,role)&order=createdat.desc";
                var response = await _http.GetAsync(url);
                response.EnsureSuccessStatusCode();

                var rows = await response.Content.ReadFromJsonAsync<List<ConversationJoinedRow>>(_jsonOptions) ?? new List<ConversationJoinedRow>();

                var matchingRows = new List<ConversationJoinedRow>();
                foreach (var r in rows)
                {
                    var isMember = r.ConversationMembers != null &&
                                   r.ConversationMembers.Any(m => string.Equals(m.GoogleUserId, googleUserId, StringComparison.OrdinalIgnoreCase));
                    var isAgencyOwner = string.Equals(r.PackageSchedules?.Agencies?.GoogleUserId, googleUserId, StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(r.AgencyUserId, googleUserId, StringComparison.OrdinalIgnoreCase);
                    var hasConfirmedBooking = confirmedScheduleIds.Contains(r.ScheduleId);

                    if (isMember || isAgencyOwner || hasConfirmedBooking)
                    {
                        // Auto-heal missing conversationmembers entry if user is agency owner or has confirmed booking
                        if (!isMember && r.ConversationId > 0)
                        {
                            var role = isAgencyOwner ? "Admin" : "Member";
                            try
                            {
                                await _http.PostAsJsonAsync("conversationmembers", new
                                {
                                    conversationid = r.ConversationId,
                                    googleuserid = googleUserId,
                                    role = role
                                });
                                r.ConversationMembers ??= new List<ConversationMemberRow>();
                                r.ConversationMembers.Add(new ConversationMemberRow
                                {
                                    ConversationId = r.ConversationId,
                                    GoogleUserId = googleUserId,
                                    Role = role,
                                    JoinedAt = DateTime.UtcNow
                                });
                            }
                            catch { }
                        }

                        matchingRows.Add(r);
                    }
                }

                var result = matchingRows
                    .Select(r => MapConversationRow(r, googleUserId))
                    .ToList();

                if (_offlineDb != null)
                {
                    await _offlineDb.SaveUserConversationsAsync(googleUserId, result);
                }

                return result;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching trip conversations: {ex.Message}");
                if (_offlineDb != null)
                {
                    return await _offlineDb.GetUserConversationsAsync(googleUserId);
                }
                return new List<TripConversationModel>();
            }
        }

        public async Task<TripConversationModel?> GetOrCreateTripGroupAsync(int scheduleId, string googleUserId)
        {
            try
            {
                try
                {
                    var rpcRes = await _http.PostAsJsonAsync(
                        "rpc/sp_api_chat_getorcreatetripgroup",
                        new { p_schedule_id = scheduleId, p_google_user_id = googleUserId });

                    if (rpcRes.IsSuccessStatusCode)
                    {
                        var rpcRows = await rpcRes.Content.ReadFromJsonAsync<List<TripConversationModel>>(_jsonOptions);
                        var conv = rpcRows?.FirstOrDefault();
                        if (conv != null && conv.ConversationId > 0)
                        {
                            conv.GroupName = !string.IsNullOrWhiteSpace(conv.GroupName) ? conv.GroupName : "Expedition Group";
                            conv.AgencyId ??= string.Empty;
                            conv.AgencyUserId ??= string.Empty;
                            conv.Status = string.IsNullOrWhiteSpace(conv.Status) ? "Active" : conv.Status;
                            conv.PackageId ??= string.Empty;
                            try
                            {
                                var codeRows = await _http.GetFromJsonAsync<List<ScheduleCodeMetaDto>>(
                                    $"packageschedules?scheduleid=eq.{scheduleId}&select=tripcode,isprivate",
                                    _jsonOptions);
                                var meta = codeRows?.FirstOrDefault();
                                if (meta != null)
                                {
                                    conv.TripCode = meta.TripCode;
                                    conv.IsPrivate = meta.IsPrivate;
                                }
                            }
                            catch { }
                            return conv;
                        }
                    }
                }
                catch (Exception rpcEx)
                {
                    Console.WriteLine($"RPC sp_api_chat_getorcreatetripgroup failed, falling back to REST: {rpcEx.Message}");
                }

                var url = $"conversations?scheduleid=eq.{scheduleId}&select=*,packageschedules(scheduleid,packageid,agencyid,startdate,starttime,iscancelled,completedat,tripcode,isprivate,packages(title,days,packageimages(imageurl,isthumbnail)),agencies(googleuserid)),conversationmembers(googleuserid,role)";
                var existing = await _http.GetFromJsonAsync<List<ConversationJoinedRow>>(url, _jsonOptions);
                if (existing != null && existing.Count > 0)
                {
                    var existingConv = existing[0];
                    var ownerId = existingConv.PackageSchedules?.Agencies?.GoogleUserId ?? existingConv.AgencyUserId ?? googleUserId;
                    await EnsureScheduleMembersSyncedAsync(existingConv.ConversationId, scheduleId, ownerId);

                    var refreshedExisting = await _http.GetFromJsonAsync<List<ConversationJoinedRow>>(url, _jsonOptions);
                    if (refreshedExisting != null && refreshedExisting.Count > 0)
                        return MapConversationRow(refreshedExisting[0], googleUserId);

                    return MapConversationRow(existingConv, googleUserId);
                }

                // Fetch schedule details (including agency owner googleuserid) to create conversation
                var schedRows = await _http.GetFromJsonAsync<List<ConversationScheduleDto>>(
                    $"packageschedules?scheduleid=eq.{scheduleId}&select=scheduleid,packageid,agencyid,startdate,starttime,packages(title,days),agencies(googleuserid)",
                    _jsonOptions);
                var sched = schedRows?.FirstOrDefault();
                if (sched == null)
                    return null;

                var agencyUserId = sched.Agencies?.GoogleUserId ?? googleUserId;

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
                    var created = await insertRes.Content.ReadFromJsonAsync<List<ConversationJoinedRow>>(_jsonOptions);
                    var conv = created?.FirstOrDefault();
                    if (conv != null)
                    {
                        await EnsureScheduleMembersSyncedAsync(conv.ConversationId, scheduleId, agencyUserId);

                        var refreshed = await _http.GetFromJsonAsync<List<ConversationJoinedRow>>(url, _jsonOptions);
                        if (refreshed != null && refreshed.Count > 0)
                            return MapConversationRow(refreshed[0], googleUserId);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error getting or creating trip group: {ex.Message}");
            }
            return null;
        }

        private async Task EnsureScheduleMembersSyncedAsync(long conversationId, int scheduleId, string agencyUserId)
        {
            if (conversationId <= 0)
                return;

            try
            {
                var existingMembers = await _http.GetFromJsonAsync<List<ConversationMemberRow>>(
                    $"conversationmembers?conversationid=eq.{conversationId}&select=conversationid,googleuserid,role",
                    _jsonOptions) ?? new List<ConversationMemberRow>();

                var memberIds = new HashSet<string>(
                    existingMembers.Where(m => !string.IsNullOrWhiteSpace(m.GoogleUserId)).Select(m => m.GoogleUserId!),
                    StringComparer.OrdinalIgnoreCase);

                if (!string.IsNullOrWhiteSpace(agencyUserId) && !memberIds.Contains(agencyUserId))
                {
                    await _http.PostAsJsonAsync("conversationmembers", new
                    {
                        conversationid = conversationId,
                        googleuserid = agencyUserId,
                        role = "Admin"
                    });
                    memberIds.Add(agencyUserId);
                }

                var confirmedBookings = await _http.GetFromJsonAsync<List<ConfirmedBookingUserDto>>(
                    $"bookings?scheduleid=eq.{scheduleId}&status=in.(Confirmed,Paid,Completed)&select=googleuserid",
                    _jsonOptions) ?? new List<ConfirmedBookingUserDto>();

                foreach (var b in confirmedBookings)
                {
                    if (!string.IsNullOrWhiteSpace(b.GoogleUserId) && !memberIds.Contains(b.GoogleUserId))
                    {
                        await _http.PostAsJsonAsync("conversationmembers", new
                        {
                            conversationid = conversationId,
                            googleuserid = b.GoogleUserId,
                            role = "Member"
                        });
                        memberIds.Add(b.GoogleUserId);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error syncing schedule members for conversation {conversationId}: {ex.Message}");
            }
        }

        public async Task<List<TripMemberModel>> GetTripMembersAsync(long conversationId)
        {
            if (_connectivity != null && !_connectivity.IsOnline)
            {
                return _offlineDb != null
                    ? await _offlineDb.GetTripMembersAsync(conversationId)
                    : new List<TripMemberModel>();
            }

            try
            {
                var membersRes = await _http.GetAsync($"conversationmembers?conversationid=eq.{conversationId}&order=joinedat.asc");
                membersRes.EnsureSuccessStatusCode();
                var members = await membersRes.Content.ReadFromJsonAsync<List<ConversationMemberRow>>(_jsonOptions) ?? new List<ConversationMemberRow>();

                if (members.Count == 0)
                {
                    if (_offlineDb != null)
                        await _offlineDb.SaveTripMembersAsync(conversationId, new List<TripMemberModel>());
                    return new List<TripMemberModel>();
                }

                var userIdsCsv = string.Join(",", members.Select(m => m.GoogleUserId).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct());
                var usersRes = await _http.GetAsync($"googleusers?googleuserid=in.({userIdsCsv})&select=googleuserid,fullname,emailaddress,tourists(profileimageurl),agencies(agencyname,logourl)");
                usersRes.EnsureSuccessStatusCode();
                var users = await usersRes.Content.ReadFromJsonAsync<List<MemberUserDto>>(_jsonOptions) ?? new List<MemberUserDto>();

                var userLookup = users.ToDictionary(u => u.GoogleUserId ?? string.Empty, u => u, StringComparer.OrdinalIgnoreCase);

                var mapped = members.Select(m =>
                {
                    userLookup.TryGetValue(m.GoogleUserId ?? string.Empty, out var u);
                    var isAdmin = string.Equals(m.Role, "Admin", StringComparison.OrdinalIgnoreCase);
                    var avatar = isAdmin
                        ? (u?.Agencies?.FirstOrDefault()?.LogoUrl ?? u?.Tourists?.FirstOrDefault()?.ProfileImageUrl)
                        : (u?.Tourists?.FirstOrDefault()?.ProfileImageUrl ?? u?.Agencies?.FirstOrDefault()?.LogoUrl);

                    var displayName = isAdmin && !string.IsNullOrWhiteSpace(u?.Agencies?.FirstOrDefault()?.AgencyName)
                        ? u!.Agencies!.First().AgencyName!
                        : (u?.FullName ?? "Trekker");

                    return new TripMemberModel
                    {
                        GoogleUserId = m.GoogleUserId ?? string.Empty,
                        FullName = displayName,
                        EmailAddress = u?.EmailAddress,
                        ProfileImageUrl = avatar,
                        Role = m.Role ?? "Member",
                        JoinedAt = m.JoinedAt
                    };
                }).ToList();

                if (_offlineDb != null)
                {
                    await _offlineDb.SaveTripMembersAsync(conversationId, mapped);
                }

                return mapped;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching trip members: {ex.Message}");
                if (_offlineDb != null)
                {
                    return await _offlineDb.GetTripMembersAsync(conversationId);
                }
                return new List<TripMemberModel>();
            }
        }

        public async Task<List<ChatMessageModel>> GetLocalMessagesAsync(long conversationId, string currentUserId)
        {
            var localMessages = await _localDb.GetMessagesAsync(conversationId, currentUserId);
            if (_connectivity != null && !_connectivity.IsOnline)
            {
                return localMessages;
            }

            var remoteMessages = await GetArchivedMessagesAsync(conversationId, currentUserId);
            if (remoteMessages.Count == 0)
                return localMessages;

            await _localDb.SyncRemoteMessagesAsync(conversationId, remoteMessages);
            var refreshedLocal = await _localDb.GetMessagesAsync(conversationId, currentUserId);
            return refreshedLocal.OrderBy(m => m.SentAt).ToList();
        }

        public async Task SaveLocalMessageAsync(ChatMessageModel message)
        {
            if (message.IsMe && message.ConversationId > 0)
            {
                message.SyncStatus = "Pending";
                await _localDb.SaveMessageAsync(message);

                if (_connectivity != null && !_connectivity.IsOnline)
                    return;

                try
                {
                    var row = new
                    {
                        conversationid = message.ConversationId,
                        senderuserid = message.SenderUserId,
                        sendername = message.SenderName,
                        senderavatar = message.SenderAvatar,
                        content = message.Content,
                        replytoid = message.ReplyToId,
                        sentat = message.SentAt
                    };
                    var res = await _http.PostAsJsonAsync("messages", row);
                    if (res.IsSuccessStatusCode)
                    {
                        message.SyncStatus = "Synced";
                        await _localDb.MarkMessageSyncedAsync(message.LocalId);
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error syncing message to Supabase (queued offline): {ex.Message}");
                }
            }
            else
            {
                message.SyncStatus = "Synced";
                await _localDb.SaveMessageAsync(message);
            }
        }

        public async Task<int> FlushPendingMessagesAsync()
        {
            if (_connectivity != null && !_connectivity.IsOnline)
                return 0;

            var pendingList = await _localDb.GetPendingMessagesAsync();
            if (pendingList.Count == 0)
                return 0;

            int flushed = 0;
            foreach (var msg in pendingList)
            {
                if (_connectivity != null && !_connectivity.IsOnline)
                    break;

                if (msg.ConversationId <= 0)
                    continue;

                try
                {
                    var row = new
                    {
                        conversationid = msg.ConversationId,
                        senderuserid = msg.SenderUserId,
                        sendername = msg.SenderName,
                        senderavatar = msg.SenderAvatar,
                        content = msg.Content,
                        replytoid = msg.ReplyToId,
                        sentat = msg.SentAt
                    };
                    var res = await _http.PostAsJsonAsync("messages", row);
                    if (res.IsSuccessStatusCode)
                    {
                        await _localDb.MarkMessageSyncedAsync(msg.LocalId);
                        flushed++;

                        if (_hubClient != null)
                        {
                            try
                            {
                                await _hubClient.SendTripMessageAsync(msg.ConversationId, new TripMessageBroadcastDto
                                {
                                    ConversationId = msg.ConversationId,
                                    SenderUserId = msg.SenderUserId,
                                    SenderName = msg.SenderName,
                                    SenderAvatar = msg.SenderAvatar,
                                    Content = msg.Content,
                                    SentAt = msg.SentAt
                                });
                            }
                            catch { }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Deferred pending chat message #{msg.LocalId}: {ex.Message}");
                    break;
                }
            }

            return flushed;
        }

        public async Task ClearLocalMessagesAsync(long conversationId)
        {
            await _localDb.ClearMessagesAsync(conversationId);
        }

        public async Task<bool> ArchiveTripChatAsync(long conversationId, string adminUserId)
        {
            try
            {
                var localMessages = await _localDb.GetMessagesAsync(conversationId, adminUserId);
                var existingRemote = await GetArchivedMessagesAsync(conversationId, adminUserId);

                var unsynced = localMessages.Where(local =>
                    !existingRemote.Any(r =>
                        string.Equals(r.SenderUserId, local.SenderUserId, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(r.Content, local.Content, StringComparison.Ordinal) &&
                        Math.Abs((r.SentAt - local.SentAt).TotalSeconds) < 10)).ToList();

                if (unsynced.Count > 0)
                {
                    var rows = unsynced.Select(m => new
                    {
                        conversationid = conversationId,
                        senderuserid = m.SenderUserId,
                        sendername = m.SenderName,
                        senderavatar = m.SenderAvatar,
                        content = m.Content,
                        replytoid = m.ReplyToId,
                        sentat = m.SentAt
                    }).ToList();

                    await _http.PostAsJsonAsync("messages", rows);
                }

                var req = new HttpRequestMessage(HttpMethod.Patch, $"conversations?conversationid=eq.{conversationId}")
                {
                    Content = JsonContent.Create(new { status = "Archived", archivedat = DateTime.UtcNow })
                };
                var patchRes = await _http.SendAsync(req);
                return patchRes.IsSuccessStatusCode;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error archiving trip chat: {ex.Message}");
                return false;
            }
        }

        public async Task<bool> DiscardTripChatAsync(long conversationId, string adminUserId)
        {
            try
            {
                var req = new HttpRequestMessage(HttpMethod.Patch, $"conversations?conversationid=eq.{conversationId}")
                {
                    Content = JsonContent.Create(new { status = "Discarded" })
                };
                var response = await _http.SendAsync(req);
                if (response.IsSuccessStatusCode)
                {
                    await _localDb.ClearMessagesAsync(conversationId);
                    return true;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error discarding trip chat: {ex.Message}");
            }
            return false;
        }

        public async Task<List<ChatMessageModel>> GetArchivedMessagesAsync(long conversationId, string googleUserId)
        {
            if (_connectivity != null && !_connectivity.IsOnline)
            {
                return await _localDb.GetMessagesAsync(conversationId, googleUserId);
            }

            try
            {
                var response = await _http.GetAsync($"messages?conversationid=eq.{conversationId}&order=sentat.asc");
                response.EnsureSuccessStatusCode();

                var rows = await response.Content.ReadFromJsonAsync<List<ArchivedServerMessageDto>>(_jsonOptions);
                if (rows != null)
                {
                    var mapped = rows.Select(s => new ChatMessageModel
                    {
                        LocalId = s.MessageId,
                        ConversationId = s.ConversationId,
                        SenderUserId = s.SenderUserId ?? string.Empty,
                        SenderName = s.SenderName ?? "Trekker",
                        SenderAvatar = s.SenderAvatar,
                        Content = s.Content ?? string.Empty,
                        ReplyToId = s.ReplyToId,
                        SentAt = s.SentAt,
                        IsMe = string.Equals(s.SenderUserId, googleUserId, StringComparison.OrdinalIgnoreCase)
                    }).ToList();

                    if (mapped.Count > 0)
                    {
                        await _localDb.SyncRemoteMessagesAsync(conversationId, mapped);
                    }

                    return mapped;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching archived messages: {ex.Message}");
            }

            return await _localDb.GetMessagesAsync(conversationId, googleUserId);
        }

        private static TripConversationModel MapConversationRow(ConversationJoinedRow r, string viewerUserId)
        {
            var sched = r.PackageSchedules;
            var pkg = sched?.Packages;
            var coverImg = pkg?.PackageImages?.FirstOrDefault(i => i.IsThumbnail)?.ImageUrl
                        ?? pkg?.PackageImages?.FirstOrDefault()?.ImageUrl;
            var agencyUserId = sched?.Agencies?.GoogleUserId ?? r.AgencyUserId ?? string.Empty;
            var days = pkg?.Days ?? 1;
            var startDate = sched?.StartDate ?? r.CreatedAt;
            var endDateTime = startDate.Date.Add(sched?.StartTime ?? TimeSpan.Zero).AddDays(days);
            var hasEnded = (sched?.CompletedAt.HasValue == true) || DateTime.UtcNow > endDateTime;

            var isAdmin = string.Equals(agencyUserId, viewerUserId, StringComparison.OrdinalIgnoreCase) ||
                          (r.ConversationMembers?.Any(m => string.Equals(m.GoogleUserId, viewerUserId, StringComparison.OrdinalIgnoreCase) && string.Equals(m.Role, "Admin", StringComparison.OrdinalIgnoreCase)) ?? false);

            return new TripConversationModel
            {
                ConversationId = r.ConversationId,
                ScheduleId = r.ScheduleId,
                GroupName = !string.IsNullOrWhiteSpace(r.GroupName) ? r.GroupName : (pkg?.Title ?? "Expedition Group"),
                GroupImageUrl = coverImg,
                AgencyId = r.AgencyId ?? sched?.AgencyId ?? string.Empty,
                AgencyUserId = agencyUserId,
                Status = r.Status ?? "Active",
                CreatedAt = r.CreatedAt,
                ArchivedAt = r.ArchivedAt,
                StartDate = startDate,
                Days = days,
                PackageId = sched?.PackageId ?? string.Empty,
                MemberCount = r.ConversationMembers?.Count ?? 0,
                IsAdmin = isAdmin,
                HasEnded = hasEnded,
                TripCode = sched?.TripCode,
                IsPrivate = sched?.IsPrivate ?? false
            };
        }

        private class ConversationJoinedRow
        {
            public long ConversationId { get; set; }
            public int ScheduleId { get; set; }
            public string? AgencyId { get; set; }
            public string? AgencyUserId { get; set; }
            public string? GroupName { get; set; }
            public string? Status { get; set; }
            public DateTime CreatedAt { get; set; }
            public DateTime? ArchivedAt { get; set; }
            public ConversationScheduleDto? PackageSchedules { get; set; }
            public List<ConversationMemberRow>? ConversationMembers { get; set; }
        }

        private class ConversationScheduleDto
        {
            public int ScheduleId { get; set; }
            public string? PackageId { get; set; }
            public string? AgencyId { get; set; }
            public DateTime StartDate { get; set; }
            public TimeSpan? StartTime { get; set; }
            public bool IsCancelled { get; set; }
            public DateTime? CompletedAt { get; set; }
            public string? TripCode { get; set; }
            public bool IsPrivate { get; set; }
            public ConversationPackageDto? Packages { get; set; }
            public ConversationAgencyDto? Agencies { get; set; }
        }

        private class ConversationPackageDto
        {
            public string? Title { get; set; }
            public int Days { get; set; }
            public List<ConversationImageDto>? PackageImages { get; set; }
        }

        private class ConversationImageDto
        {
            public string? ImageUrl { get; set; }
            public bool IsThumbnail { get; set; }
        }

        private class ConversationAgencyDto
        {
            public string? GoogleUserId { get; set; }
        }

        private class ConversationMemberRow
        {
            public long ConversationId { get; set; }
            public string? GoogleUserId { get; set; }
            public string? Role { get; set; }
            public DateTime JoinedAt { get; set; }
        }

        private class MemberUserDto
        {
            public string? GoogleUserId { get; set; }
            public string? FullName { get; set; }
            public string? EmailAddress { get; set; }

            [JsonConverter(typeof(SingleOrListJsonConverter<MemberTouristDto>))]
            public List<MemberTouristDto>? Tourists { get; set; }

            [JsonConverter(typeof(SingleOrListJsonConverter<MemberAgencyDto>))]
            public List<MemberAgencyDto>? Agencies { get; set; }
        }

        private class MemberTouristDto
        {
            public string? ProfileImageUrl { get; set; }
        }

        private class MemberAgencyDto
        {
            public string? AgencyName { get; set; }
            public string? LogoUrl { get; set; }
        }

        private class ArchivedServerMessageDto
        {
            public long MessageId { get; set; }
            public long ConversationId { get; set; }
            public string? SenderUserId { get; set; }
            public string? SenderName { get; set; }
            public string? SenderAvatar { get; set; }
            public string? Content { get; set; }
            public long? ReplyToId { get; set; }
            public DateTime SentAt { get; set; }
        }

        private class ConfirmedBookingScheduleDto
        {
            public int? ScheduleId { get; set; }
        }

        private class ConfirmedBookingUserDto
        {
            public string? GoogleUserId { get; set; }
        }

        private class ScheduleCodeMetaDto
        {
            public string? TripCode { get; set; }
            public bool IsPrivate { get; set; }
        }
    }
}
