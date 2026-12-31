using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HololensHermes.Services
{
    /// <summary>
    /// Accumulated spatial-mesh geometry for one room map, in meters and a single
    /// coordinate frame (normally the HoloLens stationary frame).
    /// </summary>
    public sealed class RoomMapGeometry
    {
        public RoomMapGeometry(float[] positions, float[] normals, uint[] indices)
        {
            Positions = positions ?? throw new ArgumentNullException(nameof(positions));
            Normals = normals ?? throw new ArgumentNullException(nameof(normals));
            Indices = indices ?? throw new ArgumentNullException(nameof(indices));
        }

        public float[] Positions { get; }
        public float[] Normals { get; }
        public uint[] Indices { get; }
        public int SurfaceCount { get; set; }
    }

    /// <summary>The generated hologram-compatible package and its summary metadata.</summary>
    public sealed class RoomMapExportResult
    {
        public byte[] PackageBytes { get; set; }
        public string AssetId { get; set; }
        public string Name { get; set; }
        public Vector3 BoundsMeters { get; set; }
        public Vector3 Center { get; set; }
        public bool IsComplete { get; set; }
        public int VertexCount { get; set; }
        public int TriangleCount { get; set; }
        public int SurfaceCount { get; set; }
        public int CoverageMask { get; set; }
        public float CoveragePercent { get; set; }
        public float Scale { get; set; }
        public string FrameId { get; set; }
        public string Sha256 { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
    }

    public sealed class RoomMapExportException : Exception
    {
        public RoomMapExportException(string message) : base(message) { }
        public RoomMapExportException(string message, Exception innerException) : base(message, innerException) { }
    }

    /// <summary>
    /// Converts accumulated spatial-mesh geometry into the app's strict hologram
    /// package format: manifest.json + model.glb, decimated/deduped to the reader
    /// limits. The code intentionally contains no UWP/Direct3D types so it can be
    /// linked into the Linux test project and validated against the real reader.
    /// </summary>
    public static class RoomMapExporter
    {
        private const int MaxVertices = 60000;
        private const int MaxIndices = 180000;
        private const float MaxDimensionMeters = 10f;
        private const float DimensionSlack = 0.000001f;
        private const float MaxCoordinateMeters = 100f;
        private const float MinScale = 0.05f;
        private const float PositionQuantization = 0.0001f;
        private const float NormalQuantization = 0.001f;
        private const float DegenerateCrossSquared = 1e-14f;
        private const int MinCompleteSurfaces = 8;
        private const int MinCompleteTriangles = 200;

        public static RoomMapExportResult Export(
            RoomMapGeometry geometry,
            string name = null,
            string assetId = null,
            DateTimeOffset? createdAt = null,
            bool? complete = null,
            string frameId = null)
        {
            if (geometry == null) throw new ArgumentNullException(nameof(geometry));
            if (geometry.Positions.Length == 0)
                throw new RoomMapExportException("The room map has no vertices.");
            if (geometry.Normals.Length != geometry.Positions.Length)
                throw new RoomMapExportException("Positions and normals must contain the same number of components.");
            if (geometry.Positions.Length % 3 != 0)
                throw new RoomMapExportException("Positions must contain whole XYZ vertices.");
            if (geometry.Indices.Length == 0)
                throw new RoomMapExportException("The room map has no triangles.");
            if (geometry.Indices.Length % 3 != 0)
                throw new RoomMapExportException("Indices must contain whole triangles.");

            int vertexCount = geometry.Positions.Length / 3;
            for (int i = 0; i < geometry.Positions.Length; i++)
            {
                if (!IsFinite(geometry.Positions[i]) || !IsFinite(geometry.Normals[i]))
                    throw new RoomMapExportException("The room map contains a non-finite vertex value.");
            }
            for (int i = 0; i < geometry.Indices.Length; i++)
            {
                if (geometry.Indices[i] >= (uint)vertexCount)
                    throw new RoomMapExportException("The room map contains an index outside the vertex list.");
            }

            var boundsMin = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            var boundsMax = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
            for (int i = 0; i < geometry.Positions.Length; i += 3)
            {
                boundsMin.X = Math.Min(boundsMin.X, geometry.Positions[i]);
                boundsMin.Y = Math.Min(boundsMin.Y, geometry.Positions[i + 1]);
                boundsMin.Z = Math.Min(boundsMin.Z, geometry.Positions[i + 2]);
                boundsMax.X = Math.Max(boundsMax.X, geometry.Positions[i]);
                boundsMax.Y = Math.Max(boundsMax.Y, geometry.Positions[i + 1]);
                boundsMax.Z = Math.Max(boundsMax.Z, geometry.Positions[i + 2]);
            }
            var bounds = boundsMax - boundsMin;
            if (bounds.X == 0f && bounds.Y == 0f && bounds.Z == 0f)
                throw new RoomMapExportException("The room map has no extent.");

            for (int i = 0; i < geometry.Positions.Length; i += 3)
            {
                if (Math.Abs(geometry.Positions[i]) > MaxCoordinateMeters ||
                    Math.Abs(geometry.Positions[i + 1]) > MaxCoordinateMeters ||
                    Math.Abs(geometry.Positions[i + 2]) > MaxCoordinateMeters)
                    throw new RoomMapExportException("The room map contains a vertex outside the +/-100 m coordinate limit.");
            }

            float maxDimension = Math.Max(bounds.X, Math.Max(bounds.Y, bounds.Z));
            float scale;
            if (maxDimension <= MaxDimensionMeters)
            {
                scale = 1f;
            }
            else
            {
                scale = MaxDimensionMeters / maxDimension;
                // Float32 division and multiplication can round to slightly above
                // 10 m. HologramPackageReader rejects scaled bounds above 10 m,
                // so leave a tiny amount of headroom when that rounding occurs.
                if (maxDimension * scale > MaxDimensionMeters)
                    scale = MaxDimensionMeters * (1f - DimensionSlack) / maxDimension;
            }
            if (scale < MinScale)
                throw new RoomMapExportException("The room is too large for one package; split it or send a simplified map.");

            var coverage = RoomMapCoverage.Estimate(geometry);
            var source = RoomMeshDecimator.Decimate(geometry, MaxVertices, MaxIndices);
            var remapped = Remap(source.Positions, source.Normals, source.Indices);
            int outputVertexCount = remapped.Positions.Length / 3;
            int outputIndexCount = remapped.Indices.Length;
            if (outputVertexCount == 0 || outputIndexCount == 0)
                throw new RoomMapExportException("The room map contains no valid triangles after removing degenerate geometry.");
            if (outputVertexCount > MaxVertices)
                throw new RoomMapExportException($"The room map has {outputVertexCount} vertices; the limit is {MaxVertices}.");
            if (outputIndexCount > MaxIndices)
                throw new RoomMapExportException($"The room map has {outputIndexCount} indices; the limit is {MaxIndices}.");

            var isComplete = complete ?? (geometry.SurfaceCount >= MinCompleteSurfaces &&
                geometry.Indices.Length / 3 >= MinCompleteTriangles);
            createdAt = createdAt ?? DateTimeOffset.UtcNow;
            var result = new RoomMapExportResult
            {
                BoundsMeters = bounds,
                Center = (boundsMin + boundsMax) * 0.5f,
                IsComplete = isComplete,
                VertexCount = outputVertexCount,
                TriangleCount = outputIndexCount / 3,
                SurfaceCount = geometry.SurfaceCount,
                CoverageMask = coverage.Mask,
                CoveragePercent = coverage.Percent,
                Scale = scale,
                FrameId = frameId,
                CreatedAt = createdAt.Value
            };
            result.AssetId = CreateAssetId(assetId, createdAt.Value);
            result.Name = string.IsNullOrWhiteSpace(name) ? "Room map" : name;
            if (result.Name.Length > 120)
                throw new RoomMapExportException("The room map name must be 120 characters or fewer.");

            var glb = CreateGlb(remapped.Positions, remapped.Normals, remapped.Indices);
            result.Sha256 = Sha256(glb);
            var manifest = CreateManifest(result, createdAt.Value);
            result.PackageBytes = CreatePackage(manifest, glb);

            // Fail early if the generated package does not satisfy the app's strict reader.
            try
            {
                HologramPackageReader.Read(result.PackageBytes);
            }
            catch (InvalidDataException ex)
            {
                throw new RoomMapExportException("The generated room map failed package validation: " + ex.Message, ex);
            }

            return result;
        }

        private sealed class RemappedMesh
        {
            public float[] Positions;
            public float[] Normals;
            public ushort[] Indices;
        }

        private struct Vertex
        {
            public float X;
            public float Y;
            public float Z;
            public float NX;
            public float NY;
            public float NZ;
            public int QX;
            public int QY;
            public int QZ;
            public int NQX;
            public int NQY;
            public int NQZ;
        }

        private static RemappedMesh Remap(float[] positions, float[] normals, uint[] indices)
        {
            var vertices = new List<Vertex>();
            var buckets = new Dictionary<long, List<int>>();
            var outputIndices = new List<ushort>();

            for (int i = 0; i < indices.Length; i += 3)
            {
                int a = GetOrAdd(vertices, buckets, positions, normals, indices[i]);
                int b = GetOrAdd(vertices, buckets, positions, normals, indices[i + 1]);
                int c = GetOrAdd(vertices, buckets, positions, normals, indices[i + 2]);

                var p0 = new Vector3(vertices[a].X, vertices[a].Y, vertices[a].Z);
                var p1 = new Vector3(vertices[b].X, vertices[b].Y, vertices[b].Z);
                var p2 = new Vector3(vertices[c].X, vertices[c].Y, vertices[c].Z);
                var cross = Vector3.Cross(p1 - p0, p2 - p0);
                if (cross.LengthSquared() < DegenerateCrossSquared) continue;

                outputIndices.Add((ushort)a);
                outputIndices.Add((ushort)b);
                outputIndices.Add((ushort)c);
            }

            var resultPositions = new float[vertices.Count * 3];
            var resultNormals = new float[vertices.Count * 3];
            for (int i = 0; i < vertices.Count; i++)
            {
                var vertex = vertices[i];
                int o = i * 3;
                resultPositions[o] = vertex.X;
                resultPositions[o + 1] = vertex.Y;
                resultPositions[o + 2] = vertex.Z;
                resultNormals[o] = vertex.NX;
                resultNormals[o + 1] = vertex.NY;
                resultNormals[o + 2] = vertex.NZ;
            }

            return new RemappedMesh
            {
                Positions = resultPositions,
                Normals = resultNormals,
                Indices = outputIndices.ToArray()
            };
        }

        private static int GetOrAdd(
            List<Vertex> vertices,
            Dictionary<long, List<int>> buckets,
            float[] positions,
            float[] normals,
            uint index)
        {
            int vi = (int)index;
            int o = vi * 3;
            int qx = Quantize(positions[o], PositionQuantization);
            int qy = Quantize(positions[o + 1], PositionQuantization);
            int qz = Quantize(positions[o + 2], PositionQuantization);
            int nqx = Quantize(normals[o], NormalQuantization);
            int nqy = Quantize(normals[o + 1], NormalQuantization);
            int nqz = Quantize(normals[o + 2], NormalQuantization);

            long key = Hash(qx, qy, qz, nqx, nqy, nqz);
            List<int> bucket;
            if (!buckets.TryGetValue(key, out bucket))
            {
                bucket = new List<int>();
                buckets[key] = bucket;
            }

            for (int i = 0; i < bucket.Count; i++)
            {
                int existing = bucket[i];
                if (vertices[existing].QX == qx && vertices[existing].QY == qy &&
                    vertices[existing].QZ == qz && vertices[existing].NQX == nqx &&
                    vertices[existing].NQY == nqy && vertices[existing].NQZ == nqz)
                    return existing;
            }

            if (vertices.Count >= ushort.MaxValue)
                throw new RoomMapExportException("The room map has too many unique vertices for a 16-bit index buffer.");

            int newIndex = vertices.Count;
            vertices.Add(new Vertex
            {
                X = positions[o],
                Y = positions[o + 1],
                Z = positions[o + 2],
                NX = normals[o],
                NY = normals[o + 1],
                NZ = normals[o + 2],
                QX = qx,
                QY = qy,
                QZ = qz,
                NQX = nqx,
                NQY = nqy,
                NQZ = nqz
            });
            bucket.Add(newIndex);
            return newIndex;
        }

        private static int Quantize(float value, float scale)
        {
            double rounded = Math.Round(value / scale);
            if (rounded > int.MaxValue) return int.MaxValue;
            if (rounded < int.MinValue) return int.MinValue;
            return (int)rounded;
        }

        private static long Hash(int qx, int qy, int qz, int nx, int ny, int nz)
        {
            unchecked
            {
                ulong hash = 14695981039346656037UL;
                hash = (hash ^ (ulong)qx) * 1099511628211UL;
                hash = (hash ^ (ulong)qy) * 1099511628211UL;
                hash = (hash ^ (ulong)qz) * 1099511628211UL;
                hash = (hash ^ (ulong)nx) * 1099511628211UL;
                hash = (hash ^ (ulong)ny) * 1099511628211UL;
                hash = (hash ^ (ulong)nz) * 1099511628211UL;
                return (long)hash;
            }
        }

        private static byte[] CreateGlb(float[] positions, float[] normals, ushort[] indices)
        {
            int vertexCount = positions.Length / 3;
            int indexCount = indices.Length;
            int positionBytes = vertexCount * 12;
            int normalBytes = vertexCount * 12;
            int indexBytes = indexCount * 2;
            int paddedIndexBytes = (indexBytes + 3) & ~3;
            int binaryLength = positionBytes + normalBytes + paddedIndexBytes;

            var min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
            for (int i = 0; i < positions.Length; i += 3)
            {
                min.X = Math.Min(min.X, positions[i]);
                min.Y = Math.Min(min.Y, positions[i + 1]);
                min.Z = Math.Min(min.Z, positions[i + 2]);
                max.X = Math.Max(max.X, positions[i]);
                max.Y = Math.Max(max.Y, positions[i + 1]);
                max.Z = Math.Max(max.Z, positions[i + 2]);
            }

            var json = new JObject
            {
                ["asset"] = new JObject
                {
                    ["version"] = "2.0",
                    ["generator"] = "HololensHermes RoomMapExporter"
                },
                ["scene"] = 0,
                ["scenes"] = new JArray { new JObject { ["nodes"] = new JArray { 0 } } },
                ["nodes"] = new JArray { new JObject { ["mesh"] = 0 } },
                ["buffers"] = new JArray { new JObject { ["byteLength"] = binaryLength } },
                ["bufferViews"] = new JArray
                {
                    new JObject
                    {
                        ["buffer"] = 0,
                        ["byteOffset"] = 0,
                        ["byteLength"] = positionBytes,
                        ["target"] = 34962
                    },
                    new JObject
                    {
                        ["buffer"] = 0,
                        ["byteOffset"] = positionBytes,
                        ["byteLength"] = normalBytes,
                        ["target"] = 34962
                    },
                    new JObject
                    {
                        ["buffer"] = 0,
                        ["byteOffset"] = positionBytes + normalBytes,
                        ["byteLength"] = paddedIndexBytes,
                        ["target"] = 34963
                    }
                },
                ["accessors"] = new JArray
                {
                    new JObject
                    {
                        ["bufferView"] = 0,
                        ["componentType"] = 5126,
                        ["count"] = vertexCount,
                        ["type"] = "VEC3",
                        ["min"] = new JArray { min.X, min.Y, min.Z },
                        ["max"] = new JArray { max.X, max.Y, max.Z }
                    },
                    new JObject
                    {
                        ["bufferView"] = 1,
                        ["componentType"] = 5126,
                        ["count"] = vertexCount,
                        ["type"] = "VEC3"
                    },
                    new JObject
                    {
                        ["bufferView"] = 2,
                        ["componentType"] = 5123,
                        ["count"] = indexCount,
                        ["type"] = "SCALAR"
                    }
                },
                ["meshes"] = new JArray
                {
                    new JObject
                    {
                        ["primitives"] = new JArray
                        {
                            new JObject
                            {
                                ["attributes"] = new JObject { ["POSITION"] = 0, ["NORMAL"] = 1 },
                                ["indices"] = 2,
                                ["mode"] = 4,
                                ["material"] = 0
                            }
                        }
                    }
                },
                ["materials"] = new JArray
                {
                    new JObject
                    {
                        ["name"] = "room-map",
                        ["pbrMetallicRoughness"] = new JObject
                        {
                            ["baseColorFactor"] = new JArray { 0.72, 0.72, 0.72, 1.0 },
                            ["metallicFactor"] = 0,
                            ["roughnessFactor"] = 1
                        }
                    }
                }
            };

            var jsonBytes = Encoding.UTF8.GetBytes(json.ToString(Formatting.None));
            int paddedJsonLength = (jsonBytes.Length + 3) & ~3;
            var result = new byte[12 + 8 + paddedJsonLength + 8 + binaryLength];
            WriteUInt32(result, 0, 0x46546C67);
            WriteUInt32(result, 4, 2);
            WriteUInt32(result, 8, (uint)result.Length);
            WriteUInt32(result, 12, (uint)paddedJsonLength);
            WriteUInt32(result, 16, 0x4E4F534A);
            Buffer.BlockCopy(jsonBytes, 0, result, 20, jsonBytes.Length);
            for (int i = jsonBytes.Length; i < paddedJsonLength; i++)
                result[20 + i] = 0x20;

            int binHeader = 20 + paddedJsonLength;
            WriteUInt32(result, binHeader, (uint)binaryLength);
            WriteUInt32(result, binHeader + 4, 0x004E4942);
            int offset = binHeader + 8;
            WriteFloats(result, offset, positions);
            offset += positionBytes;
            WriteFloats(result, offset, normals);
            offset += normalBytes;
            for (int i = 0; i < indices.Length; i++)
            {
                WriteUInt16(result, offset, indices[i]);
                offset += 2;
            }
            for (int i = indices.Length; i < paddedIndexBytes / 2; i++)
            {
                WriteUInt16(result, offset, 0);
                offset += 2;
            }
            return result;
        }

        private static string CreateManifest(RoomMapExportResult result, DateTimeOffset createdAt)
        {
            var manifest = new JObject
            {
                ["schemaVersion"] = 1,
                ["assetId"] = result.AssetId,
                ["name"] = result.Name,
                ["format"] = "glb",
                ["units"] = "meters",
                ["recommendedScale"] = result.Scale,
                ["placement"] = "surface",
                ["sha256"] = result.Sha256,
                ["roomMap"] = new JObject
                {
                    ["type"] = "room-map",
                    ["createdAt"] = createdAt.ToString("O"),
                    ["boundsMeters"] = new JArray
                    {
                        result.BoundsMeters.X,
                        result.BoundsMeters.Y,
                        result.BoundsMeters.Z
                    },
                    ["center"] = new JArray { result.Center.X, result.Center.Y, result.Center.Z },
                    ["complete"] = result.IsComplete,
                    ["vertexCount"] = result.VertexCount,
                    ["triangleCount"] = result.TriangleCount,
                    ["surfaceCount"] = result.SurfaceCount,
                    ["coverageMask"] = result.CoverageMask,
                    ["coveragePercent"] = result.CoveragePercent,
                    ["cornerCount"] = RoomMapCoverage.CornerCount,
                    ["recommendedScale"] = result.Scale,
                    ["frameId"] = result.FrameId ?? string.Empty,
                    ["coordinateFrame"] = "stationary",
                    ["source"] = "hololens-spatial-mapping",
                    ["version"] = 1
                }
            };
            return manifest.ToString(Formatting.None);
        }

        private static byte[] CreatePackage(string manifest, byte[] glb)
        {
            using (var output = new MemoryStream())
            {
                using (var archive = new ZipArchive(output, ZipArchiveMode.Create, true))
                {
                    WriteEntry(archive, "manifest.json", Encoding.UTF8.GetBytes(manifest));
                    WriteEntry(archive, "model.glb", glb);
                }
                return output.ToArray();
            }
        }

        private static void WriteEntry(ZipArchive archive, string name, byte[] bytes)
        {
            var entry = archive.CreateEntry(name);
            using (var stream = entry.Open())
                stream.Write(bytes, 0, bytes.Length);
        }

        private static string CreateAssetId(string requested, DateTimeOffset createdAt)
        {
            if (!string.IsNullOrWhiteSpace(requested))
            {
                if (requested.Length > 64)
                    throw new RoomMapExportException("The room map asset ID must be 64 characters or fewer.");
                for (int i = 0; i < requested.Length; i++)
                {
                    char c = requested[i];
                    if (!IsAssetIdCharacter(c))
                        throw new RoomMapExportException("The room map asset ID may contain only letters, digits, '.', '_' and '-'.");
                }
                return requested;
            }

            return "roommap-" + createdAt.ToString("yyyyMMddHHmmss") + "-" +
                Guid.NewGuid().ToString("N").Substring(0, 8);
        }

        private static bool IsAssetIdCharacter(char c)
        {
            return (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') ||
                (c >= '0' && c <= '9') || c == '.' || c == '_' || c == '-';
        }

        private static string Sha256(byte[] bytes)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static void WriteFloats(byte[] bytes, int offset, float[] values)
        {
            for (int i = 0; i < values.Length; i++)
                Buffer.BlockCopy(BitConverter.GetBytes(values[i]), 0, bytes, offset + i * 4, 4);
        }

        private static void WriteUInt16(byte[] bytes, int offset, ushort value)
        {
            bytes[offset] = (byte)value;
            bytes[offset + 1] = (byte)(value >> 8);
        }

        private static void WriteUInt32(byte[] bytes, int offset, uint value)
        {
            bytes[offset] = (byte)value;
            bytes[offset + 1] = (byte)(value >> 8);
            bytes[offset + 2] = (byte)(value >> 16);
            bytes[offset + 3] = (byte)(value >> 24);
        }
    }
}