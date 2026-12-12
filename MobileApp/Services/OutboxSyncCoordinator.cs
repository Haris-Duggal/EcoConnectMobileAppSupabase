using System;
using System.Threading;
using System.Threading.Tasks;
using IServices;
using Microsoft.Extensions.DependencyInjection;

namespace MobileApp.Services
{
    public class OutboxSyncCoordinator : IDisposable
    {
        private readonly IConnectivityService _connectivity;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly AppStateService _appState;
        private readonly SemaphoreSlim _flushLock = new(1, 1);
        private CancellationTokenSource? _noticeCts;
        private bool _initialized;

        public OutboxSyncCoordinator(
            IConnectivityService connectivity,
            IServiceScopeFactory scopeFactory,
            AppStateService appState)
        {
            _connectivity = connectivity;
            _scopeFactory = scopeFactory;
            _appState = appState;
            _connectivity.ConnectivityChanged += HandleConnectivityChanged;
        }

        public async Task InitializeAsync()
        {
            if (_initialized) return;
            _initialized = true;

            await RefreshCountsAsync();
            if (_connectivity.IsOnline && _appState.PendingOutboxCount > 0)
            {
                await FlushNowAsync();
            }
        }

        public async Task RefreshCountsAsync()
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var syncService = scope.ServiceProvider.GetRequiredService<IOfflineTripSyncService>();
                var summary = await syncService.GetPendingOutboxCountsAsync();
                _appState.UpdateOutboxState(summary.TotalPending, isSyncing: _appState.IsSyncingOutbox);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Outbox count refresh failed: {ex.Message}");
            }
        }

        public async Task FlushNowAsync()
        {
            if (!_connectivity.IsOnline)
            {
                await RefreshCountsAsync();
                return;
            }

            if (!await _flushLock.WaitAsync(0))
                return;

            try
            {
                using var scope = _scopeFactory.CreateScope();
                var syncService = scope.ServiceProvider.GetRequiredService<IOfflineTripSyncService>();

                var initial = await syncService.GetPendingOutboxCountsAsync();
                if (initial.TotalPending == 0)
                {
                    _appState.UpdateOutboxState(0, isSyncing: false);
                    return;
                }

                _appState.UpdateOutboxState(initial.TotalPending, isSyncing: true);

                var summary = await syncService.FlushAllPendingOutboxAsync();
                string? notice = null;
                if (summary.TotalFlushed > 0)
                {
                    var label = summary.TotalFlushed == 1 ? "1 queued item" : $"{summary.TotalFlushed} queued items";
                    notice = $"Synced {label} to cloud ✓";
                    _appState.RecordOfflineSync();
                }

                _appState.UpdateOutboxState(summary.TotalPending, isSyncing: false, notice: notice);

                if (summary.TotalFlushed > 0)
                {
                    _ = _appState.TriggerRefreshAsync();
                    ScheduleNoticeAutoClear();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Outbox flush failed: {ex.Message}");
                await RefreshCountsAsync();
                _appState.UpdateOutboxState(_appState.PendingOutboxCount, isSyncing: false);
            }
            finally
            {
                _flushLock.Release();
            }
        }

        private void HandleConnectivityChanged(bool isOnline)
        {
            if (isOnline)
            {
                _ = FlushNowAsync();
            }
            else
            {
                _ = RefreshCountsAsync();
            }
        }

        private void ScheduleNoticeAutoClear()
        {
            _noticeCts?.Cancel();
            _noticeCts?.Dispose();
            var cts = new CancellationTokenSource();
            _noticeCts = cts;

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(5000, cts.Token);
                    if (!cts.Token.IsCancellationRequested)
                    {
                        _appState.ClearOutboxNotice();
                    }
                }
                catch { }
            });
        }

        public void Dispose()
        {
            _connectivity.ConnectivityChanged -= HandleConnectivityChanged;
            _noticeCts?.Cancel();
            _noticeCts?.Dispose();
        }
    }
}
