using System;
using System.Collections.Generic;
using System.Numerics;

namespace HololensHermes.Services
{
    /// <summary>
    /// Reduces a dense spatial mesh with position-based vertex clustering. The
    /// exporter uses this before the strict 60k vertex / 180k index package limits;
    /// a full room scan can otherwise be far too large to import.
    /// </summary>
    public static class RoomMeshDecimator
    {
        public const float MaxCellSize = 2f;

        public static RoomMapGeometry Decimate(RoomMapGeometry geometry, int maxVertices, int maxIndices)
        {
            if (geometry == null) throw new ArgumentNullException(nameof(geometry));
            if (maxVertices <= 0) throw new ArgumentOutOfRangeException(nameof(maxVertices));
            if (maxIndices < 3) throw new ArgumentOutOfRangeException(nameof(maxIndices));

            int inputVertices = geometry.Positions.Length / 3;
            int inputTriangles = geometry.Indices.Length / 3;
            if (inputTriangles == 0)
                throw new ArgumentException("The geometry has no triangles.", nameof(geometry));
            if (inputVertices <= maxVertices && geometry.Indices.Length <= maxIndices)
                return geometry;

            float cell = 0.02f;
            while (cell <= MaxCellSize)
            {
                RoomMapGeometry decimated = Cluster(geometry, cell);
                if (decimated.Positions.Length / 3 <= maxVertices && decimated.Indices.Length <= maxIndices &&
                    decimated.Indices.Length >= 3)
                    return decimated;
                cell *= 2f;
            }

            throw new InvalidOperationException(
                "The room map is too dense for the hologram package limits; capture a smaller area or simplify the mesh.");
        }

        private static RoomMapGeometry Cluster(RoomMapGeometry geometry, float cell)
        {
            var clusterIndex = new Dictionary<(long, long, long), int>();
            var sums = new List<Vector3>();
            var normalSums = new List<Vector3>();
            var counts = new List<int>();
            var vertexClusters = new int[geometry.Positions.Length / 3];

            for (int vi = 0; vi < vertexClusters.Length; vi++)
            {
                int o = vi * 3;
                var position = new Vector3(geometry.Positions[o], geometry.Positions[o + 1], geometry.Positions[o + 2]);
                var normal = new Vector3(geometry.Normals[o], geometry.Normals[o + 1], geometry.Normals[o + 2]);
                long qx = (long)Math.Floor(position.X / cell);
                long qy = (long)Math.Floor(position.Y / cell);
                long qz = (long)Math.Floor(position.Z / cell);
                var key = (qx, qy, qz);

                if (!clusterIndex.TryGetValue(key, out int index))
                {
                    index = sums.Count;
                    clusterIndex[key] = index;
                    sums.Add(position);
                    normalSums.Add(normal);
                    counts.Add(1);
                }
                else
                {
                    sums[index] += position;
                    normalSums[index] += normal;
                    counts[index]++;
                }
                vertexClusters[vi] = index;
            }

            var positions = new float[sums.Count * 3];
            var normals = new float[sums.Count * 3];
            for (int i = 0; i < sums.Count; i++)
            {
                Vector3 position = sums[i] / counts[i];
                Vector3 normal = normalSums[i] / counts[i];
                if (normal.LengthSquared() > 0f) normal = Vector3.Normalize(normal);
                else normal = Vector3.UnitY;

                int o = i * 3;
                positions[o] = position.X;
                positions[o + 1] = position.Y;
                positions[o + 2] = position.Z;
                normals[o] = normal.X;
                normals[o + 1] = normal.Y;
                normals[o + 2] = normal.Z;
            }

            var indices = new uint[geometry.Indices.Length];
            int output = 0;
            for (int ti = 0; ti < geometry.Indices.Length; ti += 3)
            {
                int a = vertexClusters[geometry.Indices[ti]];
                int b = vertexClusters[geometry.Indices[ti + 1]];
                int c = vertexClusters[geometry.Indices[ti + 2]];
                if (a == b || b == c || a == c) continue;
                indices[output++] = (uint)a;
                indices[output++] = (uint)b;
                indices[output++] = (uint)c;
            }

            return new RoomMapGeometry(positions, normals, Truncate(indices, output));
        }

        private static uint[] Truncate(uint[] values, int length)
        {
            if (length == values.Length) return values;
            var result = new uint[length];
            Array.Copy(values, result, length);
            return result;
        }
    }
}