using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Capture;
using Windows.Media.MediaProperties;
using Windows.Storage.Streams;

namespace HololensHermes.Services
{
    /// <summary>
    /// Records microphone audio to an in-memory WAV stream and can be stopped early
    /// so short voice messages do not have to wait for the 30-second maximum.
    /// The recorded stream is also read in real time so the VAD can detect when
    /// the user has been silent long enough to stop and send automatically.
    /// </summary>
    internal sealed class VoiceRecorder : IDisposable
    {
        private const int SampleRate = 48000;
        private const int ReadBufferSize = 4096;

        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private readonly VoiceActivityDetector _detector;
        private MediaCapture _capture;
        private InMemoryRandomAccessStream _recordStream;
        private Stream _readStream;
        private CancellationTokenSource _readCts;
        private Task _readLoop;
        private bool _recording;
        private DateTimeOffset _startedUtc;

        public VoiceRecorder()
            : this(SampleRate)
        {
        }

        public VoiceRecorder(int sampleRate)
        {
            if (sampleRate <= 0) throw new ArgumentOutOfRangeException("sampleRate");
            _detector = new VoiceActivityDetector(sampleRate);
        }

        public VoiceActivityDetector Detector
        {
            get { return _detector; }
        }

        public bool IsRecording
        {
            get { lock (_gate) return _recording; }
        }

        public TimeSpan Elapsed
        {
            get
            {
                lock (_gate)
                    return _recording ? DateTimeOffset.UtcNow - _startedUtc : TimeSpan.Zero;
            }
        }

        public bool HasSpeech
        {
            get { lock (_gate) return _detector.HasSpeech; }
        }

        public TimeSpan TimeSinceSpeech
        {
            get { lock (_gate) return _detector.TimeSinceSpeech; }
        }

        public async Task StartAsync(CancellationToken cancellationToken)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (_recording) return;
                _capture = new MediaCapture();
                _recordStream = new InMemoryRandomAccessStream();
                _readStream = _recordStream.GetInputStreamAt(0).AsStreamForRead();
                _readCts = new CancellationTokenSource();
                _readLoop = Task.Run(() => ReadLoopAsync(_readCts.Token));
                _startedUtc = DateTimeOffset.UtcNow;
                await _capture.InitializeAsync(new MediaCaptureInitializationSettings
                {
                    StreamingCaptureMode = StreamingCaptureMode.Audio
                });
                var profile = MediaEncodingProfile.CreateWav(AudioEncodingQuality.High);
                profile.Audio = AudioEncodingProperties.CreatePcm(SampleRate, 1, 16);
                await _capture.StartRecordToStreamAsync(profile, _recordStream);
                _recording = true;
            }
            catch
            {
                await StopReadLoopAsync().ConfigureAwait(false);
                DisposeCapture();
                throw;
            }
            finally
            {
                _gate.Release();
            }
        }

        private async Task ReadLoopAsync(CancellationToken cancellationToken)
        {
            var buffer = new byte[ReadBufferSize];
            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    int read;
                    try
                    {
                        read = await _readStream.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine("Voice read loop failed: " + ex);
                        break;
                    }

                    if (read == 0)
                    {
                        await Task.Delay(20, cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    FeedSamples(buffer, read);
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        private void FeedSamples(byte[] buffer, int count)
        {
            int sampleCount = count / 2;
            if (sampleCount <= 0) return;
            var samples = new short[sampleCount];
            for (int i = 0; i < sampleCount; i++)
                samples[i] = BitConverter.ToInt16(buffer, i * 2);
            _detector.Feed(samples, 0, sampleCount);
        }

        public async Task<byte[]> StopAsync(CancellationToken cancellationToken)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (!_recording) return null;
                _recording = false;
                try
                {
                    await _capture.StopRecordAsync();
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("Voice recorder stop failed: " + ex);
                }
                await StopReadLoopAsync().ConfigureAwait(false);
                var data = _recordStream != null ? await ReadAllWavAsync(_recordStream).ConfigureAwait(false) : null;
                DisposeCapture();
                return data;
            }
            finally
            {
                _gate.Release();
            }
        }

        private async Task StopReadLoopAsync()
        {
            if (_readCts != null)
            {
                try { _readCts.Cancel(); }
                catch (Exception) { /* best effort */ }
            }
            if (_readLoop != null)
            {
                try { await _readLoop.ConfigureAwait(false); }
                catch (Exception) { /* best effort */ }
            }
        }

        private async Task<byte[]> ReadAllWavAsync(InMemoryRandomAccessStream stream)
        {
            using (var input = stream.GetInputStreamAt(0).AsStreamForRead())
            using (var ms = new MemoryStream())
            {
                var buffer = new byte[ReadBufferSize];
                int read;
                while ((read = await input.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) > 0)
                    ms.Write(buffer, 0, read);
                return ms.ToArray();
            }
        }

        private void DisposeCapture()
        {
            var capture = _capture;
            _capture = null;
            var stream = _recordStream;
            _recordStream = null;
            _readStream = null;
            if (_readCts != null)
            {
                try { _readCts.Cancel(); }
                catch (Exception) { /* best effort */ }
            }
            if (_readLoop != null)
            {
                try { _readLoop.Wait(2000); }
                catch (Exception) { /* best effort */ }
            }
            if (capture != null)
            {
                try { capture.Dispose(); }
                catch (Exception) { /* best effort */ }
            }
            if (stream != null)
            {
                try { stream.Dispose(); }
                catch (Exception) { /* best effort */ }
            }
        }

        public void Dispose()
        {
            _gate.Wait();
            try
            {
                if (_recording)
                {
                    try
                    {
                        if (_capture != null) _ = _capture.StopRecordAsync().AsTask();
                    }
                    catch (Exception) { /* best effort */ }
                    _recording = false;
                }
                DisposeCapture();
            }
            finally
            {
                _gate.Release();
                _gate.Dispose();
            }
        }
    }
}