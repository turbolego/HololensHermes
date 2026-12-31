using System;
using System.Collections.Generic;
using System.Numerics;
using HololensHermes.Services;
using Xunit;

namespace HololensHermes.Tests
{
    public sealed class RoomMeshDecimatorTests
    {
        [Fact]
        public void Decimate_KeepsGeometryWhenUnderLimits()
        {
            var geometry = CreateGrid(4, 1f);

            var result = RoomMeshDecimator.Decimate(geometry, 10000, 30000);

            Assert.Equal(geometry.Positions.Length, result.Positions.Length);
            Assert.Equal(geometry.Indices.Length, result.Indices.Length);
        }

        [Fact]
        public void Decimate_DenseGridFitsPackageLimits()
        {
            var geometry = CreateGrid(200, 4f);

            var result = RoomMeshDecimator.Decimate(geometry, 60000, 180000);

            Assert.True(result.Positions.Length / 3 <= 60000);
            Assert.True(result.Indices.Length <= 180000);
            Assert.True(result.Indices.Length / 3 < geometry.Indices.Length / 3);
            Assert.True(Vector3.Distance(Bounds(result), new Vector3(4f, 0f, 4f)) < 0.05f,
                $"bounds={Bounds(result)} verts={result.Positions.Length / 3} indices={result.Indices.Length}");
        }

        [Fact]
        public void Decimate_StillTooDense_Throws()
        {
            var geometry = CreateGrid(50, 20f);

            Assert.Throws<InvalidOperationException>(
                () => RoomMeshDecimator.Decimate(geometry, 10, 30));
        }

        private static RoomMapGeometry CreateGrid(int cells, float extent)
        {
            var positions = new List<float>();
            var normals = new List<float>();
            var indices = new List<uint>();

            for (int y = 0; y <= cells; y++)
            {
                for (int x = 0; x <= cells; x++)
                {
                    positions.Add(extent * x / cells);
                    positions.Add(0f);
                    positions.Add(extent * y / cells);
                    normals.Add(0f);
                    normals.Add(1f);
                    normals.Add(0f);
                }
            }

            float stride = extent / cells;
            for (int y = 0; y < cells; y++)
            {
                for (int x = 0; x < cells; x++)
                {
                    int a = y * (cells + 1) + x;
                    int b = a + 1;
                    int c = a + cells + 1;
                    int d = c + 1;
                    indices.Add((uint)a);
                    indices.Add((uint)c);
                    indices.Add((uint)b);
                    indices.Add((uint)b);
                    indices.Add((uint)c);
                    indices.Add((uint)d);
                }
            }

            return new RoomMapGeometry(positions.ToArray(), normals.ToArray(), indices.ToArray());
        }

        private static Vector3 Bounds(RoomMapGeometry geometry)
        {
            var min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
            for (int i = 0; i < geometry.Positions.Length; i += 3)
            {
                var p = new Vector3(geometry.Positions[i], geometry.Positions[i + 1], geometry.Positions[i + 2]);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            return max - min;
        }
    }
}