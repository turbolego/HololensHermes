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
        private static readonly TimeSpan ObservationTimeout = TimeSpan.FromSeconds(10);

        private readonly SpatialSurfaceObserver _observer = new SpatialSurfaceObserver();
        private SpatialStationaryFrameOfReference stationaryFrame;
        private string frameId;

        /// <summary>
        /// Frame used for captures. The app supplies its launch-time stationary
        /// frame so stored room maps and rendered holograms share one origin.
        /// </summary>
        public SpatialStationaryFrameOfReference StationaryFrame
        {
            get => stationaryFrame;
            set => stationaryFrame = value;
        }

        /// <summary>Identity of <see cref="StationaryFrame"/>, stored in the manifest.</summary>
        public string FrameId
        {
            get => frameId;
            set => frameId = value;
        }

        public async Task<RoomMapExportResult> CaptureAsync(
            CancellationToken cancellationToken = default,
            Action<RoomMapCoverage> progress = null,
            SpatialStationaryFrameOfReference stationaryFrame = null,
            string frameId = null)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!SpatialSurfaceObserver.IsSupported())
                throw new InvalidOperationException("Spatial mapping is not supported on this device.");

            var access = await SpatialSurfaceObserver.RequestAccessAsync();
            if (access != SpatialPerceptionAccessStatus.Allowed)
                throw new InvalidOperationException($"Spatial mapping access failed: {access}.");

            var frame = stationaryFrame ?? StationaryFrame;
            var id = frameId ?? FrameId;
            SpatialCoordinateSystem coordinateSystem;
            if (frame != null)
            {
                coordinateSystem = frame.CoordinateSystem;
            }
            else
            {
                frame = SpatialLocator.GetDefault().CreateStationaryFrameOfReferenceAtCurrentLocation();
                coordinateSystem = frame.CoordinateSystem;
            }
            if (string.IsNullOrWhiteSpace(id))
                id = Guid.NewGuid().ToString("N");
            var box = new SpatialBoundingBox();
            box.Center = Vector3.Zero;
            box.Extents = BoundingBoxSize / 2f;
            _observer.SetBoundingVolume(SpatialBoundingVolume.FromBox(coordinateSystem, box));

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
                    var mesh = await pair.Value.TryComputeLatestMeshAsync(
                        2000.0,
                        new SpatialSurfaceMeshOptions { IncludeVertexNormals = true });
                    if (mesh == null || mesh.VertexPositions == null || mesh.TriangleIndices == null ||
                        mesh.VertexNormals == null) continue;

                    Matrix4x4? transform = mesh.CoordinateSystem.TryGetTransformTo(coordinateSystem);
                    if (transform == null) continue;

                    var positions = SpatialMeshBufferReader.ReadPositions(mesh.VertexPositions, mesh.VertexPositionScale);
                    var normals = SpatialMeshBufferReader.ReadNormals(mesh.VertexNormals);
                    var indices = SpatialMeshBufferReader.ReadIndices(mesh.TriangleIndices);
                    accumulator.AddSurface(positions, normals, indices, transform.Value);
                    processed++;

                    if (progress != null && (processed == 1 || processed % 4 == 0))
                    {
                        progress(RoomMapCoverage.Estimate(accumulator.Build()));
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is NotSupportedException ||
                                           ex is AggregateException || ex is ArgumentNullException)
                {
                    // One bad surface should not discard the rest of the room.
                }

                if (processed >= MaxSurfaces) break;
            }

            if (accumulator.IsEmpty)
                throw new InvalidOperationException("The spatial map contains no triangles. Try capturing again after looking around.");

            var geometry = accumulator.Build();
            var name = "Room map " + DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm");
            var truncated = processed >= MaxSurfaces;
            var complete = !truncated && processed >= 8 && accumulator.TriangleCount >= 200;

            // Clustering, deduplication, ZIP compression, and strict package
            // validation are CPU-heavy; keep them off the rendering/UI thread.
            return await Task.Run(() => RoomMapExporter.Export(
                geometry, name, complete: complete, frameId: id));
        }
    }
}