namespace LanScreenShare.Core.Models;

public sealed record AppSessionState(
    AppRole Role,
    ConnectionState ConnectionState,
    OverlayProtectionState OverlayProtectionState,
    RemoteEndpoint? RemoteEndpoint,
    bool IsOverlayVisible);
