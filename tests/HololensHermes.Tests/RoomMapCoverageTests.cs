using System.Numerics;
using System.Linq;
using HololensHermes.Services;
using Xunit;

namespace HololensHermes.Tests
{
    public sealed class RoomMapCoverageTests
    {
        [Fact]
        public void Estimate_FullBox_CoversAllEightCorners()
        {
            var coverage = RoomMapCoverage.Estimate(CreateBox(4f, 2.5f, 3f));

            Assert.Equal(255, coverage.Mask);
            Assert.Equal(8, coverage.CoveredCorners);
            Assert.Equal(100f, coverage.Percent, 5);
        }

        [Fact]
        public void Estimate_SmallTriangle_CoversOnlyNearCorner()
        {
            float[] positions =
            {
                0f, 0f, 0f,
                1f, 0f, 0f,
                0f, 0f, 1f
            };
            float[] normals =
            {
                0f, 0f, 1f,
                0f, 0f, 1f,
                0f, 0f, 1f
            };
            uint[] indices = { 0, 1, 2 };

            var coverage = RoomMapCoverage.Estimate(
                new RoomMapGeometry(positions, normals, indices));

            Assert.True(coverage.Percent < 100f);
        }

        [Fact]
        public void Estimate_BcEdge_CornerNearSegmentIsCovered()
        {
            float[] positions =
            {
                0f, 0f, 0f,
                0.3f, 0f, 0f,
                0f, 0.3f, 0f
            };
            float[] normals =
            {
                0f, 0f, 1f,
                0f, 0f, 1f,
                0f, 0f, 1f
            };
            uint[] indices = { 0, 1, 2 };

            var coverage = RoomMapCoverage.Estimate(
                new RoomMapGeometry(positions, normals, indices));

            Assert.True(coverage.IsCovered(7));
            Assert.Equal(255, coverage.Mask);
        }

        [Fact]
        public void Estimate_BcEdge_UsesBToCSegment()
        {
            float[] positions =
            {
                0f, 0f, 0f,
                0.4f, 0f, 0f,
                0f, 0.4f, 0f
            };
            float[] normals =
            {
                0f, 0f, 1f,
                0f, 0f, 1f,
                0f, 0f, 1f
            };
            uint[] indices = { 0, 1, 2 };

            var coverage = RoomMapCoverage.Estimate(
                new RoomMapGeometry(positions, normals, indices));

            Assert.False(coverage.IsCovered(7));
            Assert.NotEqual(255, coverage.Mask);
        }

        [Fact]
        public void Estimate_GetCornerMatchesBitMaskOrder()
        {
            var min = new Vector3(0f, 0f, 0f);
            var max = new Vector3(10f, 2f, 5f);

            Assert.Equal(new Vector3(0f, 0f, 0f), RoomMapCoverage.GetCorner(min, max, 0));
            Assert.Equal(new Vector3(10f, 0f, 0f), RoomMapCoverage.GetCorner(min, max, 1));
            Assert.Equal(new Vector3(0f, 2f, 0f), RoomMapCoverage.GetCorner(min, max, 2));
            Assert.Equal(new Vector3(10f, 2f, 5f), RoomMapCoverage.GetCorner(min, max, 7));
        }

        [Fact]
        public void Export_AndCoverageHologram_UseCornerMask()
        {
            var result = RoomMapExporter.Export(CreateBox(4f, 2.5f, 3f), "Room", null, null, true);

            Assert.Equal(255, result.CoverageMask);
            Assert.Equal(100f, result.CoveragePercent, 5);

            var room = HologramPackageReader.Read(result.PackageBytes);
            Assert.Equal(255, room.CoverageMask);
            Assert.Equal(8, room.CoveredCorners);

            var overlay = RoomMapCoverageHologram.Create(room);
            Assert.NotNull(overlay);
            Assert.False(overlay.IsRoomMap);
            Assert.Equal(8 * 24, overlay.Positions.Length);
            Assert.Equal(8 * 36, overlay.Indices.Length);
            Assert.Equal(8, overlay.SurfaceCount);
        }

        [Fact]
        public void CoverageHologram_UsesUnscaledRoomBounds()
        {
            var result = RoomMapExporter.Export(CreateBox(20f, 3f, 8f), "Large room", null, null, true);
            var overlay = RoomMapCoverageHologram.Create(HologramPackageReader.Read(result.PackageBytes));

            Assert.NotNull(overlay);
            var min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
            foreach (var position in overlay.Positions)
            {
                min = Vector3.Min(min, position);
                max = Vector3.Max(max, position);
            }

            Assert.InRange(max.X - min.X, 19f, 21f);
            Assert.InRange(max.Y - min.Y, 2.9f, 4f);
            Assert.InRange(max.Z - min.Z, 7.9f, 9f);
        }

        [Fact]
        public void CoverageHologram_MarksMissingCornerRed()
        {
            var geometry = CreateBox(4f, 2.5f, 3f);
            var indices = geometry.Indices.Chunk(3)
                .Where(triangle => triangle.All(index => index != 0))
                .SelectMany(triangle => triangle)
                .ToArray();
            var partial = new RoomMapGeometry(geometry.Positions, geometry.Normals, indices);
            var result = RoomMapExporter.Export(partial, "Partial room", null, null, true);

            Assert.NotEqual(255, result.CoverageMask);
            var overlay = RoomMapCoverageHologram.Create(HologramPackageReader.Read(result.PackageBytes));
            Assert.Contains(overlay.Colors, color => color.X > 0.9f && color.Y < 0.3f);
        }

        private static RoomMapGeometry CreateBox(float width, float height, float depth)
        {
            float[] positions =
            {
                -width / 2f, -height / 2f, -depth / 2f,
                width / 2f, -height / 2f, -depth / 2f,
                width / 2f, height / 2f, -depth / 2f,
                -width / 2f, height / 2f, -depth / 2f,
                -width / 2f, -height / 2f, depth / 2f,
                width / 2f, -height / 2f, depth / 2f,
                width / 2f, height / 2f, depth / 2f,
                -width / 2f, height / 2f, depth / 2f
            };
            float[] normals = new float[positions.Length];
            for (int i = 0; i < positions.Length; i += 3)
                normals[i + 2] = 1f;
            uint[] indices =
            {
                0, 1, 2, 0, 2, 3,
                4, 6, 5, 0, 4, 5,
                1, 2, 6, 1, 6, 5,
                3, 7, 6, 3, 6, 2,
                0, 4, 7, 0, 7, 3,
                1, 5, 4, 1, 4, 0,
                2, 6, 7, 2, 7, 3,
                1, 2, 3, 1, 3, 0
            };

            return new RoomMapGeometry(positions, normals, indices);
        }
    }
}