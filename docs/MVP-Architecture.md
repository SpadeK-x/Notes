# MVP Architecture

## 1. Product Goal

Build a Windows 11 native LAN application with two roles:

- `A` side: desktop is viewed, receives messages, and shows those messages in a local floating overlay
- `B` side: watches `A` desktop and sends messages to `A`

The MVP must treat "anti-recording" as a required feature. In Windows desktop terms, the concrete goal is:

- the `A` side floating overlay should be excluded from standard Windows screen capture paths
- the exclusion state should be detectable and visible in the UI

This is implemented with `SetWindowDisplayAffinity(..., WDA_EXCLUDEFROMCAPTURE)` on the overlay window.

## 2. Platform Boundaries

### What we can guarantee

- The floating overlay is excluded from common Windows capture APIs when the OS and window state allow it.
- The app can verify whether the exclusion flag is applied successfully.

### What we cannot guarantee

- Absolute prevention of all recording methods
- Blocking camera-based recording
- Blocking all third-party kernel or driver-level capture tools

This boundary should be reflected in product wording and logs.

## 3. Recommended Tech Stack

### Client UI

- `C#`
- `.NET 8`
- `WPF` for the MVP desktop shell UI (current implementation)
- `WinUI 3` remains an optional later upgrade once core media/overlay pipeline is stable

### System Window Layer

- `Win32 P/Invoke`
- dedicated top-level overlay window for `A`
- `SetWindowDisplayAffinity`
- `GetWindowDisplayAffinity`
- optional click-through support via extended window styles

### Capture and Render

- `Windows.Graphics.Capture`
- `Direct3D 11`
- `SwapChainPanel` or D3D-backed host for preview/playback

### Video Codec

- `Media Foundation`
- `H.264` hardware encode/decode when available

### Networking

MVP recommendation:

- custom LAN transport over `TCP` for control + messages
- `UDP` for video frame packets in the first prototype, or a single reliable stream if we want to reduce moving parts

Upgrade path:

- `WebRTC` for better real-time behavior and adaptive transport after MVP

### Serialization

- `MessagePack` or `System.Text.Json`

MVP preference:

- `System.Text.Json` for readability and debugging
- binary framing for video payloads

### Persistence and Logging

- `SQLite` for settings and message history if needed
- `Serilog` with rolling log files
- Windows crash dump capture later if needed

## 4. Proposed Solution Layout

```text
src/
  LanScreenShare.App/
    Main WPF desktop app shell
  LanScreenShare.Core/
    Contracts, models, shared state, settings
  LanScreenShare.Capture/
    Windows.Graphics.Capture and D3D interop
  LanScreenShare.Media/
    Media Foundation encode/decode pipeline
  LanScreenShare.Transport/
    Session, sockets, framing, reconnect logic
  LanScreenShare.Overlay/
    Win32 floating window and display-affinity control
  LanScreenShare.Diagnostics/
    Logging, event IDs, diagnostics helpers
tests/
  LanScreenShare.Tests/
docs/
```

## 5. Runtime Architecture

### A Side

Modules:

- `SessionHost`: listens for a single `B` connection
- `CaptureService`: captures desktop frames
- `EncodeService`: compresses frames to H.264
- `VideoSender`: sends encoded frames to `B`
- `MessageReceiver`: receives text messages from `B`
- `OverlayController`: updates and shows the topmost local overlay
- `CaptureExclusionController`: applies and verifies `WDA_EXCLUDEFROMCAPTURE`
- `SettingsService`: stores bitrate, frame rate, overlay style, and behavior

Data flow:

1. `B` connects to `A`
2. `A` starts capture session
3. Captured frames flow into encoder
4. Encoded frames are sent to `B`
5. Text messages from `B` are delivered to `A`
6. Overlay on `A` shows the latest message locally
7. Overlay exclusion state is monitored and surfaced to the operator

### B Side

Modules:

- `SessionClient`: connects to `A`
- `VideoReceiver`: receives frame stream
- `DecodeService`: decodes H.264 frames
- `PlaybackViewModel`: drives full-screen, zoom, and aspect ratio
- `MessageSender`: sends text messages to `A`

Data flow:

1. User enters `A` IP address
2. `B` connects and receives capability info
3. Video packets are decoded and rendered
4. User sends text messages to `A`
5. Connection state and reconnect hints are shown

## 6. Process Model

Single process for MVP:

- one desktop app executable
- user chooses role on startup: `A` or `B`

Reason:

- shared models and configuration
- faster MVP delivery
- easier local testing

Later split option:

- separate `A` and `B` executables if deployment or permission boundaries require it

## 7. Transport Design

### MVP channels

- `Control channel`
  - reliable
  - session open/close
  - settings sync
  - role handshake
  - heartbeat
- `Message channel`
  - reliable
  - text messages from `B` to `A`
- `Video channel`
  - optimized for continuous delivery
  - may tolerate frame loss better than message loss

### MVP simplification choice

To reduce complexity in the first slice:

- start with one reliable socket stream for both control and messages
- send video in the same connection with packet framing, or use a second socket once capture is stable

Recommended first implementation:

- one `TCP` connection
- framed packets with `PacketType`
- keep packet design versioned

Packet types:

- `Hello`
- `HelloAck`
- `Heartbeat`
- `VideoConfig`
- `VideoFrame`
- `TextMessage`
- `SessionState`
- `Error`

## 8. Overlay Window Design

The overlay should not be a normal child control inside the main desktop shell window.

Use a dedicated top-level window with:

- always-on-top style
- borderless appearance
- translucent background
- draggable surface
- optional click-through mode
- auto-hide timer

Anti-capture behavior:

1. Create overlay window
2. Ensure DWM composition is active
3. Apply `SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE)`
4. Read back state with `GetWindowDisplayAffinity`
5. Show status in `A` side UI and write diagnostic log

Failure handling:

- if exclusion fails, show a warning status
- keep overlay functional even when exclusion is unavailable
- never silently claim protection

## 9. Capture Pipeline

Recommended first path:

- capture primary monitor only
- fixed frame rate target: `10` to `15` FPS for earliest prototype
- downscale before encoding if needed
- H.264 baseline or main profile depending on encoder support

MVP tuning knobs:

- resolution preset
- frame rate
- bitrate

## 10. MVP Feature Cut

### In scope

- single `A`
- single `B`
- manual IP connect
- screen viewing
- text messages
- local overlay
- overlay capture exclusion
- basic reconnect
- logs

### Out of scope for now

- multi-viewer mode
- pairing code
- mDNS discovery
- rich chat UI
- audio
- file transfer
- advanced adaptive bitrate
- service mode

## 11. Development Sequence

### Phase 1

- initialize solution and shared contracts
- create role-select shell UI
- create overlay window proof of concept
- verify `WDA_EXCLUDEFROMCAPTURE`

### Phase 2

- add `A` side desktop capture
- add local preview
- add `B` side network receive shell

### Phase 3

- send captured frames to `B`
- decode and render on `B`

### Phase 4

- implement message send/receive
- route messages into `A` overlay

### Phase 5

- reconnect handling
- settings
- diagnostics and packaging

## 12. Key Risks

- WPF shell and Win32 overlay interop can be awkward if window ownership is not kept explicit
- capture, encode, network, and render must not block the UI thread
- Media Foundation hardware encoder behavior differs by machine
- anti-capture depends on OS support and exact window type

The first engineering spike should focus on the overlay and exclusion status because it is a hard requirement.


