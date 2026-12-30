using System.Numerics;

namespace HololensHermes.Models
{
    public sealed class HologramPackage
    {
        internal HologramPackage(string assetId, string name, float recommendedScale,
            string placement, Vector3[] positions, Vector3[] normals, Vector3[] colors,
            ushort[] indices, Vector3 boundsMeters,
            Vector3? roomMapCenter = null, bool isRoomMap = false, bool isComplete = false,
            int surfaceCount = 0, int triangleCount = 0, PlacementRequest placementRequest = null,
            int coverageMask = 0, string frameId = null)
        {
            AssetId = assetId;
            Name = name;
            RecommendedScale = recommendedScale;
            Placement = placement;
            Positions = positions;
            Normals = normals;
            Colors = colors;
            Indices = indices;
            BoundsMeters = boundsMeters;
            RoomMapCenter = roomMapCenter;
            IsRoomMap = isRoomMap;
            IsComplete = isComplete;
            SurfaceCount = surfaceCount;
            TriangleCount = triangleCount;
            PlacementRequest = placementRequest;
            CoverageMask = coverageMask & 0xFF;
            FrameId = frameId;
        }

        /// <summary>
        /// Creates a non-room hologram used for overlays such as room-coverage
        /// markers. Geometry is supplied in world coordinates and is drawn by
        /// the model renderer without head-relative placement.
        /// </summary>
        public static HologramPackage CreateCoverage(
            string assetId,
            string name,
            Vector3[] positions,
            Vector3[] normals,
            Vector3[] colors,
            ushort[] indices,
            Vector3 boundsMeters,
            int surfaceCount,
            int triangleCount,
            int coverageMask)
        {
            return new HologramPackage(
                assetId ?? "room-coverage",
                name ?? "Coverage",
                1f,
                "surface",
                positions,
                normals,
                colors,
                indices,
                boundsMeters,
                null,
                false,
                true,
                surfaceCount,
                triangleCount,
                null,
                coverageMask);
        }

        public string AssetId { get; private set; }
        public string Name { get; private set; }
        public float RecommendedScale { get; private set; }
        public string Placement { get; private set; }
        public Vector3[] Positions { get; private set; }
        public Vector3[] Normals { get; private set; }
        public Vector3[] Colors { get; private set; }
        public ushort[] Indices { get; private set; }
        public Vector3 BoundsMeters { get; private set; }

        public Vector3? RoomMapCenter { get; private set; }
        public bool IsRoomMap { get; private set; }
        public bool IsComplete { get; private set; }
        public int SurfaceCount { get; private set; }
        public int TriangleCount { get; private set; }
        public int CoverageMask { get; private set; }
        public string FrameId { get; private set; }
        public int CoveredCorners
        {
            get
            {
                int count = 0;
                for (int i = 0; i < 8; i++)
                    if ((CoverageMask & (1 << i)) != 0) count++;
                return count;
            }
        }

        public float CoveragePercent => 100f * CoveredCorners / 8f;
        public PlacementRequest PlacementRequest { get; private set; }
    }
}
