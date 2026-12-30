using System;

namespace HololensHermes.Services
{
    /// <summary>
    /// Detects speech in 48 kHz mono 16-bit PCM and tracks how long the user
    /// has been silent. Used by the continuous voice recorder to stop a turn
    /// after five seconds of silence and to reject recordings with no speech.
    /// </summary>
    internal sealed class VoiceActivityDetector
    {
        private const int FrameSamples = 960; // 20 ms at 48 kHz
        private const int SpeechFrames = 3; // 60 ms of consistent audio
        private const int NoiseWindowFrames = 75; // 1.5 s of history
        private const double MinimumThreshold = 200.0;

        private readonly Func<DateTimeOffset> _clock;
        private readonly object _gate = new object();
        private readonly short[] _frame = new short[FrameSamples];
        private readonly double[] _recentRms = new double[NoiseWindowFrames];
        private int _frameCount;
        private int _recentCount;
        private int _recentIndex;
        private double _noiseFloor;
        private double _threshold = MinimumThreshold;
        private int _speechStreak;
        private bool _hasSpeech;
        private DateTimeOffset _startedUtc;
        private DateTimeOffset _lastSpeechUtc;

        public VoiceActivityDetector(int sampleRate, Func<DateTimeOffset> clock = null)
        {
            if (sampleRate <= 0) throw new ArgumentOutOfRangeException("sampleRate");
            _clock = clock ?? (() => DateTimeOffset.UtcNow);
            _startedUtc = _clock();
        }

        public bool HasSpeech
        {
            get { lock (_gate) return _hasSpeech; }
        }

        public TimeSpan TimeSinceSpeech
        {
            get
            {
                lock (_gate)
                {
                    var reference = _hasSpeech ? _lastSpeechUtc : _startedUtc;
                    return _clock() - reference;
                }
            }
        }

        /// <summary>Feeds PCM samples; partial samples are buffered until a frame completes.</summary>
        public void Feed(short[] samples, int offset, int count)
        {
            if (samples == null) throw new ArgumentNullException("samples");
            if (offset < 0 || count < 0 || offset + count > samples.Length)
                throw new ArgumentException("Invalid sample range.", "offset");

            lock (_gate)
            {
                int position = offset;
                int remaining = count;
                while (remaining > 0)
                {
                    int take = Math.Min(FrameSamples - _frameCount, remaining);
                    Array.Copy(samples, position, _frame, _frameCount, take);
                    _frameCount += take;
                    position += take;
                    remaining -= take;
                    if (_frameCount == FrameSamples)
                    {
                        ProcessFrame();
                        _frameCount = 0;
                    }
                }
            }
        }

        private void ProcessFrame()
        {
            double sum = 0;
            for (int i = 0; i < FrameSamples; i++)
            {
                double value = _frame[i];
                sum += value * value;
            }
            double rms = Math.Sqrt(sum / FrameSamples);

            _recentRms[_recentIndex] = rms;
            _recentIndex = (_recentIndex + 1) % NoiseWindowFrames;
            if (_recentCount < NoiseWindowFrames) _recentCount++;

            double noise = double.MaxValue;
            for (int i = 0; i < _recentCount; i++)
                noise = Math.Min(noise, _recentRms[i]);
            _noiseFloor = noise;
            _threshold = Math.Max(_noiseFloor * 4.0, MinimumThreshold);

            if (rms > _threshold)
            {
                _speechStreak++;
                if (_speechStreak >= SpeechFrames)
                {
                    _hasSpeech = true;
                    _lastSpeechUtc = _clock();
                }
            }
            else
            {
                _speechStreak = 0;
            }
        }
    }
}