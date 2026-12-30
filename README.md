# HololensHermes

[![build](https://github.com/turbolego/HololensHermes/actions/workflows/dotnet.yml/badge.svg)](https://github.com/turbolego/HololensHermes/actions/workflows/dotnet.yml)
[![tests](https://github.com/turbolego/HololensHermes/actions/workflows/tests.yml/badge.svg)](https://github.com/turbolego/HololensHermes/actions/workflows/tests.yml)

<a href="https://get.microsoft.com/installer/download/9nr3z5g9gbj7?referrer=appbadge" target="_self">
  <img src="https://get.microsoft.com/images/en-us%20dark.svg" width="200"/>
</a>

**[HoloLens Hermès](https://apps.microsoft.com/detail/9nr3z5g9gbj7?hl=en-GB&gl=NO)** — a **Microsoft HoloLens 1** prototype for spatial guidance and a future Hermes agent interface.

The app is a Direct3D 11 holographic client (SharpDX, forked from the
HololensSatelliteViewer pipeline) with platform-neutral venue-selection,
calibration, and accessible-guidance logic. For conversation it runs a
**direct Telegram user client over TDLib**: the user signs in to their own
account (application **API ID/hash** from [my.telegram.org](https://my.telegram.org))
and talks to their existing Hermes bot through Telegram — no Hermes gateway or
relay required in the normal path.

Conversation is **phone-number + login code** primary, with an **optional QR**
code for the case where the HoloLens screen is mirrored on a computer (the
phone camera cannot be inside the headset). An **experimental** TDLib client
implements chat selection, text, photos, voice notes, and speech presentation.
Incoming `.zip` hologram packages are validated and their uncompressed GLB 2.0
triangle meshes can be rendered as world-locked Direct3D models. The default
app uses TDLib directly; the earlier relay prototype remains only as an
explicit legacy build. See [AGENT_INTERFACE_PLAN.md](./AGENT_INTERFACE_PLAN.md)
for limitations and [logging_debugging.md](./logging_debugging.md) for the
diagnostic-logging design.

---

## Contents

- [Current Status](#current-status)
- [Architecture](#architecture)
- [Telegram Login and Controls](#telegram-login-and-controls)
- [Room map](#room-map)
- [Diagnostic Logs](#diagnostic-logs)
- [Telegram Hologram Packages](#telegram-hologram-packages)
- [Project Structure](#project-structure)
- [Prerequisites](#prerequisites)
- [Build](#build)
- [Deploy to HoloLens](#deploy-to-holoLens)
- [CI / CD](#ci--cd)
- [Legacy Relay Prototype](#legacy-relay-prototype)
- [Privacy Policy](#privacy-policy)
- [Documentation](#documentation)

---

## Current Status

The app is an **incomplete prototype**, not yet a usable Hermes chat client.

| Area | Status |
|------|--------|
| HoloLens 1 Direct3D rendering, spatial mapping, floor-plan, and target-marker components | Implemented (renderer/scaffold) |
| Venue resolution, multi-point calibration, route validation, accessible guidance | Platform-neutral logic (not all wired into the running app) |
| Direct Telegram client (TDLib, API ID/hash, phone+code, optional QR) | Implemented; **not** yet verified with a real account or on HoloLens |
| Chat selection, text, photos, voice notes, speech | Experimental; hardware- and account-pending |
| Incoming hologram ZIP → GLB 2.0 triangle mesh rendering | Implemented slice (not a full glTF renderer or spatial-placement workflow) |
| Spatial room-map capture → validated package → Telegram document | Implemented in code and CI (319 tests, Debug/Release builds); on-device headset verification pending |
| Legacy relay client | Explicit legacy build only; not production-ready |
| Cross-platform navigation/conversation tests (fake adapters) | Passing on Linux/net8 |

The app does not yet load a floor plan or route by default. The single-device
relay prototype requires a compatible external agent; without one its turn and
image endpoints return HTTP 503. Builds succeed (Debug and .NET Native Release
x86), but success does not establish HoloLens compatibility, Store readiness,
or Telegram terms compliance.

---

## Architecture

```mermaid
flowchart LR
  user["Telegram user<br/>(existing account)"]
  tg["Telegram"]
  tdlib["TdLibClient<br/>+ TelegramAuthorization"]
  app["HololensHermes<br/>UWP app"]
  d3d["Direct3D 11 / SharpDX<br/>holographic renderer"]
  panel["Conversation panel<br/>+ input (keyboard / gaze / air tap)"]
  pkg["Hologram package<br/>ZIP → GLB 2.0"]
  hermes["Hermes (external)<br/>sends MEDIA: ZIP"]
  relay["Legacy relay<br/>(optional, non-production)"]
  agent["External agent<br/>(relay only)"]

  user -->|"phone+code, or optional QR"| tg
  tg <-->|"TDLib over HTTPS/TLS"| tdlib
  tdlib --> app
  app --> d3d
  app --> panel
  hermes -->|"document (ZIP)"| tg
  tg -->|"incoming .zip"| pkg
  pkg --> app
  app -->|"render mesh"| d3d
  app -.->|"legacy turns / images"| relay
  relay -->|"turn/image contract"| agent
```

Login flow — **phone + code is primary**; QR is optional and only used when
the screen is mirrored so a phone can scan it:

```mermaid
flowchart TD
  start["App launch<br/>(no saved session)"] --> creds["Enter API ID + API hash<br/>(masked; kept in Windows PasswordVault)"]
  creds --> phone["Enter phone number<br/>(international format)"]
  phone -->|"SubmitPhoneNumber"| code["Telegram sends the login code<br/>to the Telegram app"]
  code -->|"CheckAuthenticationCode"| twostep{"Two-step<br/>password enabled?"}
  twostep -->|"yes"| pw["Enter two-step password"]
  twostep -->|"no"| chats["Select chat:<br/>listed number or bot @username"]
  pw --> chats
  chats --> ready["Authorized → chat list / loading"]
  phone -.->|"optional: type q"| qr["Show QR code<br/>(screen mirrored on a computer)"]
  qr --> scan["Scan with the phone camera<br/>(not from inside the headset)"]
  scan --> ready
  ready --> signout["Sign out (F1 twice)<br/>removes credentials + TDLib session"]
```

Hologram package flow:

```mermaid
flowchart LR
  hermes["Hermes agent"] -->|"MEDIA: path / ZIP document"| tg["Telegram"]
  tg -->|"incoming document from the bot"| app["TdLibClient + HologramPackageReader"]
  app -->|"sender gate + manifest + SHA-256 + limits"| ok{"Valid?"}
  ok -->|"no"| reject["Reject / log warning"]
  ok -->|"yes"| glb["Parse uncompressed GLB 2.0<br/>triangle geometry"]
  glb --> render["HologramModelRenderer<br/>(~1.35 m in front)"]
  render --> fs["F7 removes the latest model"]
```

CI/CD pipeline:

```mermaid
flowchart LR
  push["Push / PR to main"] --> dotnet["dotnet.yml<br/>compile Debug + Release (windows)"]
  push --> tests["tests.yml<br/>net8 tests (ubuntu)"]
  push --> desktop["dotnet-desktop.yml<br/>signed .appxupload (windows)"]
  manual["Manual dispatch"] --> store["store-submission.yml<br/>WACK + Partner Center submit"]
```

All rendering is custom Direct3D 11 with SharpDX — there is no external render
engine.

---

## Telegram Login and Controls

Build TDLib as described in [Build](#build) (or see
[AGENT_INTERFACE_PLAN.md](./AGENT_INTERFACE_PLAN.md)). The native HoloLens
keyboard should appear when a text-entry field is focused; a Bluetooth
keyboard remains a useful fallback.

**Credentials.** On first use, enter your Telegram **API ID and API hash**
(application credentials from my.telegram.org). The hash and any two-step
password are masked. The API ID/hash are kept in the Windows **PasswordVault**
for later launches. Use **Settings** to replace them or log out; logging out
removes the saved app credentials and the local TDLib session.

**Sign-in (primary).** Enter your phone number, then the login code Telegram
sends to your Telegram app, and your two-step password if enabled, then select
a listed chat number or enter the existing bot's `@username`.

**Optional QR (screen mirroring).** On the phone prompt you can instead type
`q` to show a Telegram QR code. Scan it with your phone after mirroring the
HoloLens screen on a computer (Windows Device Portal live preview); the QR link
refreshes until scanned. QR is optional — phone + code is the normal path, and
the phone camera cannot be used from inside the headset.

Select the intended chat carefully: this signs in to your actual Telegram
account.

**Keyboard / input.** **Enter** composes and sends; **F3** photo; **F4** start a
voice note; **F5** chats; **F2** the latest photo; **F1** twice signs
out. **Escape** cancels capture/composition and stops speech (submitted messages
cannot be reliably cancelled). Left/right arrows page the panel. Photo, Voice,
Chats, Image/Text, Next, Settings, Stop, and Auto are also reachable by gaze and
air tap. Incoming text is spoken automatically.

**Voice notes.** F4 starts recording. The footer **Stop** button (or **F9**) sends
the audio recorded so far, so short answers do not have to fill the 30-second
maximum; **Escape** discards the take. Recording stops by itself at 30 seconds.
The footer **Auto** checkbox (or **F8**) toggles continuous voice mode, which
persists across sessions. When enabled, after a Hermes reply has finished
playing (text-to-speech or an incoming voice note) and the agent is idle, the
app starts recording automatically. It stops and sends the take after five
seconds of silence, or at 30 seconds if speech continues; a take with no speech
is discarded and the app waits for the next reply. Continuous mode applies to
the selected Telegram bot chat.

### Room map

**Room map.** Gaze/air-tap the footer **Update room map** while the selected Telegram chat is the bot chat. The app captures the current spatial mesh (20 m box, up to 256 surfaces), transforms it into a stationary frame, decimates it to the hologram-package limits, and sends a `manifest.json` + `model.glb` ZIP plus a text notice (asset ID, triangle count, real-world bounds, recommended scale) to the chat. The manifest marks the coordinate frame as stationary and the source as HoloLens spatial mapping; rooms larger than 10 m are exported with a recommended scale so the receiver can scale them without mistaking the model for a smaller room. Limits: 20 m capture box, 10 m package cap, 256 surfaces; a room outside those limits returns an explicit error or a partial map. The capture path is built and unit-tested on Linux, and the UWP Debug/Release builds pass in CI, but the end-to-end headset send is not verified here: deploy the latest build, sign in, select the bot chat, tap **Update room map**, look around, keep still, and confirm the ZIP and notice arrive in Telegram.

**Native input fields.** The app now starts with `Application.Start` and a
real XAML view before creating its separate SharpDX holographic view. This
follows Microsoft's [XAML/holographic view-switching workflow](https://learn.microsoft.com/en-us/windows/mixed-reality/develop/native/using-xaml-with-holographic-directx-apps)
for HoloLens 1. Text-entry modes switch to a visible, scrollable input page:

- API ID, phone number, chat selection and messages use labelled `TextBox`
  controls. Air-tap the field to open the native HoloLens keyboard.
- API hash, login code and two-step password use masked `PasswordBox` controls.
- Settings has **Change Telegram API ID and hash** and **Log out** buttons;
  no typing "1" or "2" is required. Destructive changes require confirmation.
- **Continue** submits the field; **Send message** explicitly sends a message.
  **Back to hologram** returns without submitting; Enter/Escape are supported
  for physical keyboards. Closing the system keyboard alone does not submit.

The XAML and SharpDX views each own their UI objects. Form completion is
dispatched to the conversation controller's thread as a complete text value,
not replayed keystrokes; stale/double submissions are rejected. Telegram
updates keep running while the form is visible, without rendering holographic
frames. After submission the next field opens, or the app switches back to
the holographic view. Air-tap the scene body to reopen the current form.

This replaces both the unsuccessful CoreText-only `pane=requested` approach
and the unsupported hidden XAML popup inside a non-XAML CoreWindow. No
application-managed CoreText context, dummy caret bounds, or hidden input
controls are used. The former CoreText `LayoutBoundsVisualPixels` startup
crash path is removed with that bridge.

The signed x86 package has been launched on emulator OS 17763.134 and the
visible phone-number form observed. Emulator keyboard/typing interaction
could not be verified with the available desktop automation.
On 2026-12-16, the user confirmed that the v1.0.45.0 native-input rewrite
works on their HoloLens.

Test on HoloLens 1 without a Bluetooth keyboard: air-tap each visible field,
type and delete characters, submit, go back, reopen settings, and confirm
the holographic scene returns. Emulator/PC hardware-keyboard presence can
suppress the soft keyboard. Build/unit-test success does not establish actual
keyboard visibility on the headset. Retrieve `NativeInput` and `InputPanel`
logs via Device Portal → LocalCache → Logs.

Messages wrap to their measured height; only the newest rows that fit are
drawn, and photo thumbnails preserve their aspect ratio inside a reserved image
area so text and images do not overlap. Keep login codes private; do not enter
credentials into the relay build.

---

## Diagnostic Logs

Logging is initialized as early as possible in `AppView.Initialize()` (before
the Direct3D device and main app object are created) and writes UTF-8 lines to
the app's private `LocalCacheFolder/Logs` as `HololensHermes-yyyy-MM-dd.log`.
Each line is timestamped (UTC, ms), leveled (`INFO`/`WARN`/`ERROR`/`CRITICAL`),
tagged with a per-session ID and a category (`Lifecycle`, `TDLib`,
`TelegramAuth`, `TelegramUI`, `Startup`, `UnhandledException`), and includes
full exception details. Logs rotate daily, cap a file at ~5 MB (older files are
archived as `.previous.log`), and retain ~7 days. The same lines go to the Debug
output. Every line carries a session ID, so multiple runs on the same day can be
told apart. Logging is best-effort: a logging failure never crashes the app and
falls back to Debug output.

See [logging_debugging.md](./logging_debugging.md) for the design and the staged
plan (persistent logging is implemented; enriched telemetry and in-app export
are follow-ups).

**Retrieval (HoloLens 1, via Windows Device Portal):** connect to the headset's
Device Portal, open **File Explorer**, navigate to the app's local storage →
**LocalCache** → **Logs**, and download the relevant `.log` file. You can also
enable **App Crash Dumps** in Device Portal and download dumps for crashes that
don't produce a managed exception.

**Redaction by policy:** never log the API hash, login codes, two-step password,
QR links/tokens, phone numbers, database keys, session credentials, or
message/media contents — log event types, result codes, and exceptions instead.

---

## Telegram Hologram Packages

The TDLib client downloads incoming `.zip` documents only from the bot user
associated with the selected private chat; messages from other senders and
outgoing documents are not imported. This sender check authenticates the
Telegram origin separately from the package checksum. A package must contain
`manifest.json` and `model.glb`; an optional `preview.png` is ignored. The
manifest requires `schemaVersion: 1`, `assetId`, `name`, `format: "glb"`,
`units: "meters"`, and the SHA-256 of the exact `model.glb` bytes.
`recommendedScale` defaults to `1`, and `placement` may be `front` or `surface`.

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

Send the ZIP as a Telegram document (Hermes can use its `MEDIA:` directive with
the ZIP path). The archive is limited to 10 MiB, the GLB to 8 MiB, and the
renderer to 60,000 vertices, 180,000 triangle indices, and 10 m maximum scaled
dimensions. The importer supports embedded, uncompressed GLB 2.0 triangle
geometry with float positions and optional normals. Draco and Meshopt
compression, node transforms, and texture rendering are not supported; base
material colors are used.

Models are placed approximately 1.35 m in front of the current head pose.
**F7** removes the latest model. The manifest's `surface` preference is
acknowledged but currently falls back to front placement. Surface detection,
move/rotate gestures, persistent anchors, and model caching are not yet
implemented. See [PLAN3_REMAINING.md](./PLAN3_REMAINING.md) for the remaining
generation, placement, persistence, scene-control, and device-validation work.
No Meshy/Hermes MCP server is required by the headset receiver; generation and
delivery remain external Hermes-side work.

#### Generate a test cube

On a machine with the .NET 8 SDK and this repository:

```powershell
dotnet run --project Tools\HologramPackageTool\HologramPackageTool.csproj -- cube C:\temp\hermes-cube.zip
```

The destination directory must exist and the output file must not already
exist. The tool validates the ZIP using the same package reader as the app.
Make the file available to the Hermes host and ask Hermes to send it as a
Telegram document, e.g. `MEDIA:C:\temp\hermes-cube.zip` when that path is
accessible to Hermes. Adjust the path for the host OS and Docker volume, if
applicable. This does not send the file or configure Hermes; end-to-end Telegram
delivery and headset rendering remain unverified.

#### Hologram package skill

`skills/hololens-hologram-package/` holds a Hermes skill for building and
sending packages: the complete reader rule table
(`references/glb-constraints.md`), a Python generator/validator that needs no
.NET SDK (`scripts/hologram_pkg.py`), and a delivery checklist (trusted-bot
sender gate, limits, renderer behavior).

---

## Project Structure

```
HololensHermes/
├── .github/workflows/
│   ├── dotnet.yml              # CI compile check (Debug + Release, windows)
│   ├── tests.yml               # net8 cross-platform tests (ubuntu)
│   ├── dotnet-desktop.yml      # Signed .appxupload artifact on push
│   └── store-submission.yml    # Full Store pipeline: build, WACK, package, submit
├── AppView.cs / AppViewSource.cs / Program.cs   # UWP entry + IFrameworkView/lifecycle
├── BasicHologramMain.cs        # HolographicTemplateAppMain (frame loop)
├── HololensHermes.csproj       # Classic UWP project (UAP, WinSDK 10.0.19041, x86/x64)
├── HololensHermes_TemporaryKey.pfx  # Dev signing cert
├── Package.appxmanifest        # Identity, capabilities, logos
├── Directory.Build.targets / ms.fxcompile.targets / FxCompile.cs
├── deploy.ps1                  # One-shot deploy to HoloLens over USB
├── Assets/                     # Hermes Agent branding and UWP logos/splash
├── Common/
│   └── DeviceResources.cs      # Direct3D device management
├── Content/
│   ├── FloorPlanRenderer.cs    # 2D floor-plan quad, world-locked, compass-rotated
│   ├── SpatialMappingRenderer.cs  # Optional mesh visualization
│   ├── AnchorRenderer.cs       # Pulsing target marker + arrow at a POI anchor
│   ├── HologramModelRenderer.cs # Direct3D renderer for imported GLB meshes
│   ├── SpatialInputHandler.cs  # Gesture/click input
│   ├── ConversationPanelRenderer.cs # World-locked text panel
│   └── Shaders/                # D3D11 shaders
├── Models/
│   └── FloorPlan.cs            # Floor plan metadata (image URI, size in meters, north rotation)
├── Services/
│   ├── AppLogger.cs / LogFormatter.cs      # Persistent diagnostic logging (+ formatter)
│   ├── TdLibClient.cs          # Direct TDLib client (loop, requests, updates)
│   ├── TelegramAuthorization.cs    # Auth state machine (phone/code/optional QR)
│   ├── TelegramConversationController.cs # Conversation UI and actions
│   ├── TelegramChatsLoader.cs / TelegramPhoneInput.cs / TelegramSendTracker.cs
│   ├── TelegramApiCredentialsStore.cs / TelegramDatabaseKeyStore.cs / TelegramApiCredentials.cs
│   ├── TelegramQrCode.cs / TelegramQrMatrix.cs / TelegramVoiceEncoder.cs
│   ├── VoiceRecorder.cs / VoiceActivityDetector.cs / ContinuousVoiceSettings.cs
│   ├── HologramPackageReader.cs # Bounded ZIP, manifest, checksum, and GLB validation
│   ├── RoomMapCaptureService.cs  # Spatial-surface capture → validated package (UWP)
│   ├── RoomMapExporter.cs        # Room geometry → manifest/GLB ZIP package
│   ├── RoomMeshAccumulator.cs    # Transforms/accumulates spatial surfaces
│   ├── RoomMeshDecimator.cs      # Decimates to the package limits
│   ├── SpatialMeshBufferReader.cs# Reads packed SpatialSurfaceMeshBuffer data
│   ├── SpatialMeshBufferDecoder.cs# UWP-free packed format logic, unit-tested
│   ├── HologramSenderPolicy.cs  # Trusted-bot sender gate
│   ├── HermesApiService.cs     # Prototype HTTPS client to Hermes backend
│   ├── GuidanceFeedbackService.cs
│   ├── ConversationSession.cs / ConversationController.cs
│   ├── ConversationGestureLayout.cs / ConversationMessageFlowLayout.cs / HoloTextEntryPanel.cs / TextEntryDelta.cs
│   ├── MediaCaptureService.cs  # Photo and voice capture adapter
│   ├── FloorPlanService.cs     # Floor-plan bitmap loading + affine transform solver
│   ├── CalibrationService.cs   # Multi-point calibration
│   ├── SpatialMappingService.cs / AnchorStoreService.cs / CompassService.cs / LocationService.cs / LocalizationService.cs
│   └── TelegramService.cs      # Optional legacy relay client
├── Tools/
│   ├── HologramPackageTool/    # net8 CLI: generate/validate hologram ZIPs
│   └── HermesGatewayProbe/     # net8 probe tool
├── Relay/                      # Non-production Telegram pairing relay prototype
│   └── Relay.http              # Authenticated endpoint examples
├── skills/hololens-hologram-package/ # Hermes skill: build + send hologram ZIPs
├── tests/HololensHermes.Tests/ # net8 tests (incl. LogFormatterTests)
├── privacy/
│   └── index.html              # Privacy policy (served via GitHub Pages)
├── logging_debugging.md        # Logging design + staged plan
├── AGENT_INTERFACE_PLAN.md     # Remaining work and end-to-end acceptance criteria
├── PLAN.md / PLAN2.md / PLAN3.md / PLAN3_FEEDBACK.md / PLAN3_REMAINING.md
├── validation-notes.md / satellite_position_bug.md / TelegramClient.md
└── LICENSE.txt
```

The app and Store artwork is derived from the Hermes Agent logo by NousResearch.
Its MIT license and attribution are in `Assets/HermesAgentLogo-LICENSE.txt` and
packaged with the app.

> The UWP app is a classic UWP project (Windows 10 SDK 10.0.19041, min
> 10.0.17763, x86/x64, .NET Native for Release). The tests, `Tools/*`, and
> `Relay/` are modern .NET 8 projects.

---

## Prerequisites

| Requirement | Version / Notes |
|-------------|-----------------|
| Windows | 10 or 11 (64-bit) |
| Visual Studio 2022 | Community (free) or higher — **UWP workload** required |
| Windows 10 SDK | **10.0.19041.0** (included in UWP workload); min platform 10.0.17763.0 |
| HoloLens 1 | Developer Mode enabled |
| Cable | Micro-USB to USB-A |
| Telegram API registration | Required for the TDLib client; obtain an application-specific API ID and hash at [my.telegram.org](https://my.telegram.org) |
| .NET 8 SDK | For `Tools/*`, `Relay/`, and `tests/` (not the UWP app) |
| Telegram bot | An existing Hermes bot conversation is needed for the TDLib client; never enter a bot token on the headset |
| Hermes relay | Required only by the optional legacy build, together with a compatible external agent; not used by the TDLib client |

---

## Build

Use MSBuild from Visual Studio 2022. The cross-platform `dotnet build` CLI
cannot resolve Windows XAML targets for the UWP app (the net8 tools/tests/relay
build with `dotnet` normally).

First prepare the pinned native TDLib dependency as described in
[AGENT_INTERFACE_PLAN.md](./AGENT_INTERFACE_PLAN.md). Its default output
location is `.tdlib-build\lib\x86`. Override `TdLibDirectory` if building TDLib
elsewhere. Set `/p:EnableTdLib=false` to build the legacy relay client instead.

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

Keep separate intermediate/output directories when switching variants.

### Release build — package (.NET Native)

Release uses .NET Native. Successful compilation does not establish HoloLens
compatibility, Store readiness, or Telegram terms compliance.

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
formats and output paths vary with the installed Windows SDK. The CI package
workflows place the public signing `.cer` next to the `.msix` so the artifact
is sideload-ready. For a local build, export the certificate's public half and
copy it next to the package:

```powershell
Export-Certificate -Cert (Get-PfxCertificate .\HololensHermes_TemporaryKey.pfx) `
    -FilePath HololensHermes_TemporaryKey.cer -Type CERT
Copy-Item HololensHermes_TemporaryKey.cer "AppPackages\...\"
```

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
    -Recurse -Filter "WinAppDeployCmd.exe"
    | Where-Object { $_.Directory.Name -eq 'x64' }
    Sort-Object {
        $version = $null
        if ([version]::TryParse($_.Directory.Parent.Name, [ref]$version)) { $version }
        else { [version]'0.0' }
    } | Select-Object -Last 1).FullName

# Inspect AppPackages for the signed package and its generated dependencies.
# Supply their actual paths to WinAppDeployCmd or use Device Portal.
```

First-time pairing may require a six-digit PIN. Deployment of the TDLib package
has not yet been verified on a HoloLens. The legacy `deploy.ps1` targets older
package dependency versions and may uninstall the existing app; it has not been
validated for the TDLib build.

### 4. Sideload a CI build (Store not required)

The `UWP Package` and `Store Submission` artifacts include the temporary public
signing certificate next to the package. Keep the `.msix` and
`HololensHermes_TemporaryKey.cer` in the same folder, then run the included
installer:

```powershell
# In the extracted artifact folder
powershell -ExecutionPolicy Bypass -File .\Add-AppDevPackage.ps1
```

The script installs the certificate and the package; accept the certificate
warning when prompted. Alternatively, import the `.cer` into
**Trusted Root Certification Authorities** and **Trusted Publishers**, then:

```powershell
Add-AppxPackage -Path .\HololensHermes_<version>_x86.msix
```

The `.appxupload`/`.appx` files are for Store/other tooling; the `.msix` is the
sideload package. The certificate is temporary and unique to each CI build, so
use the `.cer` from the same artifact as the `.msix`.

---

## CI / CD

Four GitHub Actions workflows run on `windows-2022` runners (the tests workflow
runs on `ubuntu-latest`).

| Workflow | Trigger | Runner | Produces |
|----------|---------|--------|----------|
| `dotnet.yml` | Push / PR to `main` | windows-2022 | Compile check (Debug + Release) |
| `tests.yml` | Push / PR to `main` | ubuntu-latest | net8 test run (`dotnet test tests/HololensHermes.Tests`) |
| `dotnet-desktop.yml` | Push to `main` | windows-2022 | Signed Release `.msix`/`.appxupload` + sideload `.cer` artifact |
| `store-submission.yml` | Manual dispatch | windows-2022 | `.appxupload`/`.msix` + sideload `.cer`, WACK, optional Store publish |

- **`dotnet.yml`** — builds Debug and Release with signing disabled; catches build regressions.
- **`tests.yml`** — runs the net8 cross-platform tests (navigation, relay, log formatting) on Linux.
- **`dotnet-desktop.yml`** — generates a fresh self-signed cert per run, builds a full signed Release package via the `Publish` target with `UapAppxPackageBuildMode=StoreUpload`, uploads the package plus its public `.cer` as one sideload-ready artifact, then removes only the private-key `.pfx`.
- **`store-submission.yml`** — manually dispatched; the same build plus WACK validation and submission to Partner Center via `microsoft-store-apppublisher` (requires `AZURE_AD_TENANT_ID`, `AZURE_AD_CLIENT_ID`, `AZURE_AD_CLIENT_SECRET`, `SELLER_ID` secrets). Its `package-only`/`release-only` runs include the `.cer` in the artifact/release so the package can be sideloaded.

---

## Legacy Relay Prototype

The .NET 8 relay is **not production-ready**. It supports one-device Telegram
pairing and forwards bounded turns and reply-image requests to a separately
configured agent implementing the provisional contract. It does not itself
provide an agent, speech-to-text, or Telegram conversation forwarding. Without
an agent, turn and image endpoints return HTTP 503. Use a dedicated test bot,
not a production bot or another active poller.

Settings (via the host's secret/config mechanism): `Relay__DeviceToken` (32–256
char bearer token shared with the headset), `Relay__BotUsername` (test bot, no
`@`), `Relay__BotToken` (test bot token, relay-only),
`Relay__EnablePolling` (`true` to poll; when false pairing returns 503),
`Relay__AgentBaseAddress` (HTTPS base of a trusted agent implementing the
turn/image contract in [AGENT_INTERFACE_PLAN.md](./AGENT_INTERFACE_PLAN.md)),
and `Relay__AgentToken` (agent bearer, relay-only). Configure both agent
settings together; leave both unset to disable turns.

Configure Kestrel with an HTTPS endpoint and a certificate trusted by the
headset. The relay rejects HTTP and does not trust forwarded-protocol headers, so
TLS must terminate at Kestrel. Start with `dotnet run --project
Relay\HololensHermes.Relay.csproj`. Authenticated endpoint examples are in
[Relay.http](./Relay/Relay.http); `/openapi/v1.json` also requires the bearer
token.

Pairing codes are single-use, expire after five minutes, and remain in memory
only as hashes. Pairing and update offsets are lost on restart. The relay stops
advancing Telegram updates on a non-pairing message instead of discarding it;
messages may still expire on Telegram. It forwards the paired chat ID, submitted
text/media, and turn metadata to the agent, but not the bot token. Image
references are authorized for the current pairing for five minutes in memory and
invalidated by re-pairing. Telegram HTTP tracing or external monitoring must not
log bot-token URLs. Before production: durable state, per-device authentication,
Telegram message routing, a compatible Hermes/STT agent, and security review.

With the pairing relay, **F5** requests a one-time Telegram pairing link; open
it in Telegram and start the bot, then press **F6** to check status. Keep the
link private (anyone with it may claim the pairing). It is kept only in memory.

---

## Privacy Policy

The experimental client sends selected messages and media through Telegram and
stores a TDLib session and cached data locally. The TDLib database key is kept
in Windows PasswordVault. See the [privacy policy](./privacy/index.html) and
[agent interface plan](./AGENT_INTERFACE_PLAN.md) for details and remaining
privacy and distribution work.

Published policy: https://turbolego.github.io/HololensHermes/privacy

---

## Documentation

- [logging_debugging.md](./logging_debugging.md) — diagnostic-logging design and staged plan.
- [AGENT_INTERFACE_PLAN.md](./AGENT_INTERFACE_PLAN.md) — remaining work and end-to-end acceptance criteria.
- [TelegramClient.md](./TelegramClient.md) — building the Telegram/TDLib client in C#.
- [PLAN3_REMAINING.md](./PLAN3_REMAINING.md) — hologram generation/placement/persistence remaining work.
- [validation-notes.md](./validation-notes.md) and [satellite_position_bug.md](./satellite_position_bug.md) — validation notes and a known bug.
