using System;
using System.Collections.Generic;
using System.Numerics;
using HololensHermes.Models;

namespace HololensHermes.Services
{
    /// <summary>
    /// Builds a small world-space hologram with one marker at each room corner:
    /// green where the accumulated map covered the corner, red where it did not.
    /// The markers use the room map's scaled bounds so they line up with the
    /// stored mesh and remain useful after the map is sent to Telegram.
    /// </summary>
    public static class RoomMapCoverageHologram
    {
        private static readonly Vector3 CoveredColor = new Vector3(0.15f, 1f, 0.3f);
        private static readonly Vector3 MissingColor = new Vector3(1f, 0.15f, 0.1f);

        public static HologramPackage Create(HologramPackage roomMap)
        {
            if (roomMap == null || !roomMap.IsRoomMap || !roomMap.RoomMapCenter.HasValue)
                return null;

            // Coverage markers use the unscaled physical room bounds. The stored mesh
            // is already in world units; RecommendedScale only describes a display
            // simplification and must not shrink the gap markers.
            var bounds = roomMap.BoundsMeters;
            var center = roomMap.RoomMapCenter.Value;
            var min = center - bounds * 0.5f;
            var max = center + bounds * 0.5f;
            float maxDimension = Math.Max(bounds.X, Math.Max(bounds.Y, bounds.Z));
            float marker = Math.Max(0.18f, Math.Min(0.75f, maxDimension * 0.05f));

            var positions = new List<Vector3>();
            var normals = new List<Vector3>();
            var colors = new List<Vector3>();
            var indices = new List<ushort>();

            for (int corner = 0; corner < RoomMapCoverage.CornerCount; corner++)
            {
                var point = RoomMapCoverage.GetCorner(min, max, corner);
                bool covered = roomMap.CoverageMask == -1 ||
                    (roomMap.CoverageMask & (1 << corner)) != 0;
                AddCube(positions, normals, colors, indices, point, marker * 0.5f,
                    covered ? CoveredColor : MissingColor);
            }

            return HologramPackage.CreateCoverage(
                "room-coverage",
                "Room coverage",
                positions.ToArray(),
                normals.ToArray(),
                colors.ToArray(),
                indices.ToArray(),
                new Vector3(marker * 2f),
                8,
                indices.Count / 3,
                roomMap.CoverageMask);
        }

        private static void AddCube(List<Vector3> positions, List<Vector3> normals,
            List<Vector3> colors, List<ushort> indices, Vector3 center, float half,
            Vector3 color)
        {
            float x = center.X, y = center.Y, z = center.Z;
            float hx = half, hy = half, hz = half;

            // Eight corners, then four vertices per face so each face gets a
            // constant normal. The renderer has no culling, but outward normals
            // keep the lighting consistent.
            var corners = new[]
            {
                new Vector3(x - hx, y - hy, z - hz),
                new Vector3(x + hx, y - hy, z - hz),
                new Vector3(x + hx, y + hy, z - hz),
                new Vector3(x - hx, y + hy, z - hz),
                new Vector3(x - hx, y - hy, z + hz),
                new Vector3(x + hx, y - hy, z + hz),
                new Vector3(x + hx, y + hy, z + hz),
                new Vector3(x - hx, y + hy, z + hz)
            };

            int baseIndex = positions.Count;
            // Six faces: +Z, -Z, +X, -X, +Y, -Y. Each face contributes four
            // vertices and two triangles.
            var faces = new[]
            {
                new[] { 4, 5, 6, 7 },
                new[] { 0, 3, 2, 1 },
                new[] { 1, 5, 6, 2 },
                new[] { 0, 4, 7, 3 },
                new[] { 3, 7, 6, 2 },
                new[] { 0, 1, 5, 4 }
            };
            var faceNormals = new[]
            {
                Vector3.UnitZ, -Vector3.UnitZ, Vector3.UnitX, -Vector3.UnitX,
                Vector3.UnitY, -Vector3.UnitY
            };
            for (int face = 0; face < faces.Length; face++)
            {
                var faceIndices = faces[face];
                for (int i = 0; i < faceIndices.Length; i++)
                {
                    positions.Add(corners[faceIndices[i]]);
                    normals.Add(faceNormals[face]);
                    colors.Add(color);
                }
                int a = baseIndex + face * 4;
                int b = a + 1;
                int c = a + 2;
                int d = a + 3;
                indices.Add((ushort)a); indices.Add((ushort)b); indices.Add((ushort)c);
                indices.Add((ushort)a); indices.Add((ushort)c); indices.Add((ushort)d);
            }
        }
    }
}