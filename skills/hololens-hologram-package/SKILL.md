---
name: hololens-hologram-package
description: Build and send 3D hologram ZIP packages to the HololensHermes HoloLens 1 app.
version: 1
author: Hummern agent (Hermes)
license: MIT
metadata:
  hermes:
    tags: [hololens, glb, gltf, hologram, telegram, holo-hermes]
    related_skills: []
---

# HoloLens hologram packages (HololensHermes)

The HoloLens 1 app (`turbolego/HololensHermes`, UWP + TDLib Telegram client)
imports 3D models as `.zip` Telegram documents. A valid package is a ZIP with
`manifest.json` + `model.glb` (optional, ignored `preview.png`). Build it so it
passes `Services/HologramPackageReader.cs` on the first try — the app is strict
on every rule and rejects the package otherwise.

- Exact reader rule table: `references/glb-constraints.md`
- Working generator + validator, no .NET SDK required: `scripts/hologram_pkg.py`
  (run `python3 hologram_pkg.py <out_dir>`, or import `build_glb` /
  `make_package` / `validate`).

## When to use
- Told to "send a 3D model hologram to the HoloLens 1" or to build a hologram
  package for this app.
- You need a `.zip` that the app's `HologramPackageReader` will accept.

## Hard limits (reader rejects on ANY of these)
- ZIP <= 10 MiB; `model.glb` <= 8 MiB.
- <= 60,000 vertices; <= 180,000 triangle indices; 16-bit index values.
- Scaled max dimension <= 10 m; `recommendedScale` in [0.05, 10].
- GLB must be **uncompressed glTF 2.0**: single embedded binary buffer (no
  `uri`), triangle-list primitives only, float (5126) VEC3 POSITION, optional
  float VEC3 NORMAL, flat PBR `baseColorFactor` color.
- NO node transforms, NO textures, NO Draco/Meshopt, NO sparse accessors,
  NO multiple buffers, NO external resources.

## Procedure
1. Produce geometry as flat float lists: `positions`, `normals` (or `None`),
   `indices`. Omitting NORMAL is fine — the reader computes normals from
   triangle faces (same as the repo's `Tools/HologramPackageTool` cube GLB).
2. Build the GLB binary (`build_glb`). Pitfall: the header `total_length`
   field = 12 + 8 + len(JSON chunk) + 8 + len(BINARY chunk) — both 8-byte
   chunk headers count. The reader asserts `total_length` == file byte length.
3. Compute SHA-256 over the EXACT GLB bytes that go into the ZIP (after 4-byte
   chunk padding) and store it in `manifest.json` `sha256`.
4. Write `manifest.json`: `schemaVersion: 1`, `assetId` (<= 64 chars,
   `[A-Za-z0-9.-_]`), `name` (<= 120), `format: "glb"`, `units: "meters"`,
   `recommendedScale` (0.05-10), `placement` `front`|`surface`, `sha256`.
5. ZIP `manifest.json` + `model.glb`, run the script's `validate()` to mirror
   the reader before shipping. Definitive checks:
   - `dotnet test tests/HololensHermes.Tests/HololensHermes.Tests.csproj
     --filter "FullyQualifiedName~Hologram"` (links the real reader; cross-platform), or
   - compile `Models/HologramPackage.cs` + `Services/HologramPackageReader.cs`
     into a tiny net8.0 console harness and call `HologramPackageReader.Read`
     on your ZIP.
   The repo also ships `Tools/HologramPackageTool` (`... cube out.zip`) with a
   validated reference cube.
6. Deliver the ZIP as a Telegram document. The app imports ONLY ZIPs whose
   sender is the selected private chat's **bot user**
   (`Services/HologramSenderPolicy.cs`: incoming only, `senderUserId` ==
   selected bot). The checksum is integrity, not authentication — the sender
   gate is separate. If you do not know which bot the app selected, confirm
   before sending. (Hermes agents can send it with a `MEDIA:` document
   directive in the selected bot chat.)

## Notes
- `placement: "surface"` is accepted but the current renderer falls back to
  front placement (~1.35 m ahead of the head, lowered by min(0.7, height/2)).
  Max 8 live models; **F7** removes the newest. No move/rotate gestures, no
  persistent anchors yet.
- Keep models small (hundreds of triangles): the renderer is a flat-color
  triangle-list blit, not a full glTF engine.

## Voice command loop (HoloLens 1)
- **Inbound (voice command):** **F4** (or air-tap the *Voice* gesture)
  records up to 30 s and sends an OGG/Opus 48 kHz mono voice note
  (`telegram-<guid>.ogg`) to the selected bot. The app does not transcribe
  it — the agent side must.
- **Agent-side transcription:** download the voice note (Bot API `getFile` or
  the message attachment) and transcribe it, e.g. with faster-whisper on the
  gateway host (`tiny` int8 is a safe default; `base`/`small` are better and
  download on first use). `ffmpeg` handles OGG→WAV if needed.
- **Voice reply:** send a plain **text** message. The app auto-speaks
  incoming text with the Windows system TTS
  (`Windows.Media.SpeechSynthesis.SpeechSynthesizer` → `MediaPlayer`);
  **Escape** cancels speech. Inbound TTS **audio files are NOT played** —
  text is the voice-reply mechanism, so do not attach OGG/MP3 and expect it
  to be heard on the headset.
- **Hologram inside the loop:** send the text message (spoken) plus the ZIP
  document (`MEDIA:`). A document message is never spoken (only text
  messages are), so pair the two: the text announces the model, the ZIP
  renders it ~1.35 m ahead. **F7** removes the newest model.
