using System;
using HololensHermes.Services;
using Xunit;

namespace HololensHermes.Tests
{
    public class VoiceActivityDetectorTests
    {
        private const int SampleRate = 48000;
        private const int FrameSamples = 960;

        [Fact]
        public void DetectsSpeechAndTracksSilence()
        {
            var now = DateTimeOffset.UnixEpoch;
            var detector = new VoiceActivityDetector(SampleRate, () => now);

            FeedSilence(detector, ref now, 0.5d);
            Assert.False(detector.HasSpeech);

            FeedTone(detector, ref now, 0.5d, 440, 8000);
            Assert.True(detector.HasSpeech);

            FeedSilence(detector, ref now, 1.0d);
            Assert.True(detector.HasSpeech);
            AssertInRange(detector.TimeSinceSpeech, 0.9, 1.1);
        }

        [Fact]
        public void SilenceWithoutSpeechDoesNotBecomeSpeech()
        {
            var now = DateTimeOffset.UnixEpoch;
            var detector = new VoiceActivityDetector(SampleRate, () => now);

            FeedSilence(detector, ref now, 3.0d);

            Assert.False(detector.HasSpeech);
            AssertInRange(detector.TimeSinceSpeech, 2.9, 3.1);
        }

        [Fact]
        public void SecondUtteranceUpdatesSpeechSilence()
        {
            var now = DateTimeOffset.UnixEpoch;
            var detector = new VoiceActivityDetector(SampleRate, () => now);

            FeedSilence(detector, ref now, 0.3d);
            FeedTone(detector, ref now, 0.5d, 440, 8000);
            FeedSilence(detector, ref now, 1.0d);
            Assert.True(detector.TimeSinceSpeech > TimeSpan.FromSeconds(0.8));

            FeedTone(detector, ref now, 0.5d, 440, 3000);
            FeedSilence(detector, ref now, 0.2d);

            // The second utterance must reset the silence timer, otherwise the
            // auto-stop would send only the first phrase.
            Assert.True(detector.TimeSinceSpeech < TimeSpan.FromSeconds(0.5));
        }

        private static void AssertInRange(TimeSpan value, double minSeconds, double maxSeconds)
        {
            Assert.True(value.TotalSeconds >= minSeconds && value.TotalSeconds <= maxSeconds,
                "Expected " + minSeconds + "-" + maxSeconds + "s but was " + value.TotalSeconds + "s.");
        }

        private static void FeedSilence(VoiceActivityDetector detector, ref DateTimeOffset now, double seconds)
        {
            var samples = new short[(int)(seconds * SampleRate)];
            for (int i = 0; i < samples.Length; i++) samples[i] = 50;
            FeedFrames(detector, ref now, samples);
        }

        private static void FeedTone(VoiceActivityDetector detector, ref DateTimeOffset now, double seconds, int frequency, int amplitude)
        {
            var samples = new short[(int)(seconds * SampleRate)];
            for (int i = 0; i < samples.Length; i++)
            {
                double time = (double)i / SampleRate;
                samples[i] = (short)(amplitude * Math.Sin(2 * Math.PI * frequency * time));
            }
            FeedFrames(detector, ref now, samples);
        }

        private static void FeedFrames(VoiceActivityDetector detector, ref DateTimeOffset now, short[] samples)
        {
            for (int offset = 0; offset < samples.Length; offset += FrameSamples)
            {
                int count = Math.Min(FrameSamples, samples.Length - offset);
                detector.Feed(samples, offset, count);
                now = now.AddSeconds(0.020);
            }
        }
    }
}