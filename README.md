# Clipard

Fast, light Windows game clipping. Clipard keeps recent gameplay in memory so an instant clip is ready before you are, and writes high-quality MP4s with the GPU's own encoder whenever one is available.

Built with C# on .NET Framework 4.8 and Windows Forms, using Windows.Graphics.Capture for the frames and Media Foundation for encoding.

## What it does

- **Instant replay clips** - a memory-bounded ring buffer of recent frames; one click (or `Ctrl+Alt+C`) saves the last seconds as MP4.
- **Direct recording** - start/stop a live MP4 recording (`Ctrl+Alt+R`), encoded on a dedicated writer thread.
- **Hardware encoding first** - detects NVENC, AMD AMF and Intel Quick Sync through Media Foundation, with automatic software fallback.
- **Real encoder controls** - preferred encoder, H.264 or HEVC, quality preset, bitrate, frame rate, output resolution, keyframe interval.
- **Window or display capture** - with cursor and capture-border toggles.
- **Dark, custom-drawn WinForms UI** - flat buttons, toggles, pills, cards, a live sparkline and accessible controls.
- **Runs in the background** - close or minimize Clipard and it lives in the system tray (toggle in Settings). Capture keeps running and the `Ctrl+Alt+C` / `Ctrl+Alt+R` hotkeys keep working while it is hidden; the tray menu shows state and offers Open, capture, clip, record and Exit.
- **Low idle cost** - nothing is captured until you arm a target; no background polling, no hidden services.

## Performance

Measured on a 1080p display with a GTX 1660 Ti (Release build):

| Stage | Result |
| --- | --- |
| Capture + BGRA→NV12 | 57.7 fps, ~5 ms per frame |
| Hardware H.264 encode | ~250 fps at 1080p |
| End-to-end smoke test | 233 frames captured, encoded in 0.93 s |

The capture path is deliberately allocation-free per frame: D3D11 staging texture, one reusable NV12 buffer from a pool, and a single copy into the replay buffer. Encoding runs off the capture callback so frame arrival is never blocked by muxing.

## Architecture

```
Clipard.sln
├─ src/Clipard.Core       domain models, settings, clip library, logging
├─ src/Clipard.Capture    Windows.Graphics.Capture, D3D11 interop, replay buffer
├─ src/Clipard.Encoding   Media Foundation encoder probe, MP4 writer, exporter
└─ src/Clipard.App        WinForms shell, theme, pages, studio controller
```

Flow:

```mermaid
flowchart LR
    W[Game / window] -->|Windows.Graphics.Capture| C[Capture service]
    C -->|BGRA to NV12| R[Replay buffer]
    C -->|live mode| Q[Writer queue]
    R -->|save clip| E[MP4 exporter]
    Q --> E
    E -->|Media Foundation| H[Hardware encoder or software fallback]
    H --> F[(MP4 file)]
```

Key classes:

- `GraphicsCaptureService` owns the capture session, Direct3D device and staging texture. Everything GPU-related lives and dies under one lock.
- `ReplayBuffer` is a queue bounded by both duration and a hard memory ceiling; the oldest frames are recycled first.
- `EncoderCapabilities` probes Media Foundation video encoder MFTs and names the vendor from the DXGI adapter.
- `Mp4Encoder` wraps the Media Foundation Sink Writer; `ClipExporter` and `RecordingSession` drive it.
- `StudioController` is the only thing the UI talks to, and marshals engine events back to the UI thread.

## Build

Requirements:

- Windows 10 (1903 or newer for Windows.Graphics.Capture) or Windows 11
- Visual Studio 2022/2026 with the **.NET desktop development** workload, or the .NET SDK with the .NET Framework 4.8 targeting pack
- x64 process (the projects target x64)

From the repo root:

```powershell
dotnet build Clipard.sln -c Release
```

Or open `Clipard.sln` in Visual Studio and press F5.

Run the app from `src/Clipard.App/bin/Release/net48/Clipard.exe`.

NuGet packages: `Microsoft.Windows.SDK.Contracts` (WinRT projection on .NET Framework), `SharpDX.Direct3D11`, `SharpDX.DXGI`, `SharpDX.MediaFoundation`, `Newtonsoft.Json`.

## Using it

1. Pick **Window** or **Display**, choose the target, press **Start capture**.
2. Keep playing. The replay buffer fills in the background.
3. Press **Save instant clip** or `Ctrl+Alt+C`.
4. Use **Record** for a normal recording; **Stop** finalizes the file.
5. Close or minimize the window to tuck Clipard into the tray; double-click the tray icon (or use its menu) to bring it back. The encoder card and the saved-clip notice always name the encoder the clip actually used.

Clips land in `%USERPROFILE%\Videos\Clipard` by default; change it in Settings. Everything is local: no account, no network calls, no telemetry.

## Diagnostics

`tools/Clipard.Smoke` is a console harness that captures the primary display for a few seconds, encodes the buffer, and reports fps and file size. It is the fastest way to check the whole pipeline on a machine without opening the UI:

```powershell
dotnet run --project tools/Clipard.Smoke -c Release
```

Logs: `%LOCALAPPDATA%\Clipard\Logs`.

## Notes and limits

- The replay buffer stores raw NV12 frames. At 1080p60 a 1 GB budget holds roughly 5-6 seconds; lower the frame rate or output resolution, or raise the budget, for longer clips. The Settings page shows the estimate.
- Encoder selection is a preference: Media Foundation picks among the installed hardware MFTs. When a requested encoder is unavailable Clipard falls back and tells you in the UI.
- This build captures video only; audio capture is not wired in yet.
- Capture of protected content (DRM) is blocked by Windows.
