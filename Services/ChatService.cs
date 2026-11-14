using IServices;
using Models.Chat;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;

namespace Services
{
    public class ChatService : IChatService
    {
        private readonly HttpClient _http;
        private readonly LocalChatDbService _localDb;

        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public ChatService(HttpClient http, LocalChatDbService localDb)
        {
            _http = http;
            _localDb = localDb;
        }

        public async Task<List<TripConversationModel>> GetMyTripConversationsAsync(string googleUserId)
        {
            if (string.IsNullOrWhiteSpace(googleUserId))
                return new List<TripConversationModel>();

            try
            {
                var url = "conversations?select=*,packageschedules(scheduleid,packageid,agencyid,startdate,starttime,iscancelled,completedat,packages(title,days,packageimages(imageurl,isthumbnail)),agencies(googleuserid)),conversationmembers(googleuserid,role)&order=createdat.desc";
                var rows = await _http.GetFromJsonAsync<List<ConversationJoinedRow>>(url, _jsonOptions) ?? new List<ConversationJoinedRow>();

                return rows
                    .Where(r =>
                        (r.ConversationMembers != null && r.ConversationMembers.Any(m => string.Equals(m.GoogleUserId, googleUserId, StringComparison.OrdinalIgnoreCase))) ||
                        string.Equals(r.PackageSchedules?.Agencies?.GoogleUserId, googleUserId, StringComparison.OrdinalIgnoreCase))
                    .Select(r => MapConversationRow(r, googleUserId))
                    .ToList();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching trip conversations: {ex.Message}");
                return new List<TripConversationModel>();
            }
        }

        public async Task<TripConversationModel?> GetOrCreateTripGroupAsync(int scheduleId, string googleUserId)
        {
            try
            {
                // 1. Try existing RPC first
                var rpcRes = await _http.PostAsJsonAsync(
                    "rpc/sp_api_chat_getorcreatetripgroup",
                    new { p_schedule_id = scheduleId, p_google_user_id = googleUserId });

                if (rpcRes.IsSuccessStatusCode)
                {
                    var list = await rpcRes.Content.ReadFromJsonAsync<List<TripConversationModel>>(_jsonOptions);
                    if (list != null && list.Count > 0)
                        return list[0];
                }
            }
            catch { }

            try
            {
                // 2. Fallback to querying or creating via PostgREST
                var url = $"conversations?scheduleid=eq.{scheduleId}&select=*,packageschedules(scheduleid,packageid,agencyid,startdate,starttime,iscancelled,completedat,packages(title,days,packageimages(imageurl,isthumbnail)),agencies(googleuserid)),conversationmembers(googleuserid,role)";
                var existing = await _http.GetFromJsonAsync<List<ConversationJoinedRow>>(url, _jsonOptions);
                if (existing != null && existing.Count > 0)
                {
                    return MapConversationRow(existing[0], googleUserId);
                }

                // Fetch schedule details to create conversation
                var schedRows = await _http.GetFromJsonAsync<List<ConversationScheduleDto>>(
                    $"packageschedules?scheduleid=eq.{scheduleId}&select=scheduleid,packageid,agencyid,startdate,starttime,packages(title,days)",
                    _jsonOptions);
                var sched = schedRows?.FirstOrDefault();
                if (sched == null)
                    return null;

                var insertReq = new HttpRequestMessage(HttpMethod.Post, "conversations")
                {
                    Content = JsonContent.Create(new
                    {
                        scheduleid = scheduleId,
                        agencyid = sched.AgencyId,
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
                        // Add admin to conversationmembers
                        await _http.PostAsJsonAsync("conversationmembers", new
                        {
                            conversationid = conv.ConversationId,
                            googleuserid = googleUserId,
                            role = "Admin"
                        });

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

        public async Task<List<TripMemberModel>> GetTripMembersAsync(long conversationId)
        {
            try
            {
                var members = await _http.GetFromJsonAsync<List<ConversationMemberRow>>(
                    $"conversationmembers?conversationid=eq.{conversationId}&order=joinedat.asc",
                    _jsonOptions) ?? new List<ConversationMemberRow>();

                if (members.Count == 0)
                    return new List<TripMemberModel>();

                var userIdsCsv = string.Join(",", members.Select(m => m.GoogleUserId).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct());
                var users = await _http.GetFromJsonAsync<List<MemberUserDto>>(
                    $"googleusers?googleuserid=in.({userIdsCsv})&select=googleuserid,fullname,emailaddress,tourists(profileimageurl),agencies(agencyname,logourl)",
                    _jsonOptions) ?? new List<MemberUserDto>();

                var userLookup = users.ToDictionary(u => u.GoogleUserId ?? string.Empty, u => u, StringComparer.OrdinalIgnoreCase);

                return members.Select(m =>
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
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching trip members: {ex.Message}");
                return new List<TripMemberModel>();
            }
        }

        public async Task<List<ChatMessageModel>> GetLocalMessagesAsync(long conversationId, string currentUserId)
        {
            return await _localDb.GetMessagesAsync(conversationId, currentUserId);
        }

        public async Task SaveLocalMessageAsync(ChatMessageModel message)
        {
            await _localDb.SaveMessageAsync(message);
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
                var uploadDtos = localMessages.Select(m => new LocalMessageUploadDto
                {
                    SenderUserId = m.SenderUserId,
                    SenderName = m.SenderName,
                    SenderAvatar = m.SenderAvatar,
                    Content = m.Content,
                    ReplyToId = m.ReplyToId,
                    SentAt = m.SentAt
                }).ToList();

                // Try RPC first
                var rpcRes = await _http.PostAsJsonAsync("rpc/sp_api_chat_archivetripchat", new
                {
                    p_conversation_id = conversationId,
                    p_admin_user_id = adminUserId,
                    p_messages_json = JsonSerializer.Serialize(uploadDtos)
                });

                if (rpcRes.IsSuccessStatusCode)
                    return true;

                // Fallback: insert messages and update conversation status directly
                if (uploadDtos.Count > 0)
                {
                    var rows = uploadDtos.Select(m => new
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
            try
            {
                var rows = await _http.GetFromJsonAsync<List<ArchivedServerMessageDto>>(
                    $"messages?conversationid=eq.{conversationId}&order=sentat.asc",
                    _jsonOptions);

                if (rows != null)
                {
                    return rows.Select(s => new ChatMessageModel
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
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching archived messages: {ex.Message}");
            }
            return new List<ChatMessageModel>();
        }

        private static TripConversationModel MapConversationRow(ConversationJoinedRow r, string viewerUserId)
        {
            var sched = r.PackageSchedules;
            var pkg = sched?.Packages;
            var coverImg = pkg?.PackageImages?.FirstOrDefault(i => i.IsThumbnail)?.ImageUrl
                        ?? pkg?.PackageImages?.FirstOrDefault()?.ImageUrl;
            var agencyUserId = sched?.Agencies?.GoogleUserId ?? string.Empty;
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
                HasEnded = hasEnded
            };
        }

        private class ConversationJoinedRow
        {
            public long ConversationId { get; set; }
            public int ScheduleId { get; set; }
            public string? AgencyId { get; set; }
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
            public List<MemberTouristDto>? Tourists { get; set; }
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
    }
}
