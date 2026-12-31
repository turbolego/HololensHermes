using System;
using System.Numerics;
using Windows.Perception.Spatial.Surfaces;
using Windows.Storage.Streams;

namespace HololensHermes.Services
{
    /// <summary>
    /// Reads the packed vertex/normal/index buffers exposed by
    /// SpatialSurfaceMeshBuffer. The byte-layout decoding lives in
    /// SpatialMeshBufferDecoder (UWP-free, unit-tested); this class only
    /// copies the WinRT IBuffer into a managed byte array.
    /// </summary>
    internal static class SpatialMeshBufferReader
    {
        public static float[] ReadPositions(SpatialSurfaceMeshBuffer buffer, Vector3 scale)
        {
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));
            return SpatialMeshBufferDecoder.ReadPositions(
                ReadBuffer(buffer.Data),
                (int)buffer.ElementCount,
                (int)buffer.Stride,
                buffer.Format.ToString(),
                scale);
        }

        public static float[] ReadNormals(SpatialSurfaceMeshBuffer buffer)
        {
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));
            return SpatialMeshBufferDecoder.ReadNormals(
                ReadBuffer(buffer.Data),
                (int)buffer.ElementCount,
                (int)buffer.Stride,
                buffer.Format.ToString());
        }

        public static uint[] ReadIndices(SpatialSurfaceMeshBuffer buffer)
        {
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));
            return SpatialMeshBufferDecoder.ReadIndices(
                ReadBuffer(buffer.Data),
                (int)buffer.ElementCount,
                (int)buffer.Stride,
                buffer.Format.ToString());
        }

        private static byte[] ReadBuffer(IBuffer buffer)
        {
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));
            using (var reader = DataReader.FromBuffer(buffer))
            {
                var bytes = new byte[buffer.Length];
                reader.ReadBytes(bytes);
                return bytes;
            }
        }
    }
}