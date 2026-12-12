using System;

namespace IServices
{
    public interface IConnectivityService
    {
        bool IsOnline { get; }
        event Action<bool>? ConnectivityChanged;
    }
}
