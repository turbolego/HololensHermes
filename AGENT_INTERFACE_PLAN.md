# HoloLens Hermes agent interface: remaining work

## Current state

The repository is a HoloLens 1 UWP/Direct3D prototype. It has platform-neutral
venue selection, floor-plan calibration, route validation, and accessible
guidance logic, plus HoloLens rendering and speech-synthesis components.
Those pieces are not yet connected into a working Hermes agent interface:

- `HermesApiService` is not connected and no route is loaded by the app.
- A conversation flow with keyboard entry and gaze/air-tap actions, holographic text panel, media capture,
  and speech presentation are wired to a provisional relay client, but have not
  been verified on HoloLens hardware. Telegram conversation updates are not routed.
- A non-production, single-device relay prototype implements Telegram pairing
  and keeps the chat ID in memory. It can forward turns and image retrieval to
  a separately configured compatible agent; without one those endpoints return 503.
  A Telegram bot cannot use its own bot identity to initiate a normal user
  conversation with another bot.
- The existing `dotnet test` project runs cross-platform navigation logic, not
  the UWP app, camera/microphone, or HoloLens rendering. It also exercises the
  provisional relay client with a fake HTTP handler and a loopback TLS fixture,
  and exercises turn coordination with fake adapters.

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

## Recommended architecture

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

## Work remaining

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
