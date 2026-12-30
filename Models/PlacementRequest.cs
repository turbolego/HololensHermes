using System;
using System.Linq;
using System.Numerics;
using Newtonsoft.Json.Linq;

namespace HololensHermes.Models
{
    /// <summary>
    /// Structured placement request carried in a hologram manifest. The manifest
    /// keeps the model contract machine-readable: Hermes can state a direction
    /// and distance instead of relying on fragile natural-language parsing.
    /// </summary>
    public sealed class PlacementRequest
    {
        public string Direction { get; set; }
        public float DistanceMeters { get; set; }
        public Vector3? DimensionsMeters { get; set; }

        public bool IsValid =>
            !string.IsNullOrWhiteSpace(Direction) &&
            IsPositiveFinite(DistanceMeters) &&
            (!DimensionsMeters.HasValue || IsPositiveFinite(DimensionsMeters.Value));

        private static bool IsPositiveFinite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value) && value > 0f;

        private static bool IsPositiveFinite(Vector3 value) =>
            IsPositiveFinite(value.X) && IsPositiveFinite(value.Y) && IsPositiveFinite(value.Z);

        internal static PlacementRequest TryParse(JObject manifest)
        {
            if (manifest == null) return null;
            var token = manifest["placementRequest"];
            if (token == null) return null;
            if (token.Type != JTokenType.Object) return null;

            var obj = (JObject)token;
            var direction = obj["direction"]?.Type == JTokenType.String
                ? obj["direction"].Value<string>()?.Trim().ToLowerInvariant()
                : null;
            if (string.IsNullOrWhiteSpace(direction)) return null;

            float distance;
            if (obj["distanceMeters"] == null ||
                (obj["distanceMeters"].Type != JTokenType.Float &&
                 obj["distanceMeters"].Type != JTokenType.Integer) ||
                !float.TryParse(obj["distanceMeters"].ToString(), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out distance))
                return null;

            Vector3? dimensions = null;
            var dimensionsToken = obj["dimensionsMeters"];
            if (dimensionsToken != null)
            {
                if (dimensionsToken.Type != JTokenType.Array ||
                    dimensionsToken.Count() != 3) return null;
                try
                {
                    dimensions = new Vector3(
                        dimensionsToken[0].Value<float>(),
                        dimensionsToken[1].Value<float>(),
                        dimensionsToken[2].Value<float>());
                }
                catch (Exception)
                {
                    return null;
                }
                if (!IsPositiveFinite(dimensions.Value)) return null;
            }

            return new PlacementRequest
            {
                Direction = direction,
                DistanceMeters = distance,
                DimensionsMeters = dimensions
            };
        }
    }
}