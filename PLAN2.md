The Copilot response calls for a significant revision to the original plan. In particular, I would **move secure Telegram-to-Hermes session identification ahead of implementing Telegram login and the HoloLens UI**.

The experimental probe is a valuable achievement, but it has not yet established the critical integration: proving that an authenticated Telegram account is connected to the correct, current private conversation.

There is also an important distinction between the unpushed Copilot changes and the current public GitHub version. The public `AGENT_INTERFACE_PLAN.md` does not yet contain the experimental probe section.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://raw.githubusercontent.com\&sz=32)

GitHub



I have revised the implementation plan below to reflect the actual state, retain the useful work already completed, and avoid treating unverified Hermes functionality as an established API.

# HoloLens Hermes: Revised implementation plan

## 1. Project objective

Complete the HoloLens 1 Hermes agent interface so that a user can authenticate using their Telegram account and connect their Microsoft HoloLens 1 to their existing private conversation with their Hermes Telegram bot.

The HoloLens must function as another interface to the existing Hermes agent, not as a separate chatbot or an independently configured AI agent.

### Target functionality

1. Log in using an existing Telegram account.
2. Link the authenticated account to its existing private conversation with the Hermes bot.
3. Connect the HoloLens securely to that conversation.
4. Read existing conversation history.
5. Send messages from the HoloLens and receive Hermes responses.
6. Support receiving messages originating from Telegram.
7. Support camera images and voice input.
8. Present responses as holographic text and speech.
9. Allow Hermes to provide structured navigation instructions using the existing spatial navigation components.

**Critical requirement:** Preserve the existing Hermes agent, configuration, memory, tools and conversation context. Do not create a second production Telegram bot or an independent AI session.

---

## 2. Actual implementation status

The repository is a HoloLens 1 UWP/Direct3D prototype with useful platform-independent navigation components and partially implemented conversation functionality.

The Copilot update adds an experimental local gateway probe. It does not complete Telegram authentication or the headset integration.

| Component                       | Status                              | Remaining work                            |
| ------------------------------- | ----------------------------------- | ----------------------------------------- |
| HoloLens 1 rendering            | Prototype implemented               | Hardware verification                     |
| Venue selection                 | Implemented and tested              | Connect to Hermes intents                 |
| Floor-plan calibration          | Implemented and tested              | Hardware verification                     |
| Route validation                | Implemented and tested              | Connect to Hermes                         |
| Holographic conversation panel  | Wired to provisional client         | Hardware verification                     |
| Keyboard and gaze/air-tap input | Wired experimentally                | Complete and test interaction             |
| Camera and microphone capture   | Adapters implemented                | Hardware and permission tests             |
| Provisional .NET relay          | Implemented                         | Replace experimental contract             |
| Telegram pairing                | Experimental, single-device         | Replace with secure account linking       |
| Telegram account login          | Not implemented                     | Implement OIDC                            |
| Device authentication           | Incomplete                          | Individual revocable credentials          |
| Hermes Gateway Probe            | Experimental local proof of concept | Real gateway verification                 |
| Shared Hermes conversation      | Unverified                          | Establish identity-to-session mapping     |
| Telegram message delivery       | Not implemented                     | Implement and test routing                |
| Hermes media integration        | Not implemented                     | Implement supported image/audio ingestion |
| Spatial navigation integration  | Not connected                       | Connect structured intents                |

### Test status

Copilot reports that all 87 existing tests pass.

These tests provide useful coverage for:

- Navigation and route logic.
- Relay client behavior using fake HTTP handlers.
- Loopback TLS communication.
- Conversation turn coordination using fake adapters.
- Gateway probe wire behavior using fixtures.

They do not establish that the solution works against a real Hermes gateway or on HoloLens hardware.

The experimental probe must continue to be treated as an operator-only proof of concept.

---

## 3. Target architecture

The recommended architecture has three separate responsibilities:

1. Telegram authenticates the user and verifies ownership of the existing bot conversation.
2. A trusted relay connects the HoloLens to the existing Hermes gateway.
3. The HoloLens provides the user interface, media capture and spatial interaction.

```
                  TELEGRAM
                      |
            Telegram OIDC Login
                      |
             Authenticated User
                      |
            Existing Hermes Bot
                      |
            Private Chat Verification
                      |
                      v
            HERMES-SIDE INTEGRATION
                      |
             Existing Hermes Gateway
                      |
             Existing Session/Context
                      |
                      v
              SECURE RELAY API
                      |
             Device Authentication
                      |
               HTTPS / TLS
                      |
                      v
                HOLOLENS 1
                      |
             Holographic Interface
                      |
              Text / Voice / Photo
                      |
              Spatial Navigation
```

### Component responsibilities

**Telegram**

- Authenticate the account.
- Provide a cryptographically verifiable user identity.
- Allow the user to confirm the existing Hermes bot chat.
- Provide a trusted Telegram update confirming the private chat identity.

**Hermes integration**

- Own the connection to the Hermes gateway.
- Verify the Telegram account-to-chat relationship.
- Resolve the correct current Hermes session.
- Provide controlled access to that session.
- Handle messages, events, errors and media.
- Keep the production Telegram bot token on the Hermes host.

**Relay**

- Manage device registration and revocation.
- Store authenticated account-to-device mappings.
- Provide a restricted HTTPS API.
- Forward permitted operations to the Hermes integration.
- Never allow the HoloLens to select arbitrary session IDs or Telegram chat IDs.

**HoloLens**

- Provide Telegram login through a companion webpage.
- Store individual device credentials securely.
- Connect to the relay.
- Display conversation history and streamed responses.
- Handle keyboard, gaze, air-tap, camera and microphone input.
- Present agent responses visually and through speech synthesis.

The Hermes gateway itself must never be exposed directly to the public internet.

---

## 4. Milestone 1: Complete real Hermes Gateway verification

**Priority: Critical. This must happen before developing the login flow.**

The experimental `Tools/HermesGatewayProbe` is a useful foundation, but it must be tested against the actual Hermes deployment.

### 4.1 Establish a controlled test environment

Requirements:

- A running Hermes installation.
- The Hermes CLI available to the same operating-system user.
- .NET 8.
- The exact supported Hermes revision:\
  `4b8866474cc77db7ae114af514ef0f7bf4fac236`.
- An existing private Telegram conversation with the test bot.

Keep the current probe's version checks and refusal of unknown gateway revisions.

Do not introduce automatic gateway startup, recovery or session creation through the probe.

### 4.2 Validate the current probe

Run the documented commands:

```
dotnet run --project Tools\HermesGatewayProbe -- --list
```

Select an explicitly identified Telegram conversation:

```
dotnet run --project Tools\HermesGatewayProbe -- --session "<listed-id>" --history
```

Send a harmless test prompt only in a controlled test conversation:

```
dotnet run --project Tools\HermesGatewayProbe -- --session "<listed-id>" --send
```

The history operation exposes private conversation content. The send operation can trigger agent actions. Both must remain explicit operator operations.

### 4.3 Verify actual session identity

This is the most important part of the milestone.

The current probe lists Telegram-labelled sessions, but that is insufficient to identify the current private conversation belonging to a particular Telegram account.

A reliable test must establish:

- The session belongs to the expected Telegram profile.
- The session originates from a private Telegram chat.
- The Telegram user identity is known.
- The chat ID is known and verified.
- The selected session is the current route for that chat.
- The session has not been superseded by `/new`, `/reset`, profile switching or another routing operation.
- Historical and group sessions cannot be selected accidentally.

Do not infer identity from a session title, preview, Telegram label or recent activity timestamp.

### 4.4 Verify message delivery semantics

Test the actual behavior of:

1. `session.resume`
2. `session.history`
3. `prompt.submit`
4. Session event streaming.
5. `session.detach`
6. Reconnection using the same session.

Verify both directions:

**Telegram to HoloLens**

Send a normal message in Telegram. Confirm that an attached HoloLens client receives the corresponding update.

**HoloLens to Telegram**

Send a message through the gateway from the test client. Confirm that:

- Hermes processes it in the existing session.
- The response arrives at the HoloLens.
- The message and response are visible in the Telegram conversation, if two-way Telegram mirroring is a requirement.

The gateway's shared-session attachment and event streaming are documented capabilities. However, they do not by themselves prove that a prompt submitted by another client will be delivered to Telegram through the existing messaging adapter.

If this behavior is missing, a Hermes-side delivery integration will be required.

### Acceptance criteria

- Real gateway connection succeeds.
- An existing Telegram session can be attached.
- Existing history is accessible.
- A message can be submitted without creating another session.
- Responses are received correctly.
- Telegram delivery behavior is explicitly verified.
- Disconnecting the probe does not interrupt the Telegram bot.
- The current session can be identified without relying on operator guesses.

**Deliverable:** A documented, repeatable real-gateway integration test.

---

## 5. Milestone 2: Design and implement secure Telegram account linking

Use Telegram's current OpenID Connect implementation rather than the legacy Telegram Login Widget.

Official documentation:

[https://core.telegram.org/bots/telegram-login](https://core.telegram.org/bots/telegram-login)

Telegram supports Authorization Code Flow with PKCE, signed ID tokens and the `openid` and `profile` scopes.

### 5.1 Configure Telegram authentication

Use the existing Hermes bot if Telegram allows the required login configuration for that bot.

Through @BotFather:

1. Open the existing Hermes bot.
2. Configure its Telegram Login functionality.
3. Register the HTTPS authentication domain.
4. Register the callback URL.
5. Obtain the Telegram Login Client ID and Client Secret.

These are authentication credentials, not the Telegram Bot API token.

The existing Hermes bot token must remain on the Hermes host.

Recommended scopes:

- `openid`
- `profile`

Consider `telegram:bot_access` only if the application needs additional permission for the bot to initiate direct messages after login.

Do not request phone-number access unless a genuine requirement emerges.

### 5.2 Implement account authentication

The relay or authentication service must implement:

- Authorization Code Flow.
- PKCE using S256.
- Random state.
- Nonce verification.
- ID-token signature validation.
- Issuer validation.
- Audience validation.
- Expiry validation.
- Replay protection.

Use Telegram's OpenID discovery document and JWKS endpoints instead of hardcoding cryptographic assumptions.

Telegram user identity should be stored using the stable verified identifier, not a username, which can change.

### 5.3 Use a QR-code companion login

The preferred HoloLens 1 login experience is a companion webpage accessed through a QR code.

This avoids relying on an embedded modern browser or WebView2 on HoloLens 1.

Proposed workflow:

1. HoloLens requests an unclaimed device pairing challenge.
2. Relay generates a random, time-limited challenge.
3. HoloLens displays a QR code.
4. User scans it using their phone.
5. Companion webpage performs Telegram OIDC authentication.
6. The authenticated user is shown a button to open the existing Hermes bot conversation.
7. The user confirms the bot chat using a one-time Telegram deep link.
8. Hermes receives the confirmation through its existing Telegram update handler.
9. Hermes verifies the identity and chat relationship.
10. Relay marks the device as linked.
11. HoloLens receives its individual device credentials.

### 5.4 Prove ownership of the existing bot conversation

OIDC login alone does not identify the user's Telegram private chat ID.

Therefore, a second verification step is necessary.

Use a one-time deep link to the existing Hermes bot, containing a cryptographically random, short-lived pairing challenge.

The user opens that link in Telegram and sends the verification command.

The existing Hermes Telegram update consumer handles this update.

Add a specific pairing handler to the Hermes-side integration that:

- Accepts only private-chat updates.
- Reads the Telegram sender ID from the actual update.
- Reads the actual private-chat ID.
- Compares the Telegram sender ID with the verified OIDC identity.
- Checks the challenge's expiration and single-use status.
- Associates the challenge with the correct device.
- Records the current chat identity.
- Rejects expired, reused or mismatched challenges.
- Consumes the challenge exactly once.

The pairing command must be intercepted before normal agent message processing so that a security code does not accidentally become an ordinary prompt.

**Do not implement another Telegram `getUpdates` poller.**

The existing Hermes gateway must remain the sole consumer of Telegram updates.

The OIDC-to-Bot-API identity equivalence must also be confirmed with real test accounts before the implementation is considered complete.

### 5.5 Resolve the current Hermes session

Once the private chat is verified, Hermes must identify its current session.

Use Hermes-owned routing information and session resolution functionality.

The public Hermes documentation describes deterministic Telegram DM session keys, but the current route must be resolved from the authoritative routing state.

If the installed gateway does not expose a suitable supported operation, implement a small Hermes-side resolver or upstream gateway extension.

Do not solve this by scanning session names or independently guessing session IDs from chat IDs.

Do not directly manipulate `state.db` while the gateway owns it.

The resolver should return:

- Hermes profile.
- Telegram user ID.
- Telegram private-chat ID.
- Current session ID.
- Current session routing identity.
- Gateway instance/version information.

If no existing conversation can be resolved, fail closed and explain that the user must first establish a normal conversation with the Hermes bot.

Do not silently create a new AI session.

### Acceptance criteria

- Telegram login succeeds.
- Invalid and expired tokens are rejected.
- The deep link verifies control of the existing private bot chat.
- OIDC identity and Telegram update identity match.
- A user cannot link another person's chat.
- The correct current Hermes session is resolved.
- Pairing challenges cannot be reused.
- No bot token or Telegram password is stored on the HoloLens.

---

## 6. Milestone 3: Build the production Hermes-side integration

The existing experimental probe is not a production relay backend.

It has no account management, persistent device authentication, continuous session handling or production message routing.

Promote the gateway integration into a dedicated, trusted service.

### 6.1 Service placement

The Hermes gateway broker must run on the same host and under the same operating-system user as the Hermes installation.

This is important because:

- `hermes gateway attach --json` is a local operator attachment mechanism.
- Its one-use tickets are intended for trusted local clients.
- The probe uses a loopback WebSocket.
- The current implementation requires the Hermes CLI and .NET runtime on the same machine.

The HoloLens must never receive the local attach ticket or connect directly to the gateway's loopback endpoint.

### 6.2 Gateway client implementation

There are two practical implementation choices.

**Option A: Official Node.js gateway client**

Use Hermes' `@hermes/shared/gateway-client` implementation in a small local service.

Advantages:

- Reuses the official gateway client.
- Provides typed events.
- Supports reconnecting with fresh tickets.
- Reduces the risk of implementing an incomplete protocol independently.

**Option B: .NET 8 gateway client**

Build on the protocol knowledge established by `HermesGatewayProbe`.

Advantages:

- Retains the existing .NET technology stack.
- Allows a common implementation language for the relay and gateway integration.

Requirements:

- Strict protocol version checks.
- Proper WebSocket lifecycle management.
- Fresh attach tickets when reconnecting.
- Explicit session attachment and detachment.
- Reconnection and event recovery.
- No automatic prompt retries following uncertain admission.
- Compatibility tests against each supported Hermes revision.

Do not simply turn the existing one-shot probe into a publicly accessible HTTP API.

### 6.3 Implement supported gateway operations

Implement only the necessary operations initially:

| Gateway operation      | Purpose                                  |
| ---------------------- | ---------------------------------------- |
| `session.list`         | Discover permitted stored sessions       |
| `session.resume`       | Attach to the existing session           |
| `session.history`      | Retrieve conversation history            |
| `prompt.submit`        | Submit a new message                     |
| `session.events.since` | Recover missed events                    |
| `session.interrupt`    | Interrupt an active turn                 |
| `session.detach`       | Disconnect without terminating the agent |

Also implement the required event handling:

- `message.delta`
- `message.complete`
- `tool.start`
- `tool.complete`
- `gateway.ready`
- `request.cancel`

A production WebSocket client must also handle server-to-client requests properly.

In particular, advertise supported request handling through `client.capabilities` after `gateway.ready`. Respond with an explicit unsupported-method error for requests the client cannot handle, rather than leaving approval or clarification requests waiting until timeout.

### 6.4 Establish delivery behavior

There are two separate requirements:

**Shared conversation**

The HoloLens and Telegram must access the same Hermes session and context.

**Cross-platform message delivery**

Messages from either interface must be available in the other interface.

The second requirement needs actual implementation and testing.

If ordinary `prompt.submit` does not produce Telegram-visible messages, extend Hermes with a trusted ingress/delivery mechanism that invokes the existing Telegram message-processing and response-delivery path.

Do not simulate Telegram input by sending messages through the Bot API to the bot's own chat.

Do not create a second poller.

Do not use the provisional `/v1/turns` agent bridge as though it were an existing Hermes API.

### Acceptance criteria

- Relay maintains a continuous gateway connection.
- Existing Telegram sessions can be attached and resumed.
- Events are delivered to connected clients.
- Disconnects do not terminate the Hermes agent.
- Message delivery semantics are verified in both directions.
- No unauthorized session can be accessed.
- The relay can recover following a gateway or service restart.

---

## 7. Milestone 4: Implement the secure persistent relay

Retain the existing ASP.NET Core .NET 8 relay as the application-facing API, but replace its provisional single-device design.

### Proposed components

```
Relay/
├── Authentication/
│   ├── TelegramOidcService.cs
│   ├── TelegramTokenValidator.cs
│   └── DeviceAuthenticationService.cs
│
├── Pairing/
│   ├── PairingChallengeService.cs
│   ├── TelegramChatVerificationService.cs
│   └── AccountLinkService.cs
│
├── Devices/
│   ├── DeviceRegistry.cs
│   ├── DeviceCredentialStore.cs
│   └── DeviceRevocationService.cs
│
├── Hermes/
│   ├── HermesGatewayClient.cs
│   ├── HermesSessionResolver.cs
│   ├── HermesConversationService.cs
│   └── HermesEventStream.cs
│
├── Storage/
│   ├── RelayDbContext.cs
│   └── Migrations/
│
└── Endpoints/
    ├── AuthenticationEndpoints.cs
    ├── PairingEndpoints.cs
    ├── DeviceEndpoints.cs
    ├── ConversationEndpoints.cs
    └── MediaEndpoints.cs
```

### Persistent storage

SQLite is sufficient for the first implementation.

Suggested records:

| Record            | Purpose                                 |
| ----------------- | --------------------------------------- |
| TelegramAccount   | Verified Telegram identity              |
| TelegramChat      | Verified bot-private-chat mapping       |
| Device            | Registered HoloLens devices             |
| DeviceCredential  | Individual revocable device credentials |
| PairingChallenge  | Temporary authentication challenges     |
| HermesSessionLink | Current verified session association    |

All session mappings must include the Hermes profile.

The relay should revalidate the current session association rather than assume that a previously stored session ID remains current forever.

### Proposed API

| Endpoint                     | Method | Purpose                             |
| ---------------------------- | ------ | ----------------------------------- |
| `/v2/auth/telegram/start`    | POST   | Start account authentication        |
| `/v2/auth/telegram/callback` | GET    | Complete OIDC                       |
| `/v2/pairings`               | POST   | Create a temporary device challenge |
| `/v2/pairings/{id}`          | GET    | Check pairing status                |
| `/v2/devices`                | GET    | List linked devices                 |
| `/v2/devices/revoke`         | POST   | Revoke a device                     |
| `/v2/conversation`           | GET    | Resolve the authorized conversation |
| `/v2/conversation/turns`     | POST   | Send a message                      |
| `/v2/conversation/events`    | GET/WS | Receive agent events                |
| `/v2/media/{id}`             | GET    | Retrieve authorized media           |

This is a proposed API, not an agreed Hermes contract. The exact request and response schemas must be versioned and tested before implementation.

### Security requirements

- HTTPS only.
- Individual device credentials.
- Credential hashes in persistent storage.
- Device revocation.
- Pairing challenge expiration and one-time use.
- Rate limiting.
- Bounded request sizes.
- Media validation on the server.
- No chat or session IDs supplied as trusted authorization by the client.
- No logging of tokens, pairing secrets, private transcripts or captured media.
- No publicly accessible Hermes gateway WebSocket.

### Acceptance criteria

The relay has durable state, supports multiple devices, provides device revocation, and securely authorizes every conversation request.

---

## 8. Milestone 5: Complete the HoloLens text conversation

Only begin the main HoloLens integration after the backend can authenticate a test device and attach to a verified session.

### Authentication UI

Replace the current provisional configuration screen with:

- Connect to Hermes.
- Display QR code.
- Wait for Telegram authentication.
- Show account identity.
- Show existing Hermes conversation connection.
- Disconnect and revoke device.

No manual Telegram bot token or Hermes gateway token entry should be required.

### Conversation UI

Retain the existing Direct3D rendering and conversation components.

Implement:

- Text entry.
- Send action.
- Conversation history.
- Streaming response rendering.
- Tool execution status.
- Error presentation.
- Cancel/interrupt.
- Reconnection.
- Paging and navigation through long responses.

The rendering thread must never block on network requests or agent execution.

Use the existing gaze and air-tap mechanisms.

A Bluetooth keyboard should remain available for initial text entry and troubleshooting.

### Acceptance criteria

On an actual HoloLens 1:

1. User completes Telegram login.
2. Existing Hermes conversation is connected.
3. History is displayed.
4. A text request is sent.
5. Hermes responds.
6. Streaming text appears in the holographic panel.
7. Telegram continues to work.
8. Reconnecting the application restores the existing conversation.

---

## 9. Milestone 6: Add photo and voice support

Implement each media type separately after text conversation is stable.

### Photo support

Reuse `MediaCaptureService`.

The existing implementation targets JPEG images with a maximum resolution of 1280x720 and a 5 MiB upload limit.

The gateway documentation supports native image attachments through `prompt.submit`, using files staged in the Hermes profile's image cache.

The Hermes-side broker should:

1. Receive a bounded image upload.
2. Validate image content and decoded dimensions.
3. Stage the image in the correct Hermes profile cache.
4. Submit it as an authorized image attachment.
5. Deliver the response through the established session event stream.

Do not rely solely on file signatures for image validation.

### Voice support

Reuse the current M4A capture adapter as a starting point.

The existing proposal supports:

- AAC/M4A.
- Maximum 30-second recording.
- Maximum 2 MiB upload.
- Explicit recording cancellation.

However, the current gateway image-attachment contract does not establish a supported generic M4A ingestion method.

Before implementing the production voice API, establish one of these paths:

- Hermes-native voice-message ingestion.
- Hermes-compatible speech-to-text processing.
- Relay-side transcription followed by a text prompt to the existing session.

Do not assume that an arbitrary M4A upload will be understood by Hermes.

Display recording duration, permission status, upload status and errors.

### Acceptance criteria

- A photo question reaches the existing Hermes session.
- A voice request is transcribed and processed.
- Responses appear visually and through speech synthesis.
- Denied permissions and cancelled operations do not crash the app.
- Upload and download limits are enforced independently by the relay.

---

## 10. Milestone 7: Complete spatial navigation integration

The existing venue selection, floor-plan calibration, route validation and accessible guidance logic are useful and should be preserved.

The remaining task is to connect them to Hermes through structured agent responses.

Do not interpret ordinary conversational text as a navigation instruction.

Define a separate structured navigation response containing, at minimum:

- Intent type.
- Venue identifier.
- Destination identifier.
- Optional floor identifier.
- Requested navigation action.

The HoloLens application must validate all navigation data before using it.

The existing safety requirements remain mandatory:

- Venue resolution.
- Floor-plan calibration.
- Tracking availability.
- Route validation.
- Handling positional tracking loss.
- Explicit presentation of movement guidance.

### Acceptance criteria

Hermes can initiate a supported spatial navigation operation, but ordinary text responses cannot accidentally trigger movement guidance.

---

## 11. Milestone 8: Testing and production readiness

### Automated tests

Expand the existing 87-test suite.

**Telegram authentication**

- Valid OIDC login.
- Invalid signature.
- Wrong audience.
- Expired token.
- Invalid state/nonce.
- Identity mismatch.
- Replayed pairing challenge.

**Device management**

- Multiple devices per account.
- Device revocation.
- Expired credentials.
- Unauthorized device access.
- Persistence across service restart.

**Hermes session integration**

- Resolve correct current Telegram DM.
- Reject group and historical sessions.
- Attach to existing session.
- Resume session.
- Verify message history.
- Verify both-direction delivery.
- Gateway disconnect/reconnect.
- Profile switching.
- `/new` and `/reset`.
- Concurrent messages.
- Running agent turn.
- Duplicate submission prevention.

**Media**

- Valid JPEG.
- Invalid image.
- Oversized upload.
- Unsupported audio format.
- Recording cancellation.
- Network failure during upload.

### Windows and UWP builds

The current cross-platform tests cannot build or execute the HoloLens UWP application.

Add a Windows build pipeline that validates:

- UWP compilation.
- Packaging.
- Required application capabilities.
- .NET Native compatibility.
- SharpDX references.
- Release configuration.

Resolve the existing SharpDX 4.2.0 versus companion application 3.0.2 compatibility concern before relying on reused renderer code.

### Hardware validation

Complete a recorded HoloLens 1 smoke test covering:

- Launch and positional tracking.
- Gaze and air-tap interaction.
- Login and connection.
- Keyboard input.
- Conversation rendering.
- Speech synthesis.
- Camera permission and capture.
- Microphone permission and recording.
- Cancellation and network interruptions.
- Tracking loss and recovery.
- Sleep and resume.
- Reconnection to the existing Hermes session.

Do not mark the project production-ready solely because automated tests pass.

---

## 12. Revised development order

The following order minimizes implementation risk.

| Order | Milestone                    | Required outcome                                       |
| ----- | ---------------------------- | ------------------------------------------------------ |
| 1     | Real gateway verification    | Prove existing session attachment and message delivery |
| 2     | Identity/session mapping     | Prove Telegram account-to-current-DM mapping           |
| 3     | Telegram OIDC                | Implement account authentication                       |
| 4     | Hermes-side integration      | Implement trusted session broker and delivery          |
| 5     | Persistent relay             | Implement multi-device security and API contract       |
| 6     | HoloLens text conversation   | Complete the working headset chat                      |
| 7     | Photo interaction            | Implement native image attachment                      |
| 8     | Voice interaction            | Implement supported transcription path                 |
| 9     | Spatial integration          | Connect structured navigation intents                  |
| 10    | Hardware and release testing | Validate complete HoloLens 1 experience                |

---

## 13. Immediate next tasks for Copilot

The next coding task should not be to implement the entire Telegram login flow.

Ask Copilot to work on a narrowly defined real-gateway integration proof of concept first.

### Task A: Verify the experimental gateway probe

1. Inspect `Tools/HermesGatewayProbe`.
2. Document exactly which gateway operations it currently supports.
3. Identify what is missing for continuous client operation.
4. Test against the pinned Hermes revision.
5. Verify existing Telegram session identity independently.
6. Verify whether `prompt.submit` results are delivered to Telegram.
7. Document the actual message-delivery limitations.
8. Retain all existing security restrictions.

Do not add remote device access or Telegram OIDC in this task.

### Task B: Design the identity-to-session resolver

Once Task A establishes real gateway behavior:

1. Identify how the installed Hermes version stores Telegram account, private chat and session routing information.
2. Determine the supported way to resolve the current session.
3. Design a one-time Telegram deep-link verification mechanism.
4. Add a secure pairing handler to the existing Telegram update processing path.
5. Define the contract between the Hermes-side integration and the .NET relay.
6. Test that `/new`, `/reset` and historical sessions cannot cause incorrect associations.

Do not bypass the gateway's ownership of its session store.

### Task C: Implement Telegram OIDC

Only after the account/session mapping contract is established:

1. Configure the existing Hermes bot for Telegram login.
2. Implement OIDC Code Flow with PKCE.
3. Implement the QR-based companion webpage.
4. Connect login to the deep-link confirmation.
5. Implement device credentials and revocation.
6. Add automated security tests.

### Task D: Complete the HoloLens application

Once the relay is available:

1. Replace provisional pairing UI.
2. Connect authenticated text chat.
3. Implement streaming.
4. Complete photo handling.
5. Complete voice handling.
6. Connect spatial navigation.
7. Complete device validation.

---

## 14. Definition of done

The project is complete when a user can:

1. Put on their HoloLens 1.
2. Scan a QR code using their phone.
3. Sign in using their existing Telegram account.
4. Confirm their existing Hermes bot conversation.
5. Have the HoloLens securely connect to that existing conversation.
6. See the previous conversation history.
7. Send messages through the HoloLens.
8. Receive Hermes responses without creating a separate agent or conversation.
9. Continue using Telegram normally, with the agreed two-way message-delivery behavior.
10. Ask questions using photos and voice.
11. Receive spoken and holographic responses.
12. Use validated Hermes navigation instructions.

All of this must work without storing the production Telegram bot token on the HoloLens or exposing the Hermes gateway to the public internet.

**The first release should prioritize text conversation, shared context, secure authentication and correct message routing.** Voice, images and spatial navigation should follow as separate milestones rather than delaying the first working HoloLens Hermes client.

## **My most important recommendation**

There are two pieces of work I would specifically give Copilot before allowing it to implement the rest:

**1. Prove message delivery through the actual Hermes gateway.**

The official gateway documentation supports attaching additional clients to existing sessions, with streaming events delivered to attached clients. It also documents `session.resume` and `prompt.submit`. But this does not establish Telegram mirroring.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://hermes-agent.nousresearch.com\&sz=32)

Hermes Agent+1



**2. Implement Telegram chat ownership verification in the existing Hermes update consumer.**

OIDC authenticates a Telegram account, but the actual private-chat ID needs to be established independently through a verified update from the existing bot. This is what prevents accidentally connecting a headset to another user's chat or an obsolete session.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://core.telegram.org\&sz=32)

Telegram+1



These two tasks solve the hardest architectural problems. Once they work, the rest is primarily implementation of the relay, UWP application and media adapters.