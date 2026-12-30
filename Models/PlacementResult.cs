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
        {
            Position = position;
            Rotation = rotation;
            Mode = mode;
            Reason = reason ?? string.Empty;
        }

        public Vector3 Position { get; }
        public Quaternion Rotation { get; }
        public PlacementMode Mode { get; }
        public string Reason { get; }

        public bool UsedRoomMap => Mode == PlacementMode.RoomMap;
    }
}