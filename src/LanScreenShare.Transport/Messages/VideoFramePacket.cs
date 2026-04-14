namespace LanScreenShare.Transport.Messages;

public sealed record VideoFramePacket(
    long SequenceId,
    DateTimeOffset CapturedAt,
    int Width,
    int Height,
    string Encoding,
    byte[] Payload);
