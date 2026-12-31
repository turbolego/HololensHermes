using System;
using System.Numerics;
using HololensHermes.Models;

namespace HololensHermes.Services
{
    /// <summary>
    /// Resolves a model's world transform from a head pose, an optional structured
    /// placement request, and the last complete room map. Explicit requests fall
    /// back to the default front placement when the map is missing/incomplete or
    /// the requested volume does not fit.
    /// </summary>
    public static class PlacementResolver
    {
        public const float DefaultDistanceMeters = 1.35f;
        private const float RoomMarginMeters = 0.02f;

        public static PlacementResult Resolve(
            HologramPackage model,
            HologramPackage roomMap,
            HeadPose head,
            PlacementRequest request)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            if (head.Position == default && head.Forward == default)
                throw new ArgumentException("A head pose is required.", nameof(head));

            var modelBounds = model.BoundsMeters * model.RecommendedScale;
            var placementScale = Vector3.One;
            if (request != null && request.IsValid && request.DimensionsMeters.HasValue)
            {
                var requested = request.DimensionsMeters.Value;
                var rendered = model.BoundsMeters * model.RecommendedScale;
                if (rendered.X > 0f && rendered.Y > 0f && rendered.Z > 0f)
                    placementScale = new Vector3(
                        requested.X / rendered.X,
                        requested.Y / rendered.Y,
                        requested.Z / rendered.Z);
                modelBounds = requested;
            }
            var modelHalf = modelBounds * 0.5f;
            var forward = Flatten(head.Forward);

            var defaultPosition = head.Position + forward * DefaultDistanceMeters -
                Vector3.UnitY * Math.Min(0.7f, modelHalf.Y);

            RoomBounds roomBounds = null;

            if (roomMap != null && roomMap.IsComplete && roomMap.RoomMapCenter.HasValue)
            {
                if (roomBounds == null) roomBounds = GetRoomBounds(roomMap);
                var floorY = roomBounds.Min.Y;
                if (IsInside(new Vector3(defaultPosition.X, floorY + modelHalf.Y, defaultPosition.Z),
                    modelHalf, roomBounds.Min, roomBounds.Max, RoomMarginMeters))
                    defaultPosition = new Vector3(defaultPosition.X, floorY + modelHalf.Y, defaultPosition.Z);
            }

            if (request == null || !request.IsValid)
                return new PlacementResult(defaultPosition, Quaternion.Identity,
                    PlacementMode.Default, "Default placement in front of the user.");

            Vector3 direction;
            if (!TryGetDirection(request.Direction, forward, out direction))
                return new PlacementResult(defaultPosition, Quaternion.Identity,
                    PlacementMode.Default, "Placement direction was not recognized; using default placement.");

            Vector3 specified = head.Position + direction * request.DistanceMeters;
            if (Math.Abs(direction.Y) < 0.001f && roomMap != null && roomMap.IsComplete &&
                roomMap.RoomMapCenter.HasValue)
            {
                if (roomBounds == null) roomBounds = GetRoomBounds(roomMap);
                specified = new Vector3(specified.X, roomBounds.Min.Y + modelHalf.Y, specified.Z);
            }

            if (roomMap == null || !roomMap.IsComplete || !roomMap.RoomMapCenter.HasValue)
                return new PlacementResult(defaultPosition, Quaternion.Identity,
                    PlacementMode.Default, "The room map is not complete; using default placement.");

            if (roomBounds == null) roomBounds = GetRoomBounds(roomMap);
            if (!IsInside(specified, modelHalf, roomBounds.Min, roomBounds.Max, RoomMarginMeters))
                return new PlacementResult(defaultPosition, Quaternion.Identity,
                    PlacementMode.Default, "Not enough room space at the requested position; using default placement.");

            return new PlacementResult(specified, Quaternion.Identity,
                PlacementMode.RoomMap, "Placed using the room map.", placementScale);
        }

        private static Vector3 Flatten(Vector3 forward)
        {
            forward.Y = 0f;
            return forward.LengthSquared() < 0.000001f ? Vector3.UnitZ : Vector3.Normalize(forward);
        }

        private static bool TryGetDirection(string direction, Vector3 forward, out Vector3 result)
        {
            var value = (direction ?? string.Empty).Trim().ToLowerInvariant();
            var right = Vector3.Cross(forward, Vector3.UnitY);
            if (right.LengthSquared() < 0.000001f) right = Vector3.UnitX;
            else right = Vector3.Normalize(right);

            switch (value)
            {
                case "front":
                case "forward":
                case "ahead":
                case "in front":
                    result = forward;
                    return true;
                case "right":
                case "to my right":
                    result = right;
                    return true;
                case "left":
                case "to my left":
                    result = -right;
                    return true;
                case "behind":
                case "back":
                case "behind me":
                    result = -forward;
                    return true;
                case "up":
                    result = Vector3.UnitY;
                    return true;
                case "down":
                    result = -Vector3.UnitY;
                    return true;
                case "default":
                case "any":
                    result = forward;
                    return true;
                default:
                    result = Vector3.Zero;
                    return false;
            }
        }

        private sealed class RoomBounds
        {
            public Vector3 Min;
            public Vector3 Max;
        }

        private static RoomBounds GetRoomBounds(HologramPackage roomMap)
        {
            // BoundsMeters are the physical room dimensions; RecommendedScale is
            // only a render-size hint for oversized captures and must not shrink
            // the floor/placement bounds.
            var bounds = roomMap.BoundsMeters;
            var center = roomMap.RoomMapCenter.Value;
            return new RoomBounds
            {
                Min = new Vector3(center.X - bounds.X * 0.5f, center.Y - bounds.Y * 0.5f,
                    center.Z - bounds.Z * 0.5f),
                Max = new Vector3(center.X + bounds.X * 0.5f, center.Y + bounds.Y * 0.5f,
                    center.Z + bounds.Z * 0.5f)
            };
        }

        private static bool IsInside(Vector3 center, Vector3 halfExtents, Vector3 min, Vector3 max, float margin)
        {
            return center.X - halfExtents.X >= min.X + margin &&
                center.X + halfExtents.X <= max.X - margin &&
                center.Z - halfExtents.Z >= min.Z + margin &&
                center.Z + halfExtents.Z <= max.Z - margin &&
                center.Y - halfExtents.Y >= min.Y &&
                center.Y + halfExtents.Y <= max.Y;
        }
    }
}