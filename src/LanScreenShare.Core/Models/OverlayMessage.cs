namespace LanScreenShare.Core.Models;

public sealed record OverlayMessage(
    string Text,
    DateTimeOffset ReceivedAt,
    string Source = "B");
