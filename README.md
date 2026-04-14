# LAN Screen Share MVP

Windows 11 native LAN screen sharing MVP for two roles:

- `A` side: share desktop, receive messages, show local floating overlay, exclude overlay from standard screen capture
- `B` side: watch `A` desktop, send text messages

## MVP Scope

- LAN direct connection by IP
- Single `B` client connected to one `A`
- Desktop viewing from `B`
- Text message sending from `B` to `A`
- Local topmost overlay on `A`
- Overlay uses `WDA_EXCLUDEFROMCAPTURE` where supported
- Basic reconnect, settings, and logging

## Current Status

The solution skeleton is in place and includes a runnable WPF MVP shell and baseline shared libraries:

- `LanScreenShare.App`: role/session/message/status shell UI
- `LanScreenShare.Core`: shared enums and models
- `LanScreenShare.Transport`: packet envelope and serializer baseline
- `LanScreenShare.Overlay`: native top-level overlay controller with Win32 window, auto-hide, and display-affinity checks
- `LanScreenShare.Capture`: primary-screen capture service for local preview slice
- `LanScreenShare.Diagnostics`: local file logger abstraction and implementation

A local .NET SDK is installed at `e:\Notes\.dotnet`.

## Current Overlay Capability

- Creates a dedicated top-level overlay window (not a child control)
- Shows incoming message text with auto-hide behavior
- Applies `SetWindowDisplayAffinity(..., WDA_EXCLUDEFROMCAPTURE)`
- Verifies status through `GetWindowDisplayAffinity`

## Current LAN Messaging Capability

- Role A can start a TCP host listener
- Role B can connect to Role A using IP + default port
- Role B send action delivers text to Role A
- Role A displays incoming text in the native overlay

## Current Video Slice

- Role A local desktop preview is wired with start/stop controls
- Preview frames are captured from the primary screen and rendered in-app
- Role A preview frames are now encoded through a Media Foundation H.264 path and streamed to Role B
- Role B receives packetized H.264 payloads and renders decoded frames in the in-app remote viewer shell

## Next Milestone

Stabilize H.264 lane quality and performance (latency, bitrate, reconnect behavior, and decode resilience).

See:

- [docs/MVP-Architecture.md](/e:/Notes/docs/MVP-Architecture.md)
- [docs/MVP-Roadmap.md](/e:/Notes/docs/MVP-Roadmap.md)
