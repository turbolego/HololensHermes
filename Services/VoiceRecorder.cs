using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Media.Capture;
using Windows.Media.MediaProperties;
using Windows.Storage.Streams;

namespace HololensHermes.Services
{
    /// <summary>
    /// Records microphone audio to a WAV stream and can be stopped early so
    /// short voice messages do not have to wait for the 30-second maximum.
    /// </summary>
    internal sealed class VoiceRecorder : IDisposable
    {
        private const int SampleRate = 48000;

        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private readonly VoiceActivityDetector _detector;
        private MediaCapture _capture;
        private CapturingOutputStream _output;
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
                _output = new CapturingOutputStream(_detector);
                _startedUtc = DateTimeOffset.UtcNow;
                await _capture.InitializeAsync(new MediaCaptureInitializationSettings
                {
                    StreamingCaptureMode = StreamingCaptureMode.Audio
                }).ConfigureAwait(false);
                var profile = MediaEncodingProfile.CreateWav(AudioEncodingQuality.High);
                profile.Audio = AudioEncodingProperties.CreatePcm(SampleRate, 1, 16);
                await _capture.StartRecordToStreamAsync(profile, _output).ConfigureAwait(false);
                _recording = true;
            }
            catch
            {
                DisposeCapture();
                throw;
            }
            finally
            {
                _gate.Release();
            }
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
                    await _capture.StopRecordAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine("Voice recorder stop failed: " + ex);
                }
                var data = _output != null ? _output.ToWavBytes() : null;
                DisposeCapture();
                return data;
            }
            finally
            {
                _gate.Release();
            }
        }

        public void Dispose()
        {
            _gate.Wait();
            try
            {
                if (_recording)
                {
                    try { _capture.StopRecordAsync(); }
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

        private void DisposeCapture()
        {
            var capture = _capture;
            _capture = null;
            _output = null;
            if (capture != null)
            {
                try { capture.Dispose(); }
                catch (Exception) { /* best effort */ }
            }
        }

        private sealed class CapturingOutputStream : IOutputStream
        {
            private readonly VoiceActivityDetector _detector;
            private readonly object _gate = new object();
            private readonly MemoryStream _buffer = new MemoryStream();
            private bool _headerParsed;
            private long _dataOffset = -1;
            private long _fedLength;

            public CapturingOutputStream(VoiceActivityDetector detector)
            {
                _detector = detector;
            }

            public IAsyncAction WriteAsync(IBuffer buffer)
            {
                return WriteAsyncCore(buffer).AsAsyncAction();
            }

            private async Task WriteAsyncCore(IBuffer buffer)
            {
                if (buffer == null) throw new ArgumentNullException("buffer");
                var bytes = new byte[buffer.Length];
                using (var reader = DataReader.FromBuffer(buffer))
                {
                    var loaded = await reader.LoadAsync(buffer).ConfigureAwait(false);
                    if (loaded != buffer.Length)
                        throw new InvalidOperationException("The audio buffer could not be read completely.");
                    reader.ReadBytes(bytes);
                }

                lock (_gate)
                {
                    _buffer.Write(bytes, 0, bytes.Length);
                    if (!_headerParsed)
                    {
                        if (_buffer.Length < 12) return;
                        ParseWavHeader();
                        if (!_headerParsed) return;
                    }
                    if (_dataOffset >= 0 && _buffer.Length > _fedLength)
                    {
                        var data = _buffer.GetBuffer();
                        int byteCount = (int)(_buffer.Length - _dataOffset);
                        int sampleCount = byteCount / 2;
                        if (sampleCount > 0)
                        {
                            var samples = new short[sampleCount];
                            for (int i = 0; i < sampleCount; i++)
                                samples[i] = BitConverter.ToInt16(data, (int)_dataOffset + i * 2);
                            _detector.Feed(samples, 0, sampleCount);
                        }
                        _fedLength = _buffer.Length;
                    }
                }
            }

            public IAsyncAction FlushAsync()
            {
                return Task.CompletedTask.AsAsyncAction();
            }

            public void Dispose()
            {
            }

            private void ParseWavHeader()
            {
                var bytes = _buffer.GetBuffer();
                if (bytes.Length < 12) return;
                if (System.Text.Encoding.ASCII.GetString(bytes, 0, 4) != "RIFF" ||
                    System.Text.Encoding.ASCII.GetString(bytes, 8, 4) != "WAVE")
                    return;

                int position = 12;
                while (position + 8 <= bytes.Length)
                {
                    var id = System.Text.Encoding.ASCII.GetString(bytes, position, 4);
                    var size = BitConverter.ToUInt32(bytes, position + 4);
                    var dataStart = position + 8;
                    if (id == "data")
                    {
                        _dataOffset = dataStart;
                        _headerParsed = true;
                        return;
                    }
                    if (size > int.MaxValue) return;
                    position = (int)(dataStart + size + (size & 1));
                }
            }

            public byte[] ToWavBytes()
            {
                lock (_gate)
                    return _buffer.ToArray();
            }
        }
    }
}