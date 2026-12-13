# HololensHermes

<a href="https://get.microsoft.com/installer/download/9nr3z5g9gbj7?referrer=appbadge" target="_self" >
	<img src="https://get.microsoft.com/images/en-us%20dark.svg" width="200"/>
</a>

[HoloLens Hermès](https://apps.microsoft.com/detail/9nr3z5g9gbj7?hl=en-GB&gl=NO) —
a **Microsoft HoloLens 1** prototype for spatial guidance and a future Hermes
agent interface.

The repository contains a Direct3D holographic rendering scaffold and
platform-neutral venue-selection, calibration, and accessible-guidance logic.
The intended chat architecture is a direct Telegram user client using TDLib:
the user signs in to their existing account and communicates with their
existing Hermes bot through Telegram, without a Hermes gateway or relay.
An **experimental** TDLib client implements phone-number login (API ID/hash,
login code, optional two-step password), chat selection,
text, photos, voice notes, and speech presentation. Debug and .NET Native
Release x86 packages build, but the client has not been tested with a
Telegram account or on HoloLens. The default app uses TDLib directly; the
earlier relay prototype remains available only as an explicit legacy build. See
[AGENT_INTERFACE_PLAN.md](./AGENT_INTERFACE_PLAN.md) for limitations.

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
- A direct Telegram client using TDLib, pending account, device, and
  distribution validation.
- Incoming ZIP hologram packages are validated and their uncompressed GLB 2.0
  triangle meshes can be rendered as world-locked Direct3D models. This
  first slice is not yet a full glTF renderer or spatial-placement workflow.
- Cross-platform navigation and conversation tests using fake adapters.

The app does not yet load a floor plan or route. The single-device relay
prototype requires a compatible external agent for conversation and image
retrieval; without one, those endpoints return 503.

### Experimental TDLib controls

Build TDLib as described below. A Bluetooth keyboard is
required. Enter your Telegram API ID and hash on first use; the hash and
any two-step password are masked. The app keeps the API ID/hash in Windows
PasswordVault for later launches. Use the **Settings** button to replace them
or log out. Logging out removes the saved app credentials and local TDLib
session. You'll be asked for your phone number, then the login code Telegram
sends to your Telegram app (and your two-step password if enabled), then
select a listed chat number or enter the existing bot's `@username`.
On the phone prompt you can instead type `q` to show a Telegram QR code, which
you scan with your phone after mirroring the HoloLens screen on a computer
(Windows Device Portal live preview); the QR link refreshes until scanned.

Select the intended chat carefully: this signs in to your actual Telegram
account.

Press **Enter** to compose and send, **F3** for a photo, **F4** for a
30-second voice note, **F5** for chats, **F2** to open the latest photo, and
**F1** twice to sign out. Photo messages among the 10 most recent chat messages
show inline thumbnails; the Image action opens the latest photo at a larger size.
**Escape** cancels capture or composition and stops speech; submitted messages
cannot be reliably cancelled. Left/right arrows page the panel. Photo, Voice,
Chats, Image/Text, Next, and Settings are also available through gaze and air
tap. Incoming text is spoken automatically.
Keep login codes private and do not enter credentials into the relay build.
Chat messages wrap to their measured height; only the newest rows that fit are
drawn, and photo thumbnails preserve their aspect ratio inside a reserved image
area so text and images do not overlap.

### Diagnostic logs

Logging is initialized as early as possible in `AppView.Initialize()` (before the Direct3D device and main app object are created) and writes UTF-8 lines to the app's private `LocalCacheFolder/Logs` as `HololensHermes-yyyy-MM-dd.log`. Each line is timestamped (UTC, ms), leveled (`INFO`/`WARN`/`ERROR`/`CRITICAL`), tagged with a per-session ID and a category (`Lifecycle`, `TDLib`, `TelegramAuth`, `TelegramUI`, `Startup`, `UnhandledException`), and includes full exception details. Logs rotate daily, cap a file at ~5 MB (older files are archived as `.previous.log`), and retain ~7 days. The same lines go to the Debug output.

Every log line carries a session ID, so multiple runs on the same day can be told apart. Logs are best-effort: a logging failure never crashes the app and falls back to Debug output.

Retrieval (HoloLens 1, via Windows Device Portal): connect to the headset's Device Portal, open **File Explorer**, navigate to the app's local storage → **LocalCache** → **Logs**, and download the relevant `.log` file. You can also enable **App Crash Dumps** in Device Portal and download dumps for crashes that don't produce a managed exception.

Redaction by policy: never log the API hash, login codes, two-step password, QR links/tokens, phone numbers, database keys, session credentials, or message/media contents — log event types, result codes and exceptions instead.

### Telegram hologram attachments

The TDLib client downloads incoming `.zip` documents only from the bot user
associated with the selected private chat; messages from other senders and
outgoing documents are not imported. This sender check authenticates the
Telegram origin separately from the package checksum. A package must contain
`manifest.json` and `model.glb`; an optional `preview.png` is ignored. The
manifest requires `schemaVersion: 1`, `assetId`, `name`,
`format: "glb"`, `units: "meters"`, and the SHA-256 of the exact `model.glb`
bytes. `recommendedScale` defaults to `1`, and `placement` may be `front` or
`surface`. For example:

```json
{
  "schemaVersion": 1,
  "assetId": "hologram-001",
  "name": "Wooden chair",
  "format": "glb",
  "units": "meters",
  "recommendedScale": 1.0,
  "placement": "front",
  "sha256": "<SHA-256 of model.glb>"
}
```

Send the ZIP as a Telegram document (Hermes can use its `MEDIA:` directive
with the ZIP path). The archive is limited to 10 MiB, the GLB to 8 MiB, and
the renderer to 60,000 vertices, 180,000 triangle indices, and 10 m maximum
scaled dimensions. The importer supports embedded, uncompressed GLB 2.0
triangle geometry with float positions and optional normals. Draco and
Meshopt compression, node transforms, and texture rendering are not supported;
base material colors are used.

Models are placed approximately 1.35 m in front of the current head pose.
`F7` removes the latest model. The manifest's `surface` preference is
acknowledged but currently falls back to front placement. Surface detection,
move/rotate gestures, persistent anchors, and model caching are not yet
implemented. See [PLAN3_REMAINING.md](./PLAN3_REMAINING.md) for the remaining
generation, placement, persistence, scene-control, and device-validation work.
No Meshy/Hermes MCP server is required by the headset receiver; generation and
delivery remain external Hermes-side work.

#### Generate a test cube

On a machine with the .NET 8 SDK and this repository, generate a deterministic,
untextured one-metre cube package:

```powershell
dotnet run --project Tools\HologramPackageTool\HologramPackageTool.csproj -- cube C:\temp\hermes-cube.zip
```

The destination directory must exist and the output file must not already
exist. The tool validates the ZIP using the same package reader as the app.
Make the file available to the Hermes gateway host and ask Hermes to send it
as a Telegram document, for example using `MEDIA:C:\temp\hermes-cube.zip`
when that path is accessible to Hermes. Adjust the path for the host OS and
Docker volume, if applicable. This command does not send the file or configure
Hermes; end-to-end Telegram delivery and headset rendering remain unverified.

#### Hologram package skill

`skills/hololens-hologram-package/` holds a Hermes skill for building and
sending packages: the complete reader rule table
(`references/glb-constraints.md`), a Python generator/validator that needs no
.NET SDK (`scripts/hologram_pkg.py`), and a delivery checklist (trusted-bot
sender gate, limits, renderer behavior).

### Legacy relay controls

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
| **Telegram** | The default TDLib client talks directly to Telegram as the signed-in user. The optional legacy relay build does not route Telegram conversation updates. |
| **3D holograms** | Incoming ZIP attachments are bounded, checksum-validated, parsed as uncompressed GLB geometry, and rendered in front of the user; surface placement and persistence are not connected. |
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
├── Assets/                     # Hermes Agent branding and UWP logos/splash
├── Common/
│   └── DeviceResources.cs      # Direct3D device management
├── Content/
│   ├── FloorPlanRenderer.cs    # 2D floor-plan quad, world-locked, compass-rotated
│   ├── SpatialMappingRenderer.cs  # Optional mesh visualization
│   ├── AnchorRenderer.cs       # Pulsing target marker + arrow at a POI anchor
│   ├── HologramModelRenderer.cs # Direct3D renderer for imported GLB meshes
│   ├── SpatialInputHandler.cs  # Gesture/click input
│   ├── ConversationPanelRenderer.cs # Experimental world-locked text panel
│   └── Shaders/                # D3D11 shaders (shared with the viewer scaffold)
├── Models/
│   └── FloorPlan.cs            # Floor plan metadata (image URI, size in meters, north rotation)
├── Services/
│   ├── HologramPackageReader.cs # Bounded ZIP, manifest, checksum, and GLB validation
│   ├── HermesApiService.cs     # HTTPS client to Hermes backend (goal, floor-plan, feedback)
│   ├── TelegramService.cs      # Optional legacy relay client
│   ├── TdLibClient.cs          # Direct Telegram authorization and messaging
│   ├── TelegramConversationController.cs # TDLib conversation UI and actions
│   ├── TelegramApiCredentialsStore.cs # API credentials in Windows PasswordVault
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
├── skills/hololens-hologram-package/ # Hermes skill: build + send hologram ZIPs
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

The app and Store artwork is derived from the Hermes Agent logo by NousResearch.
Its MIT license and attribution are included in `Assets/HermesAgentLogo-LICENSE.txt`
and packaged with the app.

## Prerequisites

| Requirement | Version / Notes |
|-------------|-----------------|
| Windows | 10 or 11 (64-bit) |
| Visual Studio 2022 | Community (free) or higher — **UWP workload** required |
| Windows 10 SDK | **10.0.19041.0** (included in UWP workload) |
| HoloLens 1 | Developer Mode enabled |
| Cable | Micro-USB to USB-A |
| Telegram API registration | Required for the TDLib client; obtain an application-specific API ID and hash at [my.telegram.org](https://my.telegram.org) |
| Hermes relay | Required only by the optional legacy build, together with a compatible external agent; not used by the TDLib client |
| Telegram bot | An existing Hermes bot conversation is needed for the TDLib client; never enter a bot token on the headset |

---

## Build

Use MSBuild from Visual Studio 2022. The cross-platform `dotnet build` CLI
cannot resolve Windows XAML targets.

First prepare the pinned native TDLib dependency as described in
[AGENT_INTERFACE_PLAN.md](./AGENT_INTERFACE_PLAN.md). Its default output
location is `.tdlib-build\lib\x86`.
Override `TdLibDirectory` if building TDLib elsewhere.

```powershell
$msbuild = "C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe"
```

### Debug build — compile check only

```powershell
& $msbuild HololensHermes.csproj `
    /restore `
    /p:Configuration=Debug `
    /p:Platform=x86 `
    /p:AppxPackageSigningEnabled=false `
    /p:GenerateAppxPackageOnBuild=false `
    /v:minimal
```

To build the legacy relay client instead, pass `/p:EnableTdLib=false`.
Keep separate intermediate/output directories when switching variants.

### Release build — package

Release builds with .NET Native. Successful compilation does not establish
HoloLens compatibility, Store readiness, or Telegram terms compliance.

```powershell
& $msbuild HololensHermes.csproj `
    /restore `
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

Check `AppPackages` for the generated package and dependencies; packaging
formats and output paths vary with the installed Windows SDK.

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

# Inspect AppPackages for the signed package and its generated dependencies.
# Supply their actual paths to WinAppDeployCmd or use Device Portal.
```

First-time pairing may require a six-digit PIN. Deployment of the TDLib
package has not yet been verified on a HoloLens.

The legacy `deploy.ps1` targets older package dependency versions and may
uninstall the existing app. It has not been validated for the TDLib build.

---

## CI / CD

Three GitHub Actions workflows run on `windows-2022` runners.

| Workflow | Trigger | Produces |
|----------|---------|----------|
| `dotnet.yml` | Push / PR to `main` | Compile check (Debug + Release) |
| `dotnet-desktop.yml` | Push to `main` | Signed `.appxupload` artifact |
| `store-submission.yml` | Manual dispatch | `.appxupload` + WACK + optional Store publish |

### `dotnet.yml` — compile check

Builds Debug and Release with signing disabled. Catches build regressions.

### `dotnet-desktop.yml` — signed artifact

Generates a fresh self-signed cert per run, builds a full signed Release
`.appxupload` via the `Publish` target with `UapAppxPackageBuildMode=StoreUpload`,
produces a downloadable artifact, then removes the cert.

### `store-submission.yml` — Store pipeline

Manually dispatched. Same build as above plus:

1. Windows App Certification Kit (WACK) validation
2. Submission to Partner Center via `microsoft-store-apppublisher` action
   (requires `AZURE_AD_TENANT_ID`, `AZURE_AD_CLIENT_ID`,
   `AZURE_AD_CLIENT_SECRET`, `SELLER_ID` secrets configured in repo)

---

## Privacy Policy

The experimental client sends selected messages and media through Telegram
and stores a TDLib session and cached data locally. The TDLib database key is
kept in Windows PasswordVault. See the [privacy policy](./privacy/index.html)
and [agent interface plan](./AGENT_INTERFACE_PLAN.md) for details and
remaining privacy and distribution work.

Published policy: https://turbolego.github.io/HololensHermes/privacy/
