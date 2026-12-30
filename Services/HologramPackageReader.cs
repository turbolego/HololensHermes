using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using HololensHermes.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HololensHermes.Services
{
    public static class HologramPackageReader
    {
        public const int MaxPackageBytes = 10 * 1024 * 1024;
        public const int MaxModelBytes = 8 * 1024 * 1024;
        private const int MaxManifestBytes = 16 * 1024;
        private const int MaxPreviewBytes = 1024 * 1024;
        private const int MaxExpandedBytes = MaxManifestBytes + MaxModelBytes + MaxPreviewBytes;
        private const int MaxVertexCount = 60000;
        private const int MaxIndexCount = 180000;
        private const float MaxCoordinateMeters = 100f;
        private const float MaxRenderedDimensionMeters = 10f;

        private sealed class MeshData
        {
            public Vector3[] Positions;
            public Vector3[] Normals;
            public Vector3[] Colors;
            public ushort[] Indices;
            public Vector3 BoundsMeters;
        }

        private sealed class ManifestData
        {
            public string AssetId;
            public string Name;
            public string Sha256;
            public string Placement;
            public float RecommendedScale;
            public Vector3? RoomMapCenter;
            public bool IsRoomMap;
            public bool IsComplete;
            public int SurfaceCount;
            public int TriangleCount;
            public int CoverageMask;
            public string FrameId;
            public PlacementRequest PlacementRequest;
        }

        public static HologramPackage Read(byte[] archiveBytes)
        {
            if (archiveBytes == null || archiveBytes.Length == 0 || archiveBytes.Length > MaxPackageBytes)
                throw new InvalidDataException("The hologram package is empty or exceeds the size limit.");

            byte[] manifestBytes = null;
            byte[] modelBytes = null;
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long expandedBytes = 0;

            try
            {
                using (var stream = new MemoryStream(archiveBytes, false))
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, false))
                {
                    if (archive.Entries.Count < 2 || archive.Entries.Count > 3)
                        throw new InvalidDataException("The hologram archive must contain a manifest and one GLB model.");

                    foreach (var entry in archive.Entries)
                    {
                        if (!names.Add(entry.FullName))
                            throw new InvalidDataException("The hologram archive contains duplicate file names.");
                        if (entry.FullName != "manifest.json" && entry.FullName != "model.glb" &&
                            entry.FullName != "preview.png")
                            throw new InvalidDataException("The hologram archive contains an unsupported file path.");

                        var limit = entry.FullName == "manifest.json" ? MaxManifestBytes :
                            entry.FullName == "model.glb" ? MaxModelBytes : MaxPreviewBytes;
                        if (entry.Length <= 0 || entry.Length > limit)
                            throw new InvalidDataException("A hologram archive entry is empty or exceeds its size limit.");

                        expandedBytes += entry.Length;
                        if (expandedBytes > MaxExpandedBytes)
                            throw new InvalidDataException("The hologram archive expands beyond the size limit.");

                        var contents = ReadEntry(entry, limit);
                        if (entry.FullName == "manifest.json") manifestBytes = contents;
                        else if (entry.FullName == "model.glb") modelBytes = contents;
                    }
                }
            }
            catch (InvalidDataException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new InvalidDataException("The hologram archive could not be read.", ex);
            }

            if (manifestBytes == null || modelBytes == null)
                throw new InvalidDataException("The hologram archive is missing manifest.json or model.glb.");

            var manifest = ReadManifest(manifestBytes);
            if (!string.Equals(manifest.Sha256, Sha256(modelBytes), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The GLB checksum does not match the manifest.");

            var mesh = ParseGlb(modelBytes);
            var scaledBounds = mesh.BoundsMeters * manifest.RecommendedScale;
            if (Math.Max(scaledBounds.X, Math.Max(scaledBounds.Y, scaledBounds.Z)) > MaxRenderedDimensionMeters)
                throw new InvalidDataException("The scaled GLB exceeds the maximum hologram dimensions.");
            return new HologramPackage(manifest.AssetId, manifest.Name, manifest.RecommendedScale,
                manifest.Placement, mesh.Positions, mesh.Normals, mesh.Colors, mesh.Indices, mesh.BoundsMeters,
                manifest.RoomMapCenter, manifest.IsRoomMap, manifest.IsComplete,
                manifest.SurfaceCount, manifest.TriangleCount, manifest.PlacementRequest,
                manifest.CoverageMask, manifest.FrameId);
        }

        private static byte[] ReadEntry(ZipArchiveEntry entry, int limit)
        {
            using (var input = entry.Open())
            using (var output = new MemoryStream((int)entry.Length))
            {
                var buffer = new byte[8192];
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) != 0)
                {
                    if (output.Length + read > limit)
                        throw new InvalidDataException("A hologram archive entry exceeds its size limit.");
                    output.Write(buffer, 0, read);
                }
                if (output.Length != entry.Length)
                    throw new InvalidDataException("A hologram archive entry was truncated.");
                return output.ToArray();
            }
        }

        private static ManifestData ReadManifest(byte[] bytes)
        {
            JObject root;
            try
            {
                root = JObject.Parse(Encoding.UTF8.GetString(bytes), new JsonLoadSettings
                {
                    DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error
                });
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("The hologram manifest is not valid JSON.", ex);
            }

            var schemaVersion = root["schemaVersion"] == null ? 0 : root["schemaVersion"].Value<int>();
            if (schemaVersion != 1)
                throw new InvalidDataException("The hologram manifest schema version is not supported.");
            var assetId = RequiredString(root, "assetId");
            var name = RequiredString(root, "name");
            var format = RequiredString(root, "format");
            var units = RequiredString(root, "units");
            var sha256 = RequiredString(root, "sha256");
            var placement = root["placement"] == null ? "front" : RequiredString(root, "placement");
            var roomMapToken = root["roomMap"] as JObject;
            var isRoomMap = roomMapToken != null &&
                string.Equals(roomMapToken["type"]?.Value<string>(), "room-map",
                    StringComparison.OrdinalIgnoreCase);
            Vector3? roomMapCenter = null;
            if (isRoomMap && roomMapToken?["center"] is JArray centerToken && centerToken.Count == 3)
            {
                try
                {
                    roomMapCenter = new Vector3(
                        centerToken[0].Value<float>(),
                        centerToken[1].Value<float>(),
                        centerToken[2].Value<float>());
                }
                catch (Exception)
                {
                    throw new InvalidDataException("The room map center is invalid.");
                }
            }
            var isComplete = isRoomMap && roomMapToken?["complete"] != null &&
                roomMapToken["complete"].Value<bool>();
            var surfaceCount = isRoomMap && roomMapToken?["surfaceCount"] != null
                ? roomMapToken["surfaceCount"].Value<int>() : 0;
            var triangleCount = isRoomMap && roomMapToken?["triangleCount"] != null
                ? roomMapToken["triangleCount"].Value<int>() : 0;
            var coverageMask = isRoomMap && roomMapToken?["coverageMask"] != null
                ? roomMapToken["coverageMask"].Value<int>() : 0;
            var frameId = isRoomMap && roomMapToken?["frameId"] is JToken frameToken &&
                frameToken.Type == JTokenType.String
                ? frameToken.Value<string>()
                : null;
            var placementRequest = PlacementRequest.TryParse(root);

            if (!IsValidIdentifier(assetId) || name.Length > 120 || string.IsNullOrWhiteSpace(name))
                throw new InvalidDataException("The hologram manifest has an invalid asset ID or name.");
            if (!string.Equals(format, "glb", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(units, "meters", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Only GLB models measured in meters are supported.");
            if (sha256.Length != 64 || !sha256.All(Uri.IsHexDigit))
                throw new InvalidDataException("The hologram manifest checksum is invalid.");
            if (!string.Equals(placement, "front", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(placement, "surface", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The hologram placement setting is not supported.");

            float scale = 1f;
            if (root["recommendedScale"] != null)
            {
                if (root["recommendedScale"].Type != JTokenType.Float &&
                    root["recommendedScale"].Type != JTokenType.Integer)
                    throw new InvalidDataException("The recommended model scale must be numeric.");
                scale = root["recommendedScale"].Value<float>();
            }
            if (!IsFinite(scale) || scale < 0.05f || scale > 10f)
                throw new InvalidDataException("The recommended model scale is outside the supported range.");

            return new ManifestData
            {
                AssetId = assetId,
                Name = name,
                Sha256 = sha256,
                Placement = placement,
                RecommendedScale = scale,
                RoomMapCenter = roomMapCenter,
                IsRoomMap = isRoomMap,
                IsComplete = isComplete,
                SurfaceCount = surfaceCount,
                TriangleCount = triangleCount,
                CoverageMask = Math.Max(0, Math.Min(255, coverageMask)),
                FrameId = frameId,
                PlacementRequest = placementRequest
            };
        }

        private static string RequiredString(JObject root, string property)
        {
            var token = root[property];
            if (token == null || token.Type != JTokenType.String)
                throw new InvalidDataException("The hologram manifest is missing " + property + ".");
            return token.Value<string>().Trim();
        }

        private static bool IsValidIdentifier(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 64) return false;
            foreach (var character in value)
                if (!char.IsLetterOrDigit(character) && character != '-' && character != '_' && character != '.')
                    return false;
            return true;
        }

        private static string Sha256(byte[] bytes)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", string.Empty);
        }

        private static MeshData ParseGlb(byte[] bytes)
        {
            if (bytes.Length < 20 || ReadUInt32(bytes, 0) != 0x46546C67 ||
                ReadUInt32(bytes, 4) != 2 || ReadUInt32(bytes, 8) != bytes.Length)
                throw new InvalidDataException("The model is not a valid GLB 2.0 file.");

            JObject root = null;
            byte[] binary = null;
            int offset = 12;
            while (offset < bytes.Length)
            {
                if (bytes.Length - offset < 8)
                    throw new InvalidDataException("The GLB contains a truncated chunk header.");
                var length = ReadUInt32(bytes, offset);
                var type = ReadUInt32(bytes, offset + 4);
                offset += 8;
                if (length > int.MaxValue || length > bytes.Length - offset || (length & 3) != 0)
                    throw new InvalidDataException("The GLB contains an invalid chunk length.");
                var chunkLength = (int)length;
                if (type == 0x4E4F534A)
                {
                    if (root != null || offset != 20)
                        throw new InvalidDataException("The GLB contains an unexpected JSON chunk.");
                    try
                    {
                        var json = Encoding.UTF8.GetString(bytes, offset, chunkLength).TrimEnd('\0', ' ', '\t', '\r', '\n');
                        root = JObject.Parse(json, new JsonLoadSettings
                        {
                            DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error
                        });
                    }
                    catch (JsonException ex)
                    {
                        throw new InvalidDataException("The GLB JSON chunk is invalid.", ex);
                    }
                }
                else if (type == 0x004E4942)
                {
                    if (root == null || binary != null)
                        throw new InvalidDataException("The GLB contains an unexpected binary chunk.");
                    binary = new byte[chunkLength];
                    Buffer.BlockCopy(bytes, offset, binary, 0, chunkLength);
                }
                offset += chunkLength;
            }

            if (root == null || binary == null)
                throw new InvalidDataException("The GLB is missing its JSON or binary chunk.");
            return ParseMesh(root, binary);
        }

        private static MeshData ParseMesh(JObject root, byte[] binary)
        {
            if (root["asset"]?["version"] == null ||
                root["asset"]["version"].Value<string>() != "2.0")
                throw new InvalidDataException("Only glTF 2.0 models are supported.");
            RejectCompressedExtensions(root);

            var buffers = root["buffers"] as JArray;
            var views = root["bufferViews"] as JArray;
            var accessors = root["accessors"] as JArray;
            var meshes = root["meshes"] as JArray;
            var buffer = buffers != null && buffers.Count == 1 ? buffers[0] as JObject : null;
            if (buffer == null || buffer["uri"] != null ||
                buffer["byteLength"] == null || buffer["byteLength"].Value<int>() <= 0 ||
                buffer["byteLength"].Value<int>() > binary.Length ||
                views == null || accessors == null || meshes == null || meshes.Count == 0)
                throw new InvalidDataException("The GLB does not contain one embedded mesh buffer.");
            foreach (var viewToken in views)
            {
                var view = viewToken as JObject;
                if (view == null)
                    throw new InvalidDataException("The GLB contains an invalid buffer view.");
                if (view["extensions"]?["EXT_meshopt_compression"] != null)
                    throw new InvalidDataException("Meshopt-compressed GLB models are not supported yet.");
            }

            var positions = new List<Vector3>();
            var normals = new List<Vector3>();
            var colors = new List<Vector3>();
            var indices = new List<ushort>();
            foreach (var mesh in meshes)
            {
                var primitives = mesh["primitives"] as JArray;
                if (primitives == null) continue;
                foreach (var primitiveToken in primitives)
                {
                    var primitive = primitiveToken as JObject;
                    if (primitive == null || primitive["mode"] != null && primitive["mode"].Value<int>() != 4)
                        throw new InvalidDataException("Only triangle-list GLB primitives are supported.");
                    if (primitive["extensions"]?["KHR_draco_mesh_compression"] != null)
                        throw new InvalidDataException("Draco-compressed GLB models are not supported yet.");
                    var attributes = primitive["attributes"] as JObject;
                    if (attributes == null || attributes["POSITION"] == null)
                        throw new InvalidDataException("A GLB primitive is missing vertex positions.");

                    var localPositions = ReadVector3(attributes["POSITION"].Value<int>(), accessors, views, binary);
                    if (localPositions.Length == 0 || positions.Count + localPositions.Length > MaxVertexCount)
                        throw new InvalidDataException("The GLB exceeds the vertex limit.");
                    var localIndices = primitive["indices"] == null
                        ? CreateSequentialIndices(localPositions.Length)
                        : ReadIndices(primitive["indices"].Value<int>(), accessors, views, binary);
                    if (localIndices.Length < 3 || localIndices.Length % 3 != 0 ||
                        indices.Count + localIndices.Length > MaxIndexCount)
                        throw new InvalidDataException("The GLB has an invalid or oversized triangle index list.");
                    foreach (var index in localIndices)
                        if (index >= localPositions.Length)
                            throw new InvalidDataException("The GLB references a vertex outside its primitive.");

                    Vector3[] localNormals = null;
                    if (attributes["NORMAL"] != null)
                    {
                        localNormals = ReadVector3(attributes["NORMAL"].Value<int>(), accessors, views, binary);
                        if (localNormals.Length != localPositions.Length)
                            throw new InvalidDataException("The GLB normal and position counts do not match.");
                        for (int i = 0; i < localNormals.Length; i++)
                        {
                            var lengthSquared = localNormals[i].LengthSquared();
                            localNormals[i] = IsFinite(lengthSquared) && lengthSquared > 0.000001f
                                ? Vector3.Normalize(localNormals[i]) : Vector3.UnitY;
                        }
                    }
                    else
                        localNormals = CalculateNormals(localPositions, localIndices);

                    var color = ReadMaterialColor(root, primitive);
                    var baseVertex = positions.Count;
                    positions.AddRange(localPositions);
                    normals.AddRange(localNormals);
                    for (int i = 0; i < localPositions.Length; i++) colors.Add(color);
                    foreach (var index in localIndices)
                    {
                        var absolute = baseVertex + (long)index;
                        if (absolute > ushort.MaxValue)
                            throw new InvalidDataException("The GLB exceeds the renderer's 16-bit index limit.");
                        indices.Add((ushort)absolute);
                    }
                }
            }
            if (positions.Count == 0 || indices.Count == 0)
                throw new InvalidDataException("The GLB does not contain renderable triangle geometry.");

            var minimum = positions[0];
            var maximum = positions[0];
            foreach (var position in positions)
            {
                if (!IsFinite(position.X) || !IsFinite(position.Y) || !IsFinite(position.Z) ||
                    Math.Abs(position.X) > MaxCoordinateMeters || Math.Abs(position.Y) > MaxCoordinateMeters ||
                    Math.Abs(position.Z) > MaxCoordinateMeters)
                    throw new InvalidDataException("The GLB contains a non-finite or out-of-range vertex.");
                minimum = Vector3.Min(minimum, position);
                maximum = Vector3.Max(maximum, position);
            }

            var bounds = maximum - minimum;
            var center = (minimum + maximum) * 0.5f;
            for (int i = 0; i < positions.Count; i++) positions[i] -= center;
            return new MeshData
            {
                Positions = positions.ToArray(),
                Normals = normals.ToArray(),
                Colors = colors.ToArray(),
                Indices = indices.ToArray(),
                BoundsMeters = bounds
            };
        }

        private static void RejectCompressedExtensions(JObject root)
        {
            var extensions = root["extensionsUsed"] as JArray;
            if (extensions == null) return;
            foreach (var extension in extensions)
                if (extension.Type == JTokenType.String &&
                    (extension.Value<string>() == "KHR_draco_mesh_compression" ||
                     extension.Value<string>() == "EXT_meshopt_compression"))
                    throw new InvalidDataException("Draco- and Meshopt-compressed GLB models are not supported yet.");
        }

        private static Vector3[] ReadVector3(int accessorIndex, JArray accessors, JArray views, byte[] binary)
        {
            var accessor = GetAccessor(accessorIndex, accessors);
            if (accessor["componentType"] == null || accessor["componentType"].Value<int>() != 5126 ||
                accessor["type"] == null || accessor["type"].Value<string>() != "VEC3" ||
                accessor["normalized"] != null && accessor["normalized"].Value<bool>())
                throw new InvalidDataException("GLB positions and normals must use float VEC3 accessors.");
            var count = GetPositiveCount(accessor);
            if (count > MaxVertexCount)
                throw new InvalidDataException("The GLB vertex accessor exceeds the vertex limit.");
            var location = GetAccessorLocation(accessor, views, binary, 12, count);
            var result = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                var index = location.Start + i * location.Stride;
                result[i] = new Vector3(ReadSingle(binary, index), ReadSingle(binary, index + 4),
                    ReadSingle(binary, index + 8));
            }
            return result;
        }

        private static uint[] ReadIndices(int accessorIndex, JArray accessors, JArray views, byte[] binary)
        {
            var accessor = GetAccessor(accessorIndex, accessors);
            if (accessor["type"] == null || accessor["type"].Value<string>() != "SCALAR" ||
                accessor["normalized"] != null && accessor["normalized"].Value<bool>())
                throw new InvalidDataException("GLB indices must use an unsigned scalar accessor.");
            var componentType = accessor["componentType"] == null ? 0 : accessor["componentType"].Value<int>();
            var elementSize = componentType == 5121 ? 1 : componentType == 5123 ? 2 : componentType == 5125 ? 4 : 0;
            if (elementSize == 0) throw new InvalidDataException("The GLB index component type is not supported.");
            var count = GetPositiveCount(accessor);
            if (count > MaxIndexCount) throw new InvalidDataException("The GLB index count exceeds the limit.");
            var location = GetAccessorLocation(accessor, views, binary, elementSize, count);
            var result = new uint[count];
            for (int i = 0; i < count; i++)
            {
                var index = location.Start + i * location.Stride;
                result[i] = elementSize == 1 ? binary[index] :
                    elementSize == 2 ? ReadUInt16(binary, index) : ReadUInt32(binary, index);
            }
            return result;
        }

        private sealed class AccessorLocation
        {
            public int Start;
            public int Stride;
        }

        private static AccessorLocation GetAccessorLocation(JObject accessor, JArray views, byte[] binary,
            int elementSize, int count)
        {
            if (accessor["sparse"] != null)
                throw new InvalidDataException("Sparse GLB accessors are not supported.");
            var viewIndex = accessor["bufferView"] == null ? -1 : accessor["bufferView"].Value<int>();
            if (viewIndex < 0 || viewIndex >= views.Count)
                throw new InvalidDataException("A GLB accessor references an invalid buffer view.");
            var view = views[viewIndex];
            if (view["buffer"] == null || view["buffer"].Value<int>() != 0)
                throw new InvalidDataException("GLB buffer views must reference the embedded buffer.");
            var viewOffset = view["byteOffset"] == null ? 0 : view["byteOffset"].Value<int>();
            var accessorOffset = accessor["byteOffset"] == null ? 0 : accessor["byteOffset"].Value<int>();
            var viewLength = view["byteLength"] == null ? -1 : view["byteLength"].Value<int>();
            var stride = view["byteStride"] == null ? elementSize : view["byteStride"].Value<int>();
            var start = (long)viewOffset + accessorOffset;
            var end = start + (long)(count - 1) * stride + elementSize;
            if (viewOffset < 0 || accessorOffset < 0 || viewLength < 0 || stride < elementSize ||
                stride > 252 || end > binary.Length || end > (long)viewOffset + viewLength)
                throw new InvalidDataException("A GLB accessor points outside its buffer view.");
            return new AccessorLocation { Start = (int)start, Stride = stride };
        }

        private static JObject GetAccessor(int accessorIndex, JArray accessors)
        {
            if (accessorIndex < 0 || accessorIndex >= accessors.Count ||
                !(accessors[accessorIndex] is JObject))
                throw new InvalidDataException("A GLB primitive references an invalid accessor.");
            return (JObject)accessors[accessorIndex];
        }

        private static int GetPositiveCount(JObject accessor)
        {
            var count = accessor["count"] == null ? 0 : accessor["count"].Value<int>();
            if (count <= 0) throw new InvalidDataException("A GLB accessor has an invalid element count.");
            return count;
        }

        private static uint[] CreateSequentialIndices(int count)
        {
            if (count % 3 != 0)
                throw new InvalidDataException("An unindexed GLB primitive must contain complete triangles.");
            var result = new uint[count];
            for (int i = 0; i < count; i++) result[i] = (uint)i;
            return result;
        }

        private static Vector3[] CalculateNormals(Vector3[] positions, uint[] indices)
        {
            var result = new Vector3[positions.Length];
            for (int i = 0; i < indices.Length; i += 3)
            {
                var a = (int)indices[i];
                var b = (int)indices[i + 1];
                var c = (int)indices[i + 2];
                var normal = Vector3.Cross(positions[b] - positions[a], positions[c] - positions[a]);
                result[a] += normal;
                result[b] += normal;
                result[c] += normal;
            }
            for (int i = 0; i < result.Length; i++)
                result[i] = result[i].LengthSquared() > 0.000001f
                    ? Vector3.Normalize(result[i]) : Vector3.UnitY;
            return result;
        }

        private static Vector3 ReadMaterialColor(JObject root, JObject primitive)
        {
            var materials = root["materials"] as JArray;
            var materialIndex = primitive["material"] == null ? -1 : primitive["material"].Value<int>();
            var factor = materialIndex >= 0 && materials != null && materialIndex < materials.Count
                ? materials[materialIndex]["pbrMetallicRoughness"]?["baseColorFactor"] as JArray
                : null;
            if (factor == null) return new Vector3(0.72f, 0.72f, 0.72f);
            if (factor.Count < 3) throw new InvalidDataException("A GLB material has an invalid base color.");
            var color = new Vector3(ReadColorComponent(factor[0]), ReadColorComponent(factor[1]),
                ReadColorComponent(factor[2]));
            return color;
        }

        private static float ReadColorComponent(JToken token)
        {
            var value = token.Value<float>();
            if (!IsFinite(value)) throw new InvalidDataException("A GLB material color is not finite.");
            return Math.Max(0f, Math.Min(1f, value));
        }

        private static uint ReadUInt32(byte[] bytes, int offset)
        {
            return (uint)(bytes[offset] | bytes[offset + 1] << 8 |
                bytes[offset + 2] << 16 | bytes[offset + 3] << 24);
        }

        private static ushort ReadUInt16(byte[] bytes, int offset)
        {
            return (ushort)(bytes[offset] | bytes[offset + 1] << 8);
        }

        private static float ReadSingle(byte[] bytes, int offset)
        {
            var value = BitConverter.ToSingle(bytes, offset);
            if (!IsFinite(value)) throw new InvalidDataException("The GLB contains a non-finite vertex attribute.");
            return value;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
