using System;
using System.Numerics;
using HololensHermes.Models;

namespace HololensHermes.Models
{
    /// <summary>A placed model and its interactive transform.</summary>
    public sealed class ModelInstance
    {
        public ModelInstance(HologramPackage package, Vector3 position, Quaternion rotation)
        {
            Package = package ?? throw new ArgumentNullException(nameof(package));
            Position = position;
            Rotation = rotation;
        }

        public HologramPackage Package { get; }
        public Vector3 Position { get; set; }
        public Quaternion Rotation { get; set; }
        public Vector3 Bounds => Package.BoundsMeters * Package.RecommendedScale;
        public Vector3 HalfExtents => Bounds * 0.5f;
        public bool Selected { get; set; }
        public bool Moving { get; set; }
        public bool Rotating { get; set; }
        public Vector3 MoveOffset { get; set; }
        public Vector3 RotateStartGaze { get; set; }
        public Quaternion RotateStartRotation { get; set; }
    }
}