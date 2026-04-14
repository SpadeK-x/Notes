using System.Text.Json;
using LanScreenShare.Core.Models;
using LanScreenShare.Transport.Messages;

namespace LanScreenShare.Transport;

internal static class PacketLineProtocol
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public static string SerializeEnvelope(PacketEnvelope envelope) =>
        JsonSerializer.Serialize(envelope, SerializerOptions);

    public static bool TryParseEnvelope(string line, out PacketEnvelope? envelope)
    {
        try
        {
            envelope = JsonSerializer.Deserialize<PacketEnvelope>(line, SerializerOptions);
            return envelope is not null;
        }
        catch
        {
            envelope = null;
            return false;
        }
    }

    public static PacketEnvelope CreateTextMessageEnvelope(string text, string senderRole)
    {
        var packet = new TextMessagePacket(new TextMessage(text, DateTimeOffset.UtcNow, senderRole));
        var payloadJson = JsonSerializer.Serialize(packet, SerializerOptions);
        return new PacketEnvelope(PacketType.TextMessage, payloadJson, ProtocolVersion.Current);
    }

    public static PacketEnvelope CreateVideoFrameEnvelope(VideoFramePacket packet)
    {
        var payloadJson = JsonSerializer.Serialize(packet, SerializerOptions);
        return new PacketEnvelope(PacketType.VideoFrame, payloadJson, ProtocolVersion.Current);
    }

    public static bool TryDeserializeTextMessage(PacketEnvelope envelope, out TextMessagePacket? packet)
    {
        packet = null;
        if (envelope.Type != PacketType.TextMessage)
        {
            return false;
        }

        try
        {
            packet = JsonSerializer.Deserialize<TextMessagePacket>(envelope.PayloadJson, SerializerOptions);
            return packet is not null;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryDeserializeVideoFrame(PacketEnvelope envelope, out VideoFramePacket? packet)
    {
        packet = null;
        if (envelope.Type != PacketType.VideoFrame)
        {
            return false;
        }

        try
        {
            packet = JsonSerializer.Deserialize<VideoFramePacket>(envelope.PayloadJson, SerializerOptions);
            return packet is not null;
        }
        catch
        {
            return false;
        }
    }
}
