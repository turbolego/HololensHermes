using System.IO;
using System.IO.Compression;
using System.Numerics;
using HololensHermes.HologramPackageTool;
using HololensHermes.Models;
using HololensHermes.Services;
using Xunit;

namespace HololensHermes.Tests
{
    public sealed class PlacementResolverTests
    {
        private static readonly HologramPackage Cube =
            HologramPackageReader.Read(CubePackageGenerator.Create());

        [Fact]
        public void Resolve_NoRequest_PlacesInFront()
        {
            var room = CreateRoom(8f, 3f, 6f, new Vector3(0f, 1.5f, 0f), true);
            var head = new HeadPose(new Vector3(0f, 1.5f, 0f), Vector3.UnitZ);

            var result = PlacementResolver.Resolve(Cube, room, head, null);

            Assert.Equal(PlacementMode.Default, result.Mode);
            Assert.False(result.UsedRoomMap);
            Assert.Equal(1.35f, result.Position.Z, 3);
            Assert.Equal(0.5f, result.Position.Y, 3); // floor + half cube height
        }

        [Fact]
        public void Resolve_RightUsesRoomMapAndFloor()
        {
            var room = CreateRoom(8f, 3f, 6f, new Vector3(0f, 1.5f, 0f), true);
            var head = new HeadPose(new Vector3(0f, 1.5f, 0f), new Vector3(0f, 0f, -1f));
            var request = new PlacementRequest
            {
                Direction = "right",
                DistanceMeters = 1f,
                DimensionsMeters = Vector3.One
            };

            Assert.True(room.IsComplete, "room should be complete");
            Assert.True(room.RoomMapCenter.HasValue, "room center should be present");
            var result = PlacementResolver.Resolve(Cube, room, head, request);
            Assert.True(result.Mode == PlacementMode.RoomMap, result.Reason);

            Assert.Equal(PlacementMode.RoomMap, result.Mode);
            Assert.True(result.UsedRoomMap);
            Assert.Equal(1f, result.Position.X, 3);
            Assert.Equal(0f, result.Position.Z, 3);
            Assert.Equal(0.5f, result.Position.Y, 3);
        }

        [Fact]
        public void Resolve_RoomCenterIsAppliedToCoordinates()
        {
            var center = new Vector3(5f, 1.5f, 2f);
            var room = CreateRoom(8f, 3f, 6f, center, true);
            var head = new HeadPose(center, new Vector3(0f, 0f, -1f));
            var request = new PlacementRequest
            {
                Direction = "right",
                DistanceMeters = 1f,
                DimensionsMeters = Vector3.One
            };

            var result = PlacementResolver.Resolve(Cube, room, head, request);

            Assert.Equal(PlacementMode.RoomMap, result.Mode);
            Assert.Equal(6f, result.Position.X, 3);
            Assert.Equal(2f, result.Position.Z, 3);
            Assert.Equal(0.5f, result.Position.Y, 3); // room floor at center.Y - 1.5
        }

        [Fact]
        public void Resolve_RequestDimensionsPropagateScaleToPlacement()
        {
            var model = CreateCubePackage(0.5f);
            var room = CreateRoom(8f, 3f, 6f, new Vector3(0f, 1.5f, 0f), true);
            var head = new HeadPose(new Vector3(0f, 1.5f, 0f), new Vector3(0f, 0f, -1f));
            var request = new PlacementRequest
            {
                Direction = "right",
                DistanceMeters = 1f,
                DimensionsMeters = new Vector3(2f, 2f, 2f)
            };

            var result = PlacementResolver.Resolve(model, room, head, request);

            Assert.True(result.Mode == PlacementMode.RoomMap, result.Reason);
            Assert.Equal(new Vector3(4f, 4f, 4f), result.Scale);
            Assert.Equal(1f, result.Position.X, 3);
            Assert.Equal(1f, result.Position.Y, 3); // floor + half of requested 2 m height
        }

        [Fact]
        public void Resolve_LargeRoomUsesUnscaledPhysicalBounds()
        {
            var room = CreateRoom(20f, 3f, 8f, new Vector3(0f, 1.5f, 0f), true);
            Assert.Equal(20f, room.BoundsMeters.X, 3);
            Assert.Equal(0.5f, room.RecommendedScale, 3);

            var head = new HeadPose(new Vector3(0f, 1.5f, 0f), new Vector3(0f, 0f, -1f));
            var request = new PlacementRequest
            {
                Direction = "right",
                DistanceMeters = 9.2f,
                DimensionsMeters = Vector3.One
            };

            var result = PlacementResolver.Resolve(Cube, room, head, request);

            Assert.True(result.Mode == PlacementMode.RoomMap, result.Reason);
            Assert.Equal(9.2f, result.Position.X, 3);
        }

        [Fact]
        public void Resolve_IncompleteRoomMap_FallsBackToDefault()
        {
            var room = CreateRoom(8f, 3f, 6f, Vector3.Zero, false);
            var head = new HeadPose(new Vector3(0f, 1.5f, 0f), Vector3.UnitZ);
            var request = new PlacementRequest
            {
                Direction = "right",
                DistanceMeters = 1f,
                DimensionsMeters = Vector3.One
            };

            var result = PlacementResolver.Resolve(Cube, room, head, request);

            Assert.Equal(PlacementMode.Default, result.Mode);
            Assert.False(result.UsedRoomMap);
            Assert.Contains("not complete", result.Reason);
        }

        [Fact]
        public void Resolve_NoRoomMap_FallsBackToDefault()
        {
            var head = new HeadPose(new Vector3(0f, 1.5f, 0f), Vector3.UnitZ);
            var request = new PlacementRequest
            {
                Direction = "right",
                DistanceMeters = 1f,
                DimensionsMeters = Vector3.One
            };

            var result = PlacementResolver.Resolve(Cube, null, head, request);

            Assert.Equal(PlacementMode.Default, result.Mode);
            Assert.Contains("not complete", result.Reason);
        }

        [Fact]
        public void Resolve_TooLittleSpace_FallsBackToDefault()
        {
            var room = CreateRoom(2f, 2.5f, 2f, Vector3.Zero, true);
            var head = new HeadPose(new Vector3(0f, 1.5f, 0f), Vector3.UnitZ);
            var request = new PlacementRequest
            {
                Direction = "right",
                DistanceMeters = 1f,
                DimensionsMeters = Vector3.One
            };

            var result = PlacementResolver.Resolve(Cube, room, head, request);

            Assert.Equal(PlacementMode.Default, result.Mode);
            Assert.Contains("Not enough room", result.Reason);
        }

        [Fact]
        public void Resolve_InvalidDirection_FallsBackToDefault()
        {
            var room = CreateRoom(8f, 3f, 6f, new Vector3(0f, 1.5f, 0f), true);
            var head = new HeadPose(new Vector3(0f, 1.5f, 0f), Vector3.UnitZ);
            var request = new PlacementRequest
            {
                Direction = "sideways",
                DistanceMeters = 1f,
                DimensionsMeters = Vector3.One
            };

            var result = PlacementResolver.Resolve(Cube, room, head, request);

            Assert.Equal(PlacementMode.Default, result.Mode);
            Assert.Contains("not recognized", result.Reason);
        }

        private static HologramPackage CreateRoom(float width, float height, float depth,
            Vector3 center, bool complete)
        {
            var geometry = CreateBox(width, height, depth);
            for (int i = 0; i < geometry.Positions.Length; i += 3)
            {
                geometry.Positions[i] += center.X;
                geometry.Positions[i + 1] += center.Y;
                geometry.Positions[i + 2] += center.Z;
            }
            geometry.SurfaceCount = 20;
            var result = RoomMapExporter.Export(geometry, "Room", null, null, complete);
            return HologramPackageReader.Read(result.PackageBytes);
        }

        private static HologramPackage CreateCubePackage(float recommendedScale)
        {
            var source = CubePackageGenerator.Create();
            using (var input = new MemoryStream(source))
            using (var archive = new ZipArchive(input, ZipArchiveMode.Read))
            using (var output = new MemoryStream())
            {
                using (var copy = new ZipArchive(output, ZipArchiveMode.Create))
                {
                    foreach (var entry in archive.Entries)
                    {
                        using (var entryStream = entry.Open())
                        using (var ms = new MemoryStream())
                        {
                            entryStream.CopyTo(ms);
                            var bytes = ms.ToArray();
                            if (entry.FullName == "manifest.json")
                            {
                                var text = System.Text.Encoding.UTF8.GetString(bytes);
                                text = text.Replace("\"recommendedScale\":1",
                                    $"\"recommendedScale\":{recommendedScale.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
                                bytes = System.Text.Encoding.UTF8.GetBytes(text);
                            }
                            var copyEntry = copy.CreateEntry(entry.FullName);
                            using (var copyStream = copyEntry.Open()) copyStream.Write(bytes, 0, bytes.Length);
                        }
                    }
                }
                return HologramPackageReader.Read(output.ToArray());
            }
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

        private static void AddFace(float[] positions, float[] normals, uint[] indices,
            ref int vertex, ref int index, Vector3 normal,
            Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            WriteVertex(positions, normals, ref vertex, a, normal);
            WriteVertex(positions, normals, ref vertex, b, normal);
            WriteVertex(positions, normals, ref vertex, c, normal);
            WriteVertex(positions, normals, ref vertex, d, normal);

            indices[index++] = (uint)vertex - 4;
            indices[index++] = (uint)(vertex - 3);
            indices[index++] = (uint)(vertex - 2);
            indices[index++] = (uint)(vertex - 4);
            indices[index++] = (uint)(vertex - 2);
            indices[index++] = (uint)(vertex - 1);
        }

        private static void WriteVertex(float[] positions, float[] normals, ref int vertex,
            Vector3 position, Vector3 normal)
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
    }
}