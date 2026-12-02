#!/usr/bin/env python3
"""Deterministic generator + validator for HololensHermes hologram packages.

Builds an uncompressed glTF-2.0 GLB from flat float geometry, wraps it with a
manifest into a ZIP, and validates the result against HologramPackageReader's
rules. No .NET required. Usage:

    python3 hologram_pkg.py [OUT_DIR]

Writes <OUT_DIR>/hermes-cube.zip and hermes-icosa.zip by default (OUT_DIR
defaults to the current directory). Import the helpers instead for other
shapes:

    from hologram_pkg import build_glb, make_package, validate
"""
import struct, hashlib, json, io, zipfile, os, math, sys


def build_glb(positions, normals, indices, color=(0.42, 0.61, 0.95)):
    """positions/normals: flat [x,y,z,...] float lists (normals may be None).
    indices: list of ints (<= 65535). Returns GLB bytes. PITFALL: header
    total_length includes BOTH 8-byte chunk headers.
    """
    has_normals = normals is not None
    pos_b = struct.pack('<%df' % len(positions), *positions)
    nrm_b = struct.pack('<%df' % len(normals), *normals) if has_normals else b''
    idx_b = struct.pack('<%dH' % len(indices), *indices)
    binary = pos_b + nrm_b + idx_b
    pv, nv = len(pos_b), len(pos_b) + len(nrm_b)
    n_vert, n_idx = len(positions) // 3, len(indices)

    attrs = {"POSITION": 0}
    accs = [{"bufferView": 0, "componentType": 5126, "count": n_vert,
             "type": "VEC3",
             "min": [min(positions[i::3]) for i in range(3)],
             "max": [max(positions[i::3]) for i in range(3)]}]
    views = [{"buffer": 0, "byteOffset": 0, "byteLength": pv, "target": 34962}]
    if has_normals:
        attrs["NORMAL"] = 1
        accs.append({"bufferView": 1, "componentType": 5126,
                    "count": n_vert, "type": "VEC3"})
        views.append({"buffer": 0, "byteOffset": pv, "byteLength": nv - pv,
                     "target": 34962})
    accs.append({"bufferView": len(views), "componentType": 5123,
                "count": n_idx, "type": "SCALAR"})
    views.append({"buffer": 0, "byteOffset": nv, "byteLength": len(idx_b),
                 "target": 34963})

    gltf = {
        "asset": {"version": "2.0"}, "scene": 0,
        "scenes": [{"nodes": [0]}], "nodes": [{"mesh": 0}],
        "buffers": [{"byteLength": len(binary)}],
        "bufferViews": views, "accessors": accs,
        "materials": [{"pbrMetallicRoughness": {
            "baseColorFactor": [color[0], color[1], color[2], 1.0]}}],
        "meshes": [{"primitives": [{"attributes": attrs,
                                     "indices": len(views) - 1,
                                     "mode": 4, "material": 0}]}],
    }
    js = json.dumps(gltf, separators=(',', ':')).encode()
    js += b'\x00' * ((4 - len(js) % 4) % 4)
    bin_ = binary + b'\x00' * ((4 - len(binary) % 4) % 4)
    # 12 (GLB header) + 8 (JSON chunk hdr) + len(JSON) + 8 (BIN chunk hdr)
    # + len(BIN). total_length MUST equal the resulting byte length.
    out = struct.pack('<III', 0x46546C67, 2, 12 + 8 + len(js) + 8 + len(bin_))
    out += struct.pack('<II', len(js), 0x4E4F534A) + js
    out += struct.pack('<II', len(bin_), 0x004E4942) + bin_
    return out


def validate(glb, manifest, pkg):
    """Mirror of HologramPackageReader's gates. Returns an error string, or
    None if the package would be accepted."""
    if len(pkg) > 10 * 1024 * 1024: return "package > 10 MiB"
    if len(glb) > 8 * 1024 * 1024: return "GLB > 8 MiB"
    if manifest.get("schemaVersion") != 1: return "schemaVersion"
    for f in ("assetId", "name", "format", "units", "sha256"):
        if f not in manifest: return "missing " + f
    aid = manifest["assetId"]
    if not (aid and len(aid) <= 64
            and all(c.isalnum() or c in '-_.' for c in aid)): return "bad assetId"
    if not (0 < len(manifest["name"]) <= 120): return "bad name"
    if manifest["format"].lower() != "glb" or manifest["units"].lower() != "meters":
        return "format/units"
    if manifest.get("placement", "front") not in ("front", "surface"): return "placement"
    if not (0.05 <= manifest.get("recommendedScale", 1) <= 10): return "scale"
    if hashlib.sha256(glb).hexdigest() != manifest["sha256"]: return "sha256"
    if len(glb) < 20 or struct.unpack_from('<I', glb, 0)[0] != 0x46546C67 \
       or struct.unpack_from('<I', glb, 4)[0] != 2 \
       or struct.unpack_from('<I', glb, 8)[0] != len(glb): return "glb header"
    off, j, binb = 12, None, None
    while off < len(glb):
        ln = struct.unpack_from('<I', glb, off)[0]
        ty = struct.unpack_from('<I', glb, off + 4)[0]
        off += 8
        if ln > len(glb) - off or ln % 4: return "chunk"
        if ty == 0x4E4F534A:
            j = json.loads(glb[off:off + ln].rstrip(b'\x00 ')); off += ln
        elif ty == 0x004E4942:
            binb = glb[off:off + ln]; off += ln
        else:
            return "unknown chunk"
    if j is None or binb is None: return "missing chunk"
    if j["asset"]["version"] != "2.0": return "gltf 2.0"
    if any(e in ("KHR_draco_mesh_compression", "EXT_meshopt_compression")
          for e in j.get("extensionsUsed", [])): return "compressed"
    bufs = j.get("buffers", [])
    if len(bufs) != 1 or "uri" in bufs[0] or bufs[0].get("byteLength", 0) <= 0 \
       or bufs[0]["byteLength"] > len(binb): return "buffer"
    accs = j.get("accessors", []) or []
    tv = ti = 0
    for m in j.get("meshes", []) or []:
        for p in m.get("primitives", []) or []:
            if p.get("mode", 4) != 4: return "not triangles"
            if "POSITION" not in p.get("attributes", {}): return "no POSITION"
            a = accs[p["attributes"]["POSITION"]]
            if a["componentType"] != 5126 or a["type"] != "VEC3": return "POSITION accessor"
            tv += a["count"]
            ia = p.get("indices")
            ti += (accs[ia]["count"] if ia is not None else a["count"])
            if tv > 60000: return "vertex limit"
            if ti > 180000: return "index limit"
    if tv == 0: return "no geometry"
    if ti % 3: return "index count"
    if tv > 65535: return "16-bit index limit"
    return None


def make_package(name, asset_id, positions, normals, indices, scale=1.0,
                 placement="front", color=None):
    """Build GLB + manifest + ZIP; raises SystemExit if it fails validate().
    Returns (zip_bytes, manifest, glb_bytes)."""
    glb = build_glb(positions, normals, indices, color or (0.42, 0.61, 0.95))
    manifest = {"schemaVersion": 1, "assetId": asset_id, "name": name,
                "format": "glb", "units": "meters", "recommendedScale": scale,
                "placement": placement, "sha256": hashlib.sha256(glb).hexdigest()}
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, 'w', zipfile.ZIP_DEFLATED) as z:
        z.writestr("manifest.json", json.dumps(manifest, separators=(',', ':')))
        z.writestr("model.glb", glb)
    pkg = buf.getvalue()
    err = validate(glb, manifest, pkg)
    if err:
        raise SystemExit("VALIDATION FAILED (%s): %s" % (name, err))
    return pkg, manifest, glb


# ---------------------------------------------------------------------------
# Demo geometry (edit / replace for other shapes)
# ---------------------------------------------------------------------------
def cube_mesh():
    v = [(-0.5, -0.5, 0.5), (0.5, -0.5, 0.5), (0.5, 0.5, 0.5), (-0.5, 0.5, 0.5),
         (0.5, -0.5, -0.5), (-0.5, -0.5, -0.5), (-0.5, 0.5, -0.5), (0.5, 0.5, -0.5)]
    tris = [(0, 1, 2), (0, 2, 3),          # +Z
            (0, 1, 5), (0, 5, 4),          # -Y
            (1, 2, 7), (1, 7, 4),          # +X
            (2, 3, 6), (2, 6, 7),          # +Y
            (4, 5, 6), (4, 6, 7),          # -Z
            (0, 3, 6), (0, 6, 5)]          # -X
    pos, idx = [], []
    for (a, b, c) in tris:
        for x in (a, b, c):
            pos += list(v[x]); idx.append(x)
    return pos, None, idx


def icosahedron_mesh():
    t = (1 + 5 ** 0.5) / 2
    r = math.sqrt(1 + t * t)  # circumradius of the raw (±1,±t) coords
    raw = [(-1, t, 0), (1, t, 0), (-1, -t, 0), (1, -t, 0), (0, -1, t), (0, 1, t),
           (0, -1, -t), (0, 1, -t), (t, 0, -1), (t, 0, 1), (-t, 0, -1), (-t, 0, 1)]
    # scale so the icosahedron fits ~[-0.5,0.5] on each axis
    v12 = [(x / r * 0.5, y / r * 0.5, z / r * 0.5) for (x, y, z) in raw]
    facets = [(0, 11, 5), (0, 5, 1), (0, 1, 7), (0, 7, 10), (0, 10, 11),
              (1, 5, 9), (5, 11, 4), (11, 10, 2), (10, 7, 6), (7, 1, 8),
              (3, 9, 4), (3, 4, 6), (3, 6, 8), (3, 8, 9), (4, 9, 5),
              (2, 4, 11), (6, 2, 10), (8, 6, 7), (9, 8, 1), (11, 9, 5),
              (2, 10, 6)]
    pos, idx = [], []
    for f in facets:
        for x in f:
            pos += list(v12[x]); idx.append(x)
    return pos, None, idx


def main():
    out_dir = sys.argv[1] if len(sys.argv) > 1 else os.getcwd()
    os.makedirs(out_dir, exist_ok=True)
    jobs = [
        ("Procedural cube", "hermes-cube-1m", cube_mesh(), 1.0, "front",
         (0.42, 0.61, 0.95), "hermes-cube.zip"),
        ("Icosahedron", "hermes-icosa-1m", icosahedron_mesh(), 1.0, "front",
         (0.95, 0.55, 0.25), "hermes-icosa.zip"),
    ]
    for name, asset_id, (pos, nrm, idx), scale, placement, color, fname in jobs:
        pkg, man, glb = make_package(name, asset_id, pos, nrm, idx, scale,
                                     placement, color)
        with open(os.path.join(out_dir, fname), "wb") as f:
            f.write(pkg)
        print("%s: pkg %d B, glb %d B, %d verts, %d indices" %
              (fname, len(pkg), len(glb), len(pos) // 3, len(idx)))
    print("all packages validated against HologramPackageReader rules: OK")


if __name__ == "__main__":
    main()
