# PLAN3 Remaining Work

This checklist records what is still required to complete [PLAN3.md](./PLAN3.md).
The HoloLens application already has a first receiver/rendering slice, but the
full PLAN3 acceptance criteria have not been verified end to end.

## Current baseline

- TDLib recognizes incoming ZIP documents in the selected chat and downloads
  eligible attachments.
- The package reader enforces archive and geometry limits, validates the
  manifest and SHA-256 checksum, and parses embedded, uncompressed GLB 2.0
  triangle geometry.
- Direct3D renders imported models in front of the user. Multiple models can
  be present, and F7 removes the latest model.
- Draco/Meshopt, textures, GLB node transforms, surface placement, model
  caching, manipulation, and per-model persistence are not implemented.
- Cross-platform tests cover the package reader. Debug and Release x86 builds
  pass, but Telegram account use and HoloLens runtime behavior have not been
  validated on-device.

## Phase 1 — Prove AI-generated GLB delivery

- [ ] Configure the existing Hermes deployment to generate a simple,
  untextured GLB through Meshy, Tripo, or another selected generator.
- [ ] Package the generated model with a valid PLAN3 manifest and deliver the
  ZIP as a Telegram document to the existing conversation.
- [ ] Verify on a signed-in HoloLens that TDLib receives and downloads the
  document, the package passes validation, and the model renders.
- [ ] Complete the acceptance test: ask Hermes for a cube or chair and see the
  generated model rendered on HoloLens 1.

The receiver-side code exists; the generation/delivery integration and
device-level acceptance test remain outstanding.

## Phase 2 — General-purpose hologram manager

- [ ] Extract the renderer and supported GLB functionality into a reusable
  model manager, keeping it compatible with the HoloLens 1 UWP/Direct3D stack.
- [ ] Give each model an independently addressable identity and support
  independent position, rotation, and scale.
- [ ] Support selecting and deleting any model, deleting all models, and
  caching validated model packages in `ApplicationData.LocalFolder`.
- [ ] Preserve the existing package, geometry, and rendered-dimension bounds;
  add tests for any new format or geometry paths.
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
- [ ] Restore saved models and anchors after app restart; handle missing,
  invalid, or unavailable anchors without silently placing a model elsewhere.
- [ ] Verify on HoloLens: place a generated model on a real desk, restart the
  app, and restore it in the same mapped space.

## Phase 4 — Hermes scene-control tools

- [ ] Implement and configure a Hermes-side MCP integration; no compatible
  model-generation or scene-control MCP endpoint is currently configured in
  this repository/session.
- [ ] Define an authenticated, versioned tool contract for
  `create_hologram`, `move_hologram`, `remove_hologram`, and
  `list_holograms`.
- [ ] Keep model generation/file delivery separate from scene-control
  operations, as required by PLAN3.
- [ ] Connect tool requests to the running HoloLens scene with explicit
  correlation IDs, operation status, and actionable error reporting.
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

- [ ] Add focused tests for new package, manager, placement, persistence, and
  MCP-contract behavior.
- [ ] Keep Debug and Release x86 UWP builds passing, including the .NET Native
  Release build.
- [ ] Measure model download, parsing, GPU memory, frame rate, and scene
  limits on HoloLens 1 hardware.
- [ ] Test Telegram account sign-in, document delivery, interruption/restart,
  and recovery using a non-production test conversation before relying on a
  production Hermes chat.
- [ ] Update README and privacy/documentation material for final data flows,
  permissions, storage, and MCP configuration.

PLAN3 is complete when the acceptance criteria for Phases 1–4 pass on the
target device and the supported Phase 5 features have documented limits and
tests. Animation is optional in PLAN3 and is not required for completion.
