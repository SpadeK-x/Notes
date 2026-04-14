using System.IO;
using System.Windows.Media.Imaging;

namespace LanScreenShare.Capture;

public sealed class DesktopFrameImageCodec
{
    public bool TryEncodeJpeg(BitmapSource frame, int quality, out byte[]? payload, out string? error)
    {
        payload = null;
        error = null;

        try
        {
            var encoder = new JpegBitmapEncoder
            {
                QualityLevel = Math.Clamp(quality, 1, 100),
            };

            encoder.Frames.Add(BitmapFrame.Create(frame));
            using var output = new MemoryStream();
            encoder.Save(output);
            payload = output.ToArray();
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public bool TryDecodeImage(byte[] payload, out BitmapSource? frame, out string? error)
    {
        frame = null;
        error = null;

        try
        {
            using var input = new MemoryStream(payload, writable: false);
            var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0)
            {
                error = "No frame was decoded from payload.";
                return false;
            }

            var bitmap = decoder.Frames[0];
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
}
