using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using HololensHermes.Services;
using Xunit;

namespace HololensHermes.Tests
{
    public class ConversationControllerTests
    {
        private sealed class Capture : IConversationCapture
        {
            public int Photos { get; private set; }
            public int Voices { get; private set; }
            public Task<byte[]> CapturePhotoAsync(CancellationToken ct) { Photos++; return Task.FromResult(new byte[] { 1 }); }
            public Task<byte[]> RecordVoiceAsync(TimeSpan duration, CancellationToken ct) { Voices++; return Task.FromResult(new byte[] { 2 }); }
        }

        private sealed class Relay : IConversationRelay
        {
            public string LastInput { get; private set; }
            public Func<Guid, CancellationToken, Task<RelayTurnResult>> Reply { get; set; }
            public byte[] Image { get; set; }
            public void Dispose() { }
            public Task<RelayTurnResult> SendTextAsync(Guid id, string text, CancellationToken ct)
            { LastInput = text; return Reply(id, ct); }
            public Task<RelayTurnResult> SendPhotoAsync(Guid id, byte[] jpeg, CancellationToken ct)
            { LastInput = "photo"; return Reply(id, ct); }
            public Task<RelayTurnResult> SendVoiceAsync(Guid id, byte[] audio, CancellationToken ct)
            { LastInput = "voice"; return Reply(id, ct); }
            public Task<byte[]> DownloadImageAsync(string id, string type, CancellationToken ct) => Task.FromResult(Image);
            public Func<CancellationToken, Task<RelayPairing>> Pair { get; set; }
            public Func<string, CancellationToken, Task<RelayPairingStatus>> PairStatus { get; set; }
            public Task<RelayPairing> CreatePairingAsync(CancellationToken ct) => Pair(ct);
            public Task<RelayPairingStatus> GetPairingStatusAsync(string id, CancellationToken ct) => PairStatus(id, ct);
        }

        [Fact]
        public void ConfiguresWithoutDisplayingTokenAndSendsText()
        {
            var displayed = new List<string>();
            var capture = new Capture();
            var relay = new Relay { Reply = (id, ct) => Task.FromResult(new RelayTurnResult
                { CorrelationId = id.ToString(), Status = "success", Text = "answer" }) };
            string receivedToken = null;
            string spoken = null;
            using var controller = new ConversationController(displayed.Add, capture, (address, token) =>
            {
                Assert.Equal("https://relay.example/", address.AbsoluteUri);
                receivedToken = token;
                return relay;
            }, text => { spoken = text; return Task.CompletedTask; }, (bytes, ct) => Task.CompletedTask, () => { });
            Configure(controller);
            Assert.Equal("secret-device-token", receivedToken);
            Assert.DoesNotContain(displayed, value => value.Contains("secret-device-token"));
            controller.KeyDown(ConversationKey.Enter);
            Type(controller, "hello");
            controller.KeyDown(ConversationKey.Enter);
            Assert.Equal("hello", relay.LastInput);
            Assert.Equal("answer", spoken);
            Assert.Contains("answer", displayed[displayed.Count - 1]);
        }

        [Theory]
        [InlineData((int)ConversationKey.Photo)]
        [InlineData((int)ConversationKey.Voice)]
        public void MediaIsCapturedOnlyOnExplicitAction(int action)
        {
            var key = (ConversationKey)action;
            var capture = new Capture();
            var relay = new Relay { Reply = (id, ct) => Task.FromResult(new RelayTurnResult
                { CorrelationId = id.ToString(), Status = "success", Text = "done" }) };
            using var controller = new ConversationController(text => { }, capture, (address, token) => relay,
                text => Task.CompletedTask, (bytes, ct) => Task.CompletedTask, () => { });
            Configure(controller);
            Assert.Equal(0, capture.Photos + capture.Voices);
            controller.KeyDown(key);
            Assert.Equal(key == ConversationKey.Photo ? 1 : 0, capture.Photos);
            Assert.Equal(key == ConversationKey.Voice ? 1 : 0, capture.Voices);
            Assert.Equal(key == ConversationKey.Photo ? "photo" : "voice", relay.LastInput);
        }

        [Fact]
        public void SpeechFailureKeepsTheReplyVisible()
        {
            string shown = null;
            var relay = new Relay { Reply = (id, ct) => Task.FromResult(new RelayTurnResult
                { CorrelationId = id.ToString(), Status = "success", Text = "reply" }) };
            using var controller = new ConversationController(text => shown = text, new Capture(), (address, token) => relay,
                text => Task.FromException(new InvalidOperationException()), (bytes, ct) => Task.CompletedTask, () => { });
            Configure(controller);
            controller.KeyDown(ConversationKey.Enter);
            Type(controller, "hello");
            controller.KeyDown(ConversationKey.Enter);
            Assert.Contains("reply", shown);
            Assert.Contains("Speech unavailable", shown);
        }

        [Fact]
        public void DisplaysReplyImageAndAllowsReturningToText()
        {
            string shown = null;
            int imageDisplays = 0;
            var relay = new Relay { Image = new byte[] { 1 }, Reply = (id, ct) => Task.FromResult(new RelayTurnResult
                { CorrelationId = id.ToString(), Status = "success", Text = "reply",
                    ImageId = Guid.NewGuid().ToString(), ImageType = "image/png" }) };
            using var controller = new ConversationController(text => shown = text, new Capture(), (address, token) => relay,
                text => Task.CompletedTask, (bytes, ct) => { imageDisplays++; return Task.CompletedTask; }, () => { });
            Configure(controller);
            controller.KeyDown(ConversationKey.Enter);
            Type(controller, "hello");
            controller.KeyDown(ConversationKey.Enter);
            Assert.Equal(1, imageDisplays);
            controller.KeyDown(ConversationKey.ToggleImage);
            Assert.Contains("reply", shown);
            controller.KeyDown(ConversationKey.ToggleImage);
            Assert.Equal(2, imageDisplays);
        }

        [Fact]
        public void PairingDisplaysOneTimeLinkAndConfirmsStatus()
        {
            string shown = null;
            var id = Guid.NewGuid().ToString();
            var code = new string('a', 32);
            var relay = new Relay
            {
                Pair = ct => Task.FromResult(new RelayPairing
                {
                    PairingId = id, BotUsername = "HermesTestBot", Code = code,
                    ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5).ToString("O")
                }),
                PairStatus = (pairingId, ct) => Task.FromResult(new RelayPairingStatus
                {
                    PairingId = pairingId, Status = "paired"
                })
            };
            using var controller = new ConversationController(text => shown = text, new Capture(), (address, token) => relay,
                text => Task.CompletedTask, (bytes, ct) => Task.CompletedTask, () => { });
            Configure(controller);
            controller.KeyDown(ConversationKey.Pair);
            Assert.Contains("https://t.me/HermesTestBot?start=" + code, shown);
            controller.KeyDown(ConversationKey.CheckPairing);
            Assert.Contains("paired", shown);
            Assert.DoesNotContain(code, shown);
        }

        [Fact]
        public async Task EscapeCancelsPendingTurn()
        {
            var completed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var relay = new Relay { Reply = async (id, ct) =>
            {
                await Task.Delay(Timeout.Infinite, ct);
                return null;
            } };
            using var controller = new ConversationController(text =>
            {
                if (text.StartsWith("Turn cancelled.")) completed.TrySetResult(text);
            }, new Capture(), (address, token) => relay, text => Task.CompletedTask, (bytes, ct) => Task.CompletedTask, () => { });
            Configure(controller);
            controller.KeyDown(ConversationKey.Enter);
            Type(controller, "hello");
            controller.KeyDown(ConversationKey.Enter);
            controller.KeyDown(ConversationKey.Escape);
            Assert.Contains("may already have received", await completed.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        }

        [Fact]
        public void EscapeAndNewTurnsInterruptSpeech()
        {
            int stops = 0;
            var relay = new Relay { Reply = (id, ct) => Task.FromResult(new RelayTurnResult
                { CorrelationId = id.ToString(), Status = "success", Text = "answer" }) };
            using var controller = new ConversationController(text => { }, new Capture(), (address, token) => relay,
                text => Task.CompletedTask, (bytes, ct) => Task.CompletedTask, () => stops++);
            Configure(controller);
            var beforeTurn = stops;
            controller.KeyDown(ConversationKey.Enter);
            Type(controller, "hello");
            controller.KeyDown(ConversationKey.Enter);
            Assert.Equal(beforeTurn + 1, stops);
            controller.KeyDown(ConversationKey.Escape);
            Assert.Equal(beforeTurn + 2, stops);
        }

        [Fact]
        public void GestureCaptureRequiresConfiguredReadyState()
        {
            var capture = new Capture();
            var relay = new Relay { Reply = (id, ct) => Task.FromResult(new RelayTurnResult
                { CorrelationId = id.ToString(), Status = "success", Text = "answer" }) };
            using var controller = new ConversationController(text => { }, capture, (address, token) => relay,
                text => Task.CompletedTask, (bytes, ct) => Task.CompletedTask, () => { });
            controller.ActivateGesture(ConversationGestureAction.Photo);
            Assert.Equal(0, capture.Photos);
            Configure(controller);
            controller.ActivateGesture(ConversationGestureAction.Photo);
            Assert.Equal(1, capture.Photos);
            controller.KeyDown(ConversationKey.Enter);
            controller.ActivateGesture(ConversationGestureAction.Voice);
            Assert.Equal(0, capture.Voices);
            controller.ActivateGesture(ConversationGestureAction.Cancel);
            controller.ActivateGesture(ConversationGestureAction.Voice);
            Assert.Equal(1, capture.Voices);
        }

        private static void Configure(ConversationController controller)
        {
            controller.KeyDown(ConversationKey.Configure);
            Type(controller, "https://relay.example");
            controller.KeyDown(ConversationKey.Enter);
            Type(controller, "secret-device-token");
            controller.KeyDown(ConversationKey.Enter);
        }

        private static void Type(ConversationController controller, string text)
        {
            foreach (char c in text) controller.CharacterReceived(c);
        }
    }
}
