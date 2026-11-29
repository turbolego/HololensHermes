using System;
using System.IO;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace HololensHermes.Services
{
    /// <summary>A client for the provisional Hermes relay protocol, not the Telegram Bot API.</summary>
    public sealed class TelegramService : IDisposable, IConversationRelay
    {
        public const int MaxPhotoBytes = 5 * 1024 * 1024;
        public const int MaxVoiceBytes = 2 * 1024 * 1024;
        public const int MaxReplyImageBytes = 5 * 1024 * 1024;
        public const int MaxTextCharacters = 4096;
        private const int MaxResponseBytes = 64 * 1024;

        private readonly HttpClient _http;
        private readonly bool _ownsHttp;
        private readonly Uri _turnUri;
        private readonly Uri _pairingUri;
        private readonly string _mediaBase;
        private readonly string _accessToken;

        public TelegramService(Uri baseAddress, string accessToken)
            : this(baseAddress, accessToken, null, true)
        {
        }

        // The caller owns an injected client and must disable redirects on its handler.
        public TelegramService(Uri baseAddress, string accessToken, HttpClient http)
            : this(baseAddress, accessToken, http, false)
        {
        }

        private TelegramService(Uri baseAddress, string accessToken, HttpClient http, bool ownsHttp)
        {
            if (baseAddress == null || !baseAddress.IsAbsoluteUri ||
                baseAddress.Scheme != "https" ||
                !string.IsNullOrEmpty(baseAddress.UserInfo) ||
                !string.IsNullOrEmpty(baseAddress.Query) ||
                !string.IsNullOrEmpty(baseAddress.Fragment))
                throw new ArgumentException("An HTTPS relay base address without credentials, query, or fragment is required.", "baseAddress");
            if (string.IsNullOrWhiteSpace(accessToken))
                throw new ArgumentException("A relay bearer token is required.", "accessToken");
            foreach (char character in accessToken)
                if (char.IsWhiteSpace(character) || char.IsControl(character))
                    throw new ArgumentException("The relay bearer token cannot contain whitespace or control characters.", "accessToken");
            if (!ownsHttp && http == null) throw new ArgumentNullException("http");

            _turnUri = new Uri(baseAddress.AbsoluteUri.TrimEnd('/') + "/v1/turns");
            _pairingUri = new Uri(baseAddress.AbsoluteUri.TrimEnd('/') + "/v1/pairings");
            _mediaBase = baseAddress.AbsoluteUri.TrimEnd('/') + "/v1/media/";
            _accessToken = accessToken;
            _http = ownsHttp ? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
                { Timeout = TimeSpan.FromSeconds(30) } : http;
            _ownsHttp = ownsHttp;
        }

        public async Task<RelayPairing> CreatePairingAsync(CancellationToken cancellationToken)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Post, _pairingUri))
            {
                request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                var result = await SendPairingRequestAsync<RelayPairing>(request, cancellationToken);
                Guid id;
                DateTimeOffset expires;
                if (result == null || !Guid.TryParseExact(result.PairingId, "D", out id) || id == Guid.Empty ||
                    !IsSafeToken(result.BotUsername, 5, 32, false) ||
                    !result.BotUsername.EndsWith("bot", StringComparison.OrdinalIgnoreCase) ||
                    !IsSafeToken(result.Code, 32, 64, true) ||
                    !DateTimeOffset.TryParse(result.ExpiresAt, CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal, out expires) ||
                    expires <= DateTimeOffset.UtcNow || expires > DateTimeOffset.UtcNow.AddMinutes(16))
                    throw new RelayException("Relay returned invalid pairing information.");
                return result;
            }
        }

        public async Task<RelayPairingStatus> GetPairingStatusAsync(string pairingId, CancellationToken cancellationToken)
        {
            Guid id;
            if (!Guid.TryParseExact(pairingId, "D", out id) || id == Guid.Empty)
                throw new ArgumentException("A valid pairing ID is required.", "pairingId");
            using (var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_pairingUri.AbsoluteUri + "/" + id.ToString("D"))))
            {
                var result = await SendPairingRequestAsync<RelayPairingStatus>(request, cancellationToken);
                Guid returnedId;
                if (result == null || !Guid.TryParseExact(result.PairingId, "D", out returnedId) || returnedId != id ||
                    (result.Status != "pending" && result.Status != "paired" && result.Status != "expired"))
                    throw new RelayException("Relay returned an invalid pairing status.");
                return result;
            }
        }

        private async Task<T> SendPairingRequestAsync<T>(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(30));
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
                using (var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token))
                {
                    if (!response.IsSuccessStatusCode)
                        throw new RelayException("Relay pairing request failed.", response.StatusCode);
                    var bytes = await ReadBoundedAsync(response.Content, MaxResponseBytes, deadline.Token);
                    try
                    {
                        using (var stream = new MemoryStream(bytes))
                            return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(stream);
                    }
                    catch (SerializationException ex) { throw new RelayException("Relay returned invalid pairing JSON.", null, ex); }
                    catch (XmlException ex) { throw new RelayException("Relay returned invalid pairing JSON.", null, ex); }
                }
            }
        }

        private static bool IsSafeToken(string value, int minimum, int maximum, bool allowHyphen)
        {
            if (value == null || value.Length < minimum || value.Length > maximum) return false;
            foreach (char c in value)
                if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                      (c >= '0' && c <= '9') || c == '_' || (allowHyphen && c == '-')))
                    return false;
            return true;
        }

        public Task<RelayTurnResult> SendTextAsync(Guid correlationId, string text, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > MaxTextCharacters)
                throw new ArgumentException("Text must contain 1 to 4096 characters.", "text");
            return SendAsync(correlationId, "text", text, null, null, cancellationToken);
        }

        public Task<RelayTurnResult> SendPhotoAsync(Guid correlationId, byte[] jpeg, CancellationToken cancellationToken)
        {
            ValidateMedia(jpeg, MaxPhotoBytes, "jpeg");
            return SendAsync(correlationId, "photo", null, jpeg, "image/jpeg", cancellationToken);
        }

        public Task<RelayTurnResult> SendVoiceAsync(Guid correlationId, byte[] audio, CancellationToken cancellationToken)
        {
            ValidateMedia(audio, MaxVoiceBytes, "audio");
            return SendAsync(correlationId, "voice", null, audio, "audio/mp4", cancellationToken);
        }

        private static void ValidateMedia(byte[] bytes, int limit, string name)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > limit)
                throw new ArgumentException("Media must be nonempty and within the relay size limit.", name);
        }

        private async Task<RelayTurnResult> SendAsync(Guid correlationId, string type, string text,
            byte[] media, string mediaType, CancellationToken cancellationToken)
        {
            if (correlationId == Guid.Empty)
                throw new ArgumentException("A correlation ID is required.", "correlationId");

            var metadata = new RelayTurnRequest
            {
                CorrelationId = correlationId.ToString("D"),
                Type = type,
                Text = text,
                MediaType = mediaType,
                MediaBytes = media == null ? 0 : media.Length
            };
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            using (var request = new HttpRequestMessage(HttpMethod.Post, _turnUri))
            using (var content = new MultipartFormDataContent())
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(30));
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
                content.Add(new StringContent(Serialize(metadata), Encoding.UTF8, "application/json"), "metadata");
                if (media != null)
                {
                    var attachment = new ByteArrayContent(media);
                    attachment.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
                    content.Add(attachment, "media", type == "photo" ? "photo.jpg" : "voice.m4a");
                }
                request.Content = content;
                using (var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token))
                {
                    if (!response.IsSuccessStatusCode)
                        throw new RelayException("Relay request failed.", response.StatusCode);
                    var bytes = await ReadBoundedAsync(response.Content, MaxResponseBytes, deadline.Token);
                    RelayTurnResult result;
                    try
                    {
                        using (var stream = new MemoryStream(bytes))
                            result = (RelayTurnResult)new DataContractJsonSerializer(typeof(RelayTurnResult)).ReadObject(stream);
                    }
                    catch (SerializationException ex)
                    {
                        throw new RelayException("Relay returned invalid JSON.", null, ex);
                    }
                    catch (XmlException ex)
                    {
                        throw new RelayException("Relay returned invalid JSON.", null, ex);
                    }
                    Guid returnedId;
                    Guid imageId;
                    bool hasImage = !string.IsNullOrEmpty(result == null ? null : result.ImageId);
                    if (result == null || !Guid.TryParse(result.CorrelationId, out returnedId) || returnedId != correlationId ||
                        (result.Status != "success" && result.Status != "error") ||
                        (result.Status == "success" && string.IsNullOrWhiteSpace(result.Text) && !hasImage) ||
                        (hasImage && (!Guid.TryParseExact(result.ImageId, "D", out imageId) || imageId == Guid.Empty ||
                            (result.ImageType != "image/jpeg" && result.ImageType != "image/png"))) ||
                        (!hasImage && !string.IsNullOrEmpty(result.ImageType)) ||
                        (result.Status == "error" && string.IsNullOrWhiteSpace(result.ErrorCode)))
                        throw new RelayException("Relay returned an invalid turn response.");
                    return result;
                }
            }
        }

        public async Task<byte[]> DownloadImageAsync(string imageId, string mediaType, CancellationToken cancellationToken)
        {
            Guid id;
            if (!Guid.TryParseExact(imageId, "D", out id) || id == Guid.Empty)
                throw new ArgumentException("A valid image ID is required.", "imageId");
            if (mediaType != "image/jpeg" && mediaType != "image/png")
                throw new ArgumentException("Only JPEG and PNG image replies are supported.", "mediaType");
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            using (var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_mediaBase + id.ToString("D"))))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(30));
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
                using (var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token))
                {
                    if (!response.IsSuccessStatusCode)
                        throw new RelayException("Relay image request failed.", response.StatusCode);
                    if (response.Content.Headers.ContentType == null ||
                        !string.Equals(response.Content.Headers.ContentType.MediaType, mediaType, StringComparison.OrdinalIgnoreCase))
                        throw new RelayException("Relay image content type does not match the turn response.");
                    var bytes = await ReadBoundedAsync(response.Content, MaxReplyImageBytes, deadline.Token);
                    if (!HasImageSignature(bytes, mediaType))
                        throw new RelayException("Relay returned an invalid image signature.");
                    return bytes;
                }
            }
        }

        private static bool HasImageSignature(byte[] bytes, string mediaType)
        {
            if (mediaType == "image/jpeg")
                return bytes.Length >= 3 && bytes[0] == 0xff && bytes[1] == 0xd8 && bytes[2] == 0xff;
            byte[] png = { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a };
            if (bytes.Length < png.Length) return false;
            for (int i = 0; i < png.Length; i++)
                if (bytes[i] != png[i]) return false;
            return true;
        }

        private static string Serialize(RelayTurnRequest request)
        {
            using (var stream = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(RelayTurnRequest)).WriteObject(stream, request);
                return Encoding.UTF8.GetString(stream.ToArray(), 0, (int)stream.Length);
            }
        }

        private static async Task<byte[]> ReadBoundedAsync(HttpContent content, int limit, CancellationToken cancellationToken)
        {
            if (content.Headers.ContentLength > limit)
                throw new RelayException("Relay response exceeds the size limit.");
            using (var source = await content.ReadAsStreamAsync())
            using (var target = new MemoryStream())
            {
                var buffer = new byte[4096];
                int count;
                while ((count = await source.ReadAsync(buffer, 0, buffer.Length, cancellationToken)) != 0)
                {
                    if (target.Length + count > limit)
                        throw new RelayException("Relay response exceeds the size limit.");
                    target.Write(buffer, 0, count);
                }
                return target.ToArray();
            }
        }

        public void Dispose()
        {
            if (_ownsHttp) _http.Dispose();
        }
    }

    [DataContract]
    internal sealed class RelayTurnRequest
    {
        [DataMember(Name = "correlationId")] public string CorrelationId { get; set; }
        [DataMember(Name = "type")] public string Type { get; set; }
        [DataMember(Name = "text", EmitDefaultValue = false)] public string Text { get; set; }
        [DataMember(Name = "mediaType", EmitDefaultValue = false)] public string MediaType { get; set; }
        [DataMember(Name = "mediaBytes")] public int MediaBytes { get; set; }
    }

    [DataContract]
    public sealed class RelayTurnResult
    {
        [DataMember(Name = "correlationId")] public string CorrelationId { get; set; }
        [DataMember(Name = "status")] public string Status { get; set; }
        [DataMember(Name = "text")] public string Text { get; set; }
        [DataMember(Name = "errorCode")] public string ErrorCode { get; set; }
        [DataMember(Name = "imageId")] public string ImageId { get; set; }
        [DataMember(Name = "imageType")] public string ImageType { get; set; }
    }

    [DataContract]
    public sealed class RelayPairing
    {
        [DataMember(Name = "pairingId")] public string PairingId { get; set; }
        [DataMember(Name = "botUsername")] public string BotUsername { get; set; }
        [DataMember(Name = "code")] public string Code { get; set; }
        [DataMember(Name = "expiresAt")] public string ExpiresAt { get; set; }
    }

    [DataContract]
    public sealed class RelayPairingStatus
    {
        [DataMember(Name = "pairingId")] public string PairingId { get; set; }
        [DataMember(Name = "status")] public string Status { get; set; }
    }

    public sealed class RelayException : Exception
    {
        public HttpStatusCode? StatusCode { get; private set; }
        public RelayException(string message, HttpStatusCode? statusCode = null, Exception innerException = null)
            : base(message, innerException)
        {
            StatusCode = statusCode;
        }
    }
}
