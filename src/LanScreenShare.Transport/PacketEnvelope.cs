namespace LanScreenShare.Transport;

public sealed record PacketEnvelope(
    PacketType Type,
    string PayloadJson,
    int Version = 1);
