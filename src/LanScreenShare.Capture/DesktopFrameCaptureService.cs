using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace LanScreenShare.Capture;

public sealed class DesktopFrameCaptureService
{
    private const int SmCxscreen = 0;
    private const int SmCyscreen = 1;
    private const int Srccopy = 0x00CC0020;
    private const int Captureblt = 0x40000000;

    public bool TryCapturePrimaryScreen(out BitmapSource? frame, out string? error)
    {
        frame = null;
        error = null;

        var width = GetSystemMetrics(SmCxscreen);
        var height = GetSystemMetrics(SmCyscreen);
        if (width <= 0 || height <= 0)
        {
            error = "Screen size is invalid.";
            return false;
        }

        var screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
        {
            error = $"GetDC failed ({Marshal.GetLastWin32Error()}).";
            return false;
        }

        var memoryDc = IntPtr.Zero;
        var bitmap = IntPtr.Zero;
        var oldObject = IntPtr.Zero;

        try
        {
            memoryDc = CreateCompatibleDC(screenDc);
            if (memoryDc == IntPtr.Zero)
            {
                error = $"CreateCompatibleDC failed ({Marshal.GetLastWin32Error()}).";
                return false;
            }

            bitmap = CreateCompatibleBitmap(screenDc, width, height);
            if (bitmap == IntPtr.Zero)
            {
                error = $"CreateCompatibleBitmap failed ({Marshal.GetLastWin32Error()}).";
                return false;
            }

            oldObject = SelectObject(memoryDc, bitmap);
            if (oldObject == IntPtr.Zero)
            {
                error = $"SelectObject failed ({Marshal.GetLastWin32Error()}).";
                return false;
            }

            var copied = BitBlt(memoryDc, 0, 0, width, height, screenDc, 0, 0, Srccopy | Captureblt);
            if (!copied)
            {
                error = $"BitBlt failed ({Marshal.GetLastWin32Error()}).";
                return false;
            }

            var source = Imaging.CreateBitmapSourceFromHBitmap(
                bitmap,
                IntPtr.Zero,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            frame = source;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            if (oldObject != IntPtr.Zero && memoryDc != IntPtr.Zero)
            {
                SelectObject(memoryDc, oldObject);
            }

            if (bitmap != IntPtr.Zero)
            {
                DeleteObject(bitmap);
            }

            if (memoryDc != IntPtr.Zero)
            {
                DeleteDC(memoryDc);
            }

            if (screenDc != IntPtr.Zero)
            {
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateCompatibleDC(IntPtr hDc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteDC(IntPtr hDc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr hDc, int nWidth, int nHeight);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr SelectObject(IntPtr hDc, IntPtr hGdiObj);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool BitBlt(
        IntPtr hdcDest,
        int xDest,
        int yDest,
        int width,
        int height,
        IntPtr hdcSrc,
        int xSrc,
        int ySrc,
        int rasterOp);
}
