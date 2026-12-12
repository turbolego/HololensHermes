# **Implementation plan: Complete HoloLens Hermes with Telegram account login and existing Hermes chat integration**

Repository: [turbolego/HololensHermes](https://github.com/turbolego/HololensHermes?utm_source=chatgpt.com)

## **1. Recommended architecture**

The best approach is to make HoloLens Hermes a **second client for an existing Hermes agent and its existing Telegram conversation**, rather than creating another Telegram bot or a separate AI agent.

The HoloLens should provide a spatial, hands-free interface to the same assistant that is already accessible through Telegram. Messages sent from either interface should reach the same Hermes conversation, with replies available in both places according to the existing bot's capabilities.

## **Existing Hermes agent**

Existing gateway, agent, tools, memory and configuration

**Telegram**

Existing bot and chat

**HoloLens 1**

New spatial client

**Hermes integration gateway**

Telegram identity linking · device authentication · session mapping · message transport

**Same Hermes conversation**

Text · voice · images · agent responses · context

An important distinction: the repository already has a prototype Telegram pairing relay. However, its own documentation states that the relay does not route normal Telegram conversation updates and that a Telegram bot cannot initiate a normal private conversation with another bot. Its provisional agent bridge is not yet an established Hermes integration contract. Reusing it unchanged would therefore not achieve the intended result.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://github.com\&sz=32)

turbolego/HololensHermes · GitHub+1



## **2. What the repository already has**

The existing code provides a useful foundation. There is no need to rewrite the HoloLens application.

| Component            | Current state                            | Work required                                      |
| -------------------- | ---------------------------------------- | -------------------------------------------------- |
| HoloLens 1 rendering | Direct3D 11 / SharpDX                    | Keep existing renderer                             |
| Conversation panel   | Experimental, wired to controller        | Complete login and conversation UI                 |
| Telegram service     | Provisional relay client                 | Replace with authenticated Hermes client           |
| Pairing              | One-time Telegram pairing                | Connect to existing Telegram identity and chat     |
| Relay                | ASP.NET Core .NET 8                      | Add account authentication and gateway integration |
| Hermes API           | Prototype goal/floor-plan calls          | Integrate with actual Hermes sessions              |
| Photos               | Capture and upload adapters              | Connect to Hermes multimodal input                 |
| Voice                | 30-second M4A recording                  | Add supported audio ingestion and transcription    |
| Tests                | Cross-platform tests and fake HTTP relay | Add authentication and gateway integration tests   |

Some important implementation details:

**The existing relay is single-device and in-memory.** `PairingRegistry` stores only one pairing, while `RelayApplication` uses a single configured device bearer token. Neither provides multi-user device management or durable authentication.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://raw.githubusercontent.com\&sz=32)

GitHub+1



**The existing Telegram poller must not be used with the production Hermes bot.** It calls `getUpdates` itself and only handles pairing messages. It is explicitly intended for a dedicated test bot, not a bot already polled by Hermes.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://raw.githubusercontent.com\&sz=32)

GitHub+2



**The existing Hermes API service is not the conversation backend.** Its `/api/goal`, `/api/floorplan` and `/api/feedback` calls are a separate provisional interface. They do not connect to an existing Telegram conversation.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://raw.githubusercontent.com\&sz=32)

GitHub+1



The best strategy is to retain the existing HoloLens rendering, media capture, conversation state and navigation components, while replacing the authentication and backend integration.

## **3. Implement Telegram account authentication**



Recommended approach

&#x20;Telegram OpenID Connect (OIDC)



Use Telegram's current official login implementation, not the older Telegram Login Widget.

Official documentation: [Log In With Telegram](https://core.telegram.org/bots/telegram-login?utm_source=chatgpt.com).

Telegram now supports standard OIDC Authorization Code Flow with PKCE, signed ID tokens, user profile claims and an optional permission that allows the associated bot to send direct messages.

### **3.1 Register the existing Hermes bot**

In Telegram:

1. Open @BotFather.
2. Select the bot already used by the Hermes gateway.
3. Configure Telegram Login.
4. Register the authentication domain and HTTPS redirect URI.
5. Obtain the Client ID and Client Secret.

The important point is to use the existing Hermes bot identity, not create another production bot.

Request these scopes:

| Scope                 | Purpose                                                             |
| --------------------- | ------------------------------------------------------------------- |
| `openid`              | Authenticate the Telegram account                                   |
| `profile`             | Obtain the Telegram user identity and profile                       |
| `telegram:bot_access` | Request permission for the bot to send direct messages, when needed |

The OIDC implementation must validate the returned ID token server-side using Telegram's JWKS public keys.

Verify at least:

- Signature and permitted signing algorithm.
- Issuer: `https://oauth.telegram.org`.
- Audience matches the registered Client ID.
- Token expiration.
- State and nonce.
- The Telegram account identifier.

Never trust the decoded JWT payload without verifying its signature.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://core.telegram.org\&sz=32)

Telegram Core+1



### **3.2 Implement the HoloLens login interface**

There are two possible authentication interfaces.

**Option A: Native UWP authentication**

[Microsoft HoloLens Hands-On Demo](https://images.openai.com/static-rsc-4/WG6ChSkBy_UyGwvQmIYd4bM-VyXZ10lLCSyIHXqzbRGD0dcVEeDEkfLm863aDGAnfCuGWJMFIm3r-2sjXthjlccEXEjjZMivqQwOHtqf7vBEjOxQEz6-nPVkk3xDEy9tckY1PF_MVBTFcK_N86jRfcYLfpBoH2E4YnUZFLUmYbk?purpose=inline)

[time.com](https://time.com/4153177/hololens-hands-on-microsoft/?utm_source=chatgpt.com)

Use `Windows.Security.Authentication.Web.WebAuthenticationBroker` to launch the authentication flow and receive the OAuth callback.

Microsoft provides this API for UWP applications and supports secure OAuth/OIDC authentication requests.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://learn.microsoft.com\&sz=32)

Microsoft Learn+1



First implementation experiment: verify that Telegram accepts the application's registered callback URI on HoloLens 1.

**Option B: QR-code login through a companion webpage**

[Bygge inn en kobling i en QR-kode for enkelt å åpne en veiledning i Dynamics 365-veiledninger - Dynamics 365 Mixed Reality | Microsoft Learn](https://images.openai.com/static-rsc-4/9gwDgFAb0tDC5LvNxAdNbam9chfy4lb10qoEeYSRjNQLu9T9JZWW4yb7gg4Qifz9xcqkIPPqHuDpFI9wQW2lR9w88jIg171O8PP0jdi7lwLQLgl5jRe27Y00SHFh49tUKDgBgTv9tJdjtui59jOWEl7N0oQtqL90jNdLPt2A-l0?purpose=inline)

[learn.microsoft.com](https://learn.microsoft.com/nb-no/dynamics365/mixed-reality/guides/pc-app-anchor-embed-qr-code-link?utm_source=chatgpt.com)

The HoloLens displays a QR code containing a short-lived authentication challenge. The user scans it with their phone and signs in with Telegram through an HTTPS authentication page.

Once authentication succeeds, the relay links the account to the headset. The HoloLens polls the pairing status and receives its device credentials.

Recommended fallback and potentially simplest first release

I would implement the QR approach as the reliable baseline, while testing native authentication separately.

Avoid building the login flow around WebView2: Microsoft's WebView2 support documentation for HoloLens specifically concerns HoloLens 2, not HoloLens 1.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://learn.microsoft.com\&sz=32)

Microsoft Learn+1



### **3.3 Connect the authenticated account to the existing bot chat**

Authentication and chat linking should be separate operations.

The relay needs to establish that:

- The Telegram identity belongs to the authenticated user.
- The user has an existing private conversation with the configured Hermes bot.
- The user is authorized to interact with that Hermes profile.
- The headset is authorized to use that conversation.

Use the actual Telegram identity and the Hermes gateway's existing session metadata to establish this mapping.

For an existing authorized user, the HoloLens should simply attach to their existing conversation. Do not create another bot conversation or ask the user to approve a second AI agent.

For new users, retain Hermes' normal DM pairing and authorization rules. Telegram login must not automatically grant access to a powerful agent. Hermes supports explicit user allowlists and pairing approval.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://hermes-agent.nousresearch.com\&sz=32)

Hermes Agent+1



The mapping should look like this:

```
Telegram account
    |
    +-- Telegram user ID
    |
    +-- Existing Hermes bot
             |
             +-- Telegram private chat
                        |
                        +-- Hermes profile
                        |
                        +-- Current conversation/session
                                  |
                                  +-- HoloLens device A
                                  +-- HoloLens device B
```

Telegram's bot deep-link mechanism can additionally be used for a one-time confirmation that the user has opened the correct existing bot conversation. See [Telegram deep linking documentation](https://core.telegram.org/bots/features?roistat_visit=3080792\&utm_source=chatgpt.com).

## **4. Integrate directly with the existing Hermes gateway**

This is the most important backend development task.

### **4.1 Use the Hermes Gateway WebSocket API**

Hermes now provides a programmatic gateway interface intended for external clients.

Documentation: [Hermes Programmatic Integration](https://github.com/nousresearch/hermes-agent/blob/main/website/docs/developer-guide/programmatic-integration.md?utm_source=chatgpt.com).

The shared gateway exposes:

```
/api/ws
```

using the `hermes-gateway-v1` WebSocket protocol.

It supports operations including:

| Operation              | Purpose                       |
| ---------------------- | ----------------------------- |
| `session.list`         | Locate existing conversations |
| `session.resume`       | Attach to an existing session |
| `session.history`      | Retrieve conversation history |
| `prompt.submit`        | Send a message                |
| `session.interrupt`    | Interrupt a running turn      |
| `session.events.since` | Recover missed events         |
| `session.detach`       | Disconnect the client         |

The gateway also streams events such as:

- `message.delta`
- `message.complete`
- `tool.start`
- `tool.complete`
- `gateway.ready`
- `request.cancel`

This is considerably more useful than implementing a separate AI endpoint because it provides a proper session and event interface.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://github.com\&sz=32)

GitHub+2



### **4.2 Attach to the Telegram conversation, not a new session**

Hermes identifies messaging sessions using platform, profile and chat information.

The gateway maintains the mapping between session keys and conversation IDs. Its documentation explicitly recommends using its session-key builder rather than manually constructing session keys.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://github.com\&sz=32)

GitHub+1



Implement a new backend component:

`HermesSessionResolver.cs`

Responsibilities:

1. Receive the verified Telegram identity.
2. Find the corresponding Telegram private conversation.
3. Resolve its current Hermes session using gateway session information.
4. Resume that session.
5. Maintain the association between the device and the conversation.
6. Handle reconnection and session changes.

Do not create a new Hermes session every time the HoloLens application starts.

An important additional consideration: Hermes supports attaching multiple clients to a live session. Resuming a session allows another client to subscribe to its events without replacing the existing attached client. This is exactly the behaviour needed for a Telegram/HoloLens multi-interface solution.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://github.com\&sz=32)

GitHub+1



### **4.3 Do not use the OpenAI-compatible endpoint as a shortcut**

Hermes also provides:

```
POST /v1/chat/completions
POST /v1/responses
```

These are useful for new API-owned conversations.

However, the current Hermes API Server explicitly refuses requests attempting to bind to sessions owned by another surface, including Telegram conversations. It returns `permission_denied`.

The documentation directs clients that need access to another surface's conversation to use the shared gateway WebSocket instead.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://hermes-agent.nousresearch.com\&sz=32)

Hermes Agent+1



This is an important architectural decision. Using the ordinary OpenAI endpoint would risk creating a separate conversation with separate transcript history.

### **4.4 Protect the gateway**

The gateway's attach tickets are single-use and carry interactive permissions.

Therefore:

- The relay should run on the same trusted host or private network as Hermes.
- The relay should obtain and manage gateway credentials server-side.
- The HoloLens must never receive the gateway attach ticket.
- The relay should expose only the limited operations the application needs.
- Do not expose `/api/ws` or the full Hermes gateway to the public internet.

There are two implementation options:

**Preferred:** Use Hermes' official `@hermes/shared/gateway-client` package through a small Node.js adapter service.

**Alternative:** Implement the `hermes-gateway-v1` WebSocket protocol using .NET 8 `ClientWebSocket`, pinning the protocol version and testing against the corresponding Hermes release.

The Node option reuses Hermes' existing gateway client implementation. The .NET option keeps the current relay architecture in one technology stack.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://github.com\&sz=32)

GitHub+1



### **4.5 Decide how Telegram and HoloLens should display messages**

There is one important functional distinction that must be tested early.

Attaching to an existing session gives the HoloLens access to the same Hermes transcript, agent context and live events. However, that alone does not prove that a prompt submitted through the gateway will also be delivered as a new message in the Telegram application.

I recommend defining two separate capabilities:

| Capability                                           | Priority                |
| ---------------------------------------------------- | ----------------------- |
| Shared conversation history and context              | Required for MVP        |
| HoloLens receives streamed Hermes responses          | Required for MVP        |
| Telegram continues working normally                  | Required for MVP        |
| HoloLens-originated messages also appear in Telegram | Optional, investigate   |
| Telegram-originated messages appear in the headset   | Required while attached |

The last capability can be implemented by subscribing to the existing session's events.

For Telegram mirroring, investigate a gateway-side delivery integration that uses the existing Telegram adapter. Do not introduce another Telegram poller or attempt to make a second Telegram bot communicate with the first.

## **5. Develop relay API version 2**

The existing .NET 8 relay is a good place for authentication, account linking and device management.

I would retain it, but replace the provisional single-device agent bridge.

### **Proposed backend components**

```
Relay/
├── Authentication/
│   ├── TelegramOidcService.cs
│   ├── TelegramTokenValidator.cs
│   └── DeviceAuthenticationService.cs
│
├── Devices/
│   ├── DeviceRegistry.cs
│   ├── DeviceCredentialStore.cs
│   └── DevicePairingService.cs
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
    ├── DeviceEndpoints.cs
    ├── ConversationEndpoints.cs
    └── MediaEndpoints.cs
```

### **Proposed API contract**

| Endpoint                     | Method | Purpose                            |
| ---------------------------- | ------ | ---------------------------------- |
| `/v2/auth/telegram/start`    | POST   | Start Telegram authentication      |
| `/v2/auth/telegram/callback` | GET    | Complete OIDC authentication       |
| `/v2/devices/pair`           | POST   | Register a headset                 |
| `/v2/devices/status`         | GET    | Check connection and account       |
| `/v2/devices/revoke`         | POST   | Disconnect a device                |
| `/v2/conversation`           | GET    | Resolve current conversation       |
| `/v2/conversation/turns`     | POST   | Submit a text or media turn        |
| `/v2/conversation/events`    | GET/WS | Receive streamed responses         |
| `/v2/media/{id}`             | GET    | Retrieve authorized response media |

The headset should not choose its own Telegram chat ID or Hermes session ID. These must be resolved and authorized by the relay.

### **Persistent storage**

Replace the existing in-memory pairing registry with SQLite.

Suggested records:

| Entity           | Important fields                                         |
| ---------------- | -------------------------------------------------------- |
| TelegramAccount  | Telegram ID, profile name, linked date                   |
| Device           | Device ID, account ID, registration date, revoked status |
| ConversationLink | Account ID, Hermes profile, Telegram chat ID             |
| DeviceCredential | Device ID, credential hash, expiry                       |
| AuthChallenge    | Challenge ID, nonce hash, expiry, used status            |

Do not store Telegram passwords or bot tokens in the HoloLens application.

Use individual device credentials rather than the existing global `Relay__DeviceToken`. Store only credential hashes on the relay, use short-lived access credentials, and support revocation.

## **6. Complete the HoloLens application**

Once the backend works independently, connect it to the existing UI.

### **6.1 Replace the current configuration screen**

Current configuration:

- F1: Enter relay URL.
- Enter: Enter bearer token.
- F5: Create pairing.
- F6: Check pairing.

New configuration:

**HERMES**

Connected

**Telegram account**

Authenticated account

**Existing Hermes conversation**

Connected to your existing Telegram bot chat

Session active

**Chat**

**Voice**

**Photo**

**Disconnect**

Illustrative target interface, not an existing repository screenshot.

The login screen should show a QR code or native login option. After authentication, the application should automatically connect to the existing conversation.

### **6.2 Update the existing services**

I recommend the following changes:

| Existing file                          | Proposed change                                                                                 |
| -------------------------------------- | ----------------------------------------------------------------------------------------------- |
| `Services/TelegramService.cs`          | Replace with `HermesRelayClient.cs` or refactor into a clearly named authenticated relay client |
| `Services/ConversationController.cs`   | Add login, connection, reconnection and account state                                           |
| `Services/ConversationSession.cs`      | Add shared-session identification and event handling                                            |
| `Services/MediaCaptureService.cs`      | Retain, validate capture formats on-device                                                      |
| `Content/ConversationPanelRenderer.cs` | Display account, session and streaming status                                                   |
| `BasicHologramMain.cs`                 | Connect authentication lifecycle to app lifecycle                                               |
| `Package.appxmanifest`                 | Verify required authentication and networking capabilities                                      |

Keep the conversation UI and Direct3D rendering independent of the backend implementation.

### **6.3 Add streaming responses**

Instead of waiting for a complete HTTP response, the relay should stream agent events to the headset.

This enables:

- Partial holographic text updates.
- Visible tool execution status.
- Immediate feedback while Hermes is thinking.
- Cancellation and interruption.
- Recovery after Wi-Fi interruptions.

The existing paging and text/image switching functionality can remain.

### **6.4 Finish photo and voice interaction**

After text conversation works:

**Photo**

Reuse the current camera capture service. Send the image through Hermes' supported attachment mechanism and make it available in the agent's conversation context.

**Voice**

Reuse the existing M4A recording functionality, but establish a supported Hermes audio-ingestion and speech-to-text path.

The existing custom relay's `audio/mp4` upload contract is not automatically equivalent to Hermes' native voice-message handling. This needs a dedicated integration test.

Keep the existing 30-second voice limit for the initial implementation.

**Speech output**

Continue using the existing Windows speech synthesis service to read responses aloud. Make sure speech can be interrupted without losing the visual response.

## **7. Implement automated testing**

The current cross-platform tests are useful, but the authentication and gateway integrations require additional coverage.

### **Authentication tests**

- Successful Telegram OIDC login.
- Invalid JWT signature.
- Incorrect audience or issuer.
- Expired token.
- Invalid nonce or state.
- Reused authentication challenge.
- Unauthorized Telegram account.
- Device revocation.
- Two different headsets linked to one Telegram account.

### **Hermes integration tests**

- Locate an existing Telegram session.
- Attach without creating a new session.
- Submit a text message.
- Receive streaming responses.
- Retrieve conversation history.
- Recover from gateway restart.
- Recover from WebSocket disconnection.
- Submit while Telegram is already using the conversation.
- Handle an already-running agent turn.
- Prevent duplicate submissions.
- Handle agent errors and timeouts.

### **End-to-end integration tests**

Use a dedicated test Hermes profile and test Telegram bot initially.

Then perform a controlled test against the existing production bot, ensuring its existing gateway remains the sole owner of Telegram updates.

| Test                    | Expected result                               |
| ----------------------- | --------------------------------------------- |
| Send text from Telegram | Hermes responds normally                      |
| Connect HoloLens        | Existing session appears                      |
| Send text from HoloLens | Same Hermes conversation receives it          |
| Check Telegram history  | No unintended second session                  |
| Continue from Telegram  | HoloLens receives the relevant session events |
| Disconnect HoloLens     | Telegram continues functioning                |
| Restart HoloLens        | Existing session can be resumed               |
| Revoke device           | Further headset requests are rejected         |

Finally, perform the HoloLens 1 hardware tests described in the existing `AGENT_INTERFACE_PLAN.md`, particularly for camera, microphone, tracking, air-tap interaction and speech.

## **8. Suggested development milestones**

I would divide the implementation into these milestones.

1. **Milestone 1: Prove Hermes session integration**

   Highest priority

   Implement a small gateway client on the Hermes host.

   Demonstrate that it can locate and attach to an existing Telegram session, submit a message and receive the response.

   Do this before spending time on the HoloLens login screen.

   Deliverable: Working command-line demonstration using the existing Hermes installation.
2. **Milestone 2: Implement Telegram authentication**

   Register the existing bot for Telegram OIDC.

   Implement server-side token verification, account mapping and the HoloLens QR authentication flow.

   Deliverable: A Telegram account can authenticate and register a device without exposing secrets.
3. **Milestone 3: Implement the persistent relay**

   Replace the provisional single-device pairing backend with persistent accounts, device credentials, session resolution and a restricted Hermes gateway connection.

   Deliverable: Authenticated clients can attach to existing Hermes sessions.
4. **Milestone 4: Complete HoloLens text chat**

   Replace the current F1/F5/F6 configuration flow with Telegram authentication and automatic session connection.

   Add text submission, streaming responses and cancellation.

   Deliverable: A fully working Telegram-connected holographic chat client.
5. **Milestone 5: Add multimodal interaction**

   Connect camera images and voice recordings to the real Hermes conversation.

   Deliverable: Photo questions and spoken requests work with the existing Hermes agent.
6. **Milestone 6: Complete spatial assistant integration**

   Connect validated Hermes navigation intents to the existing venue resolution, floor-plan calibration and holographic navigation components.

   Deliverable: Hermes can provide both normal assistant responses and safe, structured spatial guidance.
7. **Milestone 7: Production hardening**

   Complete HoloLens hardware testing, device revocation, security review, privacy documentation and release packaging.

   Deliverable: A distributable HoloLens 1 application with a properly secured backend.

## **9. Important implementation decisions**

These are the decisions I would lock down before starting the main development work.

| Decision                | Recommendation                                                        |
| ----------------------- | --------------------------------------------------------------------- |
| Telegram integration    | Existing Hermes bot                                                   |
| Account authentication  | Telegram OIDC                                                         |
| Login interface         | QR companion page, with native UWP authentication as an experiment    |
| HoloLens communication  | HTTPS relay                                                           |
| Hermes communication    | Shared Gateway WebSocket                                              |
| Conversation management | Attach to existing Telegram session                                   |
| Relay persistence       | SQLite                                                                |
| Relay implementation    | Existing .NET 8 project                                               |
| Hermes gateway client   | Official Node.js gateway client or version-pinned .NET implementation |
| AI model                | Existing Hermes configuration                                         |
| Telegram bot token      | Hermes host only                                                      |
| Device credentials      | Individual, revocable                                                 |
| Photo and voice         | Implement after text chat                                             |
| Navigation              | Implement after conversational integration                            |

### **Three things to avoid**

1\. **Do not create another production Telegram bot.** It would introduce a separate conversation identity and complicate the intended shared-chat experience.

2\. **Do not run a second&#x20;**`getUpdates`**&#x20;poller.** The existing Hermes gateway must remain the only Telegram update consumer. Telegram also does not allow bots to communicate with other bots as ordinary users.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://core.telegram.org\&sz=32)

Telegram Core+1



3\. **Do not give the HoloLens Hermes or Telegram bot credentials.** All authentication, authorization, device management and agent access should be handled by the relay.

## **10. Recommended first implementation**

I would start with a small, independently testable proof of concept, before changing the Direct3D application.

**First proof of concept**

1. Connect to the existing Hermes gateway using its programmatic WebSocket interface.
2. Find an existing Telegram DM session using gateway session metadata.
3. Attach to the session without creating another one.
4. Send a test message with `prompt.submit`.
5. Receive the streamed response.
6. Verify that the existing Telegram conversation history and Hermes context are preserved.
7. Verify that normal Telegram operation is unaffected.

**Success criterion:** A message sent by a separate client appears in the existing Hermes session and receives a response from the same configured agent, without a second bot, separate agent or duplicate Telegram polling process.

After that succeeds, implement Telegram OIDC and device linking in the existing relay, followed by the HoloLens UI.

**One final architectural distinction:** the proof of concept should first establish shared Hermes session history and context. Whether HoloLens-originated messages and replies should also be mirrored into the visible Telegram chat is a separate feature that needs an explicit gateway-side delivery implementation.

## **Reference documentation**

The following are the most useful resources for implementing the project:

| Resource                                                                                                                                       | Relevant information                            |
| ---------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------- |
| [HololensHermes repository](https://github.com/turbolego/HololensHermes?utm_source=chatgpt.com)                                                | Existing application                            |
| [AGENT_INTERFACE_PLAN.md](https://github.com/turbolego/HololensHermes/blob/main/AGENT_INTERFACE_PLAN.md?utm_source=chatgpt.com)                | Existing technical plan and acceptance criteria |
| [Telegram Login](https://core.telegram.org/bots/telegram-login?utm_source=chatgpt.com)                                                         | OIDC authentication                             |
| [Telegram Deep Linking](https://core.telegram.org/bots/features?utm_source=chatgpt.com#deep-linking)                                           | Existing bot chat linking                       |
| [Hermes Programmatic Integration](https://hermes-agent.nousresearch.com/docs/developer-guide/programmatic-integration?utm_source=chatgpt.com)  | Gateway WebSocket and client interface          |
| [Hermes Gateway Internals](https://hermes-agent.nousresearch.com/docs/developer-guide/gateway-internals?utm_source=chatgpt.com)                | Sessions, routing and message delivery          |
| [Hermes API Server](https://hermes-agent.nousresearch.com/docs/user-guide/features/api-server?utm_source=chatgpt.com)                          | API limitations and session semantics           |
| [Microsoft Web Authentication Broker](https://learn.microsoft.com/en-us/windows/uwp/security/web-authentication-broker?utm_source=chatgpt.com) | Native UWP authentication                       |

**My overall recommendation:** Prioritize Milestone 1. The hardest and most consequential part is not implementing a Telegram login screen. It is getting an independently authenticated HoloLens client attached to the existing Hermes Telegram conversation without creating another agent session or interfering with the existing Telegram gateway. Once that works, the rest of the project has a much clearer implementation path.