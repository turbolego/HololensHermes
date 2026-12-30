using System;
using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace HololensHermes.Services
{
    internal enum ConversationKey { Escape, Configure, Backspace, Enter, Photo, Voice, Stop, ContinuousVoice, ToggleImage, Pair, CheckPairing, Settings, RemoveHologram, RoomMap, Coverage }

    /// <summary>Keyboard-driven interaction for a configured relay session.</summary>
    internal sealed class ConversationController : IDisposable
    {
        private enum Mode { Unconfigured, Address, Token, Ready, Compose, Busy }
        private readonly Action<string> _show;
        private readonly Func<string, Task> _speak;
        private readonly Action _stopSpeech;
        private readonly Func<byte[], CancellationToken, Task> _showImage;
        private readonly IConversationCapture _capture;
        private readonly Func<Uri, string, IConversationRelay> _createRelay;
        private readonly StringBuilder _input = new StringBuilder();
        private IConversationRelay _relay;
        private ConversationSession _session;
        private CancellationTokenSource _turnCancellation;
        private Uri _address;
        private Mode _mode = Mode.Unconfigured;
        private ConversationTurnStatus _displayedStatus;
        private bool _disposed;
        private byte[] _lastImage;
        private string _lastReply;
        private bool _showingImage;
        private RelayPairing _pairing;

        public ConversationController(Action<string> show, IConversationCapture capture,
            Func<Uri, string, IConversationRelay> createRelay, Func<string, Task> speak,
            Func<byte[], CancellationToken, Task> showImage, Action stopSpeech)
        {
            _show = show ?? throw new ArgumentNullException("show");
            _capture = capture ?? throw new ArgumentNullException("capture");
            _createRelay = createRelay ?? throw new ArgumentNullException("createRelay");
            _speak = speak ?? throw new ArgumentNullException("speak");
            _stopSpeech = stopSpeech ?? throw new ArgumentNullException("stopSpeech");
            _showImage = showImage ?? throw new ArgumentNullException("showImage");
            ShowInstructions();
        }

        public void KeyDown(ConversationKey key)
        {
            if (_disposed) return;
            if (key == ConversationKey.Escape)
            {
                _stopSpeech();
                if (_mode == Mode.Busy) Cancel();
                else
                {
                    _input.Clear();
                    _mode = _session == null ? Mode.Unconfigured : Mode.Ready;
                    ShowInstructions();
                }
                return;
            }
            if (_mode == Mode.Busy) return;
            if (key == ConversationKey.Configure)
            {
                _stopSpeech();
                _input.Clear();
                _mode = Mode.Address;
                ShowInput();
            }
            else if (key == ConversationKey.Backspace && IsEditing())
            {
                if (_input.Length > 0)
                {
                    int count = 1;
                    if (_input.Length > 1 && char.IsLowSurrogate(_input[_input.Length - 1]) &&
                        char.IsHighSurrogate(_input[_input.Length - 2])) count = 2;
                    _input.Remove(_input.Length - count, count);
                }
                ShowInput();
            }
            else if (key == ConversationKey.Enter)
            {
                AcceptInput();
            }
            else if (_mode == Mode.Ready && key == ConversationKey.Photo)
            {
                StartTurn(ct => _session.SendPhotoAsync(ct), "Capturing photo...");
            }
            else if (_mode == Mode.Ready && key == ConversationKey.Voice)
            {
                StartTurn(ct => _session.SendVoiceAsync(ConversationSession.MaximumVoiceDuration, ct),
                    "Recording voice for 30 seconds. Press Escape to cancel.");
            }
            else if (_mode == Mode.Ready && key == ConversationKey.ToggleImage && _lastImage != null)
                ToggleImage();
            else if (_mode == Mode.Ready && key == ConversationKey.Pair)
                StartPairing(false);
            else if (_mode == Mode.Ready && key == ConversationKey.CheckPairing)
            {
                if (_pairing == null) _show("No active pairing. Press F5 to begin.");
                else StartPairing(true);
            }
        }

        public void CharacterReceived(uint code)
        {
            if (_disposed || !IsEditing() || code < 32 || code > 0x10ffff) return;
            string value;
            if (code <= 0xffff)
                value = ((char)code).ToString();
            else
                value = char.ConvertFromUtf32((int)code);
            if (_input.Length + value.Length > TelegramService.MaxTextCharacters) return;
            _input.Append(value);
            ShowInput();
        }

        public void Update()
        {
            if (_disposed || _mode != Mode.Busy || _session == null) return;
            var status = _session.Snapshot.Status;
            if (status == ConversationTurnStatus.Sending && status != _displayedStatus)
            {
                _displayedStatus = status;
                _show("Sending to relay... Press Escape to cancel.");
            }
        }

        internal ConversationGestureAction AvailableGestureActions
        {
            get
            {
                if (_disposed) return ConversationGestureAction.None;
                var actions = ConversationGestureAction.Cancel | ConversationGestureAction.NextPage;
                if (_mode != Mode.Ready) return actions;
                actions |= ConversationGestureAction.Photo | ConversationGestureAction.Voice | ConversationGestureAction.Pair;
                if (_pairing != null) actions |= ConversationGestureAction.CheckPairing;
                if (_lastImage != null) actions |= ConversationGestureAction.Image;
                return actions;
            }
        }

        /// <summary>The relay path has no continuous voice mode.</summary>
        public bool ContinuousVoiceMode
        {
            get { return false; }
        }

        internal void ActivateGesture(ConversationGestureAction action)
        {
            if ((AvailableGestureActions & action) == 0) return;
            switch (action)
            {
                case ConversationGestureAction.Photo: KeyDown(ConversationKey.Photo); break;
                case ConversationGestureAction.Voice: KeyDown(ConversationKey.Voice); break;
                case ConversationGestureAction.Pair: KeyDown(ConversationKey.Pair); break;
                case ConversationGestureAction.CheckPairing: KeyDown(ConversationKey.CheckPairing); break;
                case ConversationGestureAction.Cancel: KeyDown(ConversationKey.Escape); break;
                case ConversationGestureAction.Image: KeyDown(ConversationKey.ToggleImage); break;
            }
        }

        private bool IsEditing() { return _mode == Mode.Address || _mode == Mode.Token || _mode == Mode.Compose; }

        private void AcceptInput()
        {
            if (_mode == Mode.Unconfigured)
            {
                ShowInstructions();
            }
            else if (_mode == Mode.Ready)
            {
                _mode = Mode.Compose;
                _input.Clear();
                ShowInput();
            }
            else if (_mode == Mode.Address)
            {
                Uri address;
                if (!Uri.TryCreate(_input.ToString(), UriKind.Absolute, out address) ||
                    address.Scheme != "https" || !string.IsNullOrEmpty(address.UserInfo) ||
                    !string.IsNullOrEmpty(address.Query) || !string.IsNullOrEmpty(address.Fragment))
                {
                    _show("Enter a valid HTTPS relay base address without credentials, query, or fragment.");
                    return;
                }
                _address = address;
                _input.Clear();
                _mode = Mode.Token;
                ShowInput();
            }
            else if (_mode == Mode.Token)
            {
                IConversationRelay relay;
                try
                {
                    relay = _createRelay(_address, _input.ToString());
                    if (relay == null) throw new InvalidOperationException("The relay factory returned no client.");
                }
                catch (ArgumentException)
                {
                    _input.Clear();
                    _show("Invalid device token. Type a token and press Enter, or Escape to cancel.");
                    return;
                }
                _input.Clear();
                if (_relay != null) _relay.Dispose();
                _relay = relay;
                _session = new ConversationSession(_relay, _capture);
                _lastReply = null;
                _lastImage = null;
                _showingImage = false;
                _pairing = null;
                _mode = Mode.Ready;
                ShowInstructions();
            }
            else if (_mode == Mode.Compose)
            {
                var text = _input.ToString();
                if (string.IsNullOrWhiteSpace(text))
                {
                    _show("Enter a message before sending.");
                    return;
                }
                _input.Clear();
                StartTurn(ct => _session.SendTextAsync(text, ct), "Sending to relay... Press Escape to cancel.");
            }
        }

        private void ShowInput()
        {
            if (_mode == Mode.Address)
                _show("Relay HTTPS address (Enter to continue, Escape to cancel):\n" + _input);
            else if (_mode == Mode.Token)
                _show("Device bearer token (Enter to continue, Escape to cancel):\n" + new string('*', _input.Length));
            else if (_mode == Mode.Compose)
                _show("Message (Enter to send, Escape to cancel):\n" + _input);
        }

        private void ShowInstructions()
        {
            _show(_session == null
                ? "Relay not configured. Press F1 to enter its HTTPS address and device token."
                : "Enter: type and send text\nF3: capture and send photo\nF4: record and send 30-second voice clip\nF2: show reply image/text\nF5: pair Telegram   F6: check pairing\nF1: relay settings");
        }

        private async void StartPairing(bool check)
        {
            _mode = Mode.Busy;
            _turnCancellation = new CancellationTokenSource();
            var cancellation = _turnCancellation;
            _show(check ? "Checking Telegram pairing..." : "Requesting Telegram pairing...");
            try
            {
                if (check)
                {
                    var result = await _relay.GetPairingStatusAsync(_pairing.PairingId, cancellation.Token);
                    if (_disposed) return;
                    if (result.Status == "paired")
                    {
                        _pairing = null;
                        _show("Telegram chat paired. Press Enter to send a message.");
                    }
                    else if (result.Status == "expired")
                    {
                        _pairing = null;
                        _show("Pairing expired. Press F5 to try again.");
                    }
                    else ShowPairing();
                }
                else
                {
                    _pairing = null;
                    _pairing = await _relay.CreatePairingAsync(cancellation.Token);
                    if (!_disposed) ShowPairing();
                }
            }
            catch (OperationCanceledException)
            {
                if (!_disposed) _show("Pairing request cancelled or timed out. Press F5 to try again.");
            }
            catch (HttpRequestException)
            {
                if (!_disposed) _show("Unable to reach the relay. Press F5 to try again.");
            }
            catch (RelayException ex)
            {
                if (!_disposed) _show("Pairing failed" +
                    (ex.StatusCode.HasValue ? " (HTTP " + (int)ex.StatusCode.Value + ")." : "."));
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Pairing failed: " + ex.GetType().Name);
                if (!_disposed) _show("Pairing failed. Check relay configuration.");
            }
            finally
            {
                if (!_disposed) _mode = Mode.Ready;
                _turnCancellation = null;
                cancellation.Dispose();
            }
        }

        private void ShowPairing()
        {
            var expires = DateTimeOffset.Parse(_pairing.ExpiresAt).ToUniversalTime();
            _show("In Telegram, open this link and start the bot:\nhttps://t.me/" +
                _pairing.BotUsername + "?start=" + _pairing.Code +
                "\nExpires " + expires.ToString("u") +
                "\nKeep the link private. Press F6 to check pairing.");
        }

        private async void StartTurn(Func<CancellationToken, Task<RelayTurnResult>> operation, string status)
        {
            _stopSpeech();
            _mode = Mode.Busy;
            _displayedStatus = ConversationTurnStatus.Idle;
            _turnCancellation = new CancellationTokenSource();
            var cancellation = _turnCancellation;
            _lastReply = null;
            _lastImage = null;
            _showingImage = false;
            _show(status);
            try
            {
                var result = await operation(cancellation.Token);
                if (_disposed) return;
                if (result.Status == "error")
                {
                    _show("Relay error: " + result.ErrorCode + "\nPress Enter for a new message.");
                }
                else
                {
                    _lastReply = "Hermes:\n" + (result.Text ?? "Image reply.") + "\n\nPress Enter for a new message.";
                    _show(_lastReply);
                    if (!string.IsNullOrEmpty(result.ImageId))
                    {
                        try
                        {
                            var image = await _relay.DownloadImageAsync(result.ImageId, result.ImageType, cancellation.Token);
                            await _showImage(image, cancellation.Token);
                            _lastImage = image;
                            _showingImage = true;
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception ex)
                        {
                            Debug.WriteLine("Conversation image failed: " + ex.GetType().Name);
                            if (!_disposed) _show(_lastReply + "\nImage unavailable.");
                        }
                    }
                    if (!string.IsNullOrWhiteSpace(result.Text))
                    {
                        try
                        {
                            await _speak(result.Text);
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine("Conversation speech failed: " + ex.GetType().Name);
                            if (!_disposed) { _show(_lastReply + "\nSpeech unavailable."); _showingImage = false; }
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                if (!_disposed)
                    _show((_lastReply == null ? "" : _lastReply + "\n") + (cancellation.IsCancellationRequested
                        ? "Turn cancelled. The relay may already have received it."
                        : "Relay timed out. The turn may already have been received."));
            }
            catch (HttpRequestException)
            {
                if (!_disposed) _show("Unable to reach the relay. The turn may already have been received.");
            }
            catch (RelayException ex)
            {
                if (!_disposed) _show("Relay request failed" +
                    (ex.StatusCode.HasValue ? " (HTTP " + (int)ex.StatusCode.Value + ")." : "."));
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Conversation turn failed: " + ex.GetType().Name);
                if (!_disposed) _show("Capture or conversation failed. Check device permissions and relay configuration.");
            }
            finally
            {
                if (!_disposed) _mode = Mode.Ready;
                _turnCancellation = null;
                cancellation.Dispose();
            }
        }

        private async void ToggleImage()
        {
            if (_showingImage)
            {
                _show(_lastReply + "\nF2: show image.");
                _showingImage = false;
                return;
            }
            _mode = Mode.Busy;
            try
            {
                await _showImage(_lastImage, CancellationToken.None);
                _showingImage = true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Conversation image failed: " + ex.GetType().Name);
                if (!_disposed) _show(_lastReply + "\nImage unavailable.");
            }
            finally
            {
                if (!_disposed) _mode = Mode.Ready;
            }
        }

        public void Cancel()
        {
            if (_turnCancellation != null && !_turnCancellation.IsCancellationRequested)
                _turnCancellation.Cancel();
        }

        public void Dispose()
        {
            _disposed = true;
            Cancel();
            _stopSpeech();
            if (_relay != null) _relay.Dispose();
            _input.Clear();
        }
    }
}
