using System.Numerics;

namespace HololensHermes.Models
{
    /// <summary>
    /// A head pose expressed in the same coordinate frame as a hologram package
    /// (normally the HoloLens stationary frame). UWP callers convert
    /// <see cref="Windows.UI.Input.Spatial.SpatialPointerPose"/> to this struct.
    /// </summary>
    public struct HeadPose
    {
        public HeadPose(Vector3 position, Vector3 forward)
        {
            Position = position;
            Forward = forward;
        }

        public Vector3 Position { get; }
        public Vector3 Forward { get; }
    }
}