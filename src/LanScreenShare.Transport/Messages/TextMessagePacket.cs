using LanScreenShare.Core.Models;

namespace LanScreenShare.Transport.Messages;

public sealed record TextMessagePacket(
    TextMessage Message);
