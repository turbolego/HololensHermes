using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HololensHermes.Models;
using Windows.Graphics.Imaging;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.Streams;
using TdApi = Telegram.Td.Api;

namespace HololensHermes.Services
{
    internal sealed class TelegramConversationController : IDisposable
    {
        private const int MaxPhotoThumbnailBytes = 512 * 1024;
        private const int VoicePlaybackMaxBytes = 32 * 1024 * 1024;
        private static readonly TimeSpan ContinuousSilence = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan AutoStartDelay = TimeSpan.FromSeconds(1);

        private readonly MediaPlayer voicePlayer = new MediaPlayer();

        private enum Mode
        {
            ApiId, ApiHash, Authorizing, PhoneNumber, Code, Password, Chats, Viewing, Compose, Busy,
            Settings, SettingsChangeConfirm, LogoutConfirm, QrLogin
        }

        private readonly Action<string> show;
        private readonly Action<string, string, IList<TelegramMessagePreview>> showConversation;
        private readonly Func<byte[], string, CancellationToken, Task> showImage;
        private readonly Action<HologramPackage> showHologram;
        private readonly Action removeLatestHologram;
        private readonly Func<string, Task> speak;
        private readonly Action stopSpeech;
        private readonly MediaCaptureService capture;
        private readonly TelegramApiCredentialsStore credentialsStore = new TelegramApiCredentialsStore();
        private readonly TelegramDatabaseKeyStore databaseKeyStore = new TelegramDatabaseKeyStore();
        private readonly StringBuilder input = new StringBuilder();
        private readonly List<TdApi.Chat> chats = new List<TdApi.Chat>();
        private readonly SortedDictionary<long, TdApi.Message> messages = new SortedDictionary<long, TdApi.Message>();
        private readonly Dictionary<Tuple<long, long>, StorageFile> uploads = new Dictionary<Tuple<long, long>, StorageFile>();
        private readonly Dictionary<Tuple<long, long>, TelegramPhotoThumbnail> photoThumbnails =
            new Dictionary<Tuple<long, long>, TelegramPhotoThumbnail>();
        private readonly HashSet<Tuple<long, long>> attemptedHologramDownloads =
            new HashSet<Tuple<long, long>>();
        private readonly Dictionary<Tuple<long, long>, string> importedHolograms =
            new Dictionary<Tuple<long, long>, string>();
        private readonly Dictionary<Tuple<long, long>, string> failedHolograms =
            new Dictionary<Tuple<long, long>, string>();
        private readonly Queue<TdApi.Message> pendingHologramDownloads = new Queue<TdApi.Message>();
        private readonly HashSet<Tuple<long, long>> failedPhotoThumbnails = new HashSet<Tuple<long, long>>();
        private readonly TelegramSendTracker sendTracker = new TelegramSendTracker();
        private readonly object chatLoadDiagnosticLock = new object();
        private TdLibClient client;
        private TelegramAuthorization authorization;
        private Mode mode = Mode.ApiId;
        private int apiId;
        private long chatId;
        private long selectedBotUserId;
        private string chatTitle;
        private bool processingAuthorization;
        private bool sendingMedia;
        private bool loadingChat;
        private bool loadingPhotoThumbnail;
        private int activeHologramDownloads;
        private CancellationTokenSource captureCancellation;
        private VoiceRecorder voiceRecorder;
        private bool recordingAuto;
        private bool startingVoiceRecording;
        private bool voiceOperationRunning;
        private bool continuousVoiceMode;
        private bool awaitingHermesPlayback;
        private bool voicePlaybackActive;
        private DateTime lastHermesMessageUtc = DateTime.MinValue;
        private TdApi.MessagePhoto lastPhoto;
        private long lastPhotoMessageId;
        private bool showingImage;
        private bool abortingQr;
        private bool disposed;
        private bool updateFailed;
        private bool telegramReady;
        private bool loggingOut;
        private Mode settingsOriginMode;
        private string settingsOriginInput;
        private Mode confirmationReturnMode;
        private readonly Action<TextEntryRequest> editingChanged;
        private readonly TextEntrySession textEntrySession = new TextEntrySession();
        private readonly Func<bool> isSpeechIdle;
        private readonly Func<bool> showCoverage;
        private readonly RoomMapCaptureService _roomMapCapture;
        private readonly RoomMapStore _roomMapStore;
        private bool _roomMapUpdating;
        private CancellationTokenSource _roomMapCancellation;

        public TelegramConversationController(Action<string> show,
            Action<string, string, IList<TelegramMessagePreview>> showConversation,
            Func<byte[], string, CancellationToken, Task> showImage, Action<HologramPackage> showHologram,
            Action removeLatestHologram, Func<string, Task> speak, Action stopSpeech,
            MediaCaptureService capture,
            RoomMapCaptureService roomMapCapture,
            RoomMapStore roomMapStore,
            Action<TextEntryRequest> editingChanged = null,
            Func<bool> isSpeechIdle = null,
            Func<bool> showCoverage = null)
        {
            this.show = show ?? throw new ArgumentNullException("show");
            this.showConversation = showConversation ?? throw new ArgumentNullException("showConversation");
            this.showImage = showImage ?? throw new ArgumentNullException("showImage");
            this.showHologram = showHologram ?? throw new ArgumentNullException("showHologram");
            this.removeLatestHologram = removeLatestHologram ?? throw new ArgumentNullException("removeLatestHologram");
            this.speak = speak ?? throw new ArgumentNullException("speak");
            this.stopSpeech = stopSpeech ?? throw new ArgumentNullException("stopSpeech");
            this.capture = capture ?? throw new ArgumentNullException(nameof(capture));
            this._roomMapCapture = roomMapCapture ?? throw new ArgumentNullException(nameof(roomMapCapture));
            this._roomMapStore = roomMapStore ?? throw new ArgumentNullException(nameof(roomMapStore));
            this.isSpeechIdle = isSpeechIdle ?? (() => true);
            this.showCoverage = showCoverage;
            this.editingChanged = editingChanged;
            voicePlayer.MediaEnded += (s, e) => voicePlaybackActive = false;
            voicePlayer.MediaFailed += (s, e) => voicePlaybackActive = false;
            continuousVoiceMode = ContinuousVoiceSettings.Load();
            try
            {
                var credentials = credentialsStore.Load();
                if (credentials == null) ShowInput();
                else StartAuthorization(credentials);
            }
            catch (Exception ex)
            {
                SetMode(Mode.ApiId);
                Debug.WriteLine("Saved Telegram app credentials could not be loaded: " + ex.GetType().Name);
                show("Saved Telegram app credentials could not be loaded (" + ex.GetType().Name + ").\n" +
                    "Enter your Telegram application API ID from my.telegram.org:");
            }
            NotifyEditingState();
        }

        /// <summary>True when continuous voice mode is enabled (persisted).</summary>
        public bool ContinuousVoiceMode
        {
            get { return continuousVoiceMode; }
        }

        /// <summary>
        /// Changes the state machine's mode and notifies the host of any
        /// editing-state transition (text-entry modes drive the HoloLens
        /// input panel).
        /// </summary>
        private void SetMode(Mode next)
        {
            if (next == mode) return;
            mode = next;
            NotifyEditingState();
        }

        private void NotifyEditingState(bool force = false)
        {
            editingChanged?.Invoke(textEntrySession.Open(mode.ToString(), input.ToString(), force));
        }

        public void RequestTextEntry()
        {
            if (!disposed) NotifyEditingState(force: true);
        }

        public void CompleteTextEntry(TextEntryRequest request, string text, bool cancelled)
        {
            if (disposed || !textEntrySession.TryComplete(request))
            {
                AppLogger.Warning("InputPanel", "Ignored stale or duplicate native form completion");
                return;
            }
            if (text == null || text.Length > TelegramService.MaxTextCharacters)
            {
                AppLogger.Warning("InputPanel", "Rejected native form text length");
                NotifyEditingState();
                return;
            }

            input.Clear();
            input.Append(text);
            if (cancelled)
            {
                KeyDown(ConversationKey.Escape);
                // Authentication fields have no Escape transition. Keep the
                // draft but return to the hologram until the next body air-tap.
                editingChanged?.Invoke(null);
                return;
            }
            KeyDown(ConversationKey.Enter);
            NotifyEditingState();
        }

        public void KeyDown(ConversationKey key)
        {
            if (disposed) return;
            if (key == ConversationKey.Settings && CanOpenSettings())
            {
                OpenSettings();
                return;
            }
            if (key == ConversationKey.Escape)
            {
                stopSpeech();
                if (IsVoiceRecording())
                {
                    DiscardVoiceRecording();
                    return;
                }
                if (captureCancellation != null) captureCancellation.Cancel();
                if (_roomMapCancellation != null) _roomMapCancellation.Cancel();
                if (mode == Mode.Settings)
                    RestoreSettingsOrigin();
                else if (mode == Mode.SettingsChangeConfirm)
                {
                    SetMode(Mode.Settings);
                    ShowSettings();
                }
                else if (mode == Mode.LogoutConfirm)
                {
                    SetMode(confirmationReturnMode);
                    ShowCurrentMode();
                }
                else if (mode == Mode.Compose)
                {
                    input.Clear();
                    SetMode(Mode.Viewing);
                    ShowConversation();
                }
                else if (mode == Mode.QrLogin && !abortingQr)
                    _ = AbortQrAsync();
                return;
            }
            if (key == ConversationKey.Backspace && IsEditing())
            {
                if (input.Length > 0)
                {
                    int count = input.Length > 1 && char.IsLowSurrogate(input[input.Length - 1]) &&
                        char.IsHighSurrogate(input[input.Length - 2]) ? 2 : 1;
                    input.Remove(input.Length - count, count);
                }
                ShowInput();
            }
            else if (key == ConversationKey.Enter)
                AcceptInput();
            else if (key == ConversationKey.Stop && IsVoiceRecording())
                StopVoiceRecordingAsync(false);
            else if (key == ConversationKey.ContinuousVoice && mode == Mode.Viewing)
                ToggleContinuousVoiceMode();
            else if (key == ConversationKey.RoomMap && mode == Mode.Viewing)
                _ = UpdateRoomMapAsync();
            else if (key == ConversationKey.Coverage && mode == Mode.Viewing)
                ShowCoverageHologram();
            else if (key == ConversationKey.Pair && mode == Mode.Viewing)
                StartOperation(RefreshChatsAsync, Mode.Chats);
            else if (key == ConversationKey.RemoveHologram && mode == Mode.Viewing)
            {
                removeLatestHologram();
                ShowConversation();
            }
            else if (key == ConversationKey.Photo && mode == Mode.Viewing)
                StartOperation(() => CapturePhotoAndSendAsync(), Mode.Viewing);
            else if (key == ConversationKey.Voice && mode == Mode.Viewing)
                StartVoiceRecordingAsync(false);
            else if (key == ConversationKey.ToggleImage && mode == Mode.Viewing && lastPhoto != null)
            {
                if (showingImage) ShowConversation();
                else StartOperation(() => DisplayPhotoAsync(lastPhoto), Mode.Viewing);
            }
            else if (key == ConversationKey.Configure && mode == Mode.Viewing)
            {
                SetMode(Mode.LogoutConfirm);
                confirmationReturnMode = Mode.Viewing;
                ShowLogoutConfirmation();
            }
            else if (key == ConversationKey.Configure && mode == Mode.LogoutConfirm)
                ConfirmLogout();
        }

        public void CharacterReceived(uint code)
        {
            if (disposed || !IsEditing() || code < 32 || code > 0x10ffff ||
                (code >= 0xd800 && code <= 0xdfff)) return;
            var value = char.ConvertFromUtf32((int)code);
            if (input.Length + value.Length > TelegramService.MaxTextCharacters) return;
            input.Append(value);
            ShowInput();
        }

        public void Update()
        {
            if (disposed || updateFailed || client == null || processingAuthorization || loadingChat) return;
            UpdateVoiceMode();
            try
            {
                TdApi.BaseObject update;
                while (client.TryReadUpdate(out update))
                {
                    var auth = update as TdApi.UpdateAuthorizationState;
                    if (auth != null)
                    {
                        ApplyAuthorization(auth.AuthorizationState);
                        return;
                    }
                    var message = update as TdApi.UpdateNewMessage;
                    if (message != null)
                    {
                        AddMessage(message.Message, true);
                        continue;
                    }
                    var edited = update as TdApi.UpdateMessageContent;
                    if (edited != null)
                    {
                        TdApi.Message existing;
                        if (messages.TryGetValue(edited.MessageId, out existing))
                        {
                            existing.Content = edited.NewContent;
                            var key = Tuple.Create(existing.ChatId, existing.Id);
                            photoThumbnails.Remove(key);
                            failedPhotoThumbnails.Remove(key);
                            if (existing.Id == lastPhotoMessageId && !(existing.Content is TdApi.MessagePhoto))
                            {
                                lastPhoto = null;
                                lastPhotoMessageId = 0;
                            }
                            AddMessage(existing, false);
                        }
                        continue;
                    }
                    var sent = update as TdApi.UpdateMessageSendSucceeded;
                    if (sent != null)
                    {
                        CleanupUpload(sent.Message.ChatId, sent.OldMessageId);
                        if (sent.Message.ChatId != chatId) continue;
                        sendTracker.MarkResolved(sent.OldMessageId);
                        messages.Remove(sent.OldMessageId);
                        AddMessage(sent.Message, false);
                        continue;
                    }
                    var failed = update as TdApi.UpdateMessageSendFailed;
                    if (failed != null)
                    {
                        CleanupUpload(failed.Message.ChatId, failed.OldMessageId);
                        if (failed.Message.ChatId != chatId) continue;
                        sendTracker.MarkResolved(failed.OldMessageId);
                        messages.Remove(failed.OldMessageId);
                        if (mode == Mode.Viewing)
                            show("Message failed (Telegram error " + failed.Error.Code + "). Press F5 for chats.");
                    }
                }
            }
            catch (TdLibUpdateOverflowException)
            {
                RecoverUpdates();
            }
            catch (Exception ex)
            {
                updateFailed = true;
                SetMode(Mode.Busy);
                ReportError("Telegram update loop failed; restart the app", ex);
            }
        }

        private bool IsVoiceRecording()
        {
            return voiceRecorder != null && voiceRecorder.IsRecording;
        }

        private void UpdateVoiceMode()
        {
            if (voiceOperationRunning || startingVoiceRecording) return;

            if (IsVoiceRecording())
            {
                if (voiceRecorder.Elapsed >= ConversationSession.MaximumVoiceDuration)
                {
                    StopVoiceRecordingAsync(!recordingAuto);
                    return;
                }
                if (!recordingAuto) return;
                if ((voiceRecorder.HasSpeech && voiceRecorder.TimeSinceSpeech >= ContinuousSilence) ||
                    (!voiceRecorder.HasSpeech && voiceRecorder.Elapsed >= ContinuousSilence))
                {
                    StopVoiceRecordingAsync(true);
                    return;
                }
                return;
            }

            if (!continuousVoiceMode || !awaitingHermesPlayback || voicePlaybackActive) return;
            if (mode != Mode.Viewing || sendingMedia || loadingChat) return;
            if (!isSpeechIdle()) return;
            if (DateTime.UtcNow - lastHermesMessageUtc < AutoStartDelay) return;
            StartVoiceRecordingAsync(true);
        }

        private async Task StartVoiceRecordingAsync(bool auto)
        {
            if (voiceOperationRunning || startingVoiceRecording) return;
            if (IsVoiceRecording()) return;

            startingVoiceRecording = true;
            VoiceRecorder recorder = null;
            try
            {
                recorder = new VoiceRecorder();
                await recorder.StartAsync(CancellationToken.None);
                voiceRecorder = recorder;
                recordingAuto = auto;
                SetMode(Mode.Busy);
                ShowVoiceRecordingUi();
            }
            catch (Exception ex)
            {
                if (recorder != null) recorder.Dispose();
                voiceRecorder = null;
                recordingAuto = false;
                SetMode(Mode.Viewing);
                ReportError("Could not start voice recording", ex);
            }
            finally
            {
                startingVoiceRecording = false;
            }
        }

        private void ShowVoiceRecordingUi()
        {
            if (!IsVoiceRecording()) return;
            int seconds = (int)voiceRecorder.Elapsed.TotalSeconds;
            show(recordingAuto
                ? "Listening (" + seconds + "s). It stops after 5 seconds of silence or 30 seconds; press Stop to send now."
                : "Recording (" + seconds + "s). Press Stop to send or Escape to discard.");
        }

        private async Task StopVoiceRecordingAsync(bool auto)
        {
            if (voiceOperationRunning || voiceRecorder == null || !voiceRecorder.IsRecording) return;

            voiceOperationRunning = true;
            VoiceRecorder recorder = voiceRecorder;
            voiceRecorder = null;
            recordingAuto = false;
            SetMode(Mode.Busy);
            show("Sending voice note...");
            try
            {
                byte[] wav = await recorder.StopAsync(CancellationToken.None);
                if (wav == null)
                {
                    SetMode(Mode.Viewing);
                    ShowConversation();
                    return;
                }
                if (!recorder.HasSpeech)
                {
                    show(auto
                        ? "No speech detected; continuous mode will wait for the next reply."
                        : "No speech detected; nothing sent.");
                    SetMode(Mode.Viewing);
                    ShowConversation();
                    return;
                }

                int durationSeconds = GetWavDurationSeconds(wav);
                byte[] audio = await Task.Run(() => TelegramVoiceEncoder.Encode(wav));
                await SendVoiceNoteAsync(audio, durationSeconds);
            }
            catch (Exception ex)
            {
                ReportError("Could not send voice message", ex);
                SetMode(Mode.Viewing);
                ShowConversation();
            }
            finally
            {
                recorder.Dispose();
                voiceOperationRunning = false;
            }
        }

        private void DiscardVoiceRecording()
        {
            if (voiceRecorder == null) return;
            VoiceRecorder recorder = voiceRecorder;
            voiceRecorder = null;
            recordingAuto = false;
            recorder.Dispose();
            SetMode(Mode.Viewing);
            show("Voice recording discarded.");
            ShowConversation();
        }

        private void ToggleContinuousVoiceMode()
        {
            continuousVoiceMode = !continuousVoiceMode;
            ContinuousVoiceSettings.Save(continuousVoiceMode);
            ShowConversation();
        }

        private async Task UpdateRoomMapAsync()
        {
            if (_roomMapUpdating)
            {
                show("Room map is already updating.");
                return;
            }
            _roomMapUpdating = true;
            _roomMapCancellation = new CancellationTokenSource();
            var roomMapToken = _roomMapCancellation.Token;
            SetMode(Mode.Busy);
            show("Updating room map. Look around, then keep still. Escape cancels.");
            bool packageSent = false;
            try
            {
                var result = await _roomMapCapture.CaptureAsync(roomMapToken, coverage =>
                    show($"Room map: {coverage.Percent:0}% covered ({coverage.CoveredCorners}/8 corners) — keep still."));
                roomMapToken.ThrowIfCancellationRequested();
                var roomMapPackage = HologramPackageReader.Read(result.PackageBytes);
                _roomMapStore.TrySetPackage(roomMapPackage);
                var completeness = roomMapPackage.IsComplete ? "complete" : "partial";
                var bounds = result.BoundsMeters;
                show($"Room map ready ({completeness}, {roomMapPackage.CoveragePercent:0}% covered): {result.TriangleCount} triangles, " +
                    $"{result.SurfaceCount} surfaces, {bounds.X:0.#}x{bounds.Y:0.#}x{bounds.Z:0.#} m, " +
                    $"scale {result.Scale:0.00}. Sending to Telegram...");
                await SendRoomMapPackageAsync(result.PackageBytes, result.AssetId, roomMapToken);
                packageSent = true;
                await SendRoomMapNoticeAsync(
                    $"Room map sent: {result.AssetId} — {result.TriangleCount} triangles, " +
                    $"{result.SurfaceCount} surfaces, " +
                    $"{bounds.X:0.#}x{bounds.Y:0.#}x{bounds.Z:0.#} m, scale {result.Scale:0.00}, " +
                    $"{roomMapPackage.CoveragePercent:0}% covered. ZIP is in this chat.",
                    roomMapToken);
                show("Room map sent.");
                ShowConversation();
            }
            catch (OperationCanceledException)
            {
                show(packageSent
                    ? "Room map sent, but the confirmation notice was canceled."
                    : "Room map update canceled.");
            }
            catch (Exception ex)
            {
                ReportError("Room map failed", ex);
            }
            finally
            {
                if (_roomMapCancellation != null)
                {
                    _roomMapCancellation.Dispose();
                    _roomMapCancellation = null;
                }
                _roomMapUpdating = false;
                if (!disposed) SetMode(Mode.Viewing);
            }
        }

        private void ShowCoverageHologram()
        {
            var roomMap = _roomMapStore?.Package;
            if (roomMap == null)
            {
                show("No room map yet. Capture one first, then show coverage.");
                return;
            }
            if (showCoverage == null || !showCoverage())
            {
                show("The coverage hologram is unavailable.");
                return;
            }
            show($"Coverage hologram: {roomMap.CoveragePercent:0}% covered ({roomMap.CoveredCorners}/8 corners).");
        }

        private async Task SendRoomMapPackageAsync(byte[] package, string assetId, CancellationToken token)
        {
            var file = await ApplicationData.Current.TemporaryFolder.CreateFileAsync(
                "roommap-" + assetId + ".zip",
                CreationCollisionOption.FailIfExists);
            bool requestStarted = false;
            try
            {
                token.ThrowIfCancellationRequested();
                await FileIO.WriteBytesAsync(file, package);
                token.ThrowIfCancellationRequested();
                if (disposed)
                {
                    await file.DeleteAsync();
                    return;
                }

                var local = new TdApi.InputFileLocal(file.Path);
                var content = new TdApi.InputMessageDocument
                {
                    Document = new TdApi.InputDocument
                    {
                        Document = local,
                        DisableContentTypeDetection = false
                    }
                };

                show("Sending room map to Telegram...");
                sendingMedia = true;
                token.ThrowIfCancellationRequested();
                requestStarted = true;
                var message = (TdApi.Message)await client.SendAsync(new TdApi.SendMessage
                {
                    ChatId = chatId,
                    InputMessageContent = content
                });
                if (disposed) return;
                if (message.SendingState == null) await file.DeleteAsync();
                else uploads[Tuple.Create(message.ChatId, message.Id)] = file;
                AddMessage(message, false);
                ShowConversation();
            }
            catch (OperationCanceledException)
            {
                if (!requestStarted) await file.DeleteAsync();
                throw;
            }
            catch (Exception ex)
            {
                if (!requestStarted || ex is TdLibException)
                    await file.DeleteAsync();
                throw;
            }
            finally
            {
                sendingMedia = false;
            }
        }

        private async Task SendRoomMapNoticeAsync(string text, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var message = (TdApi.Message)await client.SendAsync(new TdApi.SendMessage
                {
                    ChatId = chatId,
                    InputMessageContent = new TdApi.InputMessageText
                    {
                        Text = new TdApi.FormattedText { Text = text, Entities = new TdApi.TextEntity[0] }
                    }
                });
                if (disposed) return;
                AddMessage(message, false);
                ShowConversation();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                show("Room map notice failed: " + ex.Message);
            }
        }

        private async Task SendVoiceNoteAsync(byte[] audio, int durationSeconds)
        {
            var file = await ApplicationData.Current.TemporaryFolder.CreateFileAsync(
                "telegram-" + Guid.NewGuid().ToString("N") + ".ogg",
                CreationCollisionOption.FailIfExists);
            bool requestStarted = false;
            try
            {
                await FileIO.WriteBytesAsync(file, audio);
                if (disposed) { await file.DeleteAsync(); return; }
                var local = new TdApi.InputFileLocal(file.Path);
                var voiceNote = new TdApi.InputVoiceNote(local, durationSeconds, new byte[0]);
                var content = new TdApi.InputMessageVoiceNote { VoiceNote = voiceNote };
                show("Sending to Telegram...");
                sendingMedia = true;
                requestStarted = true;
                var message = (TdApi.Message)await client.SendAsync(new TdApi.SendMessage
                {
                    ChatId = chatId,
                    InputMessageContent = content
                });
                if (disposed) return;
                if (message.SendingState == null) await file.DeleteAsync();
                else uploads[Tuple.Create(message.ChatId, message.Id)] = file;
                SetMode(Mode.Viewing);
                AddMessage(message, false);
                ShowConversation();
            }
            catch (Exception ex)
            {
                if (!requestStarted || ex is TdLibException)
                    await file.DeleteAsync();
                throw;
            }
            finally { sendingMedia = false; }
        }

        private static int GetWavDurationSeconds(byte[] wav)
        {
            if (wav == null || wav.Length < 44) return 1;
            int position = 12;
            while (position + 8 <= wav.Length)
            {
                string id = Encoding.ASCII.GetString(wav, position, 4);
                uint size = BitConverter.ToUInt32(wav, position + 4);
                int dataStart = position + 8;
                if (id == "data")
                {
                    long bytes = Math.Min((long)size, wav.Length - dataStart);
                    return Math.Max(1, (int)Math.Round((bytes / 2.0) / 48000.0));
                }
                position = dataStart + (int)size + (int)(size & 1);
            }
            return 1;
        }

        private bool IsHermesMessage(TdApi.Message message)
        {
            if (message == null || message.IsOutgoing) return false;
            var sender = message.SenderId as TdApi.MessageSenderUser;
            return selectedBotUserId > 0 && sender != null && sender.UserId == selectedBotUserId;
        }

        private async void RecoverUpdates()
        {
            processingAuthorization = true;
            SetMode(Mode.Authorizing);
            show("Telegram updates were lost; refreshing the session and chat list.");
            try
            {
                var state = (TdApi.AuthorizationState)await client.SendAsync(new TdApi.GetAuthorizationState());
                if (!disposed)
                {
                    processingAuthorization = false;
                    ApplyAuthorization(state);
                }
            }
            catch (Exception ex)
            {
                if (!disposed)
                {
                    updateFailed = true;
                    SetMode(Mode.Busy);
                    ReportError("Telegram could not refresh; restart the app", ex);
                }
                processingAuthorization = false;
            }
        }

        internal ConversationGestureAction AvailableGestureActions
        {
            get
            {
                if (disposed) return ConversationGestureAction.None;
                var actions = ConversationGestureAction.NextPage;
                if (CanOpenSettings()) actions |= ConversationGestureAction.Settings;
                if (mode == Mode.Viewing)
                {
                    actions |= ConversationGestureAction.Pair | ConversationGestureAction.Photo |
                        ConversationGestureAction.ContinuousVoice | ConversationGestureAction.RoomMap;
                    actions |= IsVoiceRecording()
                        ? ConversationGestureAction.Stop
                        : ConversationGestureAction.Voice;
                    if (lastPhoto != null) actions |= ConversationGestureAction.Image;
                }
                else if (IsVoiceRecording())
                    actions |= ConversationGestureAction.Stop | ConversationGestureAction.Cancel;
                else if (captureCancellation != null || _roomMapCancellation != null)
                    actions |= ConversationGestureAction.Cancel;
                if (_roomMapStore != null && _roomMapStore.HasPackage)
                    actions |= ConversationGestureAction.Coverage;
                return actions;
            }
        }

        internal void ActivateGesture(ConversationGestureAction action)
        {
            if ((AvailableGestureActions & action) == 0) return;
            if (action == ConversationGestureAction.Settings) KeyDown(ConversationKey.Settings);
            else if (action == ConversationGestureAction.Pair) KeyDown(ConversationKey.Pair);
            else if (action == ConversationGestureAction.Photo) KeyDown(ConversationKey.Photo);
            else if (action == ConversationGestureAction.Voice) KeyDown(ConversationKey.Voice);
            else if (action == ConversationGestureAction.Stop) KeyDown(ConversationKey.Stop);
            else if (action == ConversationGestureAction.ContinuousVoice) KeyDown(ConversationKey.ContinuousVoice);
            else if (action == ConversationGestureAction.RoomMap) KeyDown(ConversationKey.RoomMap);
            else if (action == ConversationGestureAction.Coverage) KeyDown(ConversationKey.Coverage);
            else if (action == ConversationGestureAction.Image) KeyDown(ConversationKey.ToggleImage);
            else if (action == ConversationGestureAction.Cancel) KeyDown(ConversationKey.Escape);
        }

        private bool IsEditing()
        {
            return mode == Mode.ApiId || mode == Mode.ApiHash || mode == Mode.PhoneNumber ||
                mode == Mode.Code || mode == Mode.Password ||
                mode == Mode.Chats || mode == Mode.Compose || mode == Mode.Settings;
        }

        private bool CanOpenSettings()
        {
            return !disposed && !processingAuthorization &&
                mode != Mode.Busy && mode != Mode.Settings &&
                mode != Mode.SettingsChangeConfirm && mode != Mode.LogoutConfirm;
        }

        private void OpenSettings()
        {
            settingsOriginMode = mode;
            settingsOriginInput = input.ToString();
            input.Clear();
            SetMode(Mode.Settings);
            ShowSettings();
        }

        private void RestoreSettingsOrigin()
        {
            mode = settingsOriginMode;
            input.Clear();
            if (!string.IsNullOrEmpty(settingsOriginInput)) input.Append(settingsOriginInput);
            settingsOriginInput = null;
            NotifyEditingState();
            ShowCurrentMode();
        }

        private void ShowCurrentMode()
        {
            switch (mode)
            {
                case Mode.Viewing: ShowConversation(); break;
                case Mode.Settings: ShowSettings(); break;
                case Mode.SettingsChangeConfirm:
                    show("Changing the API ID/hash closes the current Telegram client. Your local session data is kept.\nSelect Confirm to continue or Back to hologram to cancel (Enter/Escape on a physical keyboard).");
                    break;
                case Mode.LogoutConfirm: ShowLogoutConfirmation(); break;
                case Mode.Authorizing: show("Connecting to Telegram..."); break;
                case Mode.Busy: show("Telegram is working..."); break;
                case Mode.QrLogin: show("Waiting for a scan with Telegram..."); break;
                default: ShowInput(); break;
            }
        }

        private void ShowSettings()
        {
            show("Telegram settings\nChoose Change Telegram API ID and hash or Log out in the settings window.\nBack to hologram cancels. Physical keyboard: 1 or 2, then Enter; Escape cancels.");
        }

        private void ShowLogoutConfirmation()
        {
            show("Log out of Telegram and remove the saved API ID/hash and local TDLib session?\nSelect Confirm to log out or Back to hologram to cancel (Enter/Escape on a physical keyboard).");
        }

        private void ConfirmLogout()
        {
            StartOperation(LogoutAsync, confirmationReturnMode);
        }

        private async Task ChangeCredentialsAsync()
        {
            show("Closing the Telegram client...");
            await CloseClientAsync();
            ResetTelegramSessionState();
            apiId = 0;
            input.Clear();
            SetMode(Mode.ApiId);
            ShowInput();
        }

        private async Task CloseClientAsync()
        {
            var closingClient = client;
            if (closingClient == null) return;

            processingAuthorization = true;
            try
            {
                await closingClient.CloseAsync();
                if (ReferenceEquals(client, closingClient))
                {
                    client = null;
                    authorization = null;
                    telegramReady = false;
                }
            }
            finally
            {
                processingAuthorization = false;
            }
        }

        private void StartAuthorization(TelegramApiCredentials credentials)
        {
            TdLibClient newClient = null;
            try
            {
                newClient = new TdLibClient();
                var newAuthorization = new TelegramAuthorization(
                    newClient, databaseKeyStore, credentials.ApiId, credentials.ApiHash);
                client = newClient;
                authorization = newAuthorization;
                telegramReady = false;
                SetMode(Mode.Authorizing);
                show("Connecting to Telegram...");
            }
            catch (Exception ex)
            {
                if (newClient != null) newClient.Dispose();
                SetMode(Mode.ApiId);
                ReportError("Telegram could not start", ex);
            }
        }

        private async Task LogoutAsync()
        {
            loggingOut = true;
            try
            {
                var activeClient = client;
                if (activeClient != null)
                {
                    show("Signing out of Telegram...");
                    if (telegramReady)
                        await activeClient.SendAsync(new TdApi.LogOut());
                    await CloseClientAsync();
                }
                await CompleteLogoutAsync();
            }
            catch
            {
                loggingOut = false;
                throw;
            }
        }

        private async Task CompleteLogoutAsync()
        {
            loggingOut = false;
            var closedClient = client;
            client = null;
            authorization = null;
            telegramReady = false;
            ResetTelegramSessionState();

            var errors = new List<Exception>();
            if (closedClient != null)
            {
                try { closedClient.Dispose(); }
                catch (Exception ex) { errors.Add(ex); }
            }
            foreach (var upload in uploads.ToList())
            {
                try
                {
                    await upload.Value.DeleteAsync();
                    uploads.Remove(upload.Key);
                }
                catch (Exception ex) { errors.Add(ex); }
            }
            try { credentialsStore.Clear(); }
            catch (Exception ex) { errors.Add(ex); }
            try { await databaseKeyStore.ClearAsync(); }
            catch (Exception ex) { errors.Add(ex); }

            if (errors.Count != 0)
            {
                SetMode(Mode.LogoutConfirm);
                ReportError("Telegram signed out, but saved credentials or local session data could not be fully removed",
                    errors.Count == 1 ? errors[0] : new AggregateException(errors));
                return;
            }

            apiId = 0;
            input.Clear();
            SetMode(Mode.ApiId);
            show("Signed out. Saved Telegram app credentials and local session data were removed.\n" +
                "Enter a new Telegram application API ID to continue.");
        }

        private void ResetTelegramSessionState()
        {
            chats.Clear();
            messages.Clear();
            ClearHologramDownloadState();
            photoThumbnails.Clear();
            failedPhotoThumbnails.Clear();
            sendTracker.Clear();
            chatId = 0;
            chatTitle = null;
            lastPhoto = null;
            lastPhotoMessageId = 0;
            showingImage = false;
            selectedBotUserId = 0;
            if (voiceRecorder != null)
            {
                voiceRecorder.Dispose();
                voiceRecorder = null;
            }
            recordingAuto = false;
            startingVoiceRecording = false;
            voiceOperationRunning = false;
            awaitingHermesPlayback = false;
            voicePlaybackActive = false;
            lastHermesMessageUtc = DateTime.MinValue;
        }

        private void AcceptInput()
        {
            if (mode == Mode.ApiId)
            {
                int parsed;
                if (!int.TryParse(input.ToString(), out parsed) || parsed <= 0)
                {
                    show("Enter your positive Telegram API ID.");
                    return;
                }
                apiId = parsed;
                input.Clear();
                SetMode(Mode.ApiHash);
                ShowInput();
            }
            else if (mode == Mode.ApiHash)
            {
                string hash = input.ToString().Trim();
                input.Clear();
                TelegramApiCredentials credentials;
                try
                {
                    credentials = TelegramApiCredentials.Create(
                        apiId.ToString(System.Globalization.CultureInfo.InvariantCulture), hash);
                }
                catch (ArgumentException ex)
                {
                    SetMode(Mode.ApiHash);
                    show(ex.Message + "\nEnter your Telegram API hash:");
                    return;
                }

                try
                {
                    credentialsStore.Save(credentials);
                }
                catch (Exception ex)
                {
                    SetMode(Mode.ApiId);
                    apiId = 0;
                    ReportError("Telegram app credentials could not be saved", ex);
                    return;
                }
                StartAuthorization(credentials);
            }
            else if (mode == Mode.PhoneNumber)
            {
                var typed = input.ToString().Trim();
                input.Clear();
                if (typed.Equals("q", StringComparison.OrdinalIgnoreCase))
                {
                    StartOperation(async () =>
                    {
                        processingAuthorization = true;
                        try
                        {
                            await authorization.RequestQrCodeAsync();
                            AppLogger.Info("TelegramUI", "QR login requested");
                            if (!disposed) { SetMode(Mode.Authorizing); show("Requesting Telegram QR code..."); }
                        }
                        finally { processingAuthorization = false; }
                    }, Mode.PhoneNumber);
                    return;
                }
                var phone = TelegramPhoneInput.Normalize(typed);
                if (phone == null)
                {
                    show("Enter a valid phone number in international format (e.g. +1 5551234567), or type q to show a QR code if your screen is mirrored on a computer.");
                    return;
                }
                StartOperation(async () =>
                {
                    processingAuthorization = true;
                    try
                    {
                        await authorization.SubmitPhoneNumberAsync(phone);
                        if (!disposed) { SetMode(Mode.Authorizing); show("Code sent to Telegram. Enter the login code:"); }
                    }
                    finally { processingAuthorization = false; }
                }, Mode.PhoneNumber);
            }
            else if (mode == Mode.Code)
            {
                string code = input.ToString().Trim();
                input.Clear();
                if (string.IsNullOrEmpty(code)) { ShowInput(); return; }
                StartOperation(async () =>
                {
                    processingAuthorization = true;
                    try
                    {
                        await authorization.CheckAuthenticationCodeAsync(code);
                        if (!disposed) { SetMode(Mode.Authorizing); show("Checking Telegram login code..."); }
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine("Login code rejected: " + ex);
                        if (!disposed) { SetMode(Mode.Code); show("That code wasn't accepted. Enter the login code sent to your Telegram app."); }
                    }
                    finally { processingAuthorization = false; }
                }, Mode.Code);
            }
            else if (mode == Mode.Settings)
            {
                string selection = input.ToString().Trim();
                input.Clear();
                if (selection == "1")
                {
                    SetMode(Mode.SettingsChangeConfirm);
                    show("Changing the API ID/hash closes the current Telegram client. Your local session data is kept.\nSelect Confirm to continue or Back to hologram to cancel (Enter/Escape on a physical keyboard).");
                }
                else if (selection == "2")
                {
                    confirmationReturnMode = Mode.Settings;
                    SetMode(Mode.LogoutConfirm);
                    ShowLogoutConfirmation();
                }
                else
                    ShowSettings();
            }
            else if (mode == Mode.SettingsChangeConfirm)
                StartOperation(ChangeCredentialsAsync, Mode.SettingsChangeConfirm);
            else if (mode == Mode.LogoutConfirm)
                ConfirmLogout();
            else if (mode == Mode.Password)
            {
                string password = input.ToString();
                input.Clear();
                if (string.IsNullOrEmpty(password)) { ShowInput(); return; }
                StartOperation(async () =>
                {
                    processingAuthorization = true;
                    try
                    {
                        await authorization.SubmitPasswordAsync(password);
                        if (!disposed) { SetMode(Mode.Authorizing); show("Checking Telegram password..."); }
                    }
                    finally { processingAuthorization = false; }
                }, Mode.Password);
            }
            else if (mode == Mode.Chats)
            {
                string selection = input.ToString().Trim();
                input.Clear();
                int index;
                if (int.TryParse(selection, out index) && index >= 1 && index <= chats.Count)
                    StartOperation(() => OpenChatAsync(chats[index - 1]), Mode.Chats);
                else if (selection.StartsWith("@", StringComparison.Ordinal) && selection.Length > 1)
                    StartOperation(async () =>
                    {
                        var chat = (TdApi.Chat)await client.SendAsync(new TdApi.SearchPublicChat(selection.Substring(1)));
                        await OpenChatAsync(chat);
                    }, Mode.Chats);
                else
                    ShowInput();
            }
            else if (mode == Mode.Viewing)
            {
                input.Clear();
                SetMode(Mode.Compose);
                ShowInput();
            }
            else if (mode == Mode.Compose)
            {
                var text = input.ToString();
                if (string.IsNullOrWhiteSpace(text)) { ShowInput(); return; }
                input.Clear();
                StartOperation(async () =>
                {
                    var sent = (TdApi.Message)await client.SendAsync(new TdApi.SendMessage
                    {
                        ChatId = chatId,
                        InputMessageContent = new TdApi.InputMessageText
                        {
                            Text = new TdApi.FormattedText { Text = text, Entities = new TdApi.TextEntity[0] }
                        }
                    });
                    if (disposed) return;
                    SetMode(Mode.Viewing);
                    AddMessage(sent, false);
                    ShowConversation();
                }, Mode.Viewing);
            }
        }

        private async void ApplyAuthorization(TdApi.AuthorizationState state)
        {
            processingAuthorization = true;
            try
            {
                var result = await authorization.ApplyAsync(state);
                if (disposed) return;
                if (result.Stage == TelegramAuthorizationStage.WaitingForPhoneNumber)
                {
                    input.Clear();
                    SetMode(Mode.PhoneNumber);
                    ShowInput();
                }
                else if (result.Stage == TelegramAuthorizationStage.WaitingForCode)
                {
                    input.Clear();
                    SetMode(Mode.Code);
                    ShowInput();
                }
                else if (result.Stage == TelegramAuthorizationStage.WaitingForPassword)
                {
                    input.Clear();
                    SetMode(Mode.Password);
                    ShowInput();
                }
                else if (result.Stage == TelegramAuthorizationStage.WaitingForQrConfirmation)
                {
                    input.Clear();
                    if (mode != Mode.QrLogin)
                    {
                        SetMode(Mode.QrLogin);
                        ShowCurrentMode();
                    }
                    await ShowTelegramQrAsync(result.QrLink);
                }
                else if (result.Stage == TelegramAuthorizationStage.Ready)
                {
                    telegramReady = true;
                    await RefreshChatsAsync();
                }
                else if (result.Stage == TelegramAuthorizationStage.Unsupported)
                    show("Telegram requires an unsupported authentication step. Check your account in Telegram.");
                else if (result.Stage == TelegramAuthorizationStage.Closed)
                {
                    telegramReady = false;
                    if (!loggingOut)
                        show("Telegram session closed. Restart the app to connect again.");
                }
            }
            catch (Exception ex)
            {
                if (!disposed) ReportError("Telegram authorization failed; restart the app", ex);
            }
            finally { processingAuthorization = false; }
        }

        private async Task RefreshChatsAsync()
        {
            SetMode(Mode.Busy);
            show("Loading Telegram chats...");
            WriteChatLoadDiagnostic("RefreshChats started");
            try
            {
                WriteChatLoadDiagnostic("LoadChats request");
                try
                {
                    await client.SendAsync(new TdApi.LoadChats(new TdApi.ChatListMain(), 30));
                    WriteChatLoadDiagnostic("LoadChats completed");
                }
                catch (TdLibException ex) when (ex.Code == 404)
                {
                    WriteChatLoadDiagnostic("LoadChats returned 404; continuing");
                }
                WriteChatLoadDiagnostic("GetChats request");
                var result = (TdApi.Chats)await client.SendAsync(new TdApi.GetChats(new TdApi.ChatListMain(), 30));
                WriteChatLoadDiagnostic("GetChats completed; chat count " + result.ChatIds.Count);
                // Load per chat but never let one bad chat (deleted chat,
                // transient TDLib error) fail the whole login-time refresh.
                var loadResult = await TelegramChatsLoader.LoadAsync(
                    result.ChatIds,
                    id => LoadChatAsync(id),
                    () => disposed);
                if (disposed) return;
                if (loadResult.FailedIds.Count == result.ChatIds.Count && result.ChatIds.Count > 0)
                {
                    WriteChatLoadDiagnostic("All " + result.ChatIds.Count + " chats failed to load");
                    throw new InvalidOperationException("All chats failed to load.");
                }
                if (loadResult.FailedIds.Count > 0)
                    WriteChatLoadDiagnostic("Skipped " + loadResult.FailedIds.Count +
                        " chat(s) that could not be loaded");
                var loaded = loadResult.Loaded;
                if (disposed) return;
                WriteChatLoadDiagnostic("Applying loaded chats");
                chats.Clear();
                chats.AddRange(loaded);
                chatId = 0;
                selectedBotUserId = 0;
                client.SelectChat(0);
                messages.Clear();
                ClearHologramDownloadState();
                photoThumbnails.Clear();
                failedPhotoThumbnails.Clear();
                sendTracker.Clear();
                lastPhoto = null;
                lastPhotoMessageId = 0;
                SetMode(Mode.Chats);
                ShowInput();
                WriteChatLoadDiagnostic("RefreshChats completed");
            }
            catch (Exception ex)
            {
                WriteChatLoadDiagnostic("RefreshChats failed: " + ex.GetType().Name +
                    ", HRESULT 0x" + ex.HResult.ToString("X8"));
                throw;
            }
        }

        private async Task<TdApi.Chat> LoadChatAsync(long chatId)
        {
            return (TdApi.Chat)await client.SendAsync(new TdApi.GetChat(chatId));
        }

        private void WriteChatLoadDiagnostic(string stage)
        {
            try
            {
                var path = Path.Combine(ApplicationData.Current.LocalFolder.Path, "telegram-chat-load.log");
                lock (chatLoadDiagnosticLock)
                    File.AppendAllText(path, DateTime.UtcNow.ToString("O") + " " + stage + Environment.NewLine);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Chat-load diagnostic could not be written: " + ex);
            }
        }

        private async Task OpenChatAsync(TdApi.Chat chat)
        {
            chatId = chat.Id;
            selectedBotUserId = 0;
            chatTitle = chat.Title;
            client.SelectChat(chatId);
            messages.Clear();
            ClearHologramDownloadState();
            photoThumbnails.Clear();
            failedPhotoThumbnails.Clear();
            sendTracker.Clear();
            lastPhoto = null;
            lastPhotoMessageId = 0;
            TdApi.Messages history;
            loadingChat = true;
            try
            {
                var privateChat = chat.Type as TdApi.ChatTypePrivate;
                if (privateChat != null)
                {
                    var user = (TdApi.User)await client.SendAsync(new TdApi.GetUser(privateChat.UserId));
                    if (user.Type is TdApi.UserTypeBot) selectedBotUserId = user.Id;
                }
                history = (TdApi.Messages)await client.SendAsync(new TdApi.GetChatHistory(chatId, 0, 0, 30, false));
            }
            catch
            {
                chatId = 0;
                selectedBotUserId = 0;
                client.SelectChat(0);
                throw;
            }
            finally { loadingChat = false; }
            if (disposed) return;
            foreach (var message in history.MessagesValue)
                if (message != null) AddMessage(message, false);
            // History is not a turn: wait for a new Hermes reply before arming
            // continuous recording, otherwise opening an old chat would start
            // recording immediately.
            awaitingHermesPlayback = false;
            lastHermesMessageUtc = DateTime.MinValue;
            voicePlaybackActive = false;
            SetMode(Mode.Viewing);
            ShowConversation();
            var latestModel = OrderedMessages().Where(item => !item.IsOutgoing && IsHologramDocument(item))
                .Where(IsTrustedHologramMessage)
                .LastOrDefault();
            if (latestModel != null) QueueHologramDownload(latestModel);
        }

        private void AddMessage(TdApi.Message message, bool speakIncoming)
        {
            if (message == null || message.ChatId != chatId) return;
            if (message.SendingState != null && sendTracker.IsResolved(message.Id)) return;
            bool isNew = !messages.ContainsKey(message.Id);
            messages[message.Id] = message;
            while (messages.Count > 50) messages.Remove(OrderedMessages().First().Id);
            if (mode == Mode.Viewing) ShowConversation();
            var text = message.Content as TdApi.MessageText;
            var photo = message.Content as TdApi.MessagePhoto;
            if (photo != null && message.Id >= lastPhotoMessageId)
            {
                lastPhoto = photo;
                lastPhotoMessageId = message.Id;
            }
            if (isNew && speakIncoming && !message.IsOutgoing && text != null &&
                text.Text != null && !string.IsNullOrWhiteSpace(text.Text.Text))
                SpeakMessage(text.Text.Text);
            if (isNew && !message.IsOutgoing && IsHermesMessage(message))
            {
                lastHermesMessageUtc = DateTime.UtcNow;
                awaitingHermesPlayback = true;
            }
            else if (message.IsOutgoing)
                awaitingHermesPlayback = false;
            if (isNew && speakIncoming && !message.IsOutgoing && IsHologramDocument(message))
                QueueHologramDownload(message);
            var voice = message.Content as TdApi.MessageVoiceNote;
            if (isNew && !message.IsOutgoing && voice != null)
            {
                _ = PlayVoiceMessageAsync(voice);
                var caption = voice.Caption?.Text;
                if (!string.IsNullOrWhiteSpace(caption))
                    SpeakMessage(caption); // TTS fallback: reply is heard even if Ogg/Opus audio can't play
            }
        }

        private async void SpeakMessage(string text)
        {
            try { await speak(text); }
            catch (Exception ex) { if (!disposed) ReportError("Speech unavailable", ex); }
        }

        private void ShowConversation()
        {
            showingImage = false;
            var visible = OrderedMessages()
                .Skip(Math.Max(0, messages.Count - ConversationGestureLayout.MaxVisibleChatMessages))
                .ToArray();
            var previews = new List<TelegramMessagePreview>(visible.Length);
            foreach (var message in visible)
            {
                var content = message.Content as TdApi.MessageText;
                var photo = message.Content as TdApi.MessagePhoto;
                var document = message.Content as TdApi.MessageDocument;
                var voice = message.Content as TdApi.MessageVoiceNote;
                var text = content != null && content.Text != null ? content.Text.Text :
                    photo != null && photo.Caption != null && !string.IsNullOrEmpty(photo.Caption.Text)
                        ? "[photo] " + photo.Caption.Text :
                    photo != null ? "[photo]" :
                    voice != null ? "[voice]" :
                    IsHologramDocument(message) ? ModelMessageText(message, document) : "[media]";
                if (message.SendingState != null) text += " (sending)";
                var key = Tuple.Create(message.ChatId, message.Id);
                TelegramPhotoThumbnail thumbnail = null;
                bool hasThumbnail = photo != null && photoThumbnails.TryGetValue(key, out thumbnail);
                previews.Add(new TelegramMessagePreview
                {
                    Text = (message.IsOutgoing ? "You: " : "Telegram: ") + text,
                    IsPhoto = photo != null,
                    ThumbnailPixels = hasThumbnail ? thumbnail.Pixels : null,
                    ThumbnailWidth = hasThumbnail ? thumbnail.Width : 0,
                    ThumbnailHeight = hasThumbnail ? thumbnail.Height : 0,
                    ThumbnailFailed = photo != null && failedPhotoThumbnails.Contains(key)
                });
            }
            var instructions = "Enter: message  F3: photo  F4: voice  F5: chats  F7: remove last hologram";
            instructions += "  F1: sign out";
            if (lastPhoto != null) instructions += "  F2: latest image";
            instructions += continuousVoiceMode
                ? "  Enable continuous voice mode [x]"
                : "  Enable continuous voice mode [ ]";
            if (IsVoiceRecording())
                instructions = "Recording... Stop sends the voice note, Escape discards it.";
            showConversation(chatTitle ?? "Telegram", instructions, previews);
            LoadVisiblePhotoThumbnail();
        }

        private void LoadVisiblePhotoThumbnail()
        {
            if (disposed || loadingPhotoThumbnail || mode != Mode.Viewing || chatId == 0) return;
            var visible = OrderedMessages()
                .Skip(Math.Max(0, messages.Count - ConversationGestureLayout.MaxVisibleChatMessages));
            var message = visible.FirstOrDefault(item =>
            {
                var key = Tuple.Create(item.ChatId, item.Id);
                return item.Content is TdApi.MessagePhoto &&
                    !photoThumbnails.ContainsKey(key) && !failedPhotoThumbnails.Contains(key);
            });
            if (message == null) return;
            loadingPhotoThumbnail = true;
            LoadPhotoThumbnailAsync(message, chatId);
        }

        private static bool IsHologramDocument(TdApi.Message message)
        {
            var content = message == null ? null : message.Content as TdApi.MessageDocument;
            var document = content == null ? null : content.Document;
            if (document == null || document.DocumentValue == null ||
                string.IsNullOrWhiteSpace(document.FileName) ||
                !document.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                return false;
            var mimeType = document.MimeType ?? string.Empty;
            return mimeType.Length == 0 || mimeType == "application/zip" ||
                mimeType == "application/x-zip-compressed" || mimeType == "application/octet-stream";
        }

        private bool IsTrustedHologramMessage(TdApi.Message message)
        {
            var sender = message == null ? null : message.SenderId as TdApi.MessageSenderUser;
            return sender != null && HologramSenderPolicy.IsTrustedMessage(
                selectedBotUserId, sender.UserId, message.IsOutgoing);
        }

        private string ModelMessageText(TdApi.Message message, TdApi.MessageDocument content)
        {
            var document = content == null ? null : content.Document;
            if (!IsTrustedHologramMessage(message))
                return "[3D model ignored: sender is not the selected private bot]";
            var key = Tuple.Create(message.ChatId, message.Id);
            string modelName;
            if (importedHolograms.TryGetValue(key, out modelName))
                return "[3D model received: " + modelName + "]";
            string failure;
            if (failedHolograms.TryGetValue(key, out failure))
                return "[3D model failed: " + failure + "]";
            return "[3D model: " + (document == null ? "ZIP attachment" : document.FileName) + "]";
        }

        private void QueueHologramDownload(TdApi.Message message)
        {
            if (disposed || message == null || message.ChatId != chatId ||
                !IsHologramDocument(message) || !IsTrustedHologramMessage(message))
                return;
            var key = Tuple.Create(message.ChatId, message.Id);
            if (!attemptedHologramDownloads.Add(key)) return;
            pendingHologramDownloads.Enqueue(message);
            StartNextHologramDownload();
        }

        private void StartNextHologramDownload()
        {
            if (disposed || activeHologramDownloads != 0 || pendingHologramDownloads.Count == 0)
                return;
            var message = pendingHologramDownloads.Dequeue();
            if (message.ChatId != chatId)
            {
                StartNextHologramDownload();
                return;
            }
            activeHologramDownloads++;
            LoadHologramPackageAsync(message, chatId);
        }

        private async void LoadHologramPackageAsync(TdApi.Message message, long requestedChatId)
        {
            var key = Tuple.Create(requestedChatId, message.Id);
            try
            {
                var content = message.Content as TdApi.MessageDocument;
                var document = content == null ? null : content.Document;
                var file = document == null ? null : document.DocumentValue;
                if (file == null)
                    throw new InvalidDataException("The Telegram document has no downloadable file.");
                if (file.Size > HologramPackageReader.MaxPackageBytes ||
                    file.ExpectedSize > HologramPackageReader.MaxPackageBytes)
                    throw new InvalidDataException("The hologram ZIP exceeds the download limit.");

                var bytes = await DownloadFileBytesAsync(file.Id, HologramPackageReader.MaxPackageBytes);
                var package = HologramPackageReader.Read(bytes);
                if (!disposed && chatId == requestedChatId)
                {
                    showHologram(package);
                    importedHolograms[key] = package.Placement == "surface"
                        ? package.Name + " (surface placement unavailable; placed in front)"
                        : package.Name + " (placed in front)";
                    failedHolograms.Remove(key);
                    ShowConversation();
                }
            }
            catch (Exception ex)
            {
                if (!disposed && chatId == requestedChatId)
                {
                    var messageText = ex.Message ?? ex.GetType().Name;
                    failedHolograms[key] = messageText.Length > 90
                        ? messageText.Substring(0, 87) + "..." : messageText;
                    Debug.WriteLine("Telegram hologram attachment could not be loaded: " + ex.GetType().Name);
                    ShowConversation();
                }
            }
            finally
            {
                activeHologramDownloads--;
                StartNextHologramDownload();
            }
        }

        private void ClearHologramDownloadState()
        {
            attemptedHologramDownloads.Clear();
            importedHolograms.Clear();
            failedHolograms.Clear();
            pendingHologramDownloads.Clear();
        }

        private async void LoadPhotoThumbnailAsync(TdApi.Message message, long requestedChatId)
        {
            var key = Tuple.Create(requestedChatId, message.Id);
            try
            {
                var photo = message.Content as TdApi.MessagePhoto;
                var size = photo == null || photo.Photo == null || photo.Photo.Sizes == null ? null :
                    photo.Photo.Sizes.Where(item => item != null && item.Photo != null &&
                        item.Width > 0 && item.Height > 0 &&
                        item.Width <= 640 && item.Height <= 640 &&
                        item.Photo.Size <= MaxPhotoThumbnailBytes &&
                        item.Photo.ExpectedSize <= MaxPhotoThumbnailBytes)
                    .OrderByDescending(item => (long)item.Width * item.Height)
                    .FirstOrDefault();
                if (size == null)
                    throw new InvalidOperationException("The Telegram photo has no thumbnail within the display limits.");
                var encoded = await DownloadFileBytesAsync(size.Photo.Id, MaxPhotoThumbnailBytes);
                var thumbnail = await DecodePhotoThumbnailAsync(encoded);
                if (!disposed && chatId == requestedChatId && messages.ContainsKey(message.Id))
                    photoThumbnails[key] = thumbnail;
            }
            catch (Exception ex)
            {
                if (!disposed && chatId == requestedChatId)
                    failedPhotoThumbnails.Add(key);
                Debug.WriteLine("Telegram photo thumbnail could not be loaded: " + ex.GetType().Name);
            }
            finally
            {
                loadingPhotoThumbnail = false;
                if (!disposed && mode == Mode.Viewing) ShowConversation();
            }
        }

        private static async Task<TelegramPhotoThumbnail> DecodePhotoThumbnailAsync(byte[] encoded)
        {
            if (encoded == null || encoded.Length == 0 || encoded.Length > MaxPhotoThumbnailBytes)
                throw new InvalidOperationException("The Telegram photo thumbnail is outside the size limit.");
            using (var stream = new InMemoryRandomAccessStream())
            {
                using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
                {
                    writer.WriteBytes(encoded);
                    await writer.StoreAsync();
                }
                stream.Seek(0);
                var decoder = await BitmapDecoder.CreateAsync(stream);
                if (decoder.PixelWidth == 0 || decoder.PixelHeight == 0 ||
                    decoder.PixelWidth > 640 || decoder.PixelHeight > 640)
                    throw new InvalidOperationException("The Telegram photo thumbnail dimensions are invalid.");
                double scale = Math.Min(64.0 / decoder.PixelWidth, 64.0 / decoder.PixelHeight);
                int width = Math.Max(1, (int)(decoder.PixelWidth * scale));
                int height = Math.Max(1, (int)(decoder.PixelHeight * scale));
                var pixels = await decoder.GetPixelDataAsync(
                    BitmapPixelFormat.Bgra8,
                    BitmapAlphaMode.Premultiplied,
                    new BitmapTransform { ScaledWidth = (uint)width, ScaledHeight = (uint)height },
                    ExifOrientationMode.IgnoreExifOrientation,
                    ColorManagementMode.DoNotColorManage);
                return new TelegramPhotoThumbnail
                {
                    Width = width,
                    Height = height,
                    Pixels = pixels.DetachPixelData()
                };
            }
        }

        private IOrderedEnumerable<TdApi.Message> OrderedMessages()
        {
            return messages.Values.OrderBy(message => message.Date)
                .ThenBy(message => message.SendingState == null ? 0 : 1)
                .ThenBy(message => message.Id);
        }

        private void ShowInput()
        {
            switch (mode)
            {
                case Mode.ApiId:
                    show("Enter your Telegram application API ID from my.telegram.org:\n" + input);
                    break;
                case Mode.ApiHash:
                    show("Enter your Telegram API hash:\n" + new string('*', input.Length));
                    break;
                case Mode.PhoneNumber:
                    show("Enter your phone number in international format (e.g. +1 5551234567),\nor type q to show a QR code if your screen is mirrored on a computer:\n" + input);
                    break;
                case Mode.Code:
                    show("Enter the login code sent to your Telegram app:\n" + new string('*', input.Length));
                    break;
                case Mode.Password:
                    show("Enter your Telegram two-step verification password:\n" + new string('*', input.Length));
                    break;
                case Mode.Compose:
                    show("Message (Enter to send, Escape to cancel):\n" + input);
                    break;
                case Mode.Chats:
                    var text = new StringBuilder("Select a chat number or enter @bot_username:\n");
                    for (int i = 0; i < chats.Count; i++)
                        text.Append(i + 1).Append(". ").Append(chats[i].Title).Append('\n');
                    text.Append("\nSelection: ").Append(input);
                    show(text.ToString());
                    break;
            }
        }

        private async void StartOperation(Func<Task> operation, Mode failureMode)
        {
            SetMode(Mode.Busy);
            try { await operation(); }
            catch (Exception ex)
            {
                if (!disposed)
                {
                    SetMode(failureMode);
                    if (ex is OperationCanceledException) show("Capture cancelled.");
                    else ReportError("Telegram operation failed", ex);
                }
            }
        }

        private async Task CapturePhotoAndSendAsync()
        {
            show("Capturing photo. Escape cancels.");
            byte[] data;
            using (var cancellation = new CancellationTokenSource())
            {
                captureCancellation = cancellation;
                try
                {
                    data = await capture.CapturePhotoAsync(cancellation.Token);
                    cancellation.Token.ThrowIfCancellationRequested();
                }
                finally { captureCancellation = null; }
            }
            if (disposed) return;
            var file = await ApplicationData.Current.TemporaryFolder.CreateFileAsync(
                "telegram-" + Guid.NewGuid().ToString("N") + ".jpg",
                CreationCollisionOption.FailIfExists);
            bool requestStarted = false;
            try
            {
                await FileIO.WriteBytesAsync(file, data);
                if (disposed) { await file.DeleteAsync(); return; }
                var local = new TdApi.InputFileLocal(file.Path);
                TdApi.InputMessageContent content = new TdApi.InputMessagePhoto
                {
                    Photo = new TdApi.InputPhoto { Photo = local, AddedStickerFileIds = new int[0] }
                };
                show("Sending to Telegram...");
                sendingMedia = true;
                requestStarted = true;
                var message = (TdApi.Message)await client.SendAsync(new TdApi.SendMessage
                {
                    ChatId = chatId,
                    InputMessageContent = content
                });
                if (disposed) return;
                if (message.SendingState == null) await file.DeleteAsync();
                else uploads[Tuple.Create(message.ChatId, message.Id)] = file;
                SetMode(Mode.Viewing);
                AddMessage(message, false);
                ShowConversation();
            }
            catch (Exception ex)
            {
                if (!requestStarted || ex is TdLibException)
                    await file.DeleteAsync();
                throw;
            }
            finally { sendingMedia = false; }
        }

        private async void CleanupUpload(long messageChatId, long messageId)
        {
            StorageFile file;
            var key = Tuple.Create(messageChatId, messageId);
            if (!uploads.TryGetValue(key, out file)) return;
            uploads.Remove(key);
            try { await file.DeleteAsync(); }
            catch (Exception ex)
            {
                if (!disposed) ReportError("The temporary Telegram media file could not be deleted", ex);
            }
        }

        private async Task ShowTelegramQrAsync(string link)
        {
            if (string.IsNullOrWhiteSpace(link)) return;
            if (disposed) return;
            try
            {
                var bytes = await TelegramQrCode.EncodeAsync(link);
                if (disposed) return;
                await showImage(bytes, "Scan with Telegram: Settings > Devices > Link Desktop Device", CancellationToken.None);
            }
            catch (Exception ex)
            {
                if (!disposed) ReportError("Could not render the Telegram QR code. Press Escape to cancel QR login and use phone login, or restart the app.", ex);
            }
        }

        private async Task AbortQrAsync()
        {
            AppLogger.Info("TelegramUI", "QR login cancelled by user");
            abortingQr = true;
            try
            {
                await CloseClientAsync();
                var credentials = credentialsStore.Load();
                if (credentials != null)
                    StartAuthorization(credentials);
                else
                {
                    apiId = 0;
                    input.Clear();
                    SetMode(Mode.ApiId);
                    ShowInput();
                }
            }
            catch (Exception ex)
            {
                ReportError("Could not cancel the QR login", ex);
            }
            finally
            {
                abortingQr = false;
            }
        }

        private async Task DisplayPhotoAsync(TdApi.MessagePhoto photo)
        {
            if (photo.Photo == null || photo.Photo.Sizes == null)
                throw new InvalidOperationException("The Telegram photo has no available sizes.");
            var size = photo.Photo.Sizes.Where(s => s != null && s.Photo != null &&
                s.Width > 0 && s.Height > 0 && s.Width <= 2048 && s.Height <= 2048 &&
                s.Photo.Size <= TelegramService.MaxReplyImageBytes &&
                s.Photo.ExpectedSize <= TelegramService.MaxReplyImageBytes)
                .OrderByDescending(s => (long)s.Width * s.Height).FirstOrDefault();
            if (size == null) throw new InvalidOperationException("The Telegram photo exceeds the display limits.");
            var bytes = await DownloadFileBytesAsync(size.Photo.Id, TelegramService.MaxReplyImageBytes);
            if (disposed) return;
            await showImage(bytes, null, CancellationToken.None);
            if (!disposed) { SetMode(Mode.Viewing); showingImage = true; }
        }

        /// <summary>
        /// Plays an incoming Telegram voice note (Opus in OGG) through the media player.
        /// Failures are logged and surfaced in the transcript so playback problems
        /// never block text replies or speech synthesis.
        /// </summary>
        private async Task PlayVoiceMessageAsync(TdApi.MessageVoiceNote voice)
        {
            try
            {
                if (disposed || voice?.VoiceNote?.Voice == null) return;
                var bytes = await DownloadFileBytesAsync(voice.VoiceNote.Voice.Id, VoicePlaybackMaxBytes);
                if (disposed) return;
                var fileName = "hermes-voice-" + voice.VoiceNote.Voice.Id + ".ogg";
                var file = await ApplicationData.Current.TemporaryFolder.CreateFileAsync(
                    fileName, CreationCollisionOption.ReplaceExisting);
                using (var output = await file.OpenAsync(FileAccessMode.ReadWrite))
                {
                    using (var writer = new DataWriter(output.GetOutputStreamAt(0)))
                    {
                        writer.WriteBytes(bytes);
                        await writer.StoreAsync();
                        await writer.FlushAsync();
                    }
                }
                if (disposed) return;
                voicePlaybackActive = true;
                voicePlayer.Source = MediaSource.CreateFromUri(new Uri(file.Path));
                voicePlayer.Play();
            }
            catch (Exception ex)
            {
                voicePlaybackActive = false;
                if (disposed) return;
                AppLogger.Error("TelegramVoicePlayback", "Could not play voice message", ex);
                show("Voice message could not be played on this device.");
            }
        }

        private async Task<byte[]> DownloadFileBytesAsync(int fileId, int maxBytes)
        {
            var downloaded = (TdApi.File)await client.SendAsync(new TdApi.DownloadFile(
                fileId, 1, 0, maxBytes + 1, true));
            if (downloaded.Local == null || !downloaded.Local.IsDownloadingCompleted ||
                string.IsNullOrEmpty(downloaded.Local.Path))
                throw new InvalidOperationException("The Telegram file did not finish downloading within the size limit.");
            var file = await StorageFile.GetFileFromPathAsync(downloaded.Local.Path);
            byte[] bytes;
            using (var stream = await file.OpenReadAsync())
            {
                if (stream.Size == 0 || stream.Size > (ulong)maxBytes)
                    throw new InvalidOperationException("The Telegram file exceeds the size limit.");
                bytes = new byte[(int)stream.Size];
                using (var reader = new DataReader(stream.GetInputStreamAt(0)))
                {
                    if (await reader.LoadAsync((uint)bytes.Length) != bytes.Length)
                        throw new InvalidOperationException("The Telegram file could not be read.");
                    reader.ReadBytes(bytes);
                }
            }
            return bytes;
        }

        private void ReportError(string message, Exception ex)
        {
            AppLogger.Error("TelegramUI", message, ex);
            Debug.WriteLine(message + ": " + ex);
            var telegramError = ex as TdLibException;
            string detail;
            if (telegramError != null)
                detail = " (code " + telegramError.Code + ").";
            else
            {
                var cause = ex;
                while (cause.InnerException != null) cause = cause.InnerException;
                var description = cause.Message;
                if (string.IsNullOrWhiteSpace(description)) description = "No additional details.";
                description = description.Replace('\r', ' ').Replace('\n', ' ').Trim();
                if (description.Length > 180) description = description.Substring(0, 177) + "...";
                detail = " (" + cause.GetType().Name + ", HRESULT 0x" +
                    cause.HResult.ToString("X8") + "): " + description + ".";
            }
            show(message + detail + (ex is TimeoutException ? " The request may still have been processed." : ""));
        }

        public void Cancel()
        {
            stopSpeech();
            if (captureCancellation != null) captureCancellation.Cancel();
            if (_roomMapCancellation != null) _roomMapCancellation.Cancel();
        }

        public void Dispose()
        {
            Cancel();
            disposed = true;
            input.Clear();
            messages.Clear();
            chats.Clear();
            photoThumbnails.Clear();
            failedPhotoThumbnails.Clear();
            sendTracker.Clear();
            stopSpeech();
            voicePlayer.Dispose();
            if (voiceRecorder != null)
            {
                voiceRecorder.Dispose();
                voiceRecorder = null;
            }
            if (client != null) client.Dispose();
        }
    }

    internal sealed class TelegramMessagePreview
    {
        internal string Text { get; set; }
        internal bool IsPhoto { get; set; }
        internal byte[] ThumbnailPixels { get; set; }
        internal int ThumbnailWidth { get; set; }
        internal int ThumbnailHeight { get; set; }
        internal bool ThumbnailFailed { get; set; }
    }

    internal sealed class TelegramPhotoThumbnail
    {
        internal byte[] Pixels { get; set; }
        internal int Width { get; set; }
        internal int Height { get; set; }
    }
}
