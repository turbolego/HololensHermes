using System;
using System.Collections.Generic;
using System.Numerics;
using HololensHermes.Common;
using HololensHermes.Models;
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

        private sealed class ModelInstance
        {
            public HologramPackage Package;
            public Vector3 Position;
            public Buffer VertexBuffer;
            public Buffer IndexBuffer;
        }

        private readonly DeviceResources deviceResources;
        private readonly List<ModelInstance> models = new List<ModelInstance>();
        private VertexShader vertexShader;
        private GeometryShader geometryShader;
        private PixelShader pixelShader;
        private InputLayout inputLayout;
        private Buffer modelConstantBuffer;
        private bool usingVprtShaders;
        private bool loaded;

        public HologramModelRenderer(DeviceResources deviceResources)
        {
            this.deviceResources = deviceResources ?? throw new ArgumentNullException("deviceResources");
        }

        public int ModelCount { get { return models.Count; } }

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
                foreach (var model in models) UploadModel(model);
            }
            catch
            {
                ReleaseDeviceDependentResources();
                throw;
            }
        }

        public bool AddModel(HologramPackage package, SpatialPointerPose headPose)
        {
            if (package == null) throw new ArgumentNullException("package");
            if (headPose == null) return false;
            if (models.Count >= MaximumModels)
                throw new InvalidOperationException("The scene already contains the maximum number of holograms.");

            var forward = headPose.Head.ForwardDirection;
            forward.Y = 0;
            if (forward.LengthSquared() < 0.001f) return false;
            forward = Vector3.Normalize(forward);
            var position = headPose.Head.Position + forward * 1.35f -
                Vector3.UnitY * Math.Min(0.7f, package.BoundsMeters.Y * 0.5f);
            var instance = new ModelInstance { Package = package, Position = position };
            models.Add(instance);
            try
            {
                if (loaded) UploadModel(instance);
                return true;
            }
            catch
            {
                ReleaseModel(instance);
                models.Remove(instance);
                throw;
            }
        }

        public bool RemoveLatest()
        {
            if (models.Count == 0) return false;
            var latest = models[models.Count - 1];
            ReleaseModel(latest);
            models.RemoveAt(models.Count - 1);
            return true;
        }

        public void Clear()
        {
            foreach (var model in models) ReleaseModel(model);
            models.Clear();
        }

        public void Render(bool isStereo)
        {
            if (!loaded || models.Count == 0) return;
            var context = deviceResources.D3DDeviceContext;
            if (context == null) return;

            context.InputAssembler.InputLayout = inputLayout;
            context.InputAssembler.PrimitiveTopology = PrimitiveTopology.TriangleList;
            context.VertexShader.Set(vertexShader);
            context.VertexShader.SetConstantBuffers(0, modelConstantBuffer);
            if (!usingVprtShaders) context.GeometryShader.Set(geometryShader);
            else context.GeometryShader.Set((GeometryShader)null);
            context.PixelShader.Set(pixelShader);

            foreach (var model in models)
            {
                if (model.VertexBuffer == null || model.IndexBuffer == null) continue;
                var transform = Matrix4x4.CreateScale(model.Package.RecommendedScale) *
                    Matrix4x4.CreateTranslation(model.Position);
                var constants = new ModelConstantBuffer { model = Matrix4x4.Transpose(transform) };
                context.UpdateSubresource(ref constants, modelConstantBuffer);
                context.InputAssembler.SetVertexBuffers(0,
                    new VertexBufferBinding(model.VertexBuffer, SharpDX.Utilities.SizeOf<VertexPositionColor>(), 0));
                context.InputAssembler.SetIndexBuffer(model.IndexBuffer, Format.R16_UInt, 0);
                context.DrawIndexedInstanced(model.Package.Indices.Length, isStereo ? 2 : 1, 0, 0, 0);
            }
        }

        private void UploadModel(ModelInstance model)
        {
            var device = deviceResources.D3DDevice;
            if (!loaded || device == null) return;

            var positions = model.Package.Positions;
            var normals = model.Package.Normals;
            var colors = model.Package.Colors;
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

            model.VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, vertices);
            try
            {
                model.IndexBuffer = Buffer.Create(device, BindFlags.IndexBuffer, model.Package.Indices);
            }
            catch
            {
                model.VertexBuffer.Dispose();
                model.VertexBuffer = null;
                throw;
            }
        }

        private static void ReleaseModel(ModelInstance model)
        {
            if (model.VertexBuffer != null) { model.VertexBuffer.Dispose(); model.VertexBuffer = null; }
            if (model.IndexBuffer != null) { model.IndexBuffer.Dispose(); model.IndexBuffer = null; }
        }

        public void ReleaseDeviceDependentResources()
        {
            loaded = false;
            foreach (var model in models) ReleaseModel(model);
            if (vertexShader != null) { vertexShader.Dispose(); vertexShader = null; }
            if (geometryShader != null) { geometryShader.Dispose(); geometryShader = null; }
            if (pixelShader != null) { pixelShader.Dispose(); pixelShader = null; }
            if (inputLayout != null) { inputLayout.Dispose(); inputLayout = null; }
            if (modelConstantBuffer != null) { modelConstantBuffer.Dispose(); modelConstantBuffer = null; }
        }

        public void Dispose()
        {
            ReleaseDeviceDependentResources();
            models.Clear();
        }
    }
}
