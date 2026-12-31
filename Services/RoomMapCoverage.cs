using System;
using System.Numerics;

namespace HololensHermes.Services
{
    /// <summary>
    /// Rough room coverage estimate. The room is sampled at its eight bounding-box
    /// corners (four floor and four ceiling corners, the usual minimum for a
    /// rectangular room). A corner counts as covered when the accumulated mesh
    /// comes within a small tolerance of it. The result is intentionally coarse:
    /// it is a status indicator and a gap locator, not a surface-area measurement.
    /// </summary>
    public sealed class RoomMapCoverage
    {
        public const int CornerCount = 8;

        public RoomMapCoverage(int mask)
        {
            Mask = mask & ((1 << CornerCount) - 1);
        }

        public int Mask { get; }

        public int CoveredCorners
        {
            get
            {
                int count = 0;
                for (int i = 0; i < CornerCount; i++)
                    if (IsCovered(i)) count++;
                return count;
            }
        }

        public float Percent => 100f * CoveredCorners / CornerCount;

        public bool IsCovered(int corner)
        {
            return corner >= 0 && corner < CornerCount && (Mask & (1 << corner)) != 0;
        }

        public static RoomMapCoverage Estimate(RoomMapGeometry geometry)
        {
            if (geometry == null) throw new ArgumentNullException(nameof(geometry));
            if (geometry.Positions == null || geometry.Positions.Length < 9 ||
                geometry.Normals == null || geometry.Normals.Length != geometry.Positions.Length ||
                geometry.Indices == null || geometry.Indices.Length < 3)
                return new RoomMapCoverage(0);

            var min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
            for (int i = 0; i < geometry.Positions.Length; i += 3)
            {
                min.X = Math.Min(min.X, geometry.Positions[i]);
                min.Y = Math.Min(min.Y, geometry.Positions[i + 1]);
                min.Z = Math.Min(min.Z, geometry.Positions[i + 2]);
                max.X = Math.Max(max.X, geometry.Positions[i]);
                max.Y = Math.Max(max.Y, geometry.Positions[i + 1]);
                max.Z = Math.Max(max.Z, geometry.Positions[i + 2]);
            }

            var bounds = max - min;
            float maxDimension = Math.Max(bounds.X, Math.Max(bounds.Y, bounds.Z));
            if (maxDimension <= 0f) return new RoomMapCoverage(0);

            // A small tolerance tolerates scan noise and corners that are only
            // represented by nearby vertices. Six percent of the room keeps the
            // estimate meaningful for both a 2 m desk-sized box and a 20 m room.
            float tolerance = Math.Max(0.25f, Math.Min(1.5f, maxDimension * 0.06f));
            int mask = 0;
            for (int corner = 0; corner < CornerCount; corner++)
            {
                var point = GetCorner(min, max, corner);
                if (IsCovered(geometry, point, tolerance))
                    mask |= 1 << corner;
            }
            return new RoomMapCoverage(mask);
        }

        public static Vector3 GetCorner(Vector3 min, Vector3 max, int corner)
        {
            if (corner < 0 || corner >= CornerCount) throw new ArgumentOutOfRangeException(nameof(corner));
            bool x = (corner & 1) != 0;
            bool y = (corner & 2) != 0;
            bool z = (corner & 4) != 0;
            return new Vector3(
                x ? max.X : min.X,
                y ? max.Y : min.Y,
                z ? max.Z : min.Z);
        }

        private static bool IsCovered(RoomMapGeometry geometry, Vector3 point, float tolerance)
        {
            int triangleCount = geometry.Indices.Length / 3;
            for (int triangle = 0; triangle < triangleCount; triangle++)
            {
                int offset = triangle * 3;
                int a = (int)geometry.Indices[offset];
                int b = (int)geometry.Indices[offset + 1];
                int c = (int)geometry.Indices[offset + 2];
                var p0 = new Vector3(
                    geometry.Positions[a * 3], geometry.Positions[a * 3 + 1], geometry.Positions[a * 3 + 2]);
                var p1 = new Vector3(
                    geometry.Positions[b * 3], geometry.Positions[b * 3 + 1], geometry.Positions[b * 3 + 2]);
                var p2 = new Vector3(
                    geometry.Positions[c * 3], geometry.Positions[c * 3 + 1], geometry.Positions[c * 3 + 2]);
                if (DistancePointTriangle(point, p0, p1, p2) <= tolerance)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Point-to-triangle distance. Uses the standard closest-feature tests
        /// and falls back to the projected point when the perpendicular lands
        /// inside the triangle.
        /// </summary>
        private static float DistancePointTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            var ab = b - a;
            var ac = c - a;
            var bc = c - b;
            var ap = p - a;
            float d1 = Vector3.Dot(ab, ap);
            float d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) return Vector3.Distance(p, a);

            var bp = p - b;
            float d3 = Vector3.Dot(ab, bp);
            float d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) return Vector3.Distance(p, b);

            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f)
            {
                float v = d1 / (d1 - d3);
                return Vector3.Distance(p, a + ab * v);
            }

            var cp = p - c;
            float d5 = Vector3.Dot(ab, cp);
            float d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) return Vector3.Distance(p, c);

            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f)
            {
                float w = d2 / (d2 - d6);
                return Vector3.Distance(p, a + ac * w);
            }

            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && (d4 - d3) >= 0f && (d5 - d6) >= 0f)
            {
                float w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
                return Vector3.Distance(p, b + bc * w);
            }

            float denominator = 1f / (va + vb + vc);
            float bv = vb * denominator;
            float cw = vc * denominator;
            var projection = a + ab * bv + ac * cw;
            return Vector3.Distance(p, projection);
        }
    }
}