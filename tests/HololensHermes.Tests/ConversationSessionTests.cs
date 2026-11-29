using System;
using System.Threading;
using System.Threading.Tasks;
using HololensHermes.Services;
using Xunit;

namespace HololensHermes.Tests
{
    public class ConversationSessionTests
    {
        private sealed class Capture : IConversationCapture
        {
            public Func<CancellationToken, Task<byte[]>> Photo { get; set; }
            public Func<CancellationToken, Task<byte[]>> Voice { get; set; }
            public Task<byte[]> CapturePhotoAsync(CancellationToken ct) => Photo(ct);
            public Task<byte[]> RecordVoiceAsync(TimeSpan duration, CancellationToken ct) => Voice(ct);
        }

        private sealed class Relay : IConversationRelay
        {
            public Func<Guid, CancellationToken, Task<RelayTurnResult>> Send { get; set; }
            public void Dispose() { }
            public Task<RelayTurnResult> SendTextAsync(Guid id, string text, CancellationToken ct) => Send(id, ct);
            public Task<RelayTurnResult> SendPhotoAsync(Guid id, byte[] jpeg, CancellationToken ct) => Send(id, ct);
            public Task<RelayTurnResult> SendVoiceAsync(Guid id, byte[] audio, CancellationToken ct) => Send(id, ct);
            public Task<byte[]> DownloadImageAsync(string id, string type, CancellationToken ct) => throw new NotImplementedException();
            public Task<RelayPairing> CreatePairingAsync(CancellationToken ct) => throw new NotImplementedException();
            public Task<RelayPairingStatus> GetPairingStatusAsync(string id, CancellationToken ct) => throw new NotImplementedException();
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task MediaTurnMovesFromCaptureToSendToReply(bool photo)
        {
            var captured = new TaskCompletionSource<byte[]>();
            var replied = new TaskCompletionSource<RelayTurnResult>();
            Guid requestId = Guid.Empty;
            var capture = new Capture { Photo = ct => captured.Task, Voice = ct => captured.Task };
            var relay = new Relay { Send = (id, ct) => { requestId = id; return replied.Task; } };
            var session = new ConversationSession(relay, capture);

            var pending = photo ? session.SendPhotoAsync(CancellationToken.None)
                : session.SendVoiceAsync(TimeSpan.FromSeconds(1), CancellationToken.None);
            Assert.Equal(ConversationTurnStatus.Capturing, session.Snapshot.Status);
            captured.SetResult(new byte[] { 1 });
            Assert.Equal(ConversationTurnStatus.Sending, session.Snapshot.Status);
            replied.SetResult(new RelayTurnResult { CorrelationId = requestId.ToString(), Status = "success", Text = "reply" });
            await pending;
            Assert.Equal(ConversationTurnStatus.Succeeded, session.Snapshot.Status);
            Assert.Equal("reply", session.Snapshot.Reply);
        }

        [Fact]
        public async Task RejectsOverlappingTurnsAndAllowsAnotherAfterCompletion()
        {
            var completion = new TaskCompletionSource<RelayTurnResult>();
            Guid id = Guid.Empty;
            var relay = new Relay { Send = (value, ct) => { id = value; return completion.Task; } };
            var session = new ConversationSession(relay, new Capture());
            var pending = session.SendTextAsync("first", CancellationToken.None);
            await Assert.ThrowsAsync<InvalidOperationException>(() => session.SendTextAsync("second", CancellationToken.None));
            completion.SetResult(new RelayTurnResult { CorrelationId = id.ToString(), Status = "success", Text = "ok" });
            await pending;
            relay.Send = (value, ct) => Task.FromResult(new RelayTurnResult { CorrelationId = value.ToString(), Status = "success", Text = "next" });
            await session.SendTextAsync("second", CancellationToken.None);
            Assert.Equal("next", session.Snapshot.Reply);
        }

        [Fact]
        public async Task SurfacesRelayErrorAndExceptionsAsFailure()
        {
            var relay = new Relay { Send = (id, ct) => Task.FromResult(new RelayTurnResult
                { CorrelationId = id.ToString(), Status = "error", ErrorCode = "not_paired" }) };
            var session = new ConversationSession(relay, new Capture());
            await session.SendTextAsync("hi", CancellationToken.None);
            Assert.Equal(ConversationTurnStatus.Failed, session.Snapshot.Status);
            Assert.Equal("not_paired", session.Snapshot.ErrorCode);
            relay.Send = (id, ct) => throw new InvalidOperationException("capture or transport failed");
            await Assert.ThrowsAsync<InvalidOperationException>(() => session.SendTextAsync("hi", CancellationToken.None));
            Assert.Equal(ConversationTurnStatus.Failed, session.Snapshot.Status);
        }

        [Fact]
        public async Task CancellationPreventsUploadingCapturedMedia()
        {
            using var cts = new CancellationTokenSource();
            var captured = new TaskCompletionSource<byte[]>();
            var capture = new Capture { Photo = ct => captured.Task };
            var relay = new Relay { Send = (id, ct) => throw new Exception("Unexpected upload") };
            var session = new ConversationSession(relay, capture);
            var pending = session.SendPhotoAsync(cts.Token);
            cts.Cancel();
            captured.SetResult(new byte[] { 1 });
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
            Assert.Equal(ConversationTurnStatus.Cancelled, session.Snapshot.Status);
        }

        [Fact]
        public async Task TimeoutIsFailureRatherThanUserCancellation()
        {
            var relay = new Relay { Send = (id, ct) => throw new TaskCanceledException("timeout") };
            var session = new ConversationSession(relay, new Capture());
            await Assert.ThrowsAsync<TaskCanceledException>(() => session.SendTextAsync("hi", CancellationToken.None));
            Assert.Equal(ConversationTurnStatus.Failed, session.Snapshot.Status);
        }
    }
}
