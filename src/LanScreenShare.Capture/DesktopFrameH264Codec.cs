using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vortice.MediaFoundation;

namespace LanScreenShare.Capture;

public sealed class DesktopFrameH264Codec
{
    private const int MaxDecodeReadAttempts = 8;

    private static readonly object MediaFoundationSync = new();
    private static bool _mediaFoundationStarted;

    public bool TryEncodeFrame(BitmapSource sourceFrame, int targetFps, int targetBitrate, out byte[]? payload, out string? error)
    {
        payload = null;
        error = null;

        try
        {
            EnsureMediaFoundationStarted();

            var frame = EnsureBgr32(sourceFrame);
            var width = frame.PixelWidth;
            var height = frame.PixelHeight;
            var stride = width * 4;
            var rawPixels = new byte[stride * height];
            frame.CopyPixels(rawPixels, stride, 0);

            using var outputStream = new MemoryStream();
            using var outputByteStream = new MFByteStream(outputStream, true);
            using var sinkWriter = MediaFactory.MFCreateSinkWriterFromURL("frame.mp4", outputByteStream, null);

            using var outputMediaType = MediaFactory.MFCreateMediaType();
            outputMediaType.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
            outputMediaType.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.H264Es);
            outputMediaType.Set(MediaTypeAttributeKeys.AvgBitrate, (uint)Math.Max(32_000, targetBitrate));
            outputMediaType.Set(MediaTypeAttributeKeys.InterlaceMode, (uint)VideoInterlaceMode.Progressive);
            outputMediaType.Set(MediaTypeAttributeKeys.FrameSize, PackPair(width, height));
            outputMediaType.Set(MediaTypeAttributeKeys.FrameRate, PackPair(Math.Max(1, targetFps), 1));
            outputMediaType.Set(MediaTypeAttributeKeys.PixelAspectRatio, PackPair(1, 1));

            var streamIndex = sinkWriter.AddStream(outputMediaType);

            using var inputMediaType = MediaFactory.MFCreateMediaType();
            inputMediaType.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
            inputMediaType.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.Rgb32);
            inputMediaType.Set(MediaTypeAttributeKeys.InterlaceMode, (uint)VideoInterlaceMode.Progressive);
            inputMediaType.Set(MediaTypeAttributeKeys.FrameSize, PackPair(width, height));
            inputMediaType.Set(MediaTypeAttributeKeys.FrameRate, PackPair(Math.Max(1, targetFps), 1));
            inputMediaType.Set(MediaTypeAttributeKeys.PixelAspectRatio, PackPair(1, 1));

            sinkWriter.SetInputMediaType(streamIndex, inputMediaType, null);
            sinkWriter.BeginWriting();

            using var sample = MediaFactory.MFCreateSample();
            using var buffer = MediaFactory.MFCreateMemoryBuffer(rawPixels.Length);
            CopyToMediaBuffer(buffer, rawPixels);
            sample.AddBuffer(buffer);

            var frameDuration = TimeSpan.TicksPerSecond / Math.Max(1, targetFps);
            sample.SampleTime = 0;
            sample.SampleDuration = frameDuration;
            sinkWriter.WriteSample(streamIndex, sample);
            sinkWriter.NotifyEndOfSegment(streamIndex);
            sinkWriter.Finalize();

            payload = outputStream.ToArray();
            if (payload.Length == 0)
            {
                error = "Encoded payload is empty.";
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public bool TryDecodeFrame(byte[] payload, int expectedWidth, int expectedHeight, out BitmapSource? frame, out string? error)
    {
        frame = null;
        error = null;

        try
        {
            EnsureMediaFoundationStarted();

            using var inputStream = new MemoryStream(payload, writable: false);
            using var inputByteStream = new MFByteStream(inputStream, true);
            using var sourceReader = MediaFactory.MFCreateSourceReaderFromByteStream(inputByteStream, null);

            using var outputMediaType = MediaFactory.MFCreateMediaType();
            outputMediaType.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
            outputMediaType.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.Rgb32);
            sourceReader.SetCurrentMediaType(SourceReaderIndex.FirstVideoStream, outputMediaType);

            IMFSample? sample = null;
            SourceReaderFlag streamFlags = SourceReaderFlag.None;
            for (var attempt = 0; attempt < MaxDecodeReadAttempts; attempt++)
            {
                sample = sourceReader.ReadSample(
                    SourceReaderIndex.FirstVideoStream,
                    SourceReaderControlFlag.None,
                    out _,
                    out streamFlags,
                    out _);

                if (sample is not null)
                {
                    break;
                }

                if ((streamFlags & SourceReaderFlag.EndOfStream) == SourceReaderFlag.EndOfStream)
                {
                    break;
                }
            }

            if (sample is null)
            {
                error = $"Decoded sample is null. Flags: {streamFlags}.";
                return false;
            }

            byte[] raw;
            using (sample)
            {
                using var contiguousBuffer = sample.ConvertToContiguousBuffer();
                raw = CopyFromMediaBuffer(contiguousBuffer);
            }

            var width = Math.Max(1, expectedWidth);
            var height = Math.Max(1, expectedHeight);
            var stride = width * 4;
            if (raw.Length < stride * height)
            {
                error = $"Decoded buffer too small ({raw.Length} bytes) for {width}x{height}.";
                return false;
            }

            var bitmap = BitmapSource.Create(
                width,
                height,
                96,
                96,
                PixelFormats.Bgr32,
                null,
                raw,
                stride);
            bitmap.Freeze();
            frame = bitmap;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static void EnsureMediaFoundationStarted()
    {
        lock (MediaFoundationSync)
        {
            if (_mediaFoundationStarted)
            {
                return;
            }

            MediaFactory.MFStartup(false);
            _mediaFoundationStarted = true;
        }
    }

    private static ulong PackPair(int high, int low) =>
        ((ulong)(uint)high << 32) | (uint)low;

    private static BitmapSource EnsureBgr32(BitmapSource source)
    {
        if (source.Format == PixelFormats.Bgr32)
        {
            return source;
        }

        var converted = new FormatConvertedBitmap();
        converted.BeginInit();
        converted.Source = source;
        converted.DestinationFormat = PixelFormats.Bgr32;
        converted.EndInit();
        converted.Freeze();
        return converted;
    }

    private static void CopyToMediaBuffer(IMFMediaBuffer buffer, byte[] source)
    {
        buffer.Lock(out var targetPtr, out _, out _);
        try
        {
            Marshal.Copy(source, 0, targetPtr, source.Length);
            buffer.CurrentLength = source.Length;
        }
        finally
        {
            buffer.Unlock();
        }
    }

    private static byte[] CopyFromMediaBuffer(IMFMediaBuffer buffer)
    {
        buffer.Lock(out var sourcePtr, out _, out var currentLength);
        try
        {
            var managed = new byte[currentLength];
            Marshal.Copy(sourcePtr, managed, 0, currentLength);
            return managed;
        }
        finally
        {
            buffer.Unlock();
        }
    }
}
