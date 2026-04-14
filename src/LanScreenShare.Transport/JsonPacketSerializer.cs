using System.Text.Json;

namespace LanScreenShare.Transport;

public sealed class JsonPacketSerializer
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
    };

    public PacketEnvelope Serialize<T>(PacketType type, T payload)
    {
        var json = JsonSerializer.Serialize(payload, SerializerOptions);
        return new PacketEnvelope(type, json, ProtocolVersion.Current);
    }

    public T? Deserialize<T>(PacketEnvelope envelope)
    {
        return JsonSerializer.Deserialize<T>(envelope.PayloadJson, SerializerOptions);
    }
}
