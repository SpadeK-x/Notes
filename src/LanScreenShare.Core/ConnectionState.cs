namespace LanScreenShare.Core;

public enum ConnectionState
{
    Disconnected = 0,
    Listening = 1,
    Connecting = 2,
    Connected = 3,
    Reconnecting = 4,
    Faulted = 5,
}
