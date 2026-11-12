using Models.Chat;
using System;
using System.Threading.Tasks;

namespace IServices
{
    public interface IChatHubClient
    {
        event Func<TripMessageBroadcastDto, Task>? OnMessageReceived;
        event Func<string, Task>? OnUserTyping;

        bool IsConnected { get; }
        Task EnsureConnectedAsync();
        Task DisconnectAsync();
        Task JoinTripGroupAsync(long conversationId);
        Task LeaveTripGroupAsync(long conversationId);
        Task SendTripMessageAsync(long conversationId, TripMessageBroadcastDto message);
        Task SendTypingAsync(long conversationId, string userName);
    }
}
