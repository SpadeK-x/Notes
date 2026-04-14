# MVP Roadmap

## Immediate Goal

Reach a testable vertical slice where:

- `A` opens a floating overlay
- overlay reports exclusion status
- `B` connects by IP
- `B` can send one message
- `A` shows the message in the floating overlay

Video streaming comes immediately after that slice.

## Milestone 1: Foundations

- Create repository structure
- Initialize solution and projects
- Add shared models and packet contracts
- Add logging and configuration bootstrap
- Add role selection screen

Definition of done:

- app launches
- role can be selected
- logs are written

## Milestone 2: Anti-Capture Overlay

- Implement top-level floating overlay window
- Add move, auto-hide, opacity, text style
- Add click-through toggle
- Apply `WDA_EXCLUDEFROMCAPTURE`
- Verify status and surface result in UI

Definition of done:

- overlay stays topmost
- overlay can display arbitrary text
- exclusion state is visible

Status:

- Implemented with a native top-level overlay controller in the current codebase.
- Next iteration should add runtime configuration (font, size, click-through, and position persistence).

## Milestone 3: LAN Session

- Implement `A` host mode
- Implement `B` connect mode
- Handshake with protocol version
- Add heartbeat and disconnect detection

Definition of done:

- `B` connects to `A` by IP
- connection status updates correctly

## Milestone 4: Messaging

- Implement `TextMessage` packet
- Add message input on `B`
- Add receive queue on `A`
- Bind incoming text to overlay

Definition of done:

- `B` sends messages reliably
- `A` displays them in overlay

Status:

- MVP path is now wired with a simple TCP message host/client.
- `B -> A` text delivery is integrated with the live overlay display.

## Milestone 5: Screen Pipeline

- Capture primary display on `A`
- Encode frames
- Send frames to `B`
- Decode and render at `B`

Definition of done:

- `B` sees live `A` desktop
- overlay is not present in captured output when exclusion is active

Status:

- Local capture preview slice is implemented in the app shell.
- Network video transport is wired end-to-end over the existing packet channel.
- Current lane uses H.264 encode/decode in the first pass, with in-app receive/render shell on `B`.
- Remaining work for this milestone is hardening (stability under reconnect/jitter and runtime tuning knobs).

## Milestone 6: Hardening

- Reconnect flow
- Settings persistence
- Failure diagnostics
- Installer / packaging

## First Coding Tasks

1. Install the .NET SDK and Windows desktop project templates.
2. Create the solution skeleton under `src/`.
3. Build the overlay proof of concept first.
4. Add a small capture test to validate that the overlay is excluded.
