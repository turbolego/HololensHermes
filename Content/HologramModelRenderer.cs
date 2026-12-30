using System;
using System.Collections.Generic;
using System.Numerics;
using HololensHermes.Common;
using HololensHermes.Models;
using HololensHermes.Services;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using Windows.UI.Input.Spatial;
using Buffer = SharpDX.Direct3D11.Buffer;

namespace HololensHermes.Content
{
    internal sealed class HologramModelRenderer : IDisposable
    {
        private const int MaximumModels = 8;

        private sealed class RenderInstance
        {
            public Models.ModelInstance Model;
            public Buffer VertexBuffer;
            public Buffer IndexBuffer;
        }

        private sealed class CoverageInstance
        {
            public Buffer VertexBuffer;
            public Buffer IndexBuffer;
            public int IndexCount;
        }

        private readonly DeviceResources deviceResources;
        private readonly RoomMapStore roomMapStore;
        private readonly List<RenderInstance> instances = new List<RenderInstance>();
        private readonly Dictionary<Models.ModelInstance, RenderInstance> renderByModel =
            new Dictionary<Models.ModelInstance, RenderInstance>();
        private HologramPackage coveragePackage;
        private readonly List<CoverageInstance> coverageInstances = new List<CoverageInstance>();
        private readonly ModelManipulator manipulator = new ModelManipulator();

        private VertexShader vertexShader;
        private GeometryShader geometryShader;
        private PixelShader pixelShader;
        private InputLayout inputLayout;
        private Buffer modelConstantBuffer;
        private bool usingVprtShaders;
        private bool loaded;

        public HologramModelRenderer(DeviceResources deviceResources)
            : this(deviceResources, null)
        {
        }

        public HologramModelRenderer(DeviceResources deviceResources, RoomMapStore roomMapStore)
        {
            this.deviceResources = deviceResources ?? throw new ArgumentNullException(nameof(deviceResources));
            this.roomMapStore = roomMapStore;
        }

        public int ModelCount { get { return manipulator.Models.Count; } }

        public async System.Threading.Tasks.Task CreateDeviceDependentResourcesAsync()
        {
            ReleaseDeviceDependentResources();
            var device = deviceResources.D3DDevice;
            if (device == null) throw new InvalidOperationException("The Direct3D device is unavailable.");

            usingVprtShaders = deviceResources.D3DDeviceSupportsVprt;
            var vertexBytes = await ShaderBytecodeLoader.LoadAsync(usingVprtShaders
                ? "Content/Shaders/VPRTVertexShader.cso"
                : "Content/Shaders/VertexShader.cso");
            var pixelBytes = await ShaderBytecodeLoader.LoadAsync("Content/Shaders/PixelShader.cso");
            byte[] geometryBytes = null;
            if (!usingVprtShaders)
                geometryBytes = await ShaderBytecodeLoader.LoadAsync("Content/Shaders/GeometryShader.cso");

            try
            {
                vertexShader = new VertexShader(device, vertexBytes);
                pixelShader = new PixelShader(device, pixelBytes);
                if (geometryBytes != null) geometryShader = new GeometryShader(device, geometryBytes);
                inputLayout = new InputLayout(device, vertexBytes, new[]
                {
                    new InputElement("POSITION", 0, Format.R32G32B32_Float, 0, 0),
                    new InputElement("COLOR", 0, Format.R32G32B32_Float, 12, 0)
                });
                modelConstantBuffer = new Buffer(device, 64, ResourceUsage.Default,
                    BindFlags.ConstantBuffer, CpuAccessFlags.None, ResourceOptionFlags.None, 0);
                loaded = true;
                foreach (var model in manipulator.Models)
                {
                    RenderInstance instance;
                    if (!renderByModel.TryGetValue(model, out instance))
                    {
                        instance = new RenderInstance { Model = model };
                        renderByModel[model] = instance;
                        instances.Add(instance);
                    }
                    UploadModel(instance);
                }
                UploadCoverage();
            }
            catch
            {
                ReleaseDeviceDependentResources();
                throw;
            }
        }

        public bool AddModel(HologramPackage package, SpatialPointerPose headPose)
        {
            if (package == null) throw new ArgumentNullException(nameof(package));
            if (headPose == null) return false;
            if (manipulator.Models.Count >= MaximumModels)
                throw new InvalidOperationException("The scene already contains the maximum number of holograms.");

            var roomMap = roomMapStore != null ? roomMapStore.Package : null;
            var head = new HeadPose(headPose.Head.Position, headPose.Head.ForwardDirection);
            var placement = PlacementResolver.Resolve(package, roomMap, head, package.PlacementRequest);
            var instance = manipulator.Add(package, placement.Position, placement.Rotation);
            var render = new RenderInstance { Model = instance };
            renderByModel[instance] = render;
            instances.Add(render);
            try
            {
                if (loaded) UploadModel(render);
                return true;
            }
            catch
            {
                manipulator.Remove(instance);
                renderByModel.Remove(instance);
                instances.Remove(render);
                throw;
            }
        }

        public void Update(StepTimer timer, SpatialPointerPose headPose,
            SpatialPointerPose interactionPose, bool isHeld)
        {
            if (!loaded || headPose == null) return;
            if (!isHeld)
            {
                manipulator.EndAll();
                return;
            }

            var selected = manipulator.SelectedInstance;
            if (selected != null && (selected.Moving || selected.Rotating))
            {
                if (selected.Moving && interactionPose != null)
                    manipulator.UpdateMove(selected, ToWorldPosition(interactionPose));
                if (selected.Rotating)
                    manipulator.UpdateRotate(selected, headPose.Head.ForwardDirection);
                return;
            }

            if (interactionPose == null)
            {
                // Without a tracked hand, a press still allows gaze-based rotation.
                var headOnly = ToHeadPose(headPose);
                var rotated = manipulator.HitTest(headOnly.Position, headOnly.Forward, 10f);
                if (rotated != null)
                {
                    manipulator.Select(rotated);
                    manipulator.BeginRotate(rotated, headOnly.Forward);
                }
                return;
            }

            var head = ToHeadPose(headPose);
            Models.ModelInstance hit;
            Vector3 point;
            if (!manipulator.TryHitTest(head.Position, head.Forward, 10f, out hit, out point))
                return;

            var interactionPosition = ToWorldPosition(interactionPose);
            var grabDistance = Vector3.Distance(interactionPosition, hit.Position);
            if (grabDistance <= Math.Max(0.25f, hit.HalfExtents.Length() * 0.75f))
            {
                manipulator.BeginMove(hit, interactionPosition);
                manipulator.UpdateMove(hit, interactionPosition);
            }
            else
            {
                manipulator.BeginRotate(hit, head.Forward);
            }
        }

        public void EndInteraction()
        {
            manipulator.EndAll();
        }

        public bool RemoveLatest()
        {
            var models = manipulator.Models;
            if (models.Count == 0) return false;
            var latest = models[models.Count - 1];
            manipulator.Remove(latest);
            if (renderByModel.Remove(latest, out var render))
            {
                ReleaseModel(render);
                instances.Remove(render);
            }
            return true;
        }

        public bool ToggleCoverage()
        {
            var roomMap = roomMapStore != null ? roomMapStore.Package : null;
            if (roomMap == null) return false;
            if (coveragePackage != null)
            {
                ReleaseCoverage();
                coveragePackage = null;
                return true;
            }

            coveragePackage = RoomMapCoverageHologram.Create(roomMap);
            if (coveragePackage == null) return false;
            UploadCoverage();
            return coveragePackage != null;
        }

        public void Clear()
        {
            manipulator.Clear();
            ReleaseCoverage();
            coveragePackage = null;
            foreach (var instance in instances) ReleaseModel(instance);
            instances.Clear();
            renderByModel.Clear();
        }

        public void Render(bool isStereo)
        {
            if (!loaded) return;
            if (coveragePackage == null && manipulator.Models.Count == 0) return;
            var context = deviceResources.D3DDeviceContext;
            if (context == null) return;

            context.InputAssembler.InputLayout = inputLayout;
            context.InputAssembler.PrimitiveTopology = PrimitiveTopology.TriangleList;
            context.VertexShader.Set(vertexShader);
            context.VertexShader.SetConstantBuffers(0, modelConstantBuffer);
            if (!usingVprtShaders) context.GeometryShader.Set(geometryShader);
            else context.GeometryShader.Set((GeometryShader)null);
            context.PixelShader.Set(pixelShader);

            if (coveragePackage != null)
            {
                foreach (var instance in coverageInstances)
                {
                    if (instance.VertexBuffer == null || instance.IndexBuffer == null) continue;
                    var identity = new ModelConstantBuffer { model = Matrix4x4.Transpose(Matrix4x4.Identity) };
                    context.UpdateSubresource(ref identity, modelConstantBuffer);
                    context.InputAssembler.SetVertexBuffers(0,
                        new VertexBufferBinding(instance.VertexBuffer, SharpDX.Utilities.SizeOf<VertexPositionColor>(), 0));
                    context.InputAssembler.SetIndexBuffer(instance.IndexBuffer, Format.R16_UInt, 0);
                    context.DrawIndexedInstanced(instance.IndexCount, isStereo ? 2 : 1, 0, 0, 0);
                }
            }

            foreach (var model in manipulator.Models)
            {
                if (!renderByModel.TryGetValue(model, out var instance) ||
                    instance.VertexBuffer == null || instance.IndexBuffer == null) continue;

                var transform = Matrix4x4.CreateScale(model.Package.RecommendedScale) *
                    Matrix4x4.CreateFromQuaternion(model.Rotation) *
                    Matrix4x4.CreateTranslation(model.Position);
                var constants = new ModelConstantBuffer { model = Matrix4x4.Transpose(transform) };
                context.UpdateSubresource(ref constants, modelConstantBuffer);
                context.InputAssembler.SetVertexBuffers(0,
                    new VertexBufferBinding(instance.VertexBuffer, SharpDX.Utilities.SizeOf<VertexPositionColor>(), 0));
                context.InputAssembler.SetIndexBuffer(instance.IndexBuffer, Format.R16_UInt, 0);
                context.DrawIndexedInstanced(model.Package.Indices.Length, isStereo ? 2 : 1, 0, 0, 0);
            }
        }

        private static Vector3 ToWorldPosition(SpatialPointerPose pose) =>
            new Vector3(pose.Head.Position.X, pose.Head.Position.Y, pose.Head.Position.Z);

        private static HeadPose ToHeadPose(SpatialPointerPose pose) =>
            new HeadPose(pose.Head.Position, pose.Head.ForwardDirection);

        private void UploadCoverage()
        {
            if (!loaded || coveragePackage == null) return;
            ReleaseCoverage();
            var device = deviceResources.D3DDevice;
            if (device == null) return;

            var package = coveragePackage;
            var vertices = new VertexPositionColor[package.Positions.Length];
            var light = Vector3.Normalize(new Vector3(0.5f, 1f, 0.3f));
            for (int i = 0; i < vertices.Length; i++)
            {
                var materialColor = package.Colors[i];
                var normal = package.Normals[i];
                var brightness = 0.35f + 0.65f * Math.Max(0f, Vector3.Dot(normal, light));
                var color = Vector3.Max(Vector3.Zero, Vector3.Min(Vector3.One, materialColor * brightness));
                vertices[i] = new VertexPositionColor(package.Positions[i], color);
            }

            var instance = new CoverageInstance
            {
                VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, vertices),
                IndexBuffer = Buffer.Create(device, BindFlags.IndexBuffer, package.Indices),
                IndexCount = package.Indices.Length
            };
            coverageInstances.Add(instance);
        }

        private void ReleaseCoverage()
        {
            foreach (var instance in coverageInstances)
            {
                if (instance.VertexBuffer != null) instance.VertexBuffer.Dispose();
                if (instance.IndexBuffer != null) instance.IndexBuffer.Dispose();
            }
            coverageInstances.Clear();
        }

        private void UploadModel(RenderInstance instance)
        {
            var device = deviceResources.D3DDevice;
            if (!loaded || device == null) return;

            var package = instance.Model.Package;
            var positions = package.Positions;
            var normals = package.Normals;
            var colors = package.Colors;
            var vertices = new VertexPositionColor[positions.Length];
            var light = Vector3.Normalize(new Vector3(0.5f, 1f, 0.3f));
            for (int i = 0; i < vertices.Length; i++)
            {
                var materialColor = colors[i];
                var normal = normals[i];
                var brightness = 0.35f + 0.65f * Math.Max(0f, Vector3.Dot(normal, light));
                var color = Vector3.Max(Vector3.Zero, Vector3.Min(Vector3.One, materialColor * brightness));
                vertices[i] = new VertexPositionColor(positions[i], color);
            }

            instance.VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, vertices);
            try
            {
                instance.IndexBuffer = Buffer.Create(device, BindFlags.IndexBuffer, package.Indices);
            }
            catch
            {
                instance.VertexBuffer.Dispose();
                instance.VertexBuffer = null;
                throw;
            }
        }

        private static void ReleaseModel(RenderInstance instance)
        {
            if (instance.VertexBuffer != null) { instance.VertexBuffer.Dispose(); instance.VertexBuffer = null; }
            if (instance.IndexBuffer != null) { instance.IndexBuffer.Dispose(); instance.IndexBuffer = null; }
        }

        public void ReleaseDeviceDependentResources()
        {
            loaded = false;
            ReleaseCoverage();
            foreach (var instance in instances) ReleaseModel(instance);
            if (vertexShader != null) { vertexShader.Dispose(); vertexShader = null; }
            if (geometryShader != null) { geometryShader.Dispose(); geometryShader = null; }
            if (pixelShader != null) { pixelShader.Dispose(); pixelShader = null; }
            if (inputLayout != null) { inputLayout.Dispose(); inputLayout = null; }
            if (modelConstantBuffer != null) { modelConstantBuffer.Dispose(); modelConstantBuffer = null; }
        }

        public void Dispose()
        {
            ReleaseDeviceDependentResources();
            manipulator.Clear();
            instances.Clear();
            renderByModel.Clear();
        }
    }
}