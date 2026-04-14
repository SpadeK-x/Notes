using LanScreenShare.Core.Models;

namespace LanScreenShare.Overlay;

public interface IOverlayWindowController
{
    OverlayProtectionStatus GetProtectionStatus();

    void ShowMessage(OverlayMessage message);
}
