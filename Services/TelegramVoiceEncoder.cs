using System;
using System.IO;
using System.Text;
using Concentus.Enums;
using Concentus.Oggfile;
using Concentus.Structs;

namespace HololensHermes.Services
{
    internal static class TelegramVoiceEncoder
    {
        private const int SampleRate = 48000;
        private const int MaxSamples = SampleRate * 30;

        public static byte[] Encode(byte[] wave)
        {
            if (wave == null) throw new ArgumentNullException("wave");
            using (var stream = new MemoryStream(wave, false))
            using (var reader = new BinaryReader(stream))
            {
                if (stream.Length < 12 || ReadId(reader) != "RIFF")
                    throw new InvalidDataException("The recording is not a WAV file.");
                long end = (long)reader.ReadUInt32() + 8;
                if (end > stream.Length || end < 12 || ReadId(reader) != "WAVE")
                    throw new InvalidDataException("The WAV recording is truncated.");
                bool formatFound = false;
                long dataOffset = -1;
                uint dataLength = 0;
                while (stream.Position + 8 <= end)
                {
                    var id = ReadId(reader);
                    uint length = reader.ReadUInt32();
                    long next = stream.Position + length + (length & 1);
                    if (next > end) throw new InvalidDataException("The WAV recording contains a truncated chunk.");
                    if (id == "fmt ")
                    {
                        if (formatFound || length < 16) throw new InvalidDataException("The WAV format is invalid.");
                        formatFound = true;
                        var format = reader.ReadUInt16();
                        var channels = reader.ReadUInt16();
                        var rate = reader.ReadUInt32();
                        reader.ReadUInt32();
                        var alignment = reader.ReadUInt16();
                        var bits = reader.ReadUInt16();
                        if (format != 1 || channels != 1 || rate != SampleRate || alignment != 2 || bits != 16)
                            throw new InvalidDataException("The microphone must provide 48 kHz mono 16-bit PCM.");
                    }
                    else if (id == "data")
                    {
                        if (dataOffset >= 0) throw new InvalidDataException("The WAV recording has multiple data chunks.");
                        dataOffset = stream.Position;
                        dataLength = length;
                    }
                    stream.Position = next;
                }
                if (stream.Position != end) throw new InvalidDataException("The WAV recording has an incomplete chunk.");
                if (!formatFound || dataOffset < 0 || dataLength == 0 || (dataLength & 1) != 0)
                    throw new InvalidDataException("The WAV recording has no valid audio data.");
                int count = (int)Math.Min(dataLength / 2, MaxSamples);
                var samples = new short[count];
                stream.Position = dataOffset;
                for (int i = 0; i < count; i++) samples[i] = reader.ReadInt16();
                using (var output = new MemoryStream())
                {
                    var encoder = new OpusEncoder(SampleRate, 1, OpusApplication.OPUS_APPLICATION_VOIP);
                    encoder.Bitrate = 24000;
                    var ogg = new OpusOggWriteStream(encoder, output, inputSampleRate: SampleRate, leaveOpen: true);
                    ogg.WriteSamples(samples, 0, samples.Length);
                    ogg.Finish();
                    if (output.Length == 0 || output.Length > TelegramService.MaxVoiceBytes)
                        throw new InvalidOperationException("The encoded voice note is empty or too large.");
                    return output.ToArray();
                }
            }
        }

        private static string ReadId(BinaryReader reader)
        {
            return Encoding.ASCII.GetString(reader.ReadBytes(4), 0, 4);
        }
    }
}
