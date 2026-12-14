# HoloLens Hermes agent interface: remaining work

## Current direction: direct Telegram client

The planned runtime is a TDLib-based Telegram user client on HoloLens 1. The
user signs in to Telegram, selects the existing Hermes bot conversation, and
sends and receives messages through Telegram. The Hermes gateway, relay,
identity-to-Hermes-session resolver, and Telegram OIDC are not required for
this path. The probe and relay documented below are historical development
tools, not dependencies of the direct client, which is now the default build.
The provisional relay remains available as an explicit legacy build.

TDLib's [UWP example](https://github.com/tdlib/td/tree/fb93d53452290a7d3baa471e0e527e2a81e3411d/example/uwp)
includes an x86 build path. Building the native SDK and running it on HoloLens 1
are separate requirements. Revision `fb93d53452290a7d3baa471e0e527e2a81e3411d`
built as an x86 UWP WinRT component with Visual Studio 2022 and Windows SDK
10.0.26100.0. Debug and Release x86 builds complete with UWP 6.2.14 and
.NET Native 2.2, but account login and HoloLens compatibility have not been
verified.
Telegram requires an application-specific API ID and hash from
[my.telegram.org](https://my.telegram.org); do not commit them, account
credentials, login codes, or authorization data.

### Reproducing the TDLib x86 package

Install Visual Studio's C++ UWP workload, CMake, and Git. From PowerShell,
create dedicated checkouts at the default ignored locations and build them:

```powershell
git clone https://github.com/tdlib/td.git .tdlib-build\td
git -C .tdlib-build\td checkout --detach fb93d53452290a7d3baa471e0e527e2a81e3411d
git clone https://github.com/microsoft/vcpkg.git .tdlib-build\vcpkg
git -C .tdlib-build\vcpkg checkout --detach c3867e714dd3a51c272826eea77267876517ed99
.\scripts\prepare-tdlib.ps1
```

The script checks both revisions, builds the x86 WinRT DLL, metadata,
OpenSSL, and zlib, and copies them to `.tdlib-build\lib\x86`. For checkouts
elsewhere, pass `-TdRoot` and `-VcpkgRoot` to the script. Generated binaries
are not checked in.
Actual deployment and compatibility with the headset remain unverified.

TDLib drives a phone-number login: the client supplies the phone number, then
the login code (and optionally a two-step verification password) that Telegram
sends to the user's Telegram app. The client handles these states and keeps
the encrypted database key and Telegram app API ID/hash in Windows
PasswordVault. The Settings flow can replace the saved API ID/hash or
log out and remove the saved credentials. Code resend/retry, account session
persistence, error recovery, and logout still require device validation.

Restrict conversation access and presentation to the chat the user selects.
The client encodes 48 kHz mono PCM as an Ogg/Opus voice note; the
legacy relay capture uses M4A. Verify microphone format support on the headset
and confirm that the existing Hermes bot handles Telegram voice notes.

Before distribution, review [Telegram's API terms](https://core.telegram.org/api/terms)
and [content licensing terms](https://telegram.org/tos/content-licensing),
including their client functionality, disclosure, and AI-data-use requirements.
The latter describes narrowly scoped consent exceptions; their applicability to
the intended Hermes bot interaction needs review and must not be assumed.

## Current state

The repository is a HoloLens 1 UWP/Direct3D prototype. It has platform-neutral
venue selection, floor-plan calibration, route validation, and accessible
guidance logic, plus HoloLens rendering and speech-synthesis components.
Those pieces are not yet connected into a working Hermes agent interface:

- `HermesApiService` is not connected and no route is loaded by the app.
- The TDLib client has keyboard and gaze/air-tap controls, a holographic
  panel, media capture, speech, and selected-chat updates. These paths have
  not been verified against a real Telegram account or HoloLens hardware.
- Text entry for settings (API ID/hash, password, chat selection, compose)
  is relayed through `HoloTextEntryPanel`, which hosts a 1x1 invisible
  `TextBox` in a `Popup` to create the XAML input scope the Direct3D-only app
  otherwise lacks. The HoloLens input panel (system on-screen keyboard) is
  shown while the conversation state machine is in a text-entry mode and
  dismissed otherwise. Typed characters and Enter/Escape/F1-F7 are forwarded
  to the existing `HandleConversationKey` / `HandleConversationCharacter`
  pipeline; Backspace is relayed as a single code-point deletion from
  `TextChanged`. The diff logic lives in `TextEntryDelta` (UWP-free, covered
  by `TextEntryDeltaTests`). The prompt appends the panel state while the
  panel is open, and a watchdog retries `TryShow`/focus if the system pane
  does not report showing. On-device panel behavior is not yet verified on
  HoloLens hardware.
- Incoming ZIP hologram documents are bounded and validated before rendering.
  The receiver imports only incoming documents whose sender is the bot user
  for the selected private chat; the SHA-256 checksum is an integrity check,
  not sender authentication. This path has not been verified on HoloLens.
- The optional legacy conversation flow remains wired to the provisional relay;
  Telegram conversation updates are not routed through that relay.
- A non-production, single-device relay prototype implements Telegram pairing
  and keeps the chat ID in memory. It can forward turns and image retrieval to
  a separately configured compatible agent; without one those endpoints return 503.
  A Telegram bot cannot use its own bot identity to initiate a normal user
  conversation with another bot.
- The existing `dotnet test` project runs cross-platform navigation logic, not
  the UWP app, camera/microphone, or HoloLens rendering. It also exercises the
  provisional relay client with a fake HTTP handler and a loopback TLS fixture,
  and exercises turn coordination with fake adapters.

## Experimental shared-gateway probe

`Tools/HermesGatewayProbe` is a local operator-only proof of concept, not a
headset backend or Telegram account login. It uses `hermes gateway attach --json`
without start/recovery, redeems the one-use ticket on a loopback WebSocket, and
checks the gateway's profile and instance. It targets the canonical protocol at
Hermes revision `4b8866474cc77db7ae114af514ef0f7bf4fac236`; other or unknown
gateway revisions are refused rather than assumed compatible. A running Hermes
gateway at that revision, the `hermes` CLI, and .NET 8 are required on the same
machine and under the same OS user.

```powershell
dotnet run --project Tools\HermesGatewayProbe -- --list
dotnet run --project Tools\HermesGatewayProbe -- --session "<listed-id>" --history
dotnet run --project Tools\HermesGatewayProbe -- --session "<listed-id>" --send
dotnet run --project Tools\HermesGatewayProbe -- --session "<listed-id>" --watch
```

Use `--hermes <executable>` if the CLI is not on PATH. `--history` explicitly
prints the selected session's private transcript; `--send` reads one line from
standard input, submits it to the selected conversation, and may trigger agent
actions. The probe lists Telegram-labelled live and stored sessions, attaches
only an explicitly selected listed ID, and correlates streamed events with the
resulting admission. A timeout, disconnect, replay gap, or failed RPC after
submission may leave its outcome unknown: inspect Hermes before sending again.
There is no automatic retry, reconnect, or session creation.
`--watch` instead waits for the first completed turn on the selected session
and prints selected event types, sequence numbers, response text and status as
JSON lines. It neither submits a prompt nor proves which client initiated the
turn. It can expose private response text, and it stops on an unsuccessful or
indeterminate completion, event gap, cancellation, or the three-minute deadline.
`--watch` and `--send` cannot be combined. Successful runs explicitly detach;
on failure or cancellation the socket is closed without interrupting the turn.

**The listing does not identify a Telegram account, chat ID, or current DM.**
It can include group chats and historical sessions whose route was superseded.
An operator must independently establish the intended session; selection is not
authentication. A local gateway prompt is not proven to mirror into Telegram.
The fake loopback tests validate wire behavior only. This probe has not been
tested against a real Hermes gateway or a HoloLens, and must not be exposed as
a remote/device API or used to authorize headset users.

For the superseded gateway approach, before implementing device login or connecting the headset, verify the selected
session with a real gateway and establish a trusted Telegram identity-to-current-
session mapping and delivery semantics. Telegram OIDC, revocable per-device
credentials, shared-session relay integration, media handling, and hardware
validation remain unimplemented.

### Probe operation inventory

The probe makes these gateway calls:

| Operation | Current behavior |
| --- | --- |
| `runtime.describe` | Checks the attached instance and profile against the local bootstrap. |
| `session.list` | Lists live and paginated stored rows labelled `telegram`; it does not prove a chat or user identity. |
| `session.resume` | Attaches the selected listed session; history is returned in its snapshot only when `--history` is requested. |
| `prompt.submit` | `--send` submits one text prompt using a unique input ID, then matches events by session and admission. |
| `session.detach` | Drops the subscription after a successful operation. |

It does not call `session.history`, `session.events.since`, `session.interrupt`,
or `client.capabilities`. `--watch` consumes the selected session's events until
one terminal turn; it is not a continuous client. The probe does not recover
missed events, reconnect, handle server-to-client requests, render interactive
approvals, authenticate Telegram accounts, resolve current routes, or route
Telegram messages. Unexpected server requests and replay gaps fail rather than
being handled. A production client needs those lifecycle and authorization
capabilities before it can serve the headset.

The pinned upstream
[session listing](https://github.com/NousResearch/hermes-agent/blob/4b8866474cc77db7ae114af514ef0f7bf4fac236/gateway/session_listing.py)
does not expose a chat ID or Telegram user ID in picker rows. Its
[route recovery](https://github.com/NousResearch/hermes-agent/blob/4b8866474cc77db7ae114af514ef0f7bf4fac236/gateway/session_route_recovery.py)
can mount a superseded messaging session as detached history. Neither a
Telegram label nor the ability to resume it establishes the active private DM.

### Real-gateway verification procedure

This procedure has **not** been executed here: the Hermes CLI and a configured
test gateway are unavailable. It requires the pinned revision and an existing,
isolated test bot conversation. Run it locally as the same OS user as the
gateway; never expose or record the bootstrap ticket, transcript, credentials,
or personal chat IDs. Do not start or recover the gateway through the probe.

1. Establish the active Hermes profile, Telegram account, private chat and
   current route through an authoritative operator-controlled Hermes mechanism.
   If these cannot be independently verified, stop: do not infer them from
   titles, history previews, timestamps, or the probe's Telegram label.
2. Run `--list`, select only the independently verified session ID, and run
   `--history`. Confirm the expected test conversation locally. This displays
   the full returned history and can exceed the probe's 2 MiB frame limit.
3. Ensure the test conversation is idle. Run `--watch`, wait for its watching
   notice, then send a harmless unique marker from the test Telegram account.
   Compare the observed response and the subsequent `--history` with the
   Telegram conversation. Watch ends at the first completed session turn, which
   could be concurrent or already in flight; an event alone does not establish
   that the marker caused it. Report inconclusive if correlation is unclear.
4. Run `--send` on the same verified session and enter a different harmless
   marker. Compare the probe's response and subsequent history with Telegram.
   Record separately whether the submitted message and the assistant response
   appear in Telegram. A successful gateway admission or local response does
   not itself establish either form of Telegram delivery.
5. After detach, send another normal test message through Telegram and verify
   that the existing bot still works. Re-run `--history` to check reattachment
   and preserved context. Do not automatically resend if a submission times
   out or its outcome is uncertain.

Record pass, fail, or inconclusive for identity, history, inbound events,
outbound request visibility, outbound response visibility, reattachment and
continued bot operation. Do not record sensitive content. Repeat after supported
route changes such as `/new` only in the isolated test conversation; the current
probe has no authoritative way to verify the new route or reject old history.

## Provisional relay client contract

This proposal is **not** an agreed Hermes contract. The included relay provides
single-device pairing, Telegram pairing-update polling, and an optional bounded
agent bridge, with in-memory state. It has no device-token provisioning, STT
implementation, Telegram conversation routing, or durable credential/state
management. Do not deploy it until the relay owner agrees on those details and
secures the server.

For pairing, the client sends authenticated `POST <base>/v1/pairings` with an
empty JSON object. The response is a JSON object with `pairingId` (a GUID in
`D` format), `botUsername` (5-32 ASCII letters, digits or underscores, ending
in `bot`), `code` (32-64 ASCII letters, digits, underscores or hyphens), and
`expiresAt` (an ISO-8601 timestamp). The client requires an expiry in the
future and no more than 16 minutes away, using the device clock. It constructs
the link `https://t.me/<botUsername>?start=<code>` locally; the relay cannot
redirect the client to a different website.

The user must start the bot from that link. Authenticated
`GET <base>/v1/pairings/<pairingId>` returns the same `pairingId` and a `status`
of `pending`, `paired`, or `expired`. The relay must scope each pairing to its
authenticated device, generate codes with cryptographic randomness, limit
attempts and lifetime, revoke superseded codes, consume each code at most once,
and accept it only from a verified Telegram private-chat update. Neither codes,
tokens nor Telegram update bodies should be logged. The chat ID remains on the
relay. A link displayed in the headset is a secret: anyone who obtains it may
claim that pairing. The client does not persist pairing state.

The client sends `POST <base>/v1/turns` over HTTPS with
`Authorization: Bearer <device-token>` and `multipart/form-data`. The `metadata`
part is JSON, and `media` is present only for photo or voice:

```json
{"correlationId":"e5a89e78-f3ed-4e4b-9ba7-1bcad29bb2ec","type":"text","text":"Hello","mediaBytes":0}
```

`type` is `text`, `photo`, or `voice`. Text is nonblank and limited to 4096
UTF-16 code units. For media the JSON omits `text`, sets `mediaType` to
`image/jpeg` or `audio/mp4`, and supplies the exact `mediaBytes` length.
Photo bytes are limited to 5 MiB and voice bytes to 2 MiB. The
capture adapter creates JPEG and M4A in memory, limits photo resolution to
1280x720 and voice duration to 30 seconds, and rejects captured media beyond
these upload limits. It still needs HoloLens permission and hardware testing.
The relay client does not verify that supplied bytes match the stated type.

A successful HTTP response is a JSON object no larger than 64 KiB with the same
`correlationId`, a `status` of `success` or `error`, and respectively nonblank
`text` or an image reference, or a nonblank `errorCode`. For example:

```json
{"correlationId":"e5a89e78-f3ed-4e4b-9ba7-1bcad29bb2ec","status":"success","text":"Hello"}
```

An image reply may include `imageId` (a nonempty GUID in `D` format) and
`imageType` (`image/jpeg` or `image/png`), optionally alongside `text`. The
client retrieves it only from `GET <base>/v1/media/<imageId>` with the same
bearer token. The relay must authorize the image for that device. The client
rejects mismatched content types, invalid JPEG/PNG signatures, downloads over
5 MiB, and decoded dimensions above 2048 pixels in either direction. Display
currently ignores EXIF orientation. Both image download and holographic
rendering require device testing.

Non-2xx responses raise an exception exposing the HTTP status, not response
body content. Requests have a 30-second deadline and accept cancellation; the
client does not retry. The relay must authenticate and authorize the device,
enforce its own size limits, and validate media independently. Correlation IDs
alone do not guarantee idempotency: retry semantics and server-side
deduplication remain to be agreed. An injected HTTP client must disable redirects.
Structured navigation intents and server-side file retrieval from Telegram
are not yet implemented.

### Optional trusted agent bridge

Set both `Relay__AgentBaseAddress` and `Relay__AgentToken` to enable forwarding.
The agent must implement the same `/v1/turns` multipart and `/v1/media/<id>`
response contract described above; this is a provisional interface, not a claim
that an existing Hermes deployment implements it. The relay authenticates to the
agent with its own bearer token, supplies the paired private-chat ID in
`X-Hermes-Telegram-Chat-Id`, and never forwards the device or Telegram bot
token. The configured agent receives the text or media and must provide any
speech-to-text and conversation processing itself.

The relay validates the correlation ID, type, metadata, size, and basic
JPEG/M4A signatures before forwarding. Signatures are not full media decoding
or malware validation. Agent responses are limited to 64 KiB, text to 8192
UTF-16 code units, and reply images to 5 MiB. Image IDs returned by the agent
are authorized only for the current pairing and expire after five minutes in relay
memory; authorization is lost on re-pairing or restart. The relay validates the image content
type and signature but does not decode it. The agent calls have a 25-second
deadline and no automatic retries; HTTP or malformed-agent errors surface as
gateway errors. An agent error turn retains its explicit `error` status and
`errorCode`. A timed-out or cancelled call may already have reached the agent.

This bridge does not receive or send Telegram conversation messages and does
not download Telegram files. Its Telegram poller still stops on non-pairing
updates to avoid silently discarding them. A compatible agent and trusted HTTPS
certificate are required for an actual end-to-end conversation.

The old direct Telegram credential-storage API was removed, but existing
credentials previously stored in Windows Credential Vault are not automatically
deleted. Users of earlier prototypes must remove them separately.

The deterministic journey tests in `tests/HololensHermes.Tests` cover the
currently testable path from coarse venue selection through calibration to
world-target guidance. They are not substitutes for the media, Telegram, or
device-level tests below.

## Previous relay architecture (superseded)

Treat Telegram as the communication channel, but keep bot credentials and
Telegram polling on a trusted Hermes-side relay. The HoloLens app should
authenticate to that relay; it should not contain a production bot token.
Define the relay's request/response contract before implementing the client.
Each conversation turn should carry a correlation ID, message type, payload
metadata, and explicit success/error status. Photo and voice bytes should use
bounded uploads rather than being embedded in JSON.

On device, keep capture, networking, conversation state, presentation, and
spatial navigation behind separate adapters. A completed agent response should
be rendered as readable holographic text and spoken using the existing speech
synthesis capability. A navigation intent may additionally produce a validated
route; ordinary assistant text must not be interpreted as a spatial target.

## Previous relay work items (superseded)

### 1. Agree on the Hermes/Telegram contract

- Identify the Hermes-side agent endpoint, Telegram relay ownership, user/device
  authentication, conversation/session model, and supported response formats.
- Specify text, image, and audio upload limits, accepted audio codecs, timeouts,
  cancellation, retry/idempotency behavior, and error responses.
- Define response types for plain text, optional synthesized audio, and
  structured navigation intents. Keep Telegram bot tokens off device.
- Decide how the user pairs a HoloLens with an authorized conversation without
  asking for a Telegram account password.

**Acceptance:** a versioned contract and a non-production relay can be exercised
with deterministic fixtures; no bot token is required by the app.

### 2. Build the conversation and transport layer

- Agree on the provisional client and agent protocols with the relay owner and implement
  a compatible agent, durable state, and device-token provisioning. The client supports
  cancellation, bounded payloads, and explicit HTTP status handling.
- Add text, JPEG photo, and recorded voice request models with validation and
  conversation correlation.
- Handle inbound replies and relay errors without blocking the holographic
  render loop; prevent duplicate submission and stale replies.
- Add unit and HTTP integration tests using a local fake relay for success,
  timeout, malformed response, oversized media, and retry behavior.

**Acceptance:** each request type round-trips through the fake relay and maps
its response or failure to an explicit conversation state.

### 3. Add HoloLens input and capture

- Verify the gaze/air-tap panel actions on device and add an accessible
  keyboard-free configuration and text-entry flow, send, and retry actions.
- Verify the connected `MediaCaptureService` still-photo and bounded M4A recording
  adapter's Windows permission prompts, available camera
  resolutions, cancellation, and resource cleanup on HoloLens 1.
- Expose recording state and duration; make cancellation and permission denial
  visible.
- Keep all camera/microphone work asynchronous and outside frame rendering.

**Acceptance:** on HoloLens 1, text, one photo, and a voice clip can each be
submitted; permission denial, cancellation, and network loss do not hang or
crash the app.

### 4. Present Hermes responses

- Verify the holographic panel's wrapping, paging, contrast and placement on
  device; add a way to dismiss or repeat the latest reply.
- Verify response speech, Escape interruption, and overlapping speech on device
  without losing the visual response.
- Keep conversation text distinct from route instructions. Accept navigation
  only from a validated structured intent and require venue/calibration/tracking
  safeguards before showing movement guidance.

**Acceptance:** the same response is legible in-headset and spoken; visual output
remains available when audio is disabled or unavailable.

### 5. Expand automated and device end-to-end coverage

- Extend the current pure .NET suite with conversation-state tests and local
  relay HTTP integration tests.
- Add a repeatable UWP build/package check on a Windows runner; the current
  cross-platform tests cannot compile or launch the HoloLens app.
- Verify the SharpDX 4.2.0 references in this repository against the companion
  HoloLens app's SharpDX 3.0.2 baseline before reusing its renderer code or
  relying on the .NET Native x86 release pipeline.
- Add a hardware test checklist (or supported device automation) for launch,
  permissions, capture, upload/download, holographic text, speech, spatial
  tracking loss, and recovery.
- Verify privacy declarations, retention, credential handling, image/audio
  limits, and user-visible consent.

**Acceptance:** CI validates core logic and relay contracts; a recorded
HoloLens 1 smoke-test run verifies hardware-dependent behaviors before release.

### HoloLens 1 smoke-test checklist

Use a test relay and non-production credentials; obtain user consent before
capturing or transmitting media. Record the device OS, app build, relay build,
and results without recording tokens, photos, audio, or conversation content.

- Launch with positional tracking available and confirm the panel is legible
  in both eyes. Check tracking loss/recovery, page navigation, and device
  sleep/resume.
- Look at each enabled footer action and air tap; verify that only the selected
  action runs, disabled actions do nothing, and the Image/Text toggle and
  pagination remain usable. Verify that a tap away from the buttons does not
  start media capture.
- Configure the relay with a Bluetooth keyboard. Confirm the token is masked,
  a valid text turn displays and speaks its reply, and HTTP/authentication errors
  are visible. Restart and confirm the token is not retained.
- Deny camera and microphone permission separately; verify each error is
  visible and the app remains responsive. Grant permission and submit a photo
  and a 30-second voice clip to the test relay; verify types, sizes, and content
  on the relay without retaining the captured content.
- Cancel during capture and during upload; verify the UI recovers and warn that
  an upload may already have reached the relay. Repeat with network loss.
- Return a multi-page text reply and JPEG/PNG image; verify paging, F2
  text/image switching, aspect ratio, image limits, and speech failure fallback.
- Exercise venue selection, calibration, and tracking-loss safeguards before
  attempting any movement guidance. Do not treat assistant text as a route.

## Suggested implementation order

1. Agree on and fixture-test the relay contract.
2. Implement conversation state and relay client with local HTTP integration
   tests.
3. Add text-only interaction and holographic text/speech presentation.
4. Add photo capture/upload, then voice recording/upload.
5. Connect structured navigation intents to the existing guarded navigation
   pipeline.
6. Complete HoloLens 1 hardware testing and release/privacy review.
