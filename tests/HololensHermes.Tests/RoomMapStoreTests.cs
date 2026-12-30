using HololensHermes.HologramPackageTool;
using HololensHermes.Models;
using HololensHermes.Services;
using Xunit;

namespace HololensHermes.Tests
{
    public sealed class RoomMapStoreTests
    {
        private static byte[] CreateRoomBytes(float width, float height, float depth, bool complete,
            string frameId = null)
        {
            var geometry = new RoomMapGeometry(
                new[] { -1f, 0f, -1f, 1f, 0f, -1f, 0f, 1f, 0f, -1f, 1f, 0f },
                new[] { 0f, 0f, 1f, 0f, 0f, 1f, 0f, 0f, 1f, 0f, 0f, 1f },
                new uint[] { 0, 1, 2, 0, 2, 3 });
            geometry.SurfaceCount = 8;
            return RoomMapExporter.Export(geometry, "Room", null, null, complete, frameId).PackageBytes;
        }

        private static HologramPackage CreateRoom(float width, float height, float depth, bool complete) =>
            HologramPackageReader.Read(CreateRoomBytes(width, height, depth, complete));

        [Fact]
        public void Store_RoundTripsCompleteRoomMap()
        {
            var room = CreateRoom(2f, 2.5f, 3f, true);
            var store = new RoomMapStore();

            Assert.NotNull(room);
            Assert.True(store.TrySetPackage(CreateRoomBytes(2f, 2.5f, 3f, true)));
            Assert.True(store.IsComplete);
            Assert.True(store.HasPackage);
            Assert.NotNull(store.Package);
        }

        [Fact]
        public void Store_RejectsNonRoomModel()
        {
            var cube = HologramPackageReader.Read(CubePackageGenerator.Create());
            var store = new RoomMapStore();

            Assert.False(cube.IsRoomMap);
            Assert.False(store.TrySetPackage(cube));
            Assert.False(store.HasPackage);
        }

        [Fact]
        public void Store_AcceptsRoomMapPackage()
        {
            var room = CreateRoom(4f, 3f, 4f, true);
            var store = new RoomMapStore();

            Assert.True(store.TrySetPackage(room));
            Assert.True(store.HasPackage);
            Assert.True(store.IsComplete);
        }

        [Fact]
        public void Store_FrameIdMismatch_RejectsImportedMap()
        {
            var bytes = CreateRoomBytes(2f, 2.5f, 3f, true, "frame-a");
            var package = HologramPackageReader.Read(bytes);
            Assert.Equal("frame-a", package.FrameId);

            var store = new RoomMapStore();
            Assert.True(store.TrySetPackage(bytes, "frame-a"));
            Assert.False(store.TrySetPackage(bytes, "frame-b"));
            Assert.True(store.HasPackage);
            Assert.Equal("frame-a", store.Package.FrameId);
        }

        [Fact]
        public void Store_ReplacesIncompleteWithComplete()
        {
            var incomplete = CreateRoomBytes(2f, 2.5f, 3f, false);
            var complete = CreateRoomBytes(4f, 3f, 4f, true);
            var store = new RoomMapStore();

            Assert.True(store.TrySetPackage(incomplete));
            Assert.False(store.IsComplete);

            Assert.True(store.TrySetPackage(complete));
            Assert.True(store.IsComplete);
            Assert.NotNull(store.Package);
        }
    }
}