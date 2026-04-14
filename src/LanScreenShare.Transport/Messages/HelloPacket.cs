using LanScreenShare.Core;

namespace LanScreenShare.Transport.Messages;

public sealed record HelloPacket(
    AppRole Role,
    string MachineName,
    int ProtocolVersion);
