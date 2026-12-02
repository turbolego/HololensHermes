# HologramPackageReader rules (exact)

Distilled from `HololensHermes/Services/HologramPackageReader.cs`. The app is
strict on every one of these; any violation rejects the package. Use this as
the checklist before shipping a ZIP.

## Archive (ZIP) gates
- 2-3 entries, named exactly `manifest.json`, `model.glb`, and optionally
  `preview.png`. Anything else (incl. `../` traversal) => reject.
- `manifest.json` <= 16 KiB; `model.glb` <= 8 MiB; `preview.png` <= 1 MiB.
- Total expanded bytes <= 16 KiB + 8 MiB + 1 MiB.
- Whole ZIP <= 10 MiB (`MaxPackageBytes`).
- Each entry non-empty; declared length matches actual bytes.

## Manifest JSON gates
- Must be valid JSON with NO duplicate property names.
- Required keys: `schemaVersion` (must be 1), `assetId`, `name`, `format`,
  `units`, `sha256`. Optional: `recommendedScale` (default 1), `placement`
  (default "front").
- `assetId`: <= 64 chars, only [A-Za-z0-9 - _ .].
- `name`: non-empty, <= 120 chars.
- `format` == "glb" (case-insens); `units` == "meters" (case-insens).
- `sha256`: 64 hex chars, must equal SHA-256 of the exact `model.glb` bytes.
- `placement`: "front" or "surface" only.
- `recommendedScale`: finite, in [0.05, 10].

## GLB / glTF gates (uncompressed glTF 2.0)
- GLB magic `0x46546C67` ("glTF"), version 2, and header total_length field
  MUST equal the actual GLB file byte length.
- JSON chunk first (0x4E4F534A), then binary chunk (0x004E4942); each chunk
  length is a multiple of 4 and within bounds.
- glTF `asset.version` == "2.0".
- No `KHR_draco_mesh_compression` / `EXT_meshopt_compression` extensions
  (global or per-view/per-primitive).
- Exactly ONE buffer, embedded (no `uri`), `byteLength` > 0 and <= binary size.
- One single binary buffer only (no external buffers, no multiple buffers).
- No sparse accessors.
- Primitives: triangle-list only (`mode` 4 or absent). POSITION attribute
  required; POSITION accessor must be float (5126) VEC3; optional NORMAL
  accessor must be float VEC3 and its count must equal POSITION count.
- Indices: unsigned SCALAR accessor (5121/5123/5125).
- Total vertices <= 60,000; total index count <= 180,000 and a multiple of 3.
- 16-bit index limit: no index may exceed 65,535 (renderer uses 16-bit).
- No non-finite (NaN/Inf) vertex floats; |coordinate| <= 100 m.
- After scaling by `recommendedScale`, max dimension <= 10 m.
- Must contain at least one renderable triangle.
- Buffer views must reference buffer 0; stride/accessor offsets within view
  bounds (stride <= 252, byteStride defaults to element size).

## After parse (renderer behavior)
- Mesh is re-centered at its AABB center; normals recomputed if absent
  (per-face cross product, averaged).
- Scaled by `recommendedScale` and placed ~1.35 m ahead of the head.
- Max 8 live holograms; F7 removes the newest. `surface` placement falls
  back to front placement in the current renderer.
