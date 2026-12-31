using System.Numerics;

namespace HololensHermes.Models
{
    public enum PlacementMode
    {
        Default,
        RoomMap
    }

    /// <summary>Result of resolving where a model should be placed.</summary>
    public sealed class PlacementResult
    {
        public PlacementResult(Vector3 position, Quaternion rotation, PlacementMode mode, string reason)
            : this(position, rotation, mode, reason, Vector3.One)
        {
        }

        public PlacementResult(Vector3 position, Quaternion rotation, PlacementMode mode,
            string reason, Vector3 scale)
        {
            Position = position;
            Rotation = rotation;
            Mode = mode;
            Reason = reason ?? string.Empty;
            Scale = scale;
        }

        public Vector3 Position { get; }
        public Quaternion Rotation { get; }
        public PlacementMode Mode { get; }
        public string Reason { get; }
        public Vector3 Scale { get; }

        public bool UsedRoomMap => Mode == PlacementMode.RoomMap;
    }
}