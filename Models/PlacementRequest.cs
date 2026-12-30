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

            double distanceValue;
            float distance;
            if (obj["distanceMeters"] == null ||
                !TryReadNumber(obj["distanceMeters"], out distanceValue) ||
                float.IsNaN((float)distanceValue) || float.IsInfinity((float)distanceValue) ||
                (float)distanceValue <= 0f)
                return null;
            distance = (float)distanceValue;

            Vector3? dimensions = null;
            var dimensionsToken = obj["dimensionsMeters"];
            if (dimensionsToken != null)
            {
                if (dimensionsToken.Type != JTokenType.Array ||
                    dimensionsToken.Count() != 3) return null;
                try
                {
                    double x, y, z;
                    if (!TryReadNumber(dimensionsToken[0], out x) ||
                        !TryReadNumber(dimensionsToken[1], out y) ||
                        !TryReadNumber(dimensionsToken[2], out z))
                        return null;
                    dimensions = new Vector3((float)x, (float)y, (float)z);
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

        private static bool TryReadNumber(JToken token, out double value)
        {
            value = 0d;
            if (token == null ||
                (token.Type != JTokenType.Float && token.Type != JTokenType.Integer))
                return false;
            try
            {
                value = token.Value<double>();
                return !double.IsNaN(value) && !double.IsInfinity(value);
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}