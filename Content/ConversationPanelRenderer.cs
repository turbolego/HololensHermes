using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using HololensHermes.Common;
using HololensHermes.Services;
using SharpDX;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using SharpDX.Mathematics.Interop;
using Buffer = SharpDX.Direct3D11.Buffer;

namespace HololensHermes.Content
{
    internal sealed class ConversationPanelRenderer : IDisposable
    {
        private const int Width = ConversationGestureLayout.PanelWidth;
        private const int Height = ConversationGestureLayout.PanelHeight;
        private const int ChatMessagesTop = 88;
        private const int ChatThumbnailSize = 56;
        private const int ChatRowPadding = 6;
        private const int ChatMessageTextRight = Width - 32 - ChatThumbnailSize - 8;
        private readonly DeviceResources _resources;
        private readonly List<string> _pages = new List<string>();
        private VertexShader _vertexShader;
        private GeometryShader _geometryShader;
        private PixelShader _pixelShader;
        private InputLayout _layout;
        private Buffer _vertices;
        private Buffer _indices;
        private Buffer _modelBuffer;
        private SamplerState _sampler;
        private RasterizerState _rasterizer;
        private Texture2D _texture;
        private ShaderResourceView _textureView;
        private Matrix4x4 _model;
        private string _text = "Hermes relay is not configured.";
        private int _page;
        private int _generation;
        private bool _ready;
        private bool _placed;
        private byte[] _imagePixels;
        private string _imageCaption;
        private string _conversationTitle;
        private string _conversationInstructions;
        private IList<TelegramMessagePreview> _conversationMessages;
        private ConversationGestureAction _gestureActions;
        private ConversationGestureAction _hoveredAction;
        private bool _continuousVoiceMode;
        private IList<ConversationMessageFlowRow> _visibleMessageRows =
            new List<ConversationMessageFlowRow>();

        public ConversationPanelRenderer(DeviceResources resources)
        {
            _resources = resources;
        }

        public async Task InitializeAsync()
        {
            int generation = ++_generation;
            var vertexBytes = await ShaderBytecodeLoader.LoadAsync(_resources.D3DDeviceSupportsVprt
                ? "Content/Shaders/TextVPRTVertexShader.cso"
                : "Content/Shaders/TextVertexShader.cso");
            var pixelBytes = await ShaderBytecodeLoader.LoadAsync("Content/Shaders/FloorPlanPixelShader.cso");
            byte[] geometryBytes = null;
            if (!_resources.D3DDeviceSupportsVprt)
                geometryBytes = await ShaderBytecodeLoader.LoadAsync("Content/Shaders/TextGeometryShader.cso");
            if (generation != _generation) return;
            var device = _resources.D3DDevice;
            if (device == null) throw new InvalidOperationException("The Direct3D device is unavailable.");

            try
            {
                _vertexShader = new VertexShader(device, vertexBytes);
                _pixelShader = new PixelShader(device, pixelBytes);
                if (geometryBytes != null) _geometryShader = new GeometryShader(device, geometryBytes);
                _layout = new InputLayout(device, vertexBytes, new[]
                {
                    new InputElement("POSITION", 0, Format.R32G32B32_Float, 0, 0),
                    new InputElement("TEXCOORD", 0, Format.R32G32_Float, 12, 0)
                });
                _vertices = Buffer.Create(device, BindFlags.VertexBuffer, new[]
                {
                    new VertexPositionTexture(new Vector3(-0.65f, 0.325f, 0), new Vector2(0, 0)),
                    new VertexPositionTexture(new Vector3(0.65f, 0.325f, 0), new Vector2(1, 0)),
                    new VertexPositionTexture(new Vector3(0.65f, -0.325f, 0), new Vector2(1, 1)),
                    new VertexPositionTexture(new Vector3(-0.65f, -0.325f, 0), new Vector2(0, 1))
                });
                _indices = Buffer.Create(device, BindFlags.IndexBuffer, new ushort[] { 0, 1, 2, 0, 2, 3 });
                _modelBuffer = new Buffer(device, 64, ResourceUsage.Default, BindFlags.ConstantBuffer,
                    CpuAccessFlags.None, ResourceOptionFlags.None, 0);
                _sampler = new SamplerState(device, new SamplerStateDescription
                {
                    Filter = Filter.MinMagMipLinear,
                    AddressU = TextureAddressMode.Clamp,
                    AddressV = TextureAddressMode.Clamp,
                    AddressW = TextureAddressMode.Clamp,
                    MaximumLod = float.MaxValue
                });
                _rasterizer = new RasterizerState(device, new RasterizerStateDescription
                {
                    FillMode = FillMode.Solid,
                    CullMode = CullMode.None,
                    IsDepthClipEnabled = true
                });
                _ready = true;
                if (_conversationMessages != null) UpdateTexture();
                else SetText(_text);
            }
            catch
            {
                ReleaseDeviceResources();
                throw;
            }
        }

        public void SetText(string text)
        {
            _text = string.IsNullOrWhiteSpace(text) ? "No message." : text;
            _imagePixels = null;
            _imageCaption = null;
            _conversationTitle = null;
            _conversationInstructions = null;
            _conversationMessages = null;
            if (!_ready) return;
            _pages.Clear();
            using (var format = new SharpDX.DirectWrite.TextFormat(_resources.DWriteFactory, "Segoe UI", 40))
            using (var layout = new SharpDX.DirectWrite.TextLayout(_resources.DWriteFactory, _text, format, Width - 64, 1000000))
            {
                var lines = layout.GetLineMetrics();
                int start = 0;
                int length = 0;
                float height = 0;
                foreach (var line in lines)
                {
                    if (length > 0 && height + line.Height > ConversationGestureLayout.FooterTop - 70)
                    {
                        _pages.Add(_text.Substring(start, length));
                        start += length;
                        length = 0;
                        height = 0;
                    }
                    length += line.Length;
                    height += line.Height;
                }
                if (length > 0) _pages.Add(_text.Substring(start, length));
            }
            if (_pages.Count == 0) _pages.Add(_text);
            _page = 0;
            UpdateTexture();
        }

        public void SetConversation(string title, string instructions, IList<TelegramMessagePreview> messages)
        {
            _text = title ?? "Telegram";
            _imagePixels = null;
            _imageCaption = null;
            _conversationTitle = _text;
            _conversationInstructions = instructions ?? string.Empty;
            _conversationMessages = messages == null
                ? new List<TelegramMessagePreview>()
                : new List<TelegramMessagePreview>(messages);
            _pages.Clear();
            _pages.Add(_text);
            _page = 0;
            if (_ready) UpdateTexture();
        }

        public void ChangePage(int offset)
        {
            if (!_ready || _pages.Count == 0) return;
            int page = Math.Max(0, Math.Min(_pages.Count - 1, _page + offset));
            if (page == _page) return;
            _page = page;
            UpdateTexture();
        }

        public void NextPage()
        {
            if (!_ready || _pages.Count < 2) return;
            _page = (_page + 1) % _pages.Count;
            UpdateTexture();
        }

        public void ResetPlacement() { _placed = false; }

        public bool CanAdvancePage
        {
            get { return _conversationMessages == null && _imagePixels == null && _pages.Count > 1; }
        }

        public void SetGestureActions(ConversationGestureAction actions)
        {
            if (_gestureActions == actions) return;
            _gestureActions = actions;
            if (_ready) UpdateTexture();
        }

        public bool ContinuousVoiceMode
        {
            set
            {
                if (_continuousVoiceMode == value) return;
                _continuousVoiceMode = value;
                if (_ready) UpdateTexture();
            }
        }

        public ConversationGestureAction HitTest(Windows.UI.Input.Spatial.SpatialPointerPose headPose)
        {
            if (!_ready || !_placed || headPose == null) return ConversationGestureAction.None;
            return ConversationGestureLayout.HitTest(headPose.Head.Position, headPose.Head.ForwardDirection,
                Matrix4x4.Transpose(_model));
        }

        public void SetGaze(Windows.UI.Input.Spatial.SpatialPointerPose headPose)
        {
            var action = HitTest(headPose);
            if ((_gestureActions & action) == 0 ||
                (action == ConversationGestureAction.NextPage && !CanAdvancePage))
                action = ConversationGestureAction.None;
            if (_hoveredAction == action) return;
            _hoveredAction = action;
            if (_ready) UpdateTexture();
        }

        public void PlaceOnce(Windows.UI.Input.Spatial.SpatialPointerPose headPose)
        {
            if (_placed || headPose == null) return;
            var forward = headPose.Head.ForwardDirection;
            forward.Y = 0;
            if (forward.LengthSquared() < 0.001f) return;
            forward = Vector3.Normalize(forward);
            var center = headPose.Head.Position + forward * 2f;
            _model = Matrix4x4.Transpose(Matrix4x4.CreateWorld(center, forward, Vector3.UnitY));
            _placed = true;
        }

        private void UpdateTexture()
        {
            var pixels = new byte[Width * Height * 4];
            using (var data = _imagePixels == null ? null : DataStream.Create(_imagePixels, true, false))
            using (var bitmap = data == null
                ? new SharpDX.WIC.Bitmap(_resources.WicImagingFactory, Width, Height,
                    SharpDX.WIC.PixelFormat.Format32bppPBGRA, SharpDX.WIC.BitmapCreateCacheOption.CacheOnLoad)
                : new SharpDX.WIC.Bitmap(_resources.WicImagingFactory, Width, Height,
                    SharpDX.WIC.PixelFormat.Format32bppPBGRA, new DataRectangle(data.DataPointer, Width * 4), _imagePixels.Length))
            using (var target = new SharpDX.Direct2D1.WicRenderTarget(_resources.D2DFactory, bitmap,
                new SharpDX.Direct2D1.RenderTargetProperties(new SharpDX.Direct2D1.PixelFormat(
                    Format.B8G8R8A8_UNorm, SharpDX.Direct2D1.AlphaMode.Premultiplied))))
            using (var format = new SharpDX.DirectWrite.TextFormat(_resources.DWriteFactory, "Segoe UI", 40))
            using (var footerFormat = new SharpDX.DirectWrite.TextFormat(_resources.DWriteFactory, "Segoe UI", 22))
            using (var chatTitleFormat = new SharpDX.DirectWrite.TextFormat(_resources.DWriteFactory, "Segoe UI", 30))
            using (var chatInstructionsFormat = new SharpDX.DirectWrite.TextFormat(_resources.DWriteFactory, "Segoe UI", 18))
            using (var chatMessageFormat = new SharpDX.DirectWrite.TextFormat(_resources.DWriteFactory, "Segoe UI", 22))
            using (var thumbnailFormat = new SharpDX.DirectWrite.TextFormat(_resources.DWriteFactory, "Segoe UI", 14))
            using (var brush = new SharpDX.Direct2D1.SolidColorBrush(target, new RawColor4(1, 1, 1, 1)))
            using (var background = new SharpDX.Direct2D1.SolidColorBrush(target, new RawColor4(0.04f, 0.12f, 0.22f, 1)))
            using (var highlight = new SharpDX.Direct2D1.SolidColorBrush(target, new RawColor4(0.12f, 0.32f, 0.48f, 1)))
            using (var disabled = new SharpDX.Direct2D1.SolidColorBrush(target, new RawColor4(0.48f, 0.52f, 0.56f, 1)))
            {
                target.TextAntialiasMode = SharpDX.Direct2D1.TextAntialiasMode.Grayscale;
                target.BeginDraw();
                if (_imagePixels == null)
                {
                    target.Clear(new RawColor4(0.04f, 0.12f, 0.22f, 1));
                    if (_conversationMessages == null)
                    {
                        target.DrawText(_pages[_page], format, new RawRectangleF(32, 24, Width - 32, ConversationGestureLayout.FooterTop - 40), brush);
                        if (_pages.Count > 1)
                            target.DrawText(string.Format("{0} / {1}  (left/right)", _page + 1, _pages.Count),
                                footerFormat, new RawRectangleF(32, ConversationGestureLayout.FooterTop - 34, Width - 32, ConversationGestureLayout.FooterTop), brush);
                    }
                    else
                    {
                        target.DrawText(_conversationTitle, chatTitleFormat,
                            new RawRectangleF(32, 16, Width - 32, 50), brush);
                        target.DrawText(_conversationInstructions, chatInstructionsFormat,
                            new RawRectangleF(32, 50, Width - 32, 78), brush);
                        chatMessageFormat.WordWrapping = SharpDX.DirectWrite.WordWrapping.Wrap;
                        chatMessageFormat.ParagraphAlignment = SharpDX.DirectWrite.ParagraphAlignment.Near;
                        thumbnailFormat.TextAlignment = SharpDX.DirectWrite.TextAlignment.Center;
                        thumbnailFormat.ParagraphAlignment = SharpDX.DirectWrite.ParagraphAlignment.Center;
                        int count = Math.Min(ConversationGestureLayout.MaxVisibleChatMessages, _conversationMessages.Count);
                        int first = _conversationMessages.Count - count;
                        var heights = new List<int>(count);
                        var candidates = new List<TelegramMessagePreview>(count);
                        int availableHeight = ConversationGestureLayout.FooterTop - ChatMessagesTop;
                        for (int i = 0; i < count; i++)
                        {
                            var message = _conversationMessages[first + i];
                            candidates.Add(message);
                            int height = Math.Max(message.IsPhoto ? ChatThumbnailSize + ChatRowPadding * 2 : 32,
                                MeasureTextHeight(message.Text ?? string.Empty, chatMessageFormat,
                                    ChatMessageTextRight - 32) + ChatRowPadding * 2);
                            heights.Add(Math.Min(height, availableHeight));
                        }
                        _visibleMessageRows = ConversationMessageFlowRow.SelectLatest(
                            heights, availableHeight);
                        for (int i = 0; i < _visibleMessageRows.Count; i++)
                        {
                            var row = _visibleMessageRows[i];
                            var message = candidates[row.MessageIndex];
                            float top = ChatMessagesTop + row.Top;
                            target.DrawText(message.Text ?? string.Empty, chatMessageFormat,
                                new RawRectangleF(32, top + ChatRowPadding, ChatMessageTextRight,
                                    top + row.Height - ChatRowPadding), brush);
                            if (message.IsPhoto)
                            {
                                var placeholder = new RawRectangleF(
                                    Width - 32 - ChatThumbnailSize,
                                    top + (row.Height - ChatThumbnailSize) * 0.5f,
                                    Width - 32,
                                    top + (row.Height + ChatThumbnailSize) * 0.5f);
                                target.FillRectangle(placeholder, message.ThumbnailFailed ? disabled : highlight);
                                if (message.ThumbnailPixels == null)
                                    target.DrawText(message.ThumbnailFailed ? "!" : "...",
                                        thumbnailFormat, placeholder, brush);
                            }
                        }
                    }
                }
                else if (!string.IsNullOrEmpty(_imageCaption))
                {
                    target.DrawText(_imageCaption, footerFormat,
                        new RawRectangleF(24, 24, 280, ConversationGestureLayout.FooterTop - 24), brush);
                }
                target.FillRectangle(new RawRectangleF(0, ConversationGestureLayout.FooterTop, Width, Height), background);
                footerFormat.TextAlignment = SharpDX.DirectWrite.TextAlignment.Center;
                footerFormat.ParagraphAlignment = SharpDX.DirectWrite.ParagraphAlignment.Center;
                for (int i = 0; i < ConversationGestureLayout.Actions.Length; i++)
                {
                    float left = (float)i * Width / ConversationGestureLayout.Actions.Length;
                    float right = (float)(i + 1) * Width / ConversationGestureLayout.Actions.Length;
                    var action = ConversationGestureLayout.Actions[i];
                    var enabled = (_gestureActions & action) != 0 &&
                        (action != ConversationGestureAction.NextPage || CanAdvancePage);
                    var label = action == ConversationGestureAction.Image && _imagePixels != null
                        ? "Text"
                        : action == ConversationGestureAction.ContinuousVoice
                            ? (_continuousVoiceMode ? "Cont [x]" : "Cont [ ]")
                            : ConversationGestureLayout.Labels[i];
                    if (enabled && action == _hoveredAction)
                        target.FillRectangle(new RawRectangleF(left, ConversationGestureLayout.FooterTop, right, Height), highlight);
                    target.DrawText(label, footerFormat,
                        new RawRectangleF(left, ConversationGestureLayout.FooterTop, right, Height),
                        enabled ? brush : disabled);
                }
                target.EndDraw();
                bitmap.CopyPixels(pixels, Width * 4);
            }

            if (_conversationMessages != null)
                CompositeConversationThumbnails(pixels);
            ReplaceTexture(pixels);
        }

        private void CompositeConversationThumbnails(byte[] pixels)
        {
            int count = Math.Min(ConversationGestureLayout.MaxVisibleChatMessages, _conversationMessages.Count);
            int first = _conversationMessages.Count - count;
            for (int i = 0; i < _visibleMessageRows.Count; i++)
            {
                var row = _visibleMessageRows[i];
                var message = _conversationMessages[first + row.MessageIndex];
                if (!message.IsPhoto || message.ThumbnailPixels == null) continue;
                if (message.ThumbnailWidth <= 0 || message.ThumbnailHeight <= 0 ||
                    message.ThumbnailPixels.Length != message.ThumbnailWidth * message.ThumbnailHeight * 4)
                    throw new InvalidOperationException("The Telegram thumbnail pixel data is invalid.");

                float fitScale = Math.Min((float)ChatThumbnailSize / message.ThumbnailWidth,
                    (float)ChatThumbnailSize / message.ThumbnailHeight);
                int width = Math.Max(1, (int)(message.ThumbnailWidth * fitScale));
                int height = Math.Max(1, (int)(message.ThumbnailHeight * fitScale));
                int boxTop = ChatMessagesTop + row.Top + (row.Height - ChatThumbnailSize) / 2;
                int left = Width - 32 - ChatThumbnailSize + (ChatThumbnailSize - width) / 2;
                int top = boxTop + (ChatThumbnailSize - height) / 2;
                for (int y = 0; y < height; y++)
                {
                    int sourceY = y * message.ThumbnailHeight / height;
                    for (int x = 0; x < width; x++)
                    {
                        int sourceX = x * message.ThumbnailWidth / width;
                        int sourceOffset = (sourceY * message.ThumbnailWidth + sourceX) * 4;
                        int destinationOffset = ((top + y) * Width + left + x) * 4;
                        int alpha = message.ThumbnailPixels[sourceOffset + 3];
                        if (alpha == 255)
                        {
                            Array.Copy(message.ThumbnailPixels, sourceOffset, pixels, destinationOffset, 4);
                        }
                        else if (alpha > 0)
                        {
                            int inverseAlpha = 255 - alpha;
                            pixels[destinationOffset] = (byte)(message.ThumbnailPixels[sourceOffset] +
                                pixels[destinationOffset] * inverseAlpha / 255);
                            pixels[destinationOffset + 1] = (byte)(message.ThumbnailPixels[sourceOffset + 1] +
                                pixels[destinationOffset + 1] * inverseAlpha / 255);
                            pixels[destinationOffset + 2] = (byte)(message.ThumbnailPixels[sourceOffset + 2] +
                                pixels[destinationOffset + 2] * inverseAlpha / 255);
                            pixels[destinationOffset + 3] = (byte)(alpha +
                                pixels[destinationOffset + 3] * inverseAlpha / 255);
                        }
                    }
                }
            }
        }

        private int MeasureTextHeight(string text, SharpDX.DirectWrite.TextFormat format, float width)
        {
            using (var layout = new SharpDX.DirectWrite.TextLayout(
                _resources.DWriteFactory, text, format, width, 1000000))
            {
                int height = 0;
                foreach (var line in layout.GetLineMetrics())
                    height += (int)Math.Ceiling(line.Height);
                return Math.Max(1, height);
            }
        }

        public async Task SetImageAsync(byte[] encoded, CancellationToken cancellationToken, string caption = null)
        {
            if (encoded == null || encoded.Length == 0 || encoded.Length > TelegramService.MaxReplyImageBytes)
                throw new ArgumentException("Image bytes are invalid.", "encoded");
            int generation = _generation;
            _conversationTitle = null;
            _conversationInstructions = null;
            _conversationMessages = null;
            using (var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream())
            {
                using (var writer = new Windows.Storage.Streams.DataWriter(stream.GetOutputStreamAt(0)))
                {
                    writer.WriteBytes(encoded);
                    await writer.StoreAsync();
                }
                cancellationToken.ThrowIfCancellationRequested();
                stream.Seek(0);
                var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
                if (decoder.PixelWidth == 0 || decoder.PixelHeight == 0 ||
                    decoder.PixelWidth > 2048 || decoder.PixelHeight > 2048)
                    throw new InvalidOperationException("Reply image dimensions exceed the 2048 pixel limit.");
                double scale = Math.Min((double)Width / decoder.PixelWidth,
                    (double)ConversationGestureLayout.FooterTop / decoder.PixelHeight);
                int imageWidth = Math.Max(1, (int)(decoder.PixelWidth * scale));
                int imageHeight = Math.Max(1, (int)(decoder.PixelHeight * scale));
                var transform = new Windows.Graphics.Imaging.BitmapTransform
                {
                    ScaledWidth = (uint)imageWidth,
                    ScaledHeight = (uint)imageHeight
                };
                var decoded = await decoder.GetPixelDataAsync(
                    Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
                    Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied,
                    transform,
                    Windows.Graphics.Imaging.ExifOrientationMode.IgnoreExifOrientation,
                    Windows.Graphics.Imaging.ColorManagementMode.DoNotColorManage);
                cancellationToken.ThrowIfCancellationRequested();
                if (!_ready || generation != _generation)
                    throw new InvalidOperationException("The display device changed while decoding the image.");
                var source = decoded.DetachPixelData();
                var pixels = new byte[Width * Height * 4];
                int x = (Width - imageWidth) / 2;
                int y = (ConversationGestureLayout.FooterTop - imageHeight) / 2;
                for (int row = 0; row < imageHeight; row++)
                    Array.Copy(source, row * imageWidth * 4, pixels, ((row + y) * Width + x) * 4, imageWidth * 4);
                _imagePixels = pixels;
                _imageCaption = caption;
                UpdateTexture();
            }
        }

        private void ReplaceTexture(byte[] pixels)
        {
            var description = new Texture2DDescription
            {
                Width = Width, Height = Height, MipLevels = 1, ArraySize = 1,
                Format = Format.B8G8R8A8_UNorm,
                SampleDescription = new SampleDescription(1, 0),
                Usage = ResourceUsage.Immutable, BindFlags = BindFlags.ShaderResource
            };
            using (var data = DataStream.Create(pixels, true, false))
            {
                var texture = new Texture2D(_resources.D3DDevice, description, new DataRectangle(data.DataPointer, Width * 4));
                ShaderResourceView view;
                try { view = new ShaderResourceView(_resources.D3DDevice, texture); }
                catch { texture.Dispose(); throw; }
                if (_textureView != null) _textureView.Dispose();
                if (_texture != null) _texture.Dispose();
                _texture = texture;
                _textureView = view;
            }
        }

        public void Render(bool isStereo)
        {
            if (!_ready || !_placed || _textureView == null) return;
            var context = _resources.D3DDeviceContext;
            context.UpdateSubresource(ref _model, _modelBuffer);
            context.VertexShader.Set(_vertexShader);
            context.GeometryShader.Set(_geometryShader);
            context.PixelShader.Set(_pixelShader);
            context.InputAssembler.InputLayout = _layout;
            context.InputAssembler.PrimitiveTopology = PrimitiveTopology.TriangleList;
            context.InputAssembler.SetVertexBuffers(0, new VertexBufferBinding(_vertices, Utilities.SizeOf<VertexPositionTexture>(), 0));
            context.InputAssembler.SetIndexBuffer(_indices, Format.R16_UInt, 0);
            context.VertexShader.SetConstantBuffer(0, _modelBuffer);
            context.PixelShader.SetShaderResource(0, _textureView);
            context.PixelShader.SetSampler(0, _sampler);
            using (var previousRasterizer = context.Rasterizer.State)
            {
                context.Rasterizer.State = _rasterizer;
                context.DrawIndexedInstanced(6, isStereo ? 2 : 1, 0, 0, 0);
                context.Rasterizer.State = previousRasterizer;
            }
            context.PixelShader.SetShaderResource(0, null);
            context.GeometryShader.Set(null);
        }

        public void ReleaseDeviceResources()
        {
            ++_generation;
            _ready = false;
            if (_textureView != null) { _textureView.Dispose(); _textureView = null; }
            if (_texture != null) { _texture.Dispose(); _texture = null; }
            if (_rasterizer != null) { _rasterizer.Dispose(); _rasterizer = null; }
            if (_sampler != null) { _sampler.Dispose(); _sampler = null; }
            if (_modelBuffer != null) { _modelBuffer.Dispose(); _modelBuffer = null; }
            if (_indices != null) { _indices.Dispose(); _indices = null; }
            if (_vertices != null) { _vertices.Dispose(); _vertices = null; }
            if (_layout != null) { _layout.Dispose(); _layout = null; }
            if (_pixelShader != null) { _pixelShader.Dispose(); _pixelShader = null; }
            if (_geometryShader != null) { _geometryShader.Dispose(); _geometryShader = null; }
            if (_vertexShader != null) { _vertexShader.Dispose(); _vertexShader = null; }
        }

        public void Dispose() { ReleaseDeviceResources(); }
    }
}
