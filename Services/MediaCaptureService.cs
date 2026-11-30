using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Capture;
using Windows.Media.MediaProperties;
using Windows.Storage.Streams;

namespace HololensHermes.Services
{
    /// <summary>Captures media in memory for conversation clients.</summary>
    public sealed class MediaCaptureService : IConversationCapture
    {
        private readonly SemaphoreSlim _captureLock = new SemaphoreSlim(1, 1);

        public async Task<byte[]> CapturePhotoAsync(CancellationToken cancellationToken)
        {
            await _captureLock.WaitAsync(cancellationToken);
            try
            {
                using (var capture = new MediaCapture())
                using (var stream = new InMemoryRandomAccessStream())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await capture.InitializeAsync(new MediaCaptureInitializationSettings
                    {
                        StreamingCaptureMode = StreamingCaptureMode.Video
                    });
                    cancellationToken.ThrowIfCancellationRequested();

                    var resolution = capture.VideoDeviceController
                        .GetAvailableMediaStreamProperties(MediaStreamType.Photo)
                        .OfType<VideoEncodingProperties>()
                        .Where(p => p.Width > 0 && p.Height > 0 && p.Width <= 1280 && p.Height <= 720)
                        .OrderByDescending(p => (long)p.Width * p.Height)
                        .FirstOrDefault();
                    if (resolution == null)
                        throw new InvalidOperationException("The camera does not support a photo resolution within 1280 by 720 pixels.");
                    await capture.VideoDeviceController.SetMediaStreamPropertiesAsync(MediaStreamType.Photo, resolution);
                    cancellationToken.ThrowIfCancellationRequested();
                    await capture.CapturePhotoToStreamAsync(ImageEncodingProperties.CreateJpeg(), stream);
                    cancellationToken.ThrowIfCancellationRequested();
                    return await ReadCaptureAsync(stream, TelegramService.MaxPhotoBytes, cancellationToken);
                }
            }
            finally
            {
                _captureLock.Release();
            }
        }

        public async Task<byte[]> RecordVoiceAsync(TimeSpan duration, CancellationToken cancellationToken)
        {
            if (duration <= TimeSpan.Zero || duration > ConversationSession.MaximumVoiceDuration)
                throw new ArgumentOutOfRangeException("duration", "Recording duration must be greater than zero and at most 30 seconds.");
            await _captureLock.WaitAsync(cancellationToken);
            try
            {
                using (var capture = new MediaCapture())
                using (var stream = new InMemoryRandomAccessStream())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await capture.InitializeAsync(new MediaCaptureInitializationSettings
                    {
                        StreamingCaptureMode = StreamingCaptureMode.Audio
                    });
                    cancellationToken.ThrowIfCancellationRequested();
                    var profile = MediaEncodingProfile.CreateM4a(AudioEncodingQuality.Medium);
                    await capture.StartRecordToStreamAsync(profile, stream);
                    try
                    {
                        await Task.Delay(duration, cancellationToken);
                    }
                    finally
                    {
                        await capture.StopRecordAsync();
                    }
                    cancellationToken.ThrowIfCancellationRequested();
                    return await ReadCaptureAsync(stream, TelegramService.MaxVoiceBytes, cancellationToken);
                }
            }
            finally
            {
                _captureLock.Release();
            }
        }

#if TDLIB
        public async Task<byte[]> RecordTelegramVoiceAsync(TimeSpan duration, CancellationToken cancellationToken)
        {
            if (duration <= TimeSpan.Zero || duration > ConversationSession.MaximumVoiceDuration)
                throw new ArgumentOutOfRangeException("duration");
            await _captureLock.WaitAsync(cancellationToken);
            try
            {
                using (var capture = new MediaCapture())
                using (var stream = new InMemoryRandomAccessStream())
                {
                    await capture.InitializeAsync(new MediaCaptureInitializationSettings
                    {
                        StreamingCaptureMode = StreamingCaptureMode.Audio
                    });
                    cancellationToken.ThrowIfCancellationRequested();
                    var profile = MediaEncodingProfile.CreateWav(AudioEncodingQuality.High);
                    profile.Audio = AudioEncodingProperties.CreatePcm(48000, 1, 16);
                    await capture.StartRecordToStreamAsync(profile, stream);
                    try { await Task.Delay(duration, cancellationToken); }
                    finally { await capture.StopRecordAsync(); }
                    cancellationToken.ThrowIfCancellationRequested();
                    var wave = await ReadCaptureAsync(stream, 3 * 1024 * 1024, cancellationToken);
                    return await Task.Run(() => TelegramVoiceEncoder.Encode(wave), cancellationToken);
                }
            }
            finally { _captureLock.Release(); }
        }
#endif

        private static async Task<byte[]> ReadCaptureAsync(InMemoryRandomAccessStream stream, int limit, CancellationToken cancellationToken)
        {
            if (stream.Size == 0 || stream.Size > (ulong)limit)
                throw new InvalidOperationException("Captured media is empty or exceeds the size limit.");
            stream.Seek(0);
            var bytes = new byte[(int)stream.Size];
            using (var reader = new DataReader(stream.GetInputStreamAt(0)))
            {
                var loaded = await reader.LoadAsync((uint)bytes.Length);
                cancellationToken.ThrowIfCancellationRequested();
                if (loaded != bytes.Length)
                    throw new InvalidOperationException("Captured media could not be read completely.");
                reader.ReadBytes(bytes);
            }
            return bytes;
        }
    }
}
