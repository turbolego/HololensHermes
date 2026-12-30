using System;
using System.Numerics;
using Windows.Perception.Spatial.Surfaces;
using Windows.Storage.Streams;

namespace HololensHermes.Services
{
    /// <summary>
    /// Reads the packed vertex/normal/index buffers exposed by
    /// SpatialSurfaceMeshBuffer. HoloLens spatial meshes use 16-bit normalized
    /// positions and 8-bit normalized normals; the reader also accepts float
    /// buffers and 16/32-bit indices.
    /// </summary>
    internal static class SpatialMeshBufferReader
    {
        public static float[] ReadPositions(SpatialSurfaceMeshBuffer buffer, Vector3 scale)
        {
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));
            var data = ReadBuffer(buffer.Data);
            int count = (int)buffer.ElementCount;
            int stride = (int)buffer.Stride;
            if (count <= 0) return new float[0];
            if (data.Length < stride * count)
                throw new InvalidOperationException("The spatial position buffer is shorter than its stride and element count.");

            string format = buffer.Format.ToString();
            var result = new float[count * 3];
            if (stride == 8 && format.IndexOf("R16G16B16A16", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                for (int i = 0; i < count; i++)
                {
                    int o = i * stride;
                    short x = BitConverter.ToInt16(data, o);
                    short y = BitConverter.ToInt16(data, o + 2);
                    short z = BitConverter.ToInt16(data, o + 4);
                    int r = i * 3;
                    result[r] = x / 32768f * scale.X;
                    result[r + 1] = y / 32768f * scale.Y;
                    result[r + 2] = z / 32768f * scale.Z;
                }
            }
            else if (stride == 12 && format.IndexOf("R32G32B32_SNORM", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                for (int i = 0; i < count; i++)
                {
                    int o = i * stride;
                    int r = i * 3;
                    result[r] = BitConverter.ToInt32(data, o) / 2147483648f * scale.X;
                    result[r + 1] = BitConverter.ToInt32(data, o + 4) / 2147483648f * scale.Y;
                    result[r + 2] = BitConverter.ToInt32(data, o + 8) / 2147483648f * scale.Z;
                }
            }
            else if (stride == 12 && format.IndexOf("R32G32B32", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                for (int i = 0; i < count; i++)
                {
                    int o = i * stride;
                    int r = i * 3;
                    result[r] = BitConverter.ToSingle(data, o) * scale.X;
                    result[r + 1] = BitConverter.ToSingle(data, o + 4) * scale.Y;
                    result[r + 2] = BitConverter.ToSingle(data, o + 8) * scale.Z;
                }
            }
            else
            {
                throw new NotSupportedException($"Unsupported spatial position format: {format} (stride {stride}).");
            }

            return result;
        }

        public static float[] ReadNormals(SpatialSurfaceMeshBuffer buffer)
        {
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));
            var data = ReadBuffer(buffer.Data);
            int count = (int)buffer.ElementCount;
            int stride = (int)buffer.Stride;
            if (count <= 0) return new float[0];
            if (data.Length < stride * count)
                throw new InvalidOperationException("The spatial normal buffer is shorter than its stride and element count.");

            string format = buffer.Format.ToString();
            var result = new float[count * 3];
            if (stride == 4 && format.IndexOf("R8G8B8A8", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                for (int i = 0; i < count; i++)
                {
                    int o = i * stride;
                    int r = i * 3;
                    var normal = new Vector3(
                        (sbyte)data[o] / 128f,
                        (sbyte)data[o + 1] / 128f,
                        (sbyte)data[o + 2] / 128f);
                    if (normal.LengthSquared() > 0f) normal = Vector3.Normalize(normal);
                    result[r] = normal.X;
                    result[r + 1] = normal.Y;
                    result[r + 2] = normal.Z;
                }
            }
            else if (stride == 12 && format.IndexOf("R32G32B32_SNORM", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                for (int i = 0; i < count; i++)
                {
                    int o = i * stride;
                    int r = i * 3;
                    var normal = new Vector3(
                        BitConverter.ToInt32(data, o) / 2147483648f,
                        BitConverter.ToInt32(data, o + 4) / 2147483648f,
                        BitConverter.ToInt32(data, o + 8) / 2147483648f);
                    if (normal.LengthSquared() > 0f) normal = Vector3.Normalize(normal);
                    result[r] = normal.X;
                    result[r + 1] = normal.Y;
                    result[r + 2] = normal.Z;
                }
            }
            else if (stride == 12 && format.IndexOf("R32G32B32", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                for (int i = 0; i < count; i++)
                {
                    int o = i * stride;
                    int r = i * 3;
                    var normal = new Vector3(
                        BitConverter.ToSingle(data, o),
                        BitConverter.ToSingle(data, o + 4),
                        BitConverter.ToSingle(data, o + 8));
                    if (normal.LengthSquared() > 0f) normal = Vector3.Normalize(normal);
                    result[r] = normal.X;
                    result[r + 1] = normal.Y;
                    result[r + 2] = normal.Z;
                }
            }
            else
            {
                throw new NotSupportedException($"Unsupported spatial normal format: {format} (stride {stride}).");
            }

            return result;
        }

        public static uint[] ReadIndices(SpatialSurfaceMeshBuffer buffer)
        {
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));
            var data = ReadBuffer(buffer.Data);
            int count = (int)buffer.ElementCount;
            int stride = (int)buffer.Stride;
            if (count <= 0) return new uint[0];
            if (data.Length < stride * count)
                throw new InvalidOperationException("The spatial index buffer is shorter than its stride and element count.");

            string format = buffer.Format.ToString();
            var result = new uint[count];
            if (stride == 2 && (format.IndexOf("R16_UINT", StringComparison.OrdinalIgnoreCase) >= 0 ||
                format.IndexOf("R16Uint", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                for (int i = 0; i < count; i++)
                    result[i] = BitConverter.ToUInt16(data, i * stride);
            }
            else if (stride == 4 && (format.IndexOf("R32_UINT", StringComparison.OrdinalIgnoreCase) >= 0 ||
                format.IndexOf("R32Uint", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                for (int i = 0; i < count; i++)
                    result[i] = BitConverter.ToUInt32(data, i * stride);
            }
            else
            {
                throw new NotSupportedException($"Unsupported spatial index format: {format} (stride {stride}).");
            }

            return result;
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