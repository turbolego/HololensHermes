using System.Numerics;

namespace HololensHermes.Models
{
    public sealed class HologramPackage
    {
        internal HologramPackage(string assetId, string name, float recommendedScale,
            string placement, Vector3[] positions, Vector3[] normals, Vector3[] colors,
            ushort[] indices, Vector3 boundsMeters)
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
    }
}
