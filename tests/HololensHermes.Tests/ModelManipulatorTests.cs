using System;
using System.Numerics;
using HololensHermes.HologramPackageTool;
using HololensHermes.Models;
using HololensHermes.Services;
using Xunit;

namespace HololensHermes.Tests
{
    public sealed class ModelManipulatorTests
    {
        [Fact]
        public void HitTest_FindsPlacedCube_AndMoveFollowsGrab()
        {
            var model = HologramPackageReader.Read(CubePackageGenerator.Create());
            var manipulator = new ModelManipulator();
            var instance = manipulator.Add(model, Vector3.Zero, Quaternion.Identity);

            var hit = manipulator.HitTest(new Vector3(0f, 5f, 0f), new Vector3(0f, -1f, 0f), 100f);

            Assert.Same(instance, hit);
            manipulator.BeginMove(hit, new Vector3(0.4f, 0f, 0f));
            manipulator.UpdateMove(hit, new Vector3(0.8f, 0f, 0f));

            Assert.Equal(0.4f, hit.Position.X, 4);
            manipulator.UpdateMove(hit, new Vector3(0.4f, 0f, 0f));
            Assert.Equal(0f, hit.Position.X, 4);
            Assert.Same(hit, manipulator.SelectedInstance);
        }

        [Fact]
        public void HitTest_UsesModelRotation()
        {
            var model = HologramPackageReader.Read(CubePackageGenerator.Create());
            var manipulator = new ModelManipulator();
            var instance = manipulator.Add(model, Vector3.Zero, Quaternion.CreateFromAxisAngle(Vector3.UnitY, (float)(Math.PI / 2.0)));

            // The model is rotated 90 degrees; a ray from +X should still hit it.
            var hit = manipulator.HitTest(new Vector3(5f, 0f, 0f), Vector3.Normalize(new Vector3(-1f, 0f, 0f)), 100f);

            Assert.Same(instance, hit);
        }

        [Fact]
        public void Rotate_UpdatesTransformFromGazeSwing()
        {
            var model = HologramPackageReader.Read(CubePackageGenerator.Create());
            var manipulator = new ModelManipulator();
            var instance = manipulator.Add(model, Vector3.Zero, Quaternion.Identity);

            manipulator.BeginRotate(instance, Vector3.UnitZ);
            manipulator.UpdateRotate(instance, new Vector3(0.7071f, 0f, 0.7071f));

            Assert.NotEqual(Quaternion.Identity, instance.Rotation);
            manipulator.End(instance);
            Assert.False(instance.Rotating);
        }

        [Fact]
        public void RemoveAndClear_UpdateModelList()
        {
            var model = HologramPackageReader.Read(CubePackageGenerator.Create());
            var manipulator = new ModelManipulator();
            var first = manipulator.Add(model, Vector3.Zero, Quaternion.Identity);
            var second = manipulator.Add(model, Vector3.Zero, Quaternion.Identity);

            Assert.True(manipulator.Remove(first));
            Assert.Single(manipulator.Models);
            Assert.Same(second, manipulator.Models[0]);

            manipulator.Clear();
            Assert.Empty(manipulator.Models);
            Assert.Null(manipulator.SelectedInstance);
        }
    }
}