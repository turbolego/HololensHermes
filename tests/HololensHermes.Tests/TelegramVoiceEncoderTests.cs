using System;
using System.IO;
using System.Text;
using Concentus.Oggfile;
using Concentus.Structs;
using HololensHermes.Services;
using Xunit;

namespace HololensHermes.Tests
{
    public class TelegramVoiceEncoderTests
    {
        [Fact]
        public void EncodesRecordedPcmAsDecodableOggOpus()
        {
            var encoded = TelegramVoiceEncoder.Encode(Wave(1));
            using (var stream = new MemoryStream(encoded))
            {
                var reader = new OpusOggReadStream(new OpusDecoder(48000, 1), stream);
                int samples = 0;
                int peak = 0;
                while (reader.HasNextPacket)
                {
                    var packet = reader.DecodeNextPacket();
                    if (packet != null)
                    {
                        samples += packet.Length;
                        foreach (var sample in packet)
                            peak = Math.Max(peak, Math.Abs((int)sample));
                    }
                }
                Assert.InRange(samples, 48000, 49920);
                Assert.True(peak > 1000, "Decoded audio should retain the recorded signal.");
            }
        }

        [Fact]
        public void RejectsUnsupportedOrTruncatedRecording()
        {
            Assert.Throws<InvalidDataException>(() => TelegramVoiceEncoder.Encode(Wave(2)));
            var truncated = Wave(1);
            Array.Resize(ref truncated, truncated.Length - 1);
            Assert.Throws<InvalidDataException>(() => TelegramVoiceEncoder.Encode(truncated));
        }

        private static byte[] Wave(short channels)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                int dataBytes = 48000 * 2;
                writer.Write(Encoding.ASCII.GetBytes("RIFF"));
                writer.Write(36 + dataBytes);
                writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                writer.Write(16);
                writer.Write((short)1);
                writer.Write(channels);
                writer.Write(48000);
                writer.Write(96000);
                writer.Write((short)2);
                writer.Write((short)16);
                writer.Write(Encoding.ASCII.GetBytes("data"));
                writer.Write(dataBytes);
                for (int i = 0; i < 48000; i++)
                    writer.Write((short)(Math.Sin(i * 2 * Math.PI * 440 / 48000) * 10000));
                return stream.ToArray();
            }
        }
    }
}
