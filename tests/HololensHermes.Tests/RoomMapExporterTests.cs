using System;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using HololensHermes.Services;
using Newtonsoft.Json.Linq;
using Xunit;

namespace HololensHermes.Tests
{
    public sealed class RoomMapExporterTests
    {
        private static readonly DateTimeOffset FixedTime =
            new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

        [Fact]
        public void Export_SimpleBox_SucceedsAndReaderAccepts()
        {
            var result = RoomMapExporter.Export(
                CreateBox(4f, 2.5f, 3f), "Test room", "test-room-1", FixedTime);

            Assert.Equal(24, result.VertexCount);
            Assert.Equal(12, result.TriangleCount);
            Assert.Equal(1f, result.Scale);
            Assert.Equal(4f, result.BoundsMeters.X, 4);
            Assert.Equal(2.5f, result.BoundsMeters.Y, 4);
            Assert.Equal(3f, result.BoundsMeters.Z, 4);
            Assert.Equal(FixedTime, result.CreatedAt);

            var package = HologramPackageReader.Read(result.PackageBytes);
            Assert.Equal(24, package.Positions.Length);
            Assert.Equal(36, package.Indices.Length);
            Assert.Equal(4f, package.BoundsMeters.X, 4);
            Assert.Equal(2.5f, package.BoundsMeters.Y, 4);
            Assert.Equal(3f, package.BoundsMeters.Z, 4);
            Assert.Equal(1f, package.RecommendedScale);

            var manifest = ReadManifest(result.PackageBytes);
            Assert.Equal("room-map", (string)manifest["roomMap"]?["type"]);
            Assert.Equal("stationary", (string)manifest["roomMap"]?["coordinateFrame"]);
            Assert.Equal("hololens-spatial-mapping", (string)manifest["roomMap"]?["source"]);
            Assert.Equal(24, (int)manifest["roomMap"]?["vertexCount"]);
            Assert.Equal(12, (int)manifest["roomMap"]?["triangleCount"]);
        }

        [Fact]
        public void Export_LargeRoom_ScalesToTenMeters()
        {
            var result = RoomMapExporter.Export(
                CreateBox(20f, 10f, 5f), "Large room", null, FixedTime);

            Assert.Equal(0.5f, result.Scale);
            Assert.Equal(20f, result.BoundsMeters.X, 4);
            Assert.Equal(10f, result.BoundsMeters.Y, 4);

            var package = HologramPackageReader.Read(result.PackageBytes);
            Assert.Equal(0.5f, package.RecommendedScale);
            Assert.Equal(20f, package.BoundsMeters.X, 4);
            Assert.Equal(10f, package.BoundsMeters.Y, 4);

            var manifest = ReadManifest(result.PackageBytes);
            Assert.Equal(20f, (float)manifest["roomMap"]?["boundsMeters"]?[0], 4);
            Assert.Equal(0.5f, (float)manifest["roomMap"]?["recommendedScale"], 4);
        }

        [Fact]
        public void Export_RoomJustOverTenMeters_KeepsWithinReaderLimit()
        {
            var result = RoomMapExporter.Export(
                CreateBox(16.61f, 2f, 2f), "Just over limit", null, FixedTime, true);

            Assert.True(result.BoundsMeters.X > 10f);
            var package = HologramPackageReader.Read(result.PackageBytes);
            var scaled = package.BoundsMeters * package.RecommendedScale;
            Assert.True(scaled.X <= 10f, $"scaled width was {scaled.X}");
            Assert.True(scaled.X > 9.99f, $"scaled width was {scaled.X}");
        }

        [Fact]
        public void Export_DedupesSharedPositionsAndNormals()
        {
            float[] positions =
            {
                0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f, 0f,
                0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f, 0f
            };
            float[] normals =
            {
                0f, 1f, 0f, 0f, 1f, 0f, 0f, 1f, 0f,
                0f, 1f, 0f, 0f, 1f, 0f, 0f, 1f, 0f
            };
            uint[] indices = { 0, 1, 2, 3, 4, 5 };

            var result = RoomMapExporter.Export(
                new RoomMapGeometry(positions, normals, indices), "Dedupe", null, FixedTime);

            Assert.Equal(3, result.VertexCount);
            Assert.Equal(2, result.TriangleCount);

            var package = HologramPackageReader.Read(result.PackageBytes);
            Assert.Equal(3, package.Positions.Length);
            Assert.Equal(6, package.Indices.Length);
        }

        [Fact]
        public void Export_RecordsRoomCenterAndCompleteness()
        {
            var geometry = CreateBox(4f, 2.5f, 3f);
            Offset(geometry, new Vector3(5f, 1.5f, 2f));
            geometry.SurfaceCount = 20;

            var result = RoomMapExporter.Export(geometry, "Room", null, FixedTime, true);

            Assert.True(Vector3.Distance(result.Center, new Vector3(5f, 1.5f, 2f)) < 1e-5f);
            Assert.True(result.IsComplete);

            var package = HologramPackageReader.Read(result.PackageBytes);
            Assert.True(package.IsRoomMap);
            Assert.True(package.IsComplete);
            Assert.True(Vector3.Distance(package.RoomMapCenter.Value, new Vector3(5f, 1.5f, 2f)) < 1e-5f);

            var manifest = ReadManifest(result.PackageBytes);
            Assert.True((bool)manifest["roomMap"]?["complete"]);
        }

        [Fact]
        public void Export_IncompleteRoomMap_IsMarkedIncomplete()
        {
            var geometry = CreateBox(4f, 2.5f, 3f);
            Offset(geometry, new Vector3(5f, 1.5f, 2f));
            geometry.SurfaceCount = 6;

            var result = RoomMapExporter.Export(geometry, "Partial room", null, FixedTime, false);

            Assert.False(result.IsComplete);
            var package = HologramPackageReader.Read(result.PackageBytes);
            Assert.False(package.IsComplete);
        }

        [Fact]
        public void Export_KeepsTriangleWhenVertexIndexIsReordered()
        {
            // Vertex 5 is new after the first triangle; the old code indexed the
            // original positions array with the deduplicated vertex index (3),
            // which was a decoy and made the second triangle look degenerate.
            float[] positions =
            {
                0f, 0f, 0f,   // 0
                1f, 0f, 0f,   // 1
                0f, 1f, 0f,   // 2
                2f, 0f, 0f,   // 3, decoy
                0f, 0f, 0f,   // 4, duplicate of 0
                0f, 0f, 1f    // 5
            };
            float[] normals = new float[positions.Length];
            for (int i = 0; i < positions.Length; i += 3)
            {
                normals[i] = 0f;
                normals[i + 1] = 0f;
                normals[i + 2] = 1f;
            }
            uint[] indices = { 0, 1, 2, 5, 0, 1 };

            var result = RoomMapExporter.Export(
                new RoomMapGeometry(positions, normals, indices), "Reordered vertices", null, FixedTime);

            Assert.Equal(2, result.TriangleCount);
        }

        [Fact]
        public void Export_DecimatesDenseVertices()
        {
            var geometry = CreateGrid(245, 245, 10f, 10f);

            var result = RoomMapExporter.Export(geometry, "Dense vertices", null, FixedTime);

            Assert.True(result.VertexCount <= 60000);
            Assert.True(result.TriangleCount <= 60000);
            var package = HologramPackageReader.Read(result.PackageBytes);
            Assert.True(package.Positions.Length / 3 <= 60000);
        }

        [Fact]
        public void Export_DecimatesDenseIndices()
        {
            var geometry = CreateGrid(200, 200, 10f, 10f);

            var result = RoomMapExporter.Export(geometry, "Dense indices", null, FixedTime);

            Assert.True(result.VertexCount <= 60000);
            Assert.True(result.TriangleCount <= 60000);
            var package = HologramPackageReader.Read(result.PackageBytes);
            Assert.True(package.Indices.Length <= 180000);
        }

        [Fact]
        public void Export_NonFinitePosition_Throws()
        {
            var geometry = CreateBox(2f, 2f, 2f);
            geometry.Positions[5] = float.NaN;

            var error = Assert.Throws<RoomMapExportException>(
                () => RoomMapExporter.Export(geometry, null, null, FixedTime));

            Assert.Contains("non-finite", error.Message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void Export_IndexOutOfRange_Throws()
        {
            var geometry = CreateBox(2f, 2f, 2f);
            geometry.Indices[0] = 9999;

            var error = Assert.Throws<RoomMapExportException>(
                () => RoomMapExporter.Export(geometry, null, null, FixedTime));

            Assert.Contains("index", error.Message, StringComparison.OrdinalIgnoreCase);
        }

        private static RoomMapGeometry CreateBox(float width, float height, float depth)
        {
            float x0 = -width / 2f, x1 = width / 2f;
            float y0 = -height / 2f, y1 = height / 2f;
            float z0 = -depth / 2f, z1 = depth / 2f;

            var positions = new float[24 * 3];
            var normals = new float[24 * 3];
            var indices = new uint[36];
            int vertex = 0;
            int index = 0;

            AddFace(positions, normals, indices, ref vertex, ref index,
                new Vector3(1, 0, 0),
                new Vector3(x1, y0, z0), new Vector3(x1, y1, z0),
                new Vector3(x1, y1, z1), new Vector3(x1, y0, z1));
            AddFace(positions, normals, indices, ref vertex, ref index,
                new Vector3(-1, 0, 0),
                new Vector3(x0, y0, z1), new Vector3(x0, y1, z1),
                new Vector3(x0, y1, z0), new Vector3(x0, y0, z0));
            AddFace(positions, normals, indices, ref vertex, ref index,
                new Vector3(0, 1, 0),
                new Vector3(x0, y1, z0), new Vector3(x1, y1, z0),
                new Vector3(x1, y1, z1), new Vector3(x0, y1, z1));
            AddFace(positions, normals, indices, ref vertex, ref index,
                new Vector3(0, -1, 0),
                new Vector3(x0, y0, z1), new Vector3(x1, y0, z1),
                new Vector3(x1, y0, z0), new Vector3(x0, y0, z0));
            AddFace(positions, normals, indices, ref vertex, ref index,
                new Vector3(0, 0, 1),
                new Vector3(x1, y0, z1), new Vector3(x1, y1, z1),
                new Vector3(x0, y1, z1), new Vector3(x0, y0, z1));
            AddFace(positions, normals, indices, ref vertex, ref index,
                new Vector3(0, 0, -1),
                new Vector3(x0, y0, z0), new Vector3(x1, y0, z0),
                new Vector3(x1, y1, z0), new Vector3(x0, y1, z0));

            return new RoomMapGeometry(positions, normals, indices);
        }

        private static void Offset(RoomMapGeometry geometry, Vector3 offset)
        {
            for (int i = 0; i < geometry.Positions.Length; i += 3)
            {
                geometry.Positions[i] += offset.X;
                geometry.Positions[i + 1] += offset.Y;
                geometry.Positions[i + 2] += offset.Z;
            }
        }

        private static void AddFace(
            float[] positions,
            float[] normals,
            uint[] indices,
            ref int vertex,
            ref int index,
            Vector3 normal,
            Vector3 a,
            Vector3 b,
            Vector3 c,
            Vector3 d)
        {
            int baseVertex = vertex;
            WriteVertex(positions, normals, ref vertex, a, normal);
            WriteVertex(positions, normals, ref vertex, b, normal);
            WriteVertex(positions, normals, ref vertex, c, normal);
            WriteVertex(positions, normals, ref vertex, d, normal);

            indices[index++] = (uint)baseVertex;
            indices[index++] = (uint)(baseVertex + 1);
            indices[index++] = (uint)(baseVertex + 2);
            indices[index++] = (uint)baseVertex;
            indices[index++] = (uint)(baseVertex + 2);
            indices[index++] = (uint)(baseVertex + 3);
        }

        private static void WriteVertex(
            float[] positions,
            float[] normals,
            ref int vertex,
            Vector3 position,
            Vector3 normal)
        {
            int o = vertex * 3;
            positions[o] = position.X;
            positions[o + 1] = position.Y;
            positions[o + 2] = position.Z;
            normals[o] = normal.X;
            normals[o + 1] = normal.Y;
            normals[o + 2] = normal.Z;
            vertex++;
        }

        private static RoomMapGeometry CreateGrid(int divisionsX, int divisionsY, float width, float depth)
        {
            int xCount = divisionsX + 1;
            int yCount = divisionsY + 1;
            int vertexCount = xCount * yCount;
            var positions = new float[vertexCount * 3];
            var normals = new float[vertexCount * 3];
            var indices = new uint[divisionsX * divisionsY * 6];

            for (int y = 0; y < yCount; y++)
            {
                for (int x = 0; x < xCount; x++)
                {
                    int o = (y * xCount + x) * 3;
                    positions[o] = -width / 2f + width * x / (float)divisionsX;
                    positions[o + 1] = 0f;
                    positions[o + 2] = -depth / 2f + depth * y / (float)divisionsY;
                    normals[o] = 0f;
                    normals[o + 1] = 1f;
                    normals[o + 2] = 0f;
                }
            }

            int index = 0;
            for (int y = 0; y < divisionsY; y++)
            {
                for (int x = 0; x < divisionsX; x++)
                {
                    int a = y * xCount + x;
                    int b = a + 1;
                    int c = a + xCount;
                    int d = c + 1;
                    indices[index++] = (uint)a;
                    indices[index++] = (uint)c;
                    indices[index++] = (uint)b;
                    indices[index++] = (uint)b;
                    indices[index++] = (uint)c;
                    indices[index++] = (uint)d;
                }
            }

            return new RoomMapGeometry(positions, normals, indices);
        }

        private static JObject ReadManifest(byte[] package)
        {
            using (var stream = new MemoryStream(package))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
            using (var entry = archive.GetEntry("manifest.json").Open())
            using (var reader = new StreamReader(entry))
                return JObject.Parse(reader.ReadToEnd());
        }
    }
}