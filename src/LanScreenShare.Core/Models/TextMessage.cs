namespace LanScreenShare.Core.Models;

public sealed record TextMessage(
    string Content,
    DateTimeOffset CreatedAt,
    string SenderRole);
