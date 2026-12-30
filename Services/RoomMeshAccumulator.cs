using System;
using System.Collections.Generic;
using System.Numerics;

namespace HololensHermes.Services
{
    /// <summary>
    /// Accumulates transformed spatial-surface triangles into one room mesh in a
    /// single coordinate frame. Pure C# so the transform/merge logic can be tested
    /// without UWP or Direct3D. The exporter performs the final dedupe/limit checks.
    /// </summary>
    public sealed class RoomMeshAccumulator
    {
        private readonly List<float> _positions = new List<float>();
        private readonly List<float> _normals = new List<float>();
        private readonly List<uint> _indices = new List<uint>();
        private Vector3 _min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        private Vector3 _max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);

        public RoomMeshAccumulator()
        {
        }

        public int SurfaceCount { get; private set; }
        public int VertexCount => _positions.Count / 3;
        public int TriangleCount => _indices.Count / 3;
        public bool IsEmpty => _positions.Count == 0;
        public Vector3 Min => _min;
        public Vector3 Max => _max;
        public Vector3 Bounds => IsEmpty ? Vector3.Zero : _max - _min;

        /// <summary>
        /// Appends one surface transformed from its own coordinate system into the
        /// room frame. Normals use the inverse-transpose of the upper 3x3 so
        /// non-uniform transforms remain correct.
        /// </summary>
        public void AddSurface(float[] positions, float[] normals, uint[] indices, Matrix4x4 transform)
        {
            if (positions == null) throw new ArgumentNullException(nameof(positions));
            if (normals == null) throw new ArgumentNullException(nameof(normals));
            if (indices == null) throw new ArgumentNullException(nameof(indices));
            if (positions.Length % 3 != 0) throw new ArgumentException("Positions must contain whole XYZ vertices.", nameof(positions));
            if (normals.Length != positions.Length) throw new ArgumentException("Positions and normals must contain the same number of components.", nameof(normals));
            if (indices.Length % 3 != 0) throw new ArgumentException("Indices must contain whole triangles.", nameof(indices));
            if (indices.Length == 0) return;

            int vertexCount = positions.Length / 3;
            for (int i = 0; i < positions.Length; i++)
            {
                if (!IsFinite(positions[i]) || !IsFinite(normals[i]))
                    throw new ArgumentException("The surface contains a non-finite vertex value.", nameof(positions));
            }
            for (int i = 0; i < indices.Length; i++)
            {
                if (indices[i] >= (uint)vertexCount)
                    throw new ArgumentException("The surface contains an index outside the vertex list.", nameof(indices));
            }

            Matrix4x4 inverse;
            if (!Matrix4x4.Invert(transform, out inverse))
                throw new ArgumentException("The surface transform is not invertible.", nameof(transform));
            Matrix4x4 normalMatrix = Matrix4x4.Transpose(inverse);

            int baseVertex = VertexCount;
            for (int i = 0; i < positions.Length; i += 3)
            {
                var position = Vector3.Transform(new Vector3(positions[i], positions[i + 1], positions[i + 2]), transform);
                var normal = Vector3.TransformNormal(new Vector3(normals[i], normals[i + 1], normals[i + 2]), normalMatrix);
                float length = normal.Length();
                if (length > 0f) normal = Vector3.Normalize(normal);

                _positions.Add(position.X);
                _positions.Add(position.Y);
                _positions.Add(position.Z);
                _normals.Add(normal.X);
                _normals.Add(normal.Y);
                _normals.Add(normal.Z);
            }

            for (int i = 0; i < indices.Length; i++)
                _indices.Add((uint)(baseVertex + indices[i]));

            UpdateBounds(positions, transform);
            SurfaceCount++;
        }

        public RoomMapGeometry Build()
        {
            if (IsEmpty)
                throw new InvalidOperationException("The room map has no surfaces.");
            var geometry = new RoomMapGeometry(_positions.ToArray(), _normals.ToArray(), _indices.ToArray());
            geometry.SurfaceCount = SurfaceCount;
            return geometry;
        }

        private void UpdateBounds(float[] positions, Matrix4x4 transform)
        {
            for (int i = 0; i < positions.Length; i += 3)
            {
                var point = Vector3.Transform(new Vector3(positions[i], positions[i + 1], positions[i + 2]), transform);
                _min = Vector3.Min(_min, point);
                _max = Vector3.Max(_max, point);
            }
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}