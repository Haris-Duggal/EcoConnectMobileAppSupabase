using IServices;
using Models.Chat;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;

namespace Services
{
    public class ChatService : IChatService
    {
        private readonly HttpClient _http;
        private readonly LocalChatDbService _localDb;

        public ChatService(HttpClient http, LocalChatDbService localDb)
        {
            _http = http;
            _localDb = localDb;
        }

        public async Task<List<TripConversationModel>> GetMyTripConversationsAsync(string googleUserId)
        {
            try
            {
                var response = await _http.GetAsync($"api/Chat/my-trips/{googleUserId}");
                if (response.IsSuccessStatusCode)
                {
                    return await response.Content.ReadFromJsonAsync<List<TripConversationModel>>() 
                           ?? new List<TripConversationModel>();
                }
            }
            catch
            {
                // Return empty list on network or parse failure
            }
            return new List<TripConversationModel>();
        }

        public async Task<TripConversationModel?> GetOrCreateTripGroupAsync(int scheduleId, string googleUserId)
        {
            try
            {
                var response = await _http.GetAsync($"api/Chat/trip/{scheduleId}/user/{googleUserId}");
                if (response.IsSuccessStatusCode)
                {
                    return await response.Content.ReadFromJsonAsync<TripConversationModel>();
                }
            }
            catch
            {
                // Network failure
            }
            return null;
        }

        public async Task<List<TripMemberModel>> GetTripMembersAsync(long conversationId)
        {
            try
            {
                var response = await _http.GetAsync($"api/Chat/conversation/{conversationId}/members");
                if (response.IsSuccessStatusCode)
                {
                    return await response.Content.ReadFromJsonAsync<List<TripMemberModel>>() 
                           ?? new List<TripMemberModel>();
                }
            }
            catch
            {
                // Network failure
            }
            return new List<TripMemberModel>();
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

                var request = new ArchiveChatRequest
                {
                    AdminUserId = adminUserId,
                    Messages = uploadDtos
                };

                var response = await _http.PostAsJsonAsync($"api/Chat/conversation/{conversationId}/archive", request);
                return response.IsSuccessStatusCode;
            }
            catch
            {
                return false;
            }
        }

        public async Task<bool> DiscardTripChatAsync(long conversationId, string adminUserId)
        {
            try
            {
                var request = new DiscardChatRequest
                {
                    AdminUserId = adminUserId
                };

                var response = await _http.PostAsJsonAsync($"api/Chat/conversation/{conversationId}/discard", request);
                if (response.IsSuccessStatusCode)
                {
                    await _localDb.ClearMessagesAsync(conversationId);
                    return true;
                }
            }
            catch
            {
                // Network failure
            }
            return false;
        }

        public async Task<List<ChatMessageModel>> GetArchivedMessagesAsync(long conversationId, string googleUserId)
        {
            try
            {
                var response = await _http.GetAsync($"api/Chat/conversation/{conversationId}/archived-messages/{googleUserId}");
                if (response.IsSuccessStatusCode)
                {
                    var serverList = await response.Content.ReadFromJsonAsync<List<ArchivedServerMessageDto>>();
                    if (serverList != null)
                    {
                        return serverList.Select(s => new ChatMessageModel
                        {
                            LocalId = s.MessageId,
                            ConversationId = s.ConversationId,
                            SenderUserId = s.SenderUserId,
                            SenderName = s.SenderName,
                            SenderAvatar = s.SenderAvatar,
                            Content = s.Content,
                            ReplyToId = s.ReplyToId,
                            SentAt = s.SentAt,
                            IsMe = s.IsMe
                        }).ToList();
                    }
                }
            }
            catch
            {
                // Network failure
            }
            return new List<ChatMessageModel>();
        }

        private class ArchivedServerMessageDto
        {
            public long MessageId { get; set; }
            public long ConversationId { get; set; }
            public string SenderUserId { get; set; } = string.Empty;
            public string SenderName { get; set; } = string.Empty;
            public string? SenderAvatar { get; set; }
            public string Content { get; set; } = string.Empty;
            public long? ReplyToId { get; set; }
            public DateTime SentAt { get; set; }
            public DateTime ArchivedAt { get; set; }
            public bool IsMe { get; set; }
        }
    }
}
