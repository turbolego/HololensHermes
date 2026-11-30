# PLAN3 Remaining Work

This checklist records what is still required to complete PLAN3.
The HoloLens application already has a first receiver/rendering slice, but the
full PLAN3 acceptance criteria have not been verified end to end.

## Current baseline

- TDLib recognizes incoming ZIP documents and imports them only when they are
  incoming messages from the bot user associated with the selected private
  chat. The sender check is separate from package checksum validation.
- The package reader enforces archive and geometry limits, validates the
  manifest and SHA-256 checksum, and parses embedded, uncompressed GLB 2.0
  triangle geometry.
- Cross-platform tests verify the sender policy, but the TDLib-to-sender
  mapping still needs a real-account/device test.
- Direct3D renders imported models in front of the user. Multiple models can
  be present, and F7 removes the latest model.
- Draco/Meshopt, textures, GLB node transforms, surface placement, model
  caching, manipulation, and per-model persistence are not implemented.
- Cross-platform tests cover the package reader and sender-policy helper.
  Debug and Release x86 builds pass, but Telegram account use and HoloLens
  runtime behavior have not been validated on-device.

## Verification record

- The initial receiver/rendering implementation is on `main` in commit
  `029572f`.
- The current working tree passes:

  ```powershell
  dotnet test tests\HololensHermes.Tests\HololensHermes.Tests.csproj --no-restore
  ```

  Result: 118 passed. These tests exercise package parsing, cube generation,
  and sender-policy logic, not the UWP controller, TDLib network behavior, or
  Direct3D runtime.
- Visual Studio MSBuild Debug x86 and Release x86/.NET Native compilation
  pass. Signed package creation is not verified: the available temporary
  certificate does not match the manifest publisher.
- HoloLens emulator installation and account-level Telegram delivery remain
  unverified; the emulator was not discoverable as a deployment target.

## Recommended implementation order

1. Establish and record the current build, test, Telegram, and device baseline.
2. Complete Phase 1 with a deterministic, untextured cube on a real HoloLens 1.
   Do not begin the model-manager refactor before this device acceptance test.
3. Add one AI generation provider only after the deterministic delivery path
   works end to end.
4. Proceed to model management and spatial placement, then MCP scene control.
   Defer textures, image-to-3D, Blender, and animation until basic rendering is
   reliable.

## Phase 1 — Prove Hermes-to-HoloLens GLB delivery

- [x] Add a local deterministic procedural cube generator that creates and
  validates a package using the headset reader.
- [ ] Integrate the cube tool into the actual Hermes-side preparation flow;
  do not make an AI provider a prerequisite for the first device milestone.
- [ ] Package the generated model with a valid PLAN3 manifest and deliver the
  ZIP as a Telegram document to the existing conversation.
- [ ] Verify on a signed-in HoloLens that TDLib receives and downloads the
  document, the package passes validation, and the model renders.
- [ ] Complete the acceptance test: ask Hermes for a cube or chair and see the
  generated model rendered on HoloLens 1.
- [ ] After that acceptance passes, integrate and test one AI 3D provider.

The receiver-side code exists; the generation/delivery integration and
device-level acceptance test remain outstanding.

- [x] Reject outgoing documents, non-bot chats, and documents from a sender
  other than the selected private bot user.
- [ ] Verify on-device that the selected Hermes bot's TDLib sender identity is
  resolved correctly and a different sender cannot trigger an import.
- [ ] Exercise duplicate deliveries, interrupted downloads, retry behavior,
  and app restart; ensure an incomplete download never becomes a model.

## Phase 2 — General-purpose hologram manager

- [ ] Extract the renderer and supported GLB functionality into a reusable
  model manager, keeping it compatible with the HoloLens 1 UWP/Direct3D stack.
- [ ] Give each model an independently addressable identity and support
  independent position, rotation, and scale.
- [ ] Support selecting and deleting any model, deleting all models, and
  caching validated model packages in `ApplicationData.LocalFolder`.
- [ ] Cache immutable geometry by content hash and share it across model
  instances; do not create duplicate asset-cache entries on repeat delivery.
- [ ] Define and test local-model versus HoloLens-world coordinate conventions
  and unit conversion before exposing transformations to Hermes.
- [ ] Preserve the existing package, geometry, and rendered-dimension bounds;
  add tests for any new format or geometry paths.
- [ ] Set and measure model-count, CPU, GPU-memory, and frame-time budgets on
  HoloLens 1 hardware.
- [ ] Verify the acceptance test: display several models and move them
  independently on the device.

## Phase 3 — Spatial placement and persistence

- [ ] Request spatial-perception access and connect `SpatialMappingService`
  to acquisition and refresh of actual spatial-surface meshes.
- [ ] Cast a ray from the user's gaze through the available mesh and determine
  a valid intersection and surface normal.
- [ ] Detect suitable horizontal surfaces, orient the model to the surface,
  and align its bottom with the placement point.
- [ ] Show a placement preview and require explicit user confirmation before
  committing a placement; retain front placement as a fallback.
- [ ] Add gaze-and-air-tap interaction to select, move, rotate, resize, and
  confirm or cancel a model.
- [ ] Extend anchor persistence to preserve model rotation and associate each
  anchor with model metadata and cached model data.
- [ ] Treat anchors as committed placement: manipulate a temporary preview,
  create the anchor only on confirmation, and replace it when a committed
  model moves to a new permanent location.
- [ ] Restore saved models and anchors after app restart; handle missing,
  invalid, or unavailable anchors without silently placing a model elsewhere.
- [ ] Verify on HoloLens: place a generated model on a real desk, restart the
  app, and restore it in the same mapped space.

## Phase 4 — Hermes scene-control tools

- [ ] Implement and configure a Hermes-side MCP integration; no compatible
  model-generation or scene-control MCP endpoint is currently configured in
  this repository/session.
- [ ] Define an authenticated, versioned tool contract for
  `create_hologram`, `move_hologram`, `rotate_hologram`, `scale_hologram`,
  `remove_hologram`, `list_holograms`, and `get_hologram_status`.
- [ ] Define `create_hologram` as instantiating an already received/cached
  `assetId`; keep model generation and Telegram file delivery separate.
- [ ] Keep model generation/file delivery separate from scene-control
  operations, as required by PLAN3.
- [ ] Decide how Hermes reaches the running headset. Keep Telegram for the
  user conversation and asset delivery; evaluate an authenticated outbound
  WebSocket for synchronous scene commands rather than polling the same bot
  from a second process.
- [ ] Version commands and correlate acknowledgements by operation ID. Report
  `success` only after the headset executes the operation; support queued,
  executing, rejected, failed, and timeout results.
- [ ] Pair/authenticate devices and define disconnect, reconnect, duplicate
  operation, and timeout behavior before exposing tools to Hermes.
- [ ] Add contract and integration tests, including disconnects, invalid model
  IDs, unavailable devices, and rejected operations.
- [ ] Verify the acceptance test: issue natural-language commands to Hermes to
  create a model and manipulate or remove an existing one.

## Phase 5 — Advanced generation

- [ ] Add an image-to-3D flow using photos captured by HoloLens and a selected
  generation service.
- [ ] Add textured GLB support, including bounded texture/image decoding and
  rendering materials and UVs.
- [ ] Evaluate procedural Blender generation and provide a bounded,
  validated output pipeline.
- [ ] Add model previews and progressive refinement if supported by the
  generation service.
- [ ] Treat animation as optional; define supported animation types and
  performance limits before implementing it.
- [ ] Verify text- and photo-driven generation on the complete Hermes-to-
  Telegram-to-HoloLens path.

## Cross-cutting completion and validation

- [ ] Complete the still-applicable spatial-navigation goal from PLAN2 using
  an explicitly structured and validated response. Ordinary conversation text
  must not trigger guidance; require venue resolution, calibration, valid
  routes, available tracking, and clear handling of tracking loss.
- [ ] Add focused tests for new package, manager, placement, persistence, and
  MCP-contract behavior.
- [ ] Keep Debug and Release x86 UWP builds passing, including the .NET Native
  Release build.
- [ ] Measure model download, parsing, GPU memory, frame rate, and scene
  limits on HoloLens 1 hardware.
- [ ] Test Telegram account sign-in, document delivery, interruption/restart,
  and recovery using a non-production test conversation before relying on a
  production Hermes chat.
- [ ] Verify document sender identity and test duplicate/incomplete download
  handling on the device.
- [ ] Document model coordinate frames, supported units, and tested resource
  limits; measure performance rather than treating parser geometry limits as
  a complete device budget.
- [ ] Update README and privacy/documentation material for final data flows,
  permissions, storage, and MCP configuration.

PLAN3 is complete when the acceptance criteria for Phases 1–4 pass on the
target device and the supported Phase 5 features have documented limits and
tests. Animation is optional in PLAN3 and is not required for completion.
