namespace LanScreenShare.Core.Models;

public sealed record OverlayProtectionStatus(
    OverlayProtectionState State,
    string Summary,
    string? Details = null,
    uint? NativeAffinity = null);
