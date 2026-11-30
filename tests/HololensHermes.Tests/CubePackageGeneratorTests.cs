using System.Numerics;
using HololensHermes.HologramPackageTool;
using HololensHermes.Services;
using Xunit;

namespace HololensHermes.Tests
{
    public class CubePackageGeneratorTests
    {
        [Fact]
        public void Create_ProducesDeterministicPackageAcceptedByReceiver()
        {
            var first = CubePackageGenerator.Create();
            var second = CubePackageGenerator.Create();
            var model = HologramPackageReader.Read(first);

            Assert.Equal(first, second);
            Assert.Equal("procedural-cube-1m", model.AssetId);
            Assert.Equal("front", model.Placement);
            Assert.Equal(Vector3.One, model.BoundsMeters);
            Assert.Equal(24, model.Positions.Length);
            Assert.Equal(36, model.Indices.Length);
        }

        [Fact]
        public void Create_CubeFacesHaveOutwardNormals()
        {
            var model = HologramPackageReader.Read(CubePackageGenerator.Create());
            for (int i = 0; i < model.Positions.Length; i++)
                Assert.True(Vector3.Dot(model.Positions[i], model.Normals[i]) > 0.49f);
        }
    }
}
