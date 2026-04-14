using LanScreenShare.Core;
using LanScreenShare.Core.Models;

namespace LanScreenShare.Overlay;

public sealed class OverlayControllerStub : IOverlayWindowController
{
    public OverlayProtectionStatus GetProtectionStatus() =>
        new(
            OverlayProtectionState.Unknown,
            "Not checked",
            "Next step: implement a dedicated Win32 overlay window and apply WDA_EXCLUDEFROMCAPTURE.");

    public void ShowMessage(OverlayMessage message)
    {
    }
}
