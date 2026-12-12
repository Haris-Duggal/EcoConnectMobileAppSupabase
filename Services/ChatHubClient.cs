using IServices;
using Microsoft.Extensions.Configuration;
using Models.Chat;
using System;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Services
{
    public class ChatHubClient : IChatHubClient, IAsyncDisposable
    {
        private readonly string _realtimeWsUrl;
        private ClientWebSocket? _ws;
        private CancellationTokenSource? _cts;
        private int _refCounter;

        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public event Func<TripMessageBroadcastDto, Task>? OnMessageReceived;
        public event Func<string, Task>? OnUserTyping;

        public bool IsConnected => _ws?.State == WebSocketState.Open;

        public ChatHubClient(IConfiguration config)
        {
            var supabaseUrl = (config["Supabase:Url"] ?? "https://ojfqbkuliudypyrqruaz.supabase.co").TrimEnd('/');
            var apiKey = config["Supabase:ApiKey"] ?? "";
            var wsBase = supabaseUrl.Replace("https://", "wss://").Replace("http://", "ws://");
            _realtimeWsUrl = $"{wsBase}/realtime/v1/websocket?apikey={Uri.EscapeDataString(apiKey)}&vsn=1.0.0";
        }

        public async Task EnsureConnectedAsync()
        {
            if (_ws != null && _ws.State == WebSocketState.Open)
                return;

            await DisconnectAsync();

            _ws = new ClientWebSocket();
            _cts = new CancellationTokenSource();

            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            connectCts.CancelAfter(TimeSpan.FromSeconds(6));
            await _ws.ConnectAsync(new Uri(_realtimeWsUrl), connectCts.Token);

            _ = Task.Run(() => ReceiveLoopAsync(_ws, _cts.Token));
            _ = Task.Run(() => HeartbeatLoopAsync(_ws, _cts.Token));
        }

        public async Task DisconnectAsync()
        {
            try
            {
                _cts?.Cancel();
                if (_ws != null && _ws.State == WebSocketState.Open)
                {
                    await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closing", CancellationToken.None);
                }
            }
            catch { }
            finally
            {
                _ws?.Dispose();
                _ws = null;
                _cts?.Dispose();
                _cts = null;
            }
        }

        public async Task JoinTripGroupAsync(long conversationId)
        {
            await EnsureConnectedAsync();
            var envelope = new
            {
                topic = $"realtime:trip_{conversationId}",
                @event = "phx_join",
                payload = new
                {
                    config = new
                    {
                        broadcast = new { self = false, ack = false }
                    }
                },
                @ref = NextRef()
            };
            await SendRawJsonAsync(envelope);
        }

        public async Task LeaveTripGroupAsync(long conversationId)
        {
            if (!IsConnected) return;
            var envelope = new
            {
                topic = $"realtime:trip_{conversationId}",
                @event = "phx_leave",
                payload = new { },
                @ref = NextRef()
            };
            await SendRawJsonAsync(envelope);
        }

        public async Task SendTripMessageAsync(long conversationId, TripMessageBroadcastDto message)
        {
            await EnsureConnectedAsync();
            var envelope = new
            {
                topic = $"realtime:trip_{conversationId}",
                @event = "broadcast",
                payload = new
                {
                    type = "broadcast",
                    @event = "ReceiveTripMessage",
                    payload = message
                },
                @ref = NextRef()
            };
            await SendRawJsonAsync(envelope);
        }

        public async Task SendTypingAsync(long conversationId, string userName)
        {
            if (!IsConnected) return;
            var envelope = new
            {
                topic = $"realtime:trip_{conversationId}",
                @event = "broadcast",
                payload = new
                {
                    type = "broadcast",
                    @event = "UserTyping",
                    payload = new { userName }
                },
                @ref = NextRef()
            };
            await SendRawJsonAsync(envelope);
        }

        private async Task SendRawJsonAsync(object obj)
        {
            if (_ws == null || _ws.State != WebSocketState.Open)
                return;

            var json = JsonSerializer.Serialize(obj);
            var bytes = Encoding.UTF8.GetBytes(json);
            await _ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None);
        }

        private async Task HeartbeatLoopAsync(ClientWebSocket ws, CancellationToken ct)
        {
            try
            {
                while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
                {
                    await Task.Delay(TimeSpan.FromSeconds(25), ct);
                    var hb = new
                    {
                        topic = "phoenix",
                        @event = "heartbeat",
                        payload = new { },
                        @ref = NextRef()
                    };
                    await SendRawJsonAsync(hb);
                }
            }
            catch { }
        }

        private async Task ReceiveLoopAsync(ClientWebSocket ws, CancellationToken ct)
        {
            var buffer = new byte[8192];
            try
            {
                while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
                {
                    using var ms = new MemoryStream();
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                        if (result.MessageType == WebSocketMessageType.Close)
                            return;
                        ms.Write(buffer, 0, result.Count);
                    } while (!result.EndOfMessage);

                    var json = Encoding.UTF8.GetString(ms.ToArray());
                    await HandleIncomingFrameAsync(json);
                }
            }
            catch { }
        }

        private async Task HandleIncomingFrameAsync(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (!root.TryGetProperty("event", out var eventProp))
                    return;

                if (eventProp.GetString() != "broadcast")
                    return;

                if (!root.TryGetProperty("payload", out var payloadProp))
                    return;

                var innerEvent = payloadProp.TryGetProperty("event", out var ie) ? ie.GetString() : null;
                if (!payloadProp.TryGetProperty("payload", out var innerPayload))
                    return;

                if (innerEvent == "ReceiveTripMessage" && OnMessageReceived != null)
                {
                    var dto = innerPayload.Deserialize<TripMessageBroadcastDto>(_jsonOptions);
                    if (dto != null)
                    {
                        await OnMessageReceived.Invoke(dto);
                    }
                }
                else if (innerEvent == "UserTyping" && OnUserTyping != null)
                {
                    if (innerPayload.TryGetProperty("userName", out var uProp))
                    {
                        var userName = uProp.GetString();
                        if (!string.IsNullOrWhiteSpace(userName))
                        {
                            await OnUserTyping.Invoke(userName);
                        }
                    }
                }
            }
            catch { }
        }

        private string NextRef() => Interlocked.Increment(ref _refCounter).ToString();

        public async ValueTask DisposeAsync()
        {
            await DisconnectAsync();
        }
    }
}
