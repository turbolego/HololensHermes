using System;
using System.Numerics;
using HololensHermes.Services;
using Xunit;

namespace HololensHermes.Tests
{
    public class SpatialMeshBufferDecoderTests
    {
        private static byte[] Int16(params short[] values)
        {
            var bytes = new byte[values.Length * sizeof(short)];
            for (int i = 0; i < values.Length; i++)
                BitConverter.GetBytes(values[i]).CopyTo(bytes, i * sizeof(short));
            return bytes;
        }

        private static byte[] Int32(params int[] values)
        {
            var bytes = new byte[values.Length * sizeof(int)];
            for (int i = 0; i < values.Length; i++)
                BitConverter.GetBytes(values[i]).CopyTo(bytes, i * sizeof(int));
            return bytes;
        }

        private static byte[] Single(params float[] values)
        {
            var bytes = new byte[values.Length * sizeof(float)];
            for (int i = 0; i < values.Length; i++)
                BitConverter.GetBytes(values[i]).CopyTo(bytes, i * sizeof(float));
            return bytes;
        }

        [Fact]
        public void ReadPositions_16BitNormalized_AppliesScale()
        {
            var data = Int16(-1, -32768, 32767, 0,
                2, -3, 4, 0,
                5, 6, 7, 0);

            var result = SpatialMeshBufferDecoder.ReadPositions(
                data, 3, 8, "R16G16B16A16_UNORM", new Vector3(2f, 3f, 4f));

            Assert.Equal(-2f / 32768f, result[0], 6);
            Assert.Equal(-3f, result[1], 6);
            Assert.Equal(32767f / 32768f * 4f, result[2], 6);
        }

        [Fact]
        public void ReadPositions_32BitSNORM_AppliesScale()
        {
            var data = Int32(int.MinValue, 0, int.MaxValue, 0,
                1, 2, 3, 0,
                4, 5, 6, 0);

            var result = SpatialMeshBufferDecoder.ReadPositions(
                data, 3, 12, "R32G32B32_SNORM", new Vector3(2f, 3f, 4f));

            Assert.Equal(-2f, result[0], 6);
            Assert.Equal(0f, result[1], 6);
            Assert.Equal(4f, result[2], 6);
        }

        [Fact]
        public void ReadPositions_32BitFloat_AppliesScale()
        {
            var data = Single(1f, 2f, 3f, 0,
                4f, 5f, 6f, 0,
                7f, 8f, 9f, 0);

            var result = SpatialMeshBufferDecoder.ReadPositions(
                data, 3, 12, "R32G32B32_FLOAT", new Vector3(2f, 3f, 4f));

            Assert.Equal(2f, result[0], 6);
            Assert.Equal(6f, result[1], 6);
            Assert.Equal(12f, result[2], 6);
        }

        [Fact]
        public void ReadNormals_8BitNormalized_Normalizes()
        {
            var data = new byte[] { 127, 0, 129, 0 };

            var result = SpatialMeshBufferDecoder.ReadNormals(data, 1, 4, "R8G8B8A8_SNORM");

            Assert.Equal(0.7071068f, result[0], 6);
            Assert.Equal(0f, result[1], 6);
            Assert.Equal(-0.7071068f, result[2], 6);
        }

        [Fact]
        public void ReadNormals_32BitSNORM_Normalizes()
        {
            var data = Int32(-1073741824, 0, 1073741824, 0);

            var result = SpatialMeshBufferDecoder.ReadNormals(data, 1, 12, "R32G32B32_SNORM");

            Assert.Equal(-0.7071068f, result[0], 6);
            Assert.Equal(0f, result[1], 6);
            Assert.Equal(0.7071068f, result[2], 6);
        }

        [Fact]
        public void ReadNormals_32BitFloat_Normalizes()
        {
            var data = Single(0f, 3f, 4f, 0);

            var result = SpatialMeshBufferDecoder.ReadNormals(data, 1, 12, "R32G32B32_FLOAT");

            Assert.Equal(0f, result[0], 6);
            Assert.Equal(0.6f, result[1], 6);
            Assert.Equal(0.8f, result[2], 6);
        }

        [Fact]
        public void ReadIndices_16Bit_ReadsUInt16()
        {
            var data = Int16(0, 1, 2);

            var result = SpatialMeshBufferDecoder.ReadIndices(data, 3, 2, "R16_UINT");

            Assert.Equal(new uint[] { 0, 1, 2 }, result);
        }

        [Fact]
        public void ReadIndices_32Bit_ReadsUInt32()
        {
            var data = Int32(0, 1, 2);

            var result = SpatialMeshBufferDecoder.ReadIndices(data, 3, 4, "R32_UINT");

            Assert.Equal(new uint[] { 0, 1, 2 }, result);
        }

        [Fact]
        public void ReadPositions_UnsupportedFormat_Throws()
        {
            var data = new byte[8];

            Assert.Throws<NotSupportedException>(() => SpatialMeshBufferDecoder.ReadPositions(
                data, 1, 8, "R8G8B8A8_UNORM", Vector3.One));
        }

        [Fact]
        public void ReadPositions_ShortBuffer_Throws()
        {
            var data = new byte[4];

            Assert.Throws<InvalidOperationException>(() => SpatialMeshBufferDecoder.ReadPositions(
                data, 3, 8, "R16G16B16A16_UNORM", Vector3.One));
        }
    }
}