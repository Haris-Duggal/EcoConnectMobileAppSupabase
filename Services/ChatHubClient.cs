using IServices;
using Microsoft.AspNetCore.SignalR.Client;
using Models.Chat;
using System;
using System.Net.Http;
using System.Threading.Tasks;

namespace Services
{
    public class ChatHubClient : IChatHubClient, IAsyncDisposable
    {
        private readonly HttpClient _httpClient;
        private HubConnection? _hubConnection;

        public event Func<TripMessageBroadcastDto, Task>? OnMessageReceived;
        public event Func<string, Task>? OnUserTyping;

        public bool IsConnected => _hubConnection?.State == HubConnectionState.Connected;

        public ChatHubClient(HttpClient httpClient)
        {
            _httpClient = httpClient;
        }

        public async Task EnsureConnectedAsync()
        {
            if (_hubConnection != null && _hubConnection.State == HubConnectionState.Connected)
                return;

            if (_hubConnection == null)
            {
                var hubUri = new Uri(_httpClient.BaseAddress ?? new Uri("https://localhost:7082"), "chathub");

                _hubConnection = new HubConnectionBuilder()
                    .WithUrl(hubUri, options =>
                    {
                        options.HttpMessageHandlerFactory = _ => new HttpClientHandler
                        {
                            ServerCertificateCustomValidationCallback = (_, _, _, _) => true
                        };
                    })
                    .WithAutomaticReconnect()
                    .Build();

                _hubConnection.On<TripMessageBroadcastDto>("ReceiveTripMessage", async message =>
                {
                    if (OnMessageReceived != null)
                    {
                        await OnMessageReceived.Invoke(message);
                    }
                });

                _hubConnection.On<string>("UserTyping", async userName =>
                {
                    if (OnUserTyping != null)
                    {
                        await OnUserTyping.Invoke(userName);
                    }
                });
            }

            if (_hubConnection.State == HubConnectionState.Disconnected)
            {
                await _hubConnection.StartAsync();
            }
        }

        public async Task DisconnectAsync()
        {
            if (_hubConnection != null && _hubConnection.State != HubConnectionState.Disconnected)
            {
                await _hubConnection.StopAsync();
            }
        }

        public async Task JoinTripGroupAsync(long conversationId)
        {
            await EnsureConnectedAsync();
            if (_hubConnection != null)
            {
                await _hubConnection.InvokeAsync("JoinTripGroup", conversationId);
            }
        }

        public async Task LeaveTripGroupAsync(long conversationId)
        {
            if (_hubConnection != null && _hubConnection.State == HubConnectionState.Connected)
            {
                await _hubConnection.InvokeAsync("LeaveTripGroup", conversationId);
            }
        }

        public async Task SendTripMessageAsync(long conversationId, TripMessageBroadcastDto message)
        {
            await EnsureConnectedAsync();
            if (_hubConnection != null)
            {
                await _hubConnection.InvokeAsync("SendTripMessage", conversationId, message);
            }
        }

        public async Task SendTypingAsync(long conversationId, string userName)
        {
            await EnsureConnectedAsync();
            if (_hubConnection != null)
            {
                await _hubConnection.InvokeAsync("SendTyping", conversationId, userName);
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_hubConnection != null)
            {
                await _hubConnection.DisposeAsync();
            }
        }
    }
}
