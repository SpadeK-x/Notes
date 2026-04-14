using System.Collections.Generic;
using System.Runtime.InteropServices;
using LanScreenShare.Core;
using LanScreenShare.Core.Models;

namespace LanScreenShare.Overlay;

public sealed class NativeOverlayWindowController : IOverlayWindowController, IDisposable
{
    private const string WindowClassName = "LanScreenShareNativeOverlayWindow";
    private const uint WdaMonitor = 0x00000001;
    private const uint WdaExcludeFromCapture = 0x00000011;

    private const int WsPopup = unchecked((int)0x80000000);
    private const int WsExTopmost = 0x00000008;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExLayered = 0x00080000;
    private const int WsExNoActivate = 0x08000000;
    private const uint LwaAlpha = 0x00000002;

    private const uint SwHide = 0;
    private const uint SwShownoactivate = 4;

    private const uint WmDestroy = 0x0002;
    private const uint WmErasebkgnd = 0x0014;
    private const uint WmPaint = 0x000F;
    private const uint WmTimer = 0x0113;
    private const uint WmNchittest = 0x0084;
    private const int HtCaption = 2;

    private const uint DtLeft = 0x00000000;
    private const uint DtTop = 0x00000000;
    private const uint DtNoPrefix = 0x00000800;
    private const uint DtWordBreak = 0x00000010;

    private const int BkModeTransparent = 1;
    private const int ColorOverlayBackground = 0x00322C25;
    private const int ColorOverlayText = 0x00F5F5F5;

    private const uint SwpNomove = 0x0002;
    private const uint SwpNosize = 0x0001;
    private const uint SwpNoactivate = 0x0010;
    private const uint SwpShowwindow = 0x0040;

    private const int CsVredraw = 0x0001;
    private const int CsHredraw = 0x0002;
    private const int IbcArrow = 32512;

    private const int DefaultGuiFont = 17;
    private const nuint HideTimerId = 1;

    private static readonly object ClassLock = new();
    private static readonly object InstancesLock = new();
    private static readonly Dictionary<IntPtr, NativeOverlayWindowController> Instances = [];
    private static readonly WndProcDelegate WndProc = WindowProcedure;

    private static ushort _windowClassAtom;
    private static IntPtr _windowClassInstance;

    private readonly object _syncRoot = new();
    private readonly uint _autoHideMs;
    private readonly byte _windowAlpha;

    private IntPtr _windowHandle;
    private string _displayText = "Ready";
    private bool _disposed;

    private OverlayProtectionStatus _status = new(
        OverlayProtectionState.Unknown,
        "Not checked",
        "Overlay window is not created yet.");

    public NativeOverlayWindowController(
        uint autoHideMs = 8000,
        byte windowAlpha = 220)
    {
        _autoHideMs = autoHideMs;
        _windowAlpha = windowAlpha;
    }

    public OverlayProtectionStatus GetProtectionStatus()
    {
        lock (_syncRoot)
        {
            EnsureWindowCreated();
            return _status;
        }
    }

    public void ShowMessage(OverlayMessage message)
    {
        lock (_syncRoot)
        {
            EnsureWindowCreated();
            if (_windowHandle == IntPtr.Zero)
            {
                return;
            }

            _displayText = $"[{message.ReceivedAt:HH:mm:ss}] {message.Text}";
            ApplyDisplayAffinity();
            ResetAutoHideTimer();

            SetWindowPos(
                _windowHandle,
                new IntPtr(-1),
                0,
                0,
                0,
                0,
                SwpNomove | SwpNosize | SwpNoactivate | SwpShowwindow);
            ShowWindow(_windowHandle, SwShownoactivate);
            InvalidateRect(_windowHandle, IntPtr.Zero, true);
        }
    }

    public void Dispose()
    {
        lock (_syncRoot)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            if (_windowHandle != IntPtr.Zero)
            {
                DestroyWindow(_windowHandle);
                _windowHandle = IntPtr.Zero;
            }
        }
    }

    private static IntPtr WindowProcedure(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        NativeOverlayWindowController? instance = null;
        lock (InstancesLock)
        {
            Instances.TryGetValue(hWnd, out instance);
        }

        if (instance is null)
        {
            return DefWindowProc(hWnd, msg, wParam, lParam);
        }

        return instance.HandleWindowMessage(hWnd, msg, wParam, lParam);
    }

    private IntPtr HandleWindowMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        return msg switch
        {
            WmPaint => HandlePaint(hWnd),
            WmTimer => HandleTimer(hWnd, (nuint)wParam),
            WmNchittest => new IntPtr(HtCaption),
            WmErasebkgnd => new IntPtr(1),
            WmDestroy => HandleDestroy(hWnd),
            _ => DefWindowProc(hWnd, msg, wParam, lParam),
        };
    }

    private IntPtr HandlePaint(IntPtr hWnd)
    {
        var hdc = BeginPaint(hWnd, out var paintStruct);
        if (hdc == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        try
        {
            GetClientRect(hWnd, out var rect);

            var brush = CreateSolidBrush(ColorOverlayBackground);
            if (brush != IntPtr.Zero)
            {
                FillRect(hdc, ref rect, brush);
                DeleteObject(brush);
            }

            SetBkMode(hdc, BkModeTransparent);
            SetTextColor(hdc, ColorOverlayText);

            var oldFont = SelectObject(hdc, GetStockObject(DefaultGuiFont));

            var textRect = new Rect
            {
                Left = 14,
                Top = 12,
                Right = rect.Right - 14,
                Bottom = rect.Bottom - 12,
            };
            DrawText(hdc, _displayText, -1, ref textRect, DtLeft | DtTop | DtNoPrefix | DtWordBreak);

            if (oldFont != IntPtr.Zero)
            {
                SelectObject(hdc, oldFont);
            }
        }
        finally
        {
            EndPaint(hWnd, ref paintStruct);
        }

        return IntPtr.Zero;
    }

    private IntPtr HandleTimer(IntPtr hWnd, nuint timerId)
    {
        if (timerId == HideTimerId)
        {
            KillTimer(hWnd, HideTimerId);
            ShowWindow(hWnd, SwHide);
        }

        return IntPtr.Zero;
    }

    private IntPtr HandleDestroy(IntPtr hWnd)
    {
        lock (InstancesLock)
        {
            Instances.Remove(hWnd);
        }

        return IntPtr.Zero;
    }

    private void EnsureWindowCreated()
    {
        if (_windowHandle != IntPtr.Zero || _disposed)
        {
            return;
        }

        EnsureWindowClass();

        const int width = 560;
        const int height = 130;
        const int left = 80;
        const int top = 80;

        _windowHandle = CreateWindowEx(
            WsExTopmost | WsExToolWindow | WsExLayered | WsExNoActivate,
            WindowClassName,
            string.Empty,
            WsPopup,
            left,
            top,
            width,
            height,
            IntPtr.Zero,
            IntPtr.Zero,
            _windowClassInstance,
            IntPtr.Zero);

        if (_windowHandle == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            _status = new OverlayProtectionStatus(
                OverlayProtectionState.Failed,
                "Overlay creation failed",
                $"CreateWindowEx failed with Win32 error {error}.");
            return;
        }

        lock (InstancesLock)
        {
            Instances[_windowHandle] = this;
        }

        SetLayeredWindowAttributes(_windowHandle, 0, _windowAlpha, LwaAlpha);
        ApplyDisplayAffinity();
        ShowWindow(_windowHandle, SwHide);
    }

    private void EnsureWindowClass()
    {
        lock (ClassLock)
        {
            if (_windowClassAtom != 0)
            {
                return;
            }

            var hInstance = GetModuleHandle(null);
            var wndClass = new WndClassEx
            {
                Size = (uint)Marshal.SizeOf<WndClassEx>(),
                Style = CsHredraw | CsVredraw,
                WindowProc = WndProc,
                Instance = hInstance,
                Cursor = LoadCursor(IntPtr.Zero, IbcArrow),
                ClassName = WindowClassName,
            };

            _windowClassAtom = RegisterClassEx(ref wndClass);
            _windowClassInstance = hInstance;
        }
    }

    private void ApplyDisplayAffinity()
    {
        if (_windowHandle == IntPtr.Zero)
        {
            _status = new OverlayProtectionStatus(
                OverlayProtectionState.Unknown,
                "Not checked",
                "Overlay window is not created yet.");
            return;
        }

        var dwmResult = DwmIsCompositionEnabled(out var compositionEnabled);
        if (dwmResult != 0 || !compositionEnabled)
        {
            _status = new OverlayProtectionStatus(
                OverlayProtectionState.NotSupported,
                "Not supported",
                "DWM composition is unavailable, so capture exclusion cannot be applied.");
            return;
        }

        var setResult = SetWindowDisplayAffinity(_windowHandle, WdaExcludeFromCapture);
        if (!setResult)
        {
            var error = Marshal.GetLastWin32Error();
            _status = new OverlayProtectionStatus(
                OverlayProtectionState.Failed,
                "Protection apply failed",
                $"SetWindowDisplayAffinity failed with Win32 error {error}.");
            return;
        }

        var getResult = GetWindowDisplayAffinity(_windowHandle, out var affinity);
        if (!getResult)
        {
            var error = Marshal.GetLastWin32Error();
            _status = new OverlayProtectionStatus(
                OverlayProtectionState.Enabled,
                "Protection enabled",
                $"Apply succeeded but readback failed with Win32 error {error}.",
                null);
            return;
        }

        if (affinity == WdaExcludeFromCapture)
        {
            _status = new OverlayProtectionStatus(
                OverlayProtectionState.Enabled,
                "Protection enabled",
                "Overlay is configured with WDA_EXCLUDEFROMCAPTURE.",
                affinity);
            return;
        }

        if (affinity == WdaMonitor)
        {
            _status = new OverlayProtectionStatus(
                OverlayProtectionState.Enabled,
                "Protection fallback enabled",
                "Overlay readback returned WDA_MONITOR; capture exclusion likely downgraded by environment.",
                affinity);
            return;
        }

        _status = new OverlayProtectionStatus(
            OverlayProtectionState.Disabled,
            "Protection disabled",
            "Display affinity did not report capture exclusion.",
            affinity);
    }

    private void ResetAutoHideTimer()
    {
        if (_windowHandle == IntPtr.Zero)
        {
            return;
        }

        KillTimer(_windowHandle, HideTimerId);
        SetTimer(_windowHandle, HideTimerId, _autoHideMs, IntPtr.Zero);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint Size;
        public int Style;
        public WndProcDelegate WindowProc;
        public int ClassExtra;
        public int WindowExtra;
        public IntPtr Instance;
        public IntPtr Icon;
        public IntPtr Cursor;
        public IntPtr BackgroundBrush;
        public string? MenuName;
        public string ClassName;
        public IntPtr IconSmall;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PaintStruct
    {
        public IntPtr Hdc;
        public int Erase;
        public Rect PaintRect;
        public int Restore;
        public int IncUpdate;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx([In] ref WndClassEx lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(
        int exStyle,
        string className,
        string windowName,
        int style,
        int x,
        int y,
        int width,
        int height,
        IntPtr parent,
        IntPtr menu,
        IntPtr instance,
        IntPtr param);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr BeginPaint(IntPtr hWnd, out PaintStruct lpPaint);

    [DllImport("user32.dll")]
    private static extern bool EndPaint(IntPtr hWnd, [In] ref PaintStruct lpPaint);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetClientRect(IntPtr hWnd, out Rect lpRect);

    [DllImport("user32.dll")]
    private static extern int FillRect(IntPtr hdc, [In] ref Rect lprc, IntPtr hbr);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateSolidBrush(int colorRef);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("gdi32.dll")]
    private static extern int SetBkMode(IntPtr hdc, int mode);

    [DllImport("gdi32.dll")]
    private static extern int SetTextColor(IntPtr hdc, int colorRef);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hObject);

    [DllImport("gdi32.dll")]
    private static extern IntPtr GetStockObject(int objectIndex);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int DrawText(IntPtr hdc, string text, int textLength, ref Rect rectangle, uint format);

    [DllImport("user32.dll")]
    private static extern bool InvalidateRect(IntPtr hWnd, IntPtr rect, bool erase);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, uint command);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern nuint SetTimer(IntPtr hWnd, nuint timerId, uint elapse, IntPtr timerFunc);

    [DllImport("user32.dll")]
    private static extern bool KillTimer(IntPtr hWnd, nuint timerId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetLayeredWindowAttributes(IntPtr hWnd, uint colorKey, byte alpha, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint affinity);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowDisplayAffinity(IntPtr hWnd, out uint affinity);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmIsCompositionEnabled(out bool enabled);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadCursor(IntPtr instance, int cursorName);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint flags);
}
