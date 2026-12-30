using System;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Windows.Perception.Spatial;
using Windows.Perception.Spatial.Surfaces;

namespace HololensHermes.Services
{
    /// <summary>
    /// Captures the current HoloLens spatial-surface map, transforms it into the
    /// stationary frame, and exports the app's hologram package format. The
    /// controller sends the resulting ZIP through Telegram; this class stays
    /// UWP-only and is covered by the pure accumulator/decimator/exporter tests.
    /// </summary>
    public sealed class RoomMapCaptureService
    {
        private const int MaxSurfaces = 256;
        private static readonly Vector3 BoundingBoxSize = new Vector3(20f, 20f, 20f);
        private static readonly TimeSpan MeshTimeout = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan ObservationTimeout = TimeSpan.FromSeconds(10);

        private readonly SpatialSurfaceObserver _observer = new SpatialSurfaceObserver();

        public async Task<RoomMapExportResult> CaptureAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!SpatialSurfaceObserver.IsSupported())
                throw new InvalidOperationException("Spatial mapping is not supported on this device.");

            var access = await SpatialSurfaceObserver.RequestAccessAsync();
            if (access != SpatialPerceptionAccessStatus.Ok)
                throw new InvalidOperationException($"Spatial mapping access failed: {access}.");

            var stationary = await SpatialLocator.GetDefault().GetStationaryCoordinateSystemAsync();
            var coordinateSystem = stationary.CoordinateSystem;
            _observer.SetBoundingVolume(SpatialBoundingVolume.FromBox(
                coordinateSystem,
                new SpatialBoundingBox(
                    new Vector3(-BoundingBoxSize.X / 2f, -BoundingBoxSize.Y / 2f, -BoundingBoxSize.Z / 2f),
                    new Vector3(BoundingBoxSize.X / 2f, BoundingBoxSize.Y / 2f, BoundingBoxSize.Z / 2f))));

            var deadline = DateTime.UtcNow + ObservationTimeout;
            while (_observer.GetObservedSurfaces().Count == 0 && DateTime.UtcNow < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await Task.Delay(100, cancellationToken);
            }

            if (_observer.GetObservedSurfaces().Count == 0)
                throw new InvalidOperationException("No spatial surfaces were observed. Look around the room and try again.");

            var accumulator = new RoomMeshAccumulator();
            int processed = 0;
            foreach (var pair in _observer.GetObservedSurfaces())
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var mesh = await pair.Value.TryComputeLatestMeshAsync(MeshTimeout, SpatialSurfaceMeshOptions.None);
                    if (mesh == null) continue;

                    Matrix4x4 transform;
                    if (!mesh.CoordinateSystem.TryGetTransformTo(coordinateSystem, out transform)) continue;

                    var positions = SpatialMeshBufferReader.ReadPositions(mesh.VertexPositions, mesh.VertexPositionScale);
                    var normals = SpatialMeshBufferReader.ReadNormals(mesh.VertexNormals);
                    var indices = SpatialMeshBufferReader.ReadIndices(mesh.TriangleIndices);
                    accumulator.AddSurface(positions, normals, indices, transform);
                    processed++;
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is NotSupportedException ||
                                           ex is AggregateException)
                {
                    // One bad surface should not discard the rest of the room.
                }

                if (processed >= MaxSurfaces) break;
            }

            if (accumulator.IsEmpty)
                throw new InvalidOperationException("The spatial map contains no triangles. Try capturing again after looking around.");

            return RoomMapExporter.Export(
                accumulator.Build(),
                "Room map " + DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm"));
        }
    }
}