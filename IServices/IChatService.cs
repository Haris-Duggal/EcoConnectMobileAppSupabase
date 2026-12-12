using Models.Chat;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace IServices
{
    public interface IChatService
    {
        Task<List<TripConversationModel>> GetMyTripConversationsAsync(string googleUserId);
        Task<TripConversationModel?> GetOrCreateTripGroupAsync(int scheduleId, string googleUserId);
        Task<List<TripMemberModel>> GetTripMembersAsync(long conversationId);
        Task<List<ChatMessageModel>> GetLocalMessagesAsync(long conversationId, string currentUserId);
        Task SaveLocalMessageAsync(ChatMessageModel message);
        Task<int> FlushPendingMessagesAsync();
        Task ClearLocalMessagesAsync(long conversationId);
        Task<bool> ArchiveTripChatAsync(long conversationId, string adminUserId);
        Task<bool> DiscardTripChatAsync(long conversationId, string adminUserId);
        Task<List<ChatMessageModel>> GetArchivedMessagesAsync(long conversationId, string googleUserId);
    }
}
