using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Media.SpeechSynthesis;

namespace HololensHermes.Services
{
    /// <summary>
    /// Speaks changes in navigation state while preventing repeated frame-by-frame
    /// announcements. Visual holograms remain useful, but speech supplies an
    /// equivalent non-visual cue for route changes and safety pauses.
    /// </summary>
    public sealed class GuidanceFeedbackService : IDisposable
    {
        private readonly SpeechSynthesizer synthesizer = new SpeechSynthesizer();
        private readonly MediaPlayer player = new MediaPlayer();
        private readonly object speechSync = new object();
        private readonly SemaphoreSlim synthesisGate = new SemaphoreSlim(1, 1);
        private IAsyncOperation<SpeechSynthesisStream> pendingSynthesis;
        private SpeechSynthesisStream playingStream;
        private int speechGeneration;
        private bool disposed;
        private string lastPrompt = string.Empty;
        private DateTimeOffset lastAnnouncementUtc = DateTimeOffset.MinValue;

        public GuidanceFeedbackService()
        {
            player.MediaEnded += (s, e) => { lock (speechSync) playingStream = null; };
            player.MediaFailed += (s, e) => { lock (speechSync) playingStream = null; };
        }

        public bool IsSpeaking
        {
            get { lock (speechSync) return playingStream != null; }
        }

        public async Task AnnounceIfChangedAsync(string prompt, bool urgent)
        {
            if (string.IsNullOrWhiteSpace(prompt))
                return;

            var now = DateTimeOffset.UtcNow;
            var minimumInterval = urgent ? TimeSpan.FromSeconds(1) : TimeSpan.FromSeconds(4);
            if (string.Equals(lastPrompt, prompt, StringComparison.Ordinal) &&
                now - lastAnnouncementUtc < minimumInterval)
            {
                return;
            }

            lastPrompt = prompt;
            lastAnnouncementUtc = now;
            try
            {
                await SpeakAsync(prompt);
            }
            catch
            {
                // Guidance remains visually available if speech synthesis is unavailable.
            }
        }

        public async Task SpeakAsync(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                throw new ArgumentException("Speech text is required.", "text");
            int generation;
            lock (speechSync)
            {
                if (disposed) throw new ObjectDisposedException("GuidanceFeedbackService");
                StopSpeechCore();
                generation = speechGeneration;
            }
            await synthesisGate.WaitAsync();
            try
            {
                IAsyncOperation<SpeechSynthesisStream> operation;
                lock (speechSync)
                {
                    if (disposed || generation != speechGeneration) return;
                    pendingSynthesis = operation = synthesizer.SynthesizeTextToStreamAsync(text);
                }
                SpeechSynthesisStream stream;
                try
                {
                    stream = await operation;
                }
                catch (OperationCanceledException)
                {
                    lock (speechSync)
                    {
                        if (disposed || generation != speechGeneration) return;
                    }
                    throw;
                }
                finally
                {
                    lock (speechSync)
                    {
                        if (ReferenceEquals(pendingSynthesis, operation)) pendingSynthesis = null;
                    }
                }
                lock (speechSync)
                {
                    if (disposed || generation != speechGeneration)
                    {
                        stream.Dispose();
                        return;
                    }
                    playingStream = stream;
                    player.Source = MediaSource.CreateFromStream(stream, stream.ContentType);
                    player.Play();
                }
            }
            finally
            {
                synthesisGate.Release();
            }
        }

        public void StopSpeech()
        {
            lock (speechSync)
            {
                if (!disposed) StopSpeechCore();
            }
        }

        private void StopSpeechCore()
        {
            speechGeneration++;
            if (pendingSynthesis != null) pendingSynthesis.Cancel();
            if (playingStream != null)
            {
                player.Pause();
                player.Source = null;
                playingStream.Dispose();
                playingStream = null;
            }
        }

        public void Dispose()
        {
            lock (speechSync)
            {
                if (disposed) return;
                StopSpeechCore();
                disposed = true;
                player.Dispose();
                synthesizer.Dispose();
            }
        }
    }
}
