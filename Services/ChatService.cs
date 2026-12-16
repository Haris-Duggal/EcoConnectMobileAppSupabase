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

        private static bool IsAgencyProfileId(string? id) =>
            !string.IsNullOrWhiteSpace(id) && id.StartsWith("AG", StringComparison.OrdinalIgnoreCase);

        public async Task<List<TripConversationModel>> GetMyTripConversationsAsync(string profileId)
        {
            if (string.IsNullOrWhiteSpace(profileId))
                return new List<TripConversationModel>();

            if (_connectivity != null && !_connectivity.IsOnline)
            {
                return _offlineDb != null
                    ? await _offlineDb.GetUserConversationsAsync(profileId)
                    : new List<TripConversationModel>();
            }

            try
            {
                var isAgency = IsAgencyProfileId(profileId);
                var confirmedScheduleIds = new HashSet<int>();
                if (!isAgency)
                {
                    try
                    {
                        var userBookings = await _http.GetFromJsonAsync<List<ConfirmedBookingScheduleDto>>(
                            $"bookings?touristid=eq.{Uri.EscapeDataString(profileId)}&status=in.(Confirmed,Paid,Completed)&select=scheduleid",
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
                }

                var url = "conversations?select=*,packageschedules(scheduleid,packageid,agencyid,startdate,starttime,iscancelled,completedat,tripcode,isprivate,packages(title,days,packageimages(imageurl,isthumbnail)),agencies(agencyid,googleuserid)),conversationmembers(touristid,agencyid,role)&order=createdat.desc";
                var response = await _http.GetAsync(url);
                response.EnsureSuccessStatusCode();

                var rows = await response.Content.ReadFromJsonAsync<List<ConversationJoinedRow>>(_jsonOptions) ?? new List<ConversationJoinedRow>();

                var matchingRows = new List<ConversationJoinedRow>();
                foreach (var r in rows)
                {
                    var isMember = r.ConversationMembers != null &&
                                   r.ConversationMembers.Any(m => isAgency
                                       ? string.Equals(m.AgencyId, profileId, StringComparison.OrdinalIgnoreCase)
                                       : string.Equals(m.TouristId, profileId, StringComparison.OrdinalIgnoreCase));
                    var rowAgencyId = r.AgencyId ?? r.PackageSchedules?.AgencyId ?? r.PackageSchedules?.Agencies?.AgencyId;
                    var isAgencyOwner = isAgency && string.Equals(rowAgencyId, profileId, StringComparison.OrdinalIgnoreCase);
                    var hasConfirmedBooking = !isAgency && confirmedScheduleIds.Contains(r.ScheduleId);

                    if (isMember || isAgencyOwner || hasConfirmedBooking)
                    {
                        if (!isMember && r.ConversationId > 0)
                        {
                            var role = isAgencyOwner ? "Admin" : "Member";
                            try
                            {
                                object memberPayload = isAgencyOwner
                                    ? new { conversationid = r.ConversationId, agencyid = profileId, role = "Admin" }
                                    : new { conversationid = r.ConversationId, touristid = profileId, role = "Member" };
                                await _http.PostAsJsonAsync("conversationmembers", memberPayload);
                                r.ConversationMembers ??= new List<ConversationMemberRow>();
                                r.ConversationMembers.Add(new ConversationMemberRow
                                {
                                    ConversationId = r.ConversationId,
                                    AgencyId = isAgencyOwner ? profileId : null,
                                    TouristId = isAgencyOwner ? null : profileId,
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
                    .Select(r => MapConversationRow(r, profileId))
                    .ToList();

                if (_offlineDb != null)
                {
                    await _offlineDb.SaveUserConversationsAsync(profileId, result);
                }

                return result;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching trip conversations: {ex.Message}");
                if (_offlineDb != null)
                {
                    return await _offlineDb.GetUserConversationsAsync(profileId);
                }
                return new List<TripConversationModel>();
            }
        }

        public async Task<TripConversationModel?> GetOrCreateTripGroupAsync(int scheduleId, string profileId)
        {
            var isAgency = IsAgencyProfileId(profileId);
            try
            {
                try
                {
                    var rpcRes = await _http.PostAsJsonAsync(
                        "rpc/sp_api_chat_ensure_trip_group",
                        new
                        {
                            p_schedule_id = scheduleId,
                            p_agency_id = isAgency ? profileId : null,
                            p_tourist_id = !isAgency ? profileId : null
                        });

                    if (rpcRes.IsSuccessStatusCode)
                    {
                        var conv = await rpcRes.Content.ReadFromJsonAsync<TripConversationModel>(_jsonOptions);
                        if (conv != null && conv.ConversationId > 0)
                        {
                            conv.GroupName = !string.IsNullOrWhiteSpace(conv.GroupName) ? conv.GroupName : "Expedition Group";
                            conv.AgencyId ??= string.Empty;
                            conv.AgencyUserId ??= string.Empty;
                            conv.Status = string.IsNullOrWhiteSpace(conv.Status) ? "Active" : conv.Status;
                            conv.PackageId ??= string.Empty;
                            return conv;
                        }
                    }
                }
                catch (Exception rpcEx)
                {
                    Console.WriteLine($"RPC sp_api_chat_ensure_trip_group failed, falling back to REST: {rpcEx.Message}");
                }

                var url = $"conversations?scheduleid=eq.{scheduleId}&select=*,packageschedules(scheduleid,packageid,agencyid,startdate,starttime,iscancelled,completedat,tripcode,isprivate,packages(title,days,packageimages(imageurl,isthumbnail)),agencies(agencyid,googleuserid)),conversationmembers(touristid,agencyid,role)";
                var existing = await _http.GetFromJsonAsync<List<ConversationJoinedRow>>(url, _jsonOptions);
                if (existing != null && existing.Count > 0)
                {
                    var existingConv = existing[0];
                    var ownerAgencyId = existingConv.AgencyId ?? existingConv.PackageSchedules?.AgencyId ?? (isAgency ? profileId : string.Empty);
                    await EnsureScheduleMembersSyncedAsync(existingConv.ConversationId, scheduleId, ownerAgencyId);

                    var refreshedExisting = await _http.GetFromJsonAsync<List<ConversationJoinedRow>>(url, _jsonOptions);
                    if (refreshedExisting != null && refreshedExisting.Count > 0)
                        return MapConversationRow(refreshedExisting[0], profileId);

                    return MapConversationRow(existingConv, profileId);
                }

                var schedRows = await _http.GetFromJsonAsync<List<ConversationScheduleDto>>(
                    $"packageschedules?scheduleid=eq.{scheduleId}&select=scheduleid,packageid,agencyid,startdate,starttime,packages(title,days),agencies(agencyid,googleuserid)",
                    _jsonOptions);
                var sched = schedRows?.FirstOrDefault();
                if (sched == null)
                    return null;

                var agencyId = sched.AgencyId ?? sched.Agencies?.AgencyId ?? (isAgency ? profileId : string.Empty);
                var agencyUserId = sched.Agencies?.GoogleUserId ?? string.Empty;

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
                    var created = await insertRes.Content.ReadFromJsonAsync<List<ConversationJoinedRow>>(_jsonOptions);
                    var conv = created?.FirstOrDefault();
                    if (conv != null)
                    {
                        await EnsureScheduleMembersSyncedAsync(conv.ConversationId, scheduleId, agencyId);

                        var refreshed = await _http.GetFromJsonAsync<List<ConversationJoinedRow>>(url, _jsonOptions);
                        if (refreshed != null && refreshed.Count > 0)
                            return MapConversationRow(refreshed[0], profileId);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error getting or creating trip group: {ex.Message}");
            }
            return null;
        }

        private async Task EnsureScheduleMembersSyncedAsync(long conversationId, int scheduleId, string agencyId)
        {
            if (conversationId <= 0)
                return;

            try
            {
                var existingMembers = await _http.GetFromJsonAsync<List<ConversationMemberRow>>(
                    $"conversationmembers?conversationid=eq.{conversationId}&select=conversationid,touristid,agencyid,role",
                    _jsonOptions) ?? new List<ConversationMemberRow>();

                var memberProfileIds = new HashSet<string>(
                    existingMembers.Select(m => m.AgencyId ?? m.TouristId ?? string.Empty).Where(id => !string.IsNullOrWhiteSpace(id)),
                    StringComparer.OrdinalIgnoreCase);

                if (!string.IsNullOrWhiteSpace(agencyId) && !memberProfileIds.Contains(agencyId))
                {
                    await _http.PostAsJsonAsync("conversationmembers", new
                    {
                        conversationid = conversationId,
                        agencyid = agencyId,
                        role = "Admin"
                    });
                    memberProfileIds.Add(agencyId);
                }

                var confirmedBookings = await _http.GetFromJsonAsync<List<ConfirmedBookingTouristDto>>(
                    $"bookings?scheduleid=eq.{scheduleId}&status=in.(Confirmed,Paid,Completed)&select=touristid",
                    _jsonOptions) ?? new List<ConfirmedBookingTouristDto>();

                foreach (var b in confirmedBookings)
                {
                    if (!string.IsNullOrWhiteSpace(b.TouristId) && !memberProfileIds.Contains(b.TouristId))
                    {
                        await _http.PostAsJsonAsync("conversationmembers", new
                        {
                            conversationid = conversationId,
                            touristid = b.TouristId,
                            role = "Member"
                        });
                        memberProfileIds.Add(b.TouristId);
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
                var membersRes = await _http.GetAsync(
                    $"conversationmembers?conversationid=eq.{conversationId}&select=conversationid,role,joinedat,touristid,agencyid,tourists(touristid,fullname,username,profileimageurl),agencies(agencyid,agencyname,logourl)&order=joinedat.asc");
                membersRes.EnsureSuccessStatusCode();
                var members = await membersRes.Content.ReadFromJsonAsync<List<ConversationMemberJoinedRow>>(_jsonOptions) ?? new List<ConversationMemberJoinedRow>();

                var mapped = members.Select(m =>
                {
                    var isAdmin = string.Equals(m.Role, "Admin", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrWhiteSpace(m.AgencyId);
                    var displayName = isAdmin
                        ? (!string.IsNullOrWhiteSpace(m.Agencies?.AgencyName) ? m.Agencies!.AgencyName! : "Trip Organizer")
                        : (!string.IsNullOrWhiteSpace(m.Tourists?.FullName) ? m.Tourists!.FullName! : "Trekker");

                    var avatar = isAdmin
                        ? m.Agencies?.LogoUrl
                        : m.Tourists?.ProfileImageUrl;

                    return new TripMemberModel
                    {
                        GoogleUserId = m.AgencyId ?? m.TouristId ?? string.Empty,
                        TouristId = m.TouristId,
                        AgencyId = m.AgencyId,
                        FullName = displayName,
                        Username = isAdmin ? null : m.Tourists?.Username,
                        ProfileImageUrl = avatar,
                        Role = isAdmin ? "Admin" : (m.Role ?? "Member"),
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
                    var isAgency = IsAgencyProfileId(message.SenderUserId);
                    object row = isAgency
                        ? new
                        {
                            conversationid = message.ConversationId,
                            agencyid = message.SenderUserId,
                            sendername = message.SenderName,
                            senderavatar = message.SenderAvatar,
                            content = message.Content,
                            replytoid = message.ReplyToId,
                            sentat = message.SentAt
                        }
                        : new
                        {
                            conversationid = message.ConversationId,
                            touristid = message.SenderUserId,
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
                    var isAgency = IsAgencyProfileId(msg.SenderUserId);
                    object row = isAgency
                        ? new
                        {
                            conversationid = msg.ConversationId,
                            agencyid = msg.SenderUserId,
                            sendername = msg.SenderName,
                            senderavatar = msg.SenderAvatar,
                            content = msg.Content,
                            replytoid = msg.ReplyToId,
                            sentat = msg.SentAt
                        }
                        : new
                        {
                            conversationid = msg.ConversationId,
                            touristid = msg.SenderUserId,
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
                        agencyid = IsAgencyProfileId(m.SenderUserId) ? m.SenderUserId : null,
                        touristid = !IsAgencyProfileId(m.SenderUserId) ? m.SenderUserId : null,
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
                    var mapped = rows.Select(s =>
                    {
                        var senderProfileId = s.AgencyId ?? s.TouristId ?? s.SenderUserId ?? string.Empty;
                        return new ChatMessageModel
                        {
                            LocalId = s.MessageId,
                            ConversationId = s.ConversationId,
                            SenderUserId = senderProfileId,
                            SenderName = s.SenderName ?? "Trekker",
                            SenderAvatar = s.SenderAvatar,
                            Content = s.Content ?? string.Empty,
                            ReplyToId = s.ReplyToId,
                            SentAt = s.SentAt,
                            IsMe = string.Equals(senderProfileId, googleUserId, StringComparison.OrdinalIgnoreCase)
                        };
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

        private static TripConversationModel MapConversationRow(ConversationJoinedRow r, string viewerProfileId)
        {
            var sched = r.PackageSchedules;
            var pkg = sched?.Packages;
            var coverImg = pkg?.PackageImages?.FirstOrDefault(i => i.IsThumbnail)?.ImageUrl
                        ?? pkg?.PackageImages?.FirstOrDefault()?.ImageUrl;
            var agencyId = r.AgencyId ?? sched?.AgencyId ?? r.PackageSchedules?.Agencies?.AgencyId ?? string.Empty;
            var agencyUserId = sched?.Agencies?.GoogleUserId ?? r.AgencyUserId ?? string.Empty;
            var days = pkg?.Days ?? 1;
            var startDate = sched?.StartDate ?? r.CreatedAt;
            var endDateTime = startDate.Date.Add(sched?.StartTime ?? TimeSpan.Zero).AddDays(days);
            var hasEnded = (sched?.CompletedAt.HasValue == true) || DateTime.UtcNow > endDateTime;

            var isAgencyViewer = IsAgencyProfileId(viewerProfileId);
            var isAdmin = (isAgencyViewer && string.Equals(agencyId, viewerProfileId, StringComparison.OrdinalIgnoreCase)) ||
                          (isAgencyViewer && (r.ConversationMembers?.Any(m => string.Equals(m.AgencyId, viewerProfileId, StringComparison.OrdinalIgnoreCase) && string.Equals(m.Role, "Admin", StringComparison.OrdinalIgnoreCase)) ?? false));

            return new TripConversationModel
            {
                ConversationId = r.ConversationId,
                ScheduleId = r.ScheduleId,
                GroupName = !string.IsNullOrWhiteSpace(r.GroupName) ? r.GroupName : (pkg?.Title ?? "Expedition Group"),
                GroupImageUrl = coverImg,
                AgencyId = agencyId,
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
            public string? AgencyId { get; set; }
            public string? GoogleUserId { get; set; }
        }

        private class ConversationMemberRow
        {
            public long ConversationId { get; set; }
            public string? TouristId { get; set; }
            public string? AgencyId { get; set; }
            public string? Role { get; set; }
            public DateTime JoinedAt { get; set; }
        }

        private class ConversationMemberJoinedRow
        {
            public long ConversationId { get; set; }
            public string? TouristId { get; set; }
            public string? AgencyId { get; set; }
            public string? Role { get; set; }
            public DateTime JoinedAt { get; set; }
            public MemberTouristDto? Tourists { get; set; }
            public MemberAgencyDto? Agencies { get; set; }
        }

        private class MemberTouristDto
        {
            public string? TouristId { get; set; }
            public string? FullName { get; set; }
            public string? Username { get; set; }
            public string? ProfileImageUrl { get; set; }
        }

        private class MemberAgencyDto
        {
            public string? AgencyId { get; set; }
            public string? AgencyName { get; set; }
            public string? LogoUrl { get; set; }
        }

        private class ArchivedServerMessageDto
        {
            public long MessageId { get; set; }
            public long ConversationId { get; set; }
            public string? TouristId { get; set; }
            public string? AgencyId { get; set; }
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

        private class ConfirmedBookingTouristDto
        {
            public string? TouristId { get; set; }
        }

        private class ScheduleCodeMetaDto
        {
            public string? TripCode { get; set; }
            public bool IsPrivate { get; set; }
        }
    }
}
