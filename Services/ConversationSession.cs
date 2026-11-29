using System;
using System.Threading;
using System.Threading.Tasks;

namespace HololensHermes.Services
{
    public interface IConversationRelay : IDisposable
    {
        Task<RelayTurnResult> SendTextAsync(Guid id, string text, CancellationToken cancellationToken);
        Task<RelayTurnResult> SendPhotoAsync(Guid id, byte[] jpeg, CancellationToken cancellationToken);
        Task<RelayTurnResult> SendVoiceAsync(Guid id, byte[] audio, CancellationToken cancellationToken);
        Task<byte[]> DownloadImageAsync(string imageId, string mediaType, CancellationToken cancellationToken);
        Task<RelayPairing> CreatePairingAsync(CancellationToken cancellationToken);
        Task<RelayPairingStatus> GetPairingStatusAsync(string pairingId, CancellationToken cancellationToken);
    }

    public interface IConversationCapture
    {
        Task<byte[]> CapturePhotoAsync(CancellationToken cancellationToken);
        Task<byte[]> RecordVoiceAsync(TimeSpan duration, CancellationToken cancellationToken);
    }

    public enum ConversationTurnStatus { Idle, Capturing, Sending, Succeeded, Failed, Cancelled }

    public sealed class ConversationSnapshot
    {
        public Guid CorrelationId { get; internal set; }
        public ConversationTurnStatus Status { get; internal set; }
        public string Reply { get; internal set; }
        public string ErrorCode { get; internal set; }
    }

    /// <summary>Coordinates one turn at a time; callers own cancellation and presentation.</summary>
    public sealed class ConversationSession
    {
        public static readonly TimeSpan MaximumVoiceDuration = TimeSpan.FromSeconds(30);
        private readonly IConversationRelay _relay;
        private readonly IConversationCapture _capture;
        private readonly object _sync = new object();
        private ConversationSnapshot _snapshot = new ConversationSnapshot { Status = ConversationTurnStatus.Idle };
        private bool _busy;

        public ConversationSession(IConversationRelay relay, IConversationCapture capture)
        {
            if (relay == null) throw new ArgumentNullException("relay");
            if (capture == null) throw new ArgumentNullException("capture");
            _relay = relay;
            _capture = capture;
        }

        public ConversationSnapshot Snapshot
        {
            get { lock (_sync) return _snapshot; }
        }

        public Task<RelayTurnResult> SendTextAsync(string text, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > TelegramService.MaxTextCharacters)
                throw new ArgumentException("Text must contain 1 to 4096 characters.", "text");
            return RunAsync(false, (id, ct) => _relay.SendTextAsync(id, text, ct), cancellationToken);
        }

        public Task<RelayTurnResult> SendPhotoAsync(CancellationToken cancellationToken)
        {
            return RunAsync(true, async (id, ct) =>
            {
                var photo = await _capture.CapturePhotoAsync(ct);
                ct.ThrowIfCancellationRequested();
                SetState(id, ConversationTurnStatus.Sending);
                return await _relay.SendPhotoAsync(id, photo, ct);
            }, cancellationToken);
        }

        public Task<RelayTurnResult> SendVoiceAsync(TimeSpan duration, CancellationToken cancellationToken)
        {
            if (duration <= TimeSpan.Zero || duration > MaximumVoiceDuration)
                throw new ArgumentOutOfRangeException("duration");
            return RunAsync(true, async (id, ct) =>
            {
                var audio = await _capture.RecordVoiceAsync(duration, ct);
                ct.ThrowIfCancellationRequested();
                SetState(id, ConversationTurnStatus.Sending);
                return await _relay.SendVoiceAsync(id, audio, ct);
            }, cancellationToken);
        }

        private async Task<RelayTurnResult> RunAsync(bool capturing,
            Func<Guid, CancellationToken, Task<RelayTurnResult>> operation, CancellationToken cancellationToken)
        {
            Guid id;
            lock (_sync)
            {
                if (_busy) throw new InvalidOperationException("A conversation turn is already in progress.");
                _busy = true;
                id = Guid.NewGuid();
                _snapshot = new ConversationSnapshot
                {
                    CorrelationId = id,
                    Status = capturing ? ConversationTurnStatus.Capturing : ConversationTurnStatus.Sending
                };
            }
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var result = await operation(id, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                Guid responseId;
                if (result == null || !Guid.TryParse(result.CorrelationId, out responseId) || responseId != id ||
                    (result.Status != "success" && result.Status != "error") ||
                    (result.Status == "success" && string.IsNullOrWhiteSpace(result.Text) && string.IsNullOrWhiteSpace(result.ImageId)) ||
                    (result.Status == "error" && string.IsNullOrWhiteSpace(result.ErrorCode)))
                    throw new InvalidOperationException("Relay returned an invalid turn result.");
                lock (_sync)
                {
                    _snapshot = new ConversationSnapshot
                    {
                        CorrelationId = id,
                        Status = result.Status == "success" ? ConversationTurnStatus.Succeeded : ConversationTurnStatus.Failed,
                        Reply = result.Text,
                        ErrorCode = result.ErrorCode
                    };
                }
                return result;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                SetState(id, ConversationTurnStatus.Cancelled);
                throw;
            }
            catch (Exception)
            {
                SetState(id, ConversationTurnStatus.Failed);
                throw;
            }
            finally
            {
                lock (_sync) _busy = false;
            }
        }

        private void SetState(Guid id, ConversationTurnStatus status)
        {
            lock (_sync) _snapshot = new ConversationSnapshot { CorrelationId = id, Status = status };
        }
    }
}
