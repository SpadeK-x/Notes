namespace LanScreenShare.Diagnostics;

public sealed record LogEntry(
    DateTimeOffset Timestamp,
    AppLogLevel Level,
    string Category,
    string Message);
