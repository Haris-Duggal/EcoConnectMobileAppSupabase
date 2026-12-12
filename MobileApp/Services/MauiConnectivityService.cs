using System;
using IServices;
using Microsoft.Maui.Networking;

namespace MobileApp.Services
{
    public class MauiConnectivityService : IConnectivityService, IDisposable
    {
        private bool _lastIsOnline;

        public bool IsOnline => Connectivity.Current.NetworkAccess == NetworkAccess.Internet;

        public event Action<bool>? ConnectivityChanged;

        public MauiConnectivityService()
        {
            _lastIsOnline = IsOnline;
            Connectivity.Current.ConnectivityChanged += OnMauiConnectivityChanged;
        }

        private void OnMauiConnectivityChanged(object? sender, ConnectivityChangedEventArgs e)
        {
            var nowOnline = e.NetworkAccess == NetworkAccess.Internet;
            if (nowOnline != _lastIsOnline)
            {
                _lastIsOnline = nowOnline;
                ConnectivityChanged?.Invoke(nowOnline);
            }
        }

        public void Dispose()
        {
            Connectivity.Current.ConnectivityChanged -= OnMauiConnectivityChanged;
        }
    }
}
