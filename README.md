# HololensHermes

<a href="https://get.microsoft.com/installer/download/9nr3z5g9gbj7?referrer=appbadge" target="_self" >
	<img src="https://get.microsoft.com/images/en-us%20dark.svg" width="200"/>
</a>

[HoloLens Hermès](https://apps.microsoft.com/detail/9nr3z5g9gbj7?hl=en-GB&gl=NO) —
a **Microsoft HoloLens 1** prototype for spatial guidance and a future Hermes
agent interface.

The repository contains a Direct3D holographic rendering scaffold and
platform-neutral venue-selection, calibration, and accessible-guidance logic.
An experimental conversation flow targets a provisional relay
contract. The included relay can forward turns to a separately configured,
compatible Hermes agent; no such agent is included, and the flow has not been
verified on HoloLens hardware. See [AGENT_INTERFACE_PLAN.md](./AGENT_INTERFACE_PLAN.md)
for the remaining work and acceptance criteria.

---

## Contents

- [Current Status](#current-status)
- [How It Works](#how-it-works)
- [Project Structure](#project-structure)
- [Prerequisites](#prerequisites)
- [Build](#build)
- [Pairing Relay Prototype](#pairing-relay-prototype)
- [Deploy to HoloLens](#deploy-to-holoLens)
- [CI / CD](#ci--cd)
- [Privacy Policy](#privacy-policy)

---

## Current Status

The current app is an incomplete prototype, not yet a usable Hermes chat client.
The repository includes:

- HoloLens 1 Direct3D rendering, spatial mapping, floor-plan, and target-marker
  components.
- Platform-neutral venue resolution, multi-point calibration, route validation,
  and accessible guidance logic.
- A provisional relay client and experimental text, photo, voice, response
  panel, and speech flow, pending a compatible relay and hardware verification.
- Cross-platform navigation and conversation tests using fake adapters.

The app does not yet load a floor plan or route. The single-device relay
prototype requires a compatible external agent for conversation and image
retrieval; without one, those endpoints return 503.

### Experimental conversation controls

With a Bluetooth keyboard, press **F1** and enter an HTTPS relay base address
and device bearer token. The token is masked and retained in memory only for
the current app session; do not enter a Telegram password or bot token.
**Enter** starts a text message and sends it on the next Enter. **F3** captures
and sends a photo; **F4** records and sends a 30-second voice clip. **F2**
switches between an image reply and its text. **Escape** cancels a pending
turn and stops reply speech, but the relay may already have received the turn. Left/right
arrows page the panel. The app transmits only
after a send action, subject to Windows camera/microphone permissions. These
controls, holographic rendering, capture, and speech need hardware testing.

After configuration, look at a labeled button along the panel's bottom edge and
air tap to select **Photo**, **Voice**, **Pair**, **Check**, **Cancel**,
**Image/Text**, or **Next**. The currently targeted enabled button is highlighted;
disabled actions are dimmed. A tap outside the
buttons advances a multi-page text reply. Photo and voice buttons immediately
begin capture and send after capture completes. A Bluetooth keyboard is still
required for relay configuration and text entry. Gaze alignment and controls
have not been verified on HoloLens hardware.

With the pairing relay, **F5** requests a one-time Telegram pairing link.
Open that link in Telegram and start the bot, then press **F6** to check the
status. Keep the link private: anyone with it may be able to claim the pairing.
The pairing link is kept only in memory.

---

## How It Works

| Component | Current implementation |
|------|--------|
| **Floor plan** | A renderer can draw a floor-plan image as a texture, but no floor plan is loaded by the running app. |
| **Calibration** | Platform-neutral logic fits a transform from 3+ image/world point pairs; an in-app calibration flow is not connected. |
| **Spatial mapping** | Spatial-mapping service and renderer components exist; an in-app mesh toggle is not connected. |
| **Targets** | Route validation, guidance logic, and an anchor renderer exist; Hermes goal resolution and route loading are not connected. |
| **Compass** | `CompassService` reads heading for renderer transforms; the running app has no loaded floor plan to rotate. |
| **Telegram** | `TelegramService` uses a provisional authenticated relay protocol. The single-device relay pairs a Telegram chat and forwards turns to a separately configured agent; it does not route Telegram conversation updates. |
| **Hermes** | `HermesApiService` contains prototype goal/floor-plan/feedback calls, but is not connected to the running interaction flow and has no agreed conversational-agent contract yet. |

No external render engine — all rendering is custom Direct3D 11 with SharpDX (forked from the HololensSatelliteViewer holographic pipeline).

---

## Project Structure

```
HololensHermes/
├── .github/workflows/
│   ├── dotnet.yml              # CI compile check (Debug + Release)
│   ├── dotnet-desktop.yml      # Signed .appxupload artifact on push
│   └── store-submission.yml    # Full Store pipeline: build, WACK, package, submit
├── Assets/                     # PNG logos/splash at required sizes
├── Common/
│   └── DeviceResources.cs      # Direct3D device management
├── Content/
│   ├── FloorPlanRenderer.cs    # 2D floor-plan quad, world-locked, compass-rotated
│   ├── SpatialMappingRenderer.cs  # Optional mesh visualization
│   ├── AnchorRenderer.cs       # Pulsing target marker + arrow at a POI anchor
│   ├── SpatialInputHandler.cs  # Gesture/click input
│   ├── ConversationPanelRenderer.cs # Experimental world-locked text panel
│   └── Shaders/                # D3D11 shaders (shared with the viewer scaffold)
├── Models/
│   └── FloorPlan.cs            # Floor plan metadata (image URI, size in meters, north rotation)
├── Services/
│   ├── HermesApiService.cs     # HTTPS client to Hermes backend (goal, floor-plan, feedback)
│   ├── TelegramService.cs      # Provisional authenticated relay client
│   ├── ConversationSession.cs  # Single-turn state and cancellation coordination
│   ├── ConversationController.cs # Keyboard interaction and response presentation
│   ├── MediaCaptureService.cs  # Photo and voice capture adapter
│   ├── FloorPlanService.cs     # Floor plan bitmap loading + affine transform solver
│   ├── CalibrationService.cs   # Multi-point calibration (user taps known floor-plan points)
│   ├── SpatialMappingService.cs  # Wraps SpatialSurfaceObserver
│   ├── AnchorStoreService.cs  # Persist SpatialAnchors via SpatialAnchorStore
│   └── CompassService.cs      # IMU magnetometer heading (reused from viewer scaffold)
├── privacy/
│   └── index.html              # Privacy policy (served via GitHub Pages)
├── Relay/                      # Non-production Telegram pairing relay prototype
├── tests/HololensHermes.Tests/ # Cross-platform tests for platform-neutral logic
├── AGENT_INTERFACE_PLAN.md     # Remaining work and end-to-end acceptance criteria
├── Properties/
│   └── AssemblyInfo.cs
├── BasicHologramMain.cs        # App lifecycle + holographic frame loop
├── HololensHermes.csproj       # UWP project — .NETCore 5.0, x86
├── HololensHermes_TemporaryKey.pfx  # Dev signing cert
├── Package.appxmanifest        # Identity, capabilities, logos
└── deploy.ps1                  # One-shot deploy to HoloLens over USB
```

---

## Prerequisites

| Requirement | Version / Notes |
|-------------|-----------------|
| Windows | 10 or 11 (64-bit) |
| Visual Studio 2022 | Community (free) or higher — **UWP workload** required |
| Windows 10 SDK | **10.0.19041.0** (included in UWP workload) |
| HoloLens 1 | Developer Mode enabled |
| Cable | Micro-USB to USB-A |
| Hermes relay | The included relay needs a compatible external agent before conversation can work |
| Telegram bot | Must be operated and paired by the future trusted relay; no bot token should be entered on the device |

---

## Build

Use MSBuild from Visual Studio 2022. The cross-platform `dotnet build` CLI
cannot resolve Windows XAML targets.

The separate .NET 8 pairing relay builds with
`dotnet build Relay\HololensHermes.Relay.csproj`. Its configuration and safety
limitations are described below.

```powershell
$msbuild = "C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe"
```

### Debug build — compile check only

```powershell
& $msbuild HololensHermes.csproj `
    /p:Configuration=Debug `
    /p:Platform=x86 `
    /p:AppxPackageSigningEnabled=false `
    /p:GenerateAppxPackageOnBuild=false `
    /v:minimal
```

### Release build — signed .appxupload (Store-ready)

```powershell
& $msbuild HololensHermes.csproj `
    /t:Publish `
    /p:Configuration=Release `
    /p:Platform=x86 `
    /p:AppxBundle=Never `
    /p:UapAppxPackageBuildMode=StoreUpload `
    /p:AppxPackageDir=AppPackages\ `
    /p:AppxPackageSigningEnabled=true `
    /p:PackageCertificateKeyFile=HololensHermes_TemporaryKey.pfx `
    /p:PackageCertificatePassword=ci `
    /v:minimal
```

Output lands in `AppPackages\HololensHermes_1.0.0.0_x86_Test\`.

---

## Pairing Relay Prototype

The .NET 8 relay is **not production-ready**. It supports one-device Telegram
pairing and forwards bounded turns and reply-image requests to a separately
configured agent implementing the provisional contract. It does not itself
provide an agent, speech-to-text, or Telegram conversation forwarding.
Without an agent, turn and image endpoints return HTTP 503. Use a dedicated
test bot, not a production bot or another active poller.

Provide these settings through the host's secret/configuration mechanism:

- `Relay__DeviceToken`: a cryptographically random bearer token, 32-256
  characters, shared with the headset.
- `Relay__BotUsername`: the test bot username without `@`.
- `Relay__BotToken`: the test bot token, kept on the relay only.
- `Relay__EnablePolling`: `true` to enable Telegram polling; when false,
  pairing requests return 503.
- `Relay__AgentBaseAddress`: HTTPS base address of a trusted agent implementing
  the turn and image contract in [AGENT_INTERFACE_PLAN.md](./AGENT_INTERFACE_PLAN.md).
- `Relay__AgentToken`: bearer token for that agent, kept on the relay only.
  Configure both agent settings together; leave both unset to disable turns.

Configure Kestrel with an HTTPS endpoint and a certificate trusted by the
headset. The relay rejects HTTP and does not trust forwarded-protocol headers,
so TLS must terminate at Kestrel. Start it with `dotnet run --project
Relay\HololensHermes.Relay.csproj`. Authenticated endpoint examples are in
[Relay.http](./Relay/Relay.http); `/openapi/v1.json` also requires the bearer
token.

Pairing codes are single-use, expire after five minutes, and remain in memory
only as hashes. Pairing and update offsets are lost on restart. The relay
deliberately stops advancing Telegram updates when it encounters a non-pairing
message instead of discarding it; messages may still expire on Telegram.
The relay forwards the paired Telegram chat ID, submitted text or media, and
turn metadata to the configured agent. It does not forward the Telegram bot
token. Image references are authorized for the current pairing for five
minutes in memory and invalidated by re-pairing. Telegram HTTP tracing or external monitoring must not log
bot-token URLs. Before production, implement durable state, per-device
authentication, Telegram message routing, a compatible Hermes/STT agent, and
security review.

---

## Deploy to HoloLens

### 1. Enable Developer Mode on HoloLens

1. **Start menu → Settings → Update & Security → For developers**
2. Toggle **Use developer features → On**
3. Toggle **Enable Device Portal → On**

### 2. Connect via USB

Connect the HoloLens with a **Micro-USB to USB-A** cable. Windows installs a
**Remote NDIS (RNDIS)** driver — the device becomes reachable at `127.0.0.1`.

### 3. Install with WinAppDeployCmd

```powershell
# Locate the tool
$wadc = (Get-ChildItem "C:\Program Files (x86)\Windows Kits\10\bin"
    -Recurse -Filter "WinAppDeployCmd.exe" |
    Where-Object { $_.Directory.Name -eq 'x64' } |
    Sort-Object {
        $version = $null
        if ([version]::TryParse($_.Directory.Parent.Name, [ref]$version)) { $version }
        else { [version]'0.0' }
    } | Select-Object -Last 1).FullName

# Install the .appx + dependencies
$pkg = "AppPackages\HololensHermes_1.0.0.0_x86_Test"
& $wadc install `
    -f  "$pkg\HololensHermes_1.0.0.0_x86.appx" `
    -ip 127.0.0.1 `
    -d  "$pkg\Dependencies\x86\Microsoft.NET.Native.Framework.1.3.appx" `
    -d  "$pkg\Dependencies\x86\Microsoft.NET.Native.Runtime.1.4.appx" `
    -d  "$pkg\Dependencies\x86\Microsoft.VCLibs.x86.14.00.appx"
```

First-time pairing: the HoloLens shows a 6-digit PIN — add `-pin 123456`.

### Quick re-deploy

```powershell
powershell -ExecutionPolicy Bypass -File .\deploy.ps1
```

---

## CI / CD

Three GitHub Actions workflows run on `windows-2022` runners.

| Workflow | Trigger | Produces |
|----------|---------|----------|
| `dotnet.yml` | Push / PR to `main` | Compile check (Debug + Release) |
| `dotnet-desktop.yml` | Push to `main` | Signed `.appxupload` artifact |
| `store-submission.yml` | Tag `v*.*.*` | `.appxupload` + WACK + optional Store publish |

### `dotnet.yml` — compile check

Builds Debug and Release with signing disabled. Catches build regressions.

### `dotnet-desktop.yml` — signed artifact

Generates a fresh self-signed cert per run, builds a full signed Release
`.appxupload` via the `Publish` target with `UapAppxPackageBuildMode=StoreUpload`,
produces a downloadable artifact, then removes the cert.

### `store-submission.yml` — Store pipeline

Triggered by a `v*.*.*` git tag. Same build as above plus:

1. Windows App Certification Kit (WACK) validation
2. Submission to Partner Center via `microsoft-store-apppublisher` action
   (requires `AZURE_AD_TENANT_ID`, `AZURE_AD_CLIENT_ID`,
   `AZURE_AD_CLIENT_SECRET`, `SELLER_ID` secrets configured in repo)

---

## Privacy Policy

This prototype requests a coarse Windows location estimate at startup and
stores it in memory; the running app does not currently send it to Hermes.
The experimental conversation flow can send text, photos, and voice to an
HTTPS relay selected by the user. The relay client accepts a device bearer token
in memory and has no bot-token storage; credentials stored by older prototype
versions are not automatically removed. See the [privacy policy](./privacy/index.html) for the current
behavior and the [agent interface plan](./AGENT_INTERFACE_PLAN.md) for the
privacy work required before adding media transmission.

Published policy: https://turbolego.github.io/HololensHermes/privacy/
