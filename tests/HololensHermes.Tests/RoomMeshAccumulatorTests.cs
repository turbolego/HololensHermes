using System;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using HololensHermes.Services;
using Newtonsoft.Json.Linq;
using Xunit;

namespace HololensHermes.Tests
{
    public sealed class RoomMeshAccumulatorTests
    {
        [Fact]
        public void AddSurface_TransformsPositionsNormalsAndRemapsIndices()
        {
            var accumulator = new RoomMeshAccumulator();
            var positions = new float[] { 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f, 0f };
            var normals = new float[] { 0f, 1f, 0f, 0f, 1f, 0f, 0f, 1f, 0f };
            var indices = new uint[] { 0, 1, 2 };
            var transform = Matrix4x4.CreateTranslation(1f, 2f, 3f) *
                Matrix4x4.CreateRotationY(MathF.PI / 2f);

            accumulator.AddSurface(positions, normals, indices, transform);

            Assert.Equal(1, accumulator.SurfaceCount);
            Assert.Equal(3, accumulator.VertexCount);
            Assert.Equal(1, accumulator.TriangleCount);

            var geometry = accumulator.Build();
            Assert.Equal(9, geometry.Positions.Length);
            Assert.Equal(9, geometry.Normals.Length);
            Assert.Equal(3, geometry.Indices.Length);

            Matrix4x4 inverse;
            Assert.True(Matrix4x4.Invert(transform, out inverse));
            var normalMatrix = Matrix4x4.Transpose(inverse);

            Assert.True(Vector3.Distance(Vector3.Transform(new Vector3(0f, 0f, 0f), transform),
                new Vector3(geometry.Positions[0], geometry.Positions[1], geometry.Positions[2])) < 1e-5f);
            Assert.True(Vector3.Distance(Vector3.Transform(new Vector3(1f, 0f, 0f), transform),
                new Vector3(geometry.Positions[3], geometry.Positions[4], geometry.Positions[5])) < 1e-5f);
            Assert.True(Vector3.Distance(Vector3.Normalize(Vector3.TransformNormal(new Vector3(0f, 1f, 0f), normalMatrix)),
                new Vector3(geometry.Normals[0], geometry.Normals[1], geometry.Normals[2])) < 1e-5f);
        }

        [Fact]
        public void AddSurface_AppendsWithOffsetAndTracksBounds()
        {
            var accumulator = new RoomMeshAccumulator();
            accumulator.AddSurface(
                new float[] { 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f, 0f },
                new float[] { 0f, 1f, 0f, 0f, 1f, 0f, 0f, 1f, 0f },
                new uint[] { 0, 1, 2 },
                Matrix4x4.CreateTranslation(0f, 0f, 0f));

            accumulator.AddSurface(
                new float[] { 0f, 0f, 0f, 2f, 0f, 0f, 0f, 2f, 0f },
                new float[] { 0f, 1f, 0f, 0f, 1f, 0f, 0f, 1f, 0f },
                new uint[] { 0, 1, 2 },
                Matrix4x4.CreateTranslation(5f, 0f, 0f));

            Assert.Equal(2, accumulator.SurfaceCount);
            Assert.Equal(6, accumulator.VertexCount);
            Assert.Equal(2, accumulator.TriangleCount);
            Assert.True(Vector3.Distance(accumulator.Min, Vector3.Zero) < 1e-5f);
            Assert.True(Vector3.Distance(accumulator.Max, new Vector3(7f, 2f, 0f)) < 1e-5f);

            var geometry = accumulator.Build();
            Assert.Equal((uint)0, geometry.Indices[0]);
            Assert.Equal((uint)3, geometry.Indices[3]);
            Assert.Equal((uint)5, geometry.Indices[5]);
        }

        [Fact]
        public void Build_EmptyAccumulator_Throws()
        {
            var accumulator = new RoomMeshAccumulator();
            Assert.True(accumulator.IsEmpty);

            Assert.Throws<InvalidOperationException>(() => accumulator.Build());
        }

        [Fact]
        public void AddSurface_RejectsIndexOutOfRange()
        {
            var accumulator = new RoomMeshAccumulator();

            Assert.Throws<ArgumentException>(() => accumulator.AddSurface(
                new float[] { 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f, 0f },
                new float[] { 0f, 1f, 0f, 0f, 1f, 0f, 0f, 1f, 0f },
                new uint[] { 0, 1, 3 },
                Matrix4x4.Identity));
        }

        [Fact]
        public void AddSurface_RejectsNonFiniteValues()
        {
            var accumulator = new RoomMeshAccumulator();

            Assert.Throws<ArgumentException>(() => accumulator.AddSurface(
                new float[] { 0f, 0f, 0f, float.NaN, 0f, 0f, 0f, 1f, 0f },
                new float[] { 0f, 1f, 0f, 0f, 1f, 0f, 0f, 1f, 0f },
                new uint[] { 0, 1, 2 },
                Matrix4x4.Identity));
        }

        [Fact]
        public void AccumulatorAndExporter_BuildValidRoomPackage()
        {
            var accumulator = new RoomMeshAccumulator();
            accumulator.AddSurface(
                new float[] { 0f, 0f, 0f, 2f, 0f, 0f, 0f, 0f, 1f },
                new float[] { 0f, 1f, 0f, 0f, 1f, 0f, 0f, 1f, 0f },
                new uint[] { 0, 1, 2 },
                Matrix4x4.CreateTranslation(1f, 2f, 3f));

            var result = RoomMapExporter.Export(
                accumulator.Build(), "Accumulator room", null,
                createdAt: new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));

            Assert.Equal(3, result.VertexCount);
            Assert.Equal(1, result.TriangleCount);
            Assert.Equal(1, result.SurfaceCount);
            Assert.Equal(1f, result.Scale);
            Assert.True(Vector3.Distance(result.BoundsMeters, new Vector3(2f, 0f, 1f)) < 1e-5f);

            var package = HologramPackageReader.Read(result.PackageBytes);
            Assert.Equal(3, package.Positions.Length);
            Assert.Equal(3, package.Indices.Length);

            using (var archive = new ZipArchive(new MemoryStream(result.PackageBytes), ZipArchiveMode.Read))
            using (var entry = archive.GetEntry("manifest.json").Open())
            using (var reader = new StreamReader(entry))
            {
                var manifest = JObject.Parse(reader.ReadToEnd());
                Assert.Equal(1, (int)manifest["roomMap"]?["surfaceCount"]);
            }
        }

        private static readonly DateTimeOffset FixedTime = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    }
}