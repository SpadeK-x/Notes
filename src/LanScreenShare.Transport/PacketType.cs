namespace LanScreenShare.Transport;

public enum PacketType
{
    Hello = 1,
    HelloAck = 2,
    Heartbeat = 3,
    SessionState = 4,
    TextMessage = 5,
    VideoConfig = 6,
    VideoFrame = 7,
    Error = 8,
}
