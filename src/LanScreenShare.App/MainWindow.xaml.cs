using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LanScreenShare.Capture;
using LanScreenShare.Core;
using LanScreenShare.Core.Models;
using LanScreenShare.Diagnostics;
using LanScreenShare.Overlay;
using LanScreenShare.Transport;
using LanScreenShare.Transport.Messages;

namespace LanScreenShare.App;

public partial class MainWindow : Window
{
    private const int DefaultMessagePort = 50555;
    private const int PreviewIntervalMs = 120;
    private const int VideoSendIntervalMs = 200;
    private const int VideoJpegQuality = 85;
    private const int H264TargetFps = 8;
    private const int H264TargetBitrate = 6_000_000;
    private const int MaxTransportWidth = 2560;
    private const int MaxTransportHeight = 1440;
    private const double RemoteZoomMin = 0.5;
    private const double RemoteZoomMax = 5.0;
    private const double RemoteZoomStep = 0.1;
    private const double RemoteViewportHeightMin = 420;
    private const double RemoteViewportHeightMax = 2200;

    private readonly IAppLogger _logger;
    private readonly IOverlayWindowController _overlayController;
    private readonly DesktopFrameCaptureService _captureService;
    private readonly DesktopFrameH264Codec _frameH264Codec;
    private readonly DesktopFrameImageCodec _frameImageCodec;
    private readonly SimpleLanMessageHost _messageHost;
    private readonly SimpleLanMessageClient _messageClient;
    private readonly DispatcherTimer _capturePreviewTimer;
    private readonly ObservableCollection<string> _activityLog = [];
    private readonly ObservableCollection<string> _recentMessages = [];

    private AppRole _currentRole = AppRole.None;
    private ConnectionState _connectionState = ConnectionState.Disconnected;
    private long _nextVideoFrameSequence = 1;
    private DateTimeOffset _lastVideoFrameSentAt = DateTimeOffset.MinValue;
    private bool _isSendingVideoFrame;
    private bool _preferH264Encoding = true;
    private int _h264EncodeFailureCount;
    private int _videoSendFailureCount;
    private DateTimeOffset _remoteFpsWindowStartedAt = DateTimeOffset.MinValue;
    private int _remoteFramesInWindow;
    private int _remoteFps;
    private double _remoteViewerZoom = 1.0;
    private bool _isUpdatingRemoteZoomUi;
    private bool _isUpdatingRemoteViewportUi;
    private bool _isRemoteFocusMode;
    private GridLength _leftPanelWidthBeforeFocus = new(280);
    private GridLength _leftPanelSpacerWidthBeforeFocus = new(16);
    private WindowState _windowStateBeforeFocus = WindowState.Normal;

    public MainWindow()
    {
        InitializeComponent();

        _logger = new FileAppLogger("LanScreenShare");
        _overlayController = new NativeOverlayWindowController();
        _captureService = new DesktopFrameCaptureService();
        _frameH264Codec = new DesktopFrameH264Codec();
        _frameImageCodec = new DesktopFrameImageCodec();
        _messageHost = new SimpleLanMessageHost();
        _messageClient = new SimpleLanMessageClient();

        _capturePreviewTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(PreviewIntervalMs),
        };

        _logger.EntryWritten += LoggerOnEntryWritten;
        _messageHost.TextMessageReceived += MessageHostOnTextMessageReceived;
        _messageHost.StatusChanged += MessageHostOnStatusChanged;
        _messageClient.TextMessageReceived += MessageClientOnTextMessageReceived;
        _messageClient.VideoFrameReceived += MessageClientOnVideoFrameReceived;
        _messageClient.StatusChanged += MessageClientOnStatusChanged;
        _capturePreviewTimer.Tick += CapturePreviewTimerOnTick;

        ActivityLogListBox.ItemsSource = _activityLog;
        RecentMessagesListBox.ItemsSource = _recentMessages;

        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateRole(AppRole.None);
        UpdateConnectionState(ConnectionState.Disconnected);
        RefreshOverlayStatus();
        ApplyRemoteViewerZoom(1.0, syncSlider: true);
        ApplyRemoteViewerViewportHeight(RemoteViewerContainerBorder.Height, syncSlider: true);
        CapturePreviewStatusTextBlock.Text = "Preview is stopped.";
        RemoteViewerStatusTextBlock.Text = "Remote viewer is idle.";
        LogInfo("App", "MVP shell started.");
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _messageHost.TextMessageReceived -= MessageHostOnTextMessageReceived;
        _messageHost.StatusChanged -= MessageHostOnStatusChanged;
        _messageClient.TextMessageReceived -= MessageClientOnTextMessageReceived;
        _messageClient.VideoFrameReceived -= MessageClientOnVideoFrameReceived;
        _messageClient.StatusChanged -= MessageClientOnStatusChanged;
        _capturePreviewTimer.Tick -= CapturePreviewTimerOnTick;

        _capturePreviewTimer.Stop();
        _messageClient.Dispose();
        _messageHost.Dispose();

        if (_overlayController is IDisposable disposable)
        {
            disposable.Dispose();
        }

        _logger.EntryWritten -= LoggerOnEntryWritten;
        _logger.Dispose();
    }

    private void RoleAButton_OnClick(object sender, RoutedEventArgs e)
    {
        UpdateRole(AppRole.A);
        RemoteViewerStatusTextBlock.Text = "Remote render is for Role B.";
        LogInfo("Role", "Switched to role A.");
    }

    private void RoleBButton_OnClick(object sender, RoutedEventArgs e)
    {
        UpdateRole(AppRole.B);
        StopCapturePreview();
        CapturePreviewImage.Source = null;
        ResetRemoteViewer("Role B waiting for stream...");
        LogInfo("Role", "Switched to role B.");
    }

    private async void ListenButton_OnClick(object sender, RoutedEventArgs e)
    {
        try
        {
            await _messageHost.StartAsync(DefaultMessagePort);
            UpdateConnectionState(ConnectionState.Listening);
            LogInfo("Session", $"Role A listening on port {DefaultMessagePort}.");
        }
        catch (Exception ex)
        {
            UpdateConnectionState(ConnectionState.Faulted);
            LogWarning("Session", $"Role A listen failed: {ex.Message}");
        }
    }

    private async void ConnectButton_OnClick(object sender, RoutedEventArgs e)
    {
        var target = IpAddressTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(target))
        {
            LogWarning("Session", "Role B connect aborted because address is empty.");
            return;
        }

        UpdateConnectionState(ConnectionState.Connecting);
        var connected = await _messageClient.ConnectAsync(target, DefaultMessagePort);
        UpdateConnectionState(connected ? ConnectionState.Connected : ConnectionState.Faulted);
        LogInfo("Session", connected
            ? $"Role B connected to {target}:{DefaultMessagePort}."
            : $"Role B failed to connect to {target}:{DefaultMessagePort}.");
    }

    private async void SendMessageButton_OnClick(object sender, RoutedEventArgs e)
    {
        var content = MessageTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(content))
        {
            LogWarning("Message", "Ignored empty message.");
            return;
        }

        if (_currentRole == AppRole.B && _messageClient.IsConnected)
        {
            var sent = await _messageClient.SendTextAsync(content);
            if (sent)
            {
                AddRecentMessage("B -> A", content);
                LogInfo("Message", "B sent one message to A.");
            }
            else
            {
                LogWarning("Message", "B failed to send message to A.");
            }

            return;
        }

        ShowOverlayMessage(content, "B (local demo)");
        LogInfo("Message", "Displayed local demo message on overlay.");
    }

    private void StartPreviewButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_currentRole != AppRole.A)
        {
            CapturePreviewStatusTextBlock.Text = "Preview is intended for Role A.";
            LogWarning("Capture", "Preview start ignored because current role is not A.");
            return;
        }

        if (_capturePreviewTimer.IsEnabled)
        {
            return;
        }

        _capturePreviewTimer.Start();
        CapturePreviewStatusTextBlock.Text = "Preview is running.";
        LogInfo("Capture", "Started local desktop preview.");
    }

    private void StopPreviewButton_OnClick(object sender, RoutedEventArgs e)
    {
        StopCapturePreview();
    }

    private async void CapturePreviewTimerOnTick(object? sender, EventArgs e)
    {
        if (!_captureService.TryCapturePrimaryScreen(out var frame, out var error) || frame is null)
        {
            CapturePreviewStatusTextBlock.Text = $"Preview error: {error}";
            LogWarning("Capture", $"Preview frame capture failed: {error}");
            return;
        }

        CapturePreviewImage.Source = frame;
        CapturePreviewStatusTextBlock.Text = _messageHost.HasClient
            ? $"Preview running and streaming at {DateTime.Now:HH:mm:ss}"
            : $"Preview running at {DateTime.Now:HH:mm:ss}";

        await TrySendPreviewFrameAsync(frame);
    }

    private void StopCapturePreview()
    {
        if (_capturePreviewTimer.IsEnabled)
        {
            _capturePreviewTimer.Stop();
            LogInfo("Capture", "Stopped local desktop preview.");
        }

        CapturePreviewStatusTextBlock.Text = "Preview is stopped.";
    }

    private void RefreshOverlayStatus()
    {
        var status = _overlayController.GetProtectionStatus();
        OverlayStatusTextBlock.Text = status.Summary;
        OverlayStatusDetailsTextBlock.Text = status.Details ?? string.Empty;
    }

    private void UpdateRole(AppRole role)
    {
        _currentRole = role;
        CurrentRoleTextBlock.Text = RoleDisplay.ToDisplayName(_currentRole);
    }

    private void UpdateConnectionState(ConnectionState state)
    {
        _connectionState = state;
        ConnectionStateTextBlock.Text = _connectionState.ToString();
    }

    private void LoggerOnEntryWritten(object? sender, LogEntry entry)
    {
        Dispatcher.Invoke(() =>
        {
            _activityLog.Insert(0, $"{entry.Timestamp:HH:mm:ss} [{entry.Level}] {entry.Category}: {entry.Message}");
            TrimCollection(_activityLog, 14);
        });
    }

    private void LogInfo(string category, string message) =>
        _logger.Log(AppLogLevel.Information, category, message);

    private void LogWarning(string category, string message) =>
        _logger.Log(AppLogLevel.Warning, category, message);

    private void MessageHostOnTextMessageReceived(object? sender, TextMessagePacket packet)
    {
        Dispatcher.Invoke(() =>
        {
            ShowOverlayMessage(packet.Message.Content, "B");
            LogInfo("Message", "A received one message from B.");
        });
    }

    private void MessageHostOnStatusChanged(object? sender, string status)
    {
        Dispatcher.Invoke(() =>
        {
            LogInfo("Host", status);

            if (status.Contains("connected", StringComparison.OrdinalIgnoreCase))
            {
                UpdateConnectionState(ConnectionState.Connected);
                return;
            }

            if (status.Contains("disconnected", StringComparison.OrdinalIgnoreCase) && _messageHost.IsListening)
            {
                UpdateConnectionState(ConnectionState.Listening);
            }
        });
    }

    private void MessageClientOnTextMessageReceived(object? sender, TextMessagePacket packet)
    {
        Dispatcher.Invoke(() =>
        {
            AddRecentMessage("A -> B", packet.Message.Content, packet.Message.CreatedAt.ToLocalTime());
            LogInfo("Message", "B received one message from A.");
        });
    }

    private void MessageClientOnVideoFrameReceived(object? sender, VideoFramePacket packet)
    {
        BitmapSource? frame = null;
        string? decodeError = null;
        var decoded = false;

        if (string.Equals(packet.Encoding, VideoFrameEncodings.H264, StringComparison.OrdinalIgnoreCase))
        {
            decoded = _frameH264Codec.TryDecodeFrame(packet.Payload, packet.Width, packet.Height, out frame, out decodeError);
        }
        else if (string.Equals(packet.Encoding, VideoFrameEncodings.Jpeg, StringComparison.OrdinalIgnoreCase))
        {
            decoded = _frameImageCodec.TryDecodeImage(packet.Payload, out frame, out decodeError);
        }
        else
        {
            Dispatcher.Invoke(() =>
            {
                RemoteViewerStatusTextBlock.Text = $"Unsupported encoding: {packet.Encoding}.";
            });
        }

        if (!decoded || frame is null)
        {
            if (!string.IsNullOrWhiteSpace(decodeError))
            {
                Dispatcher.Invoke(() =>
                {
                    RemoteViewerStatusTextBlock.Text = $"Decode failed: {decodeError}";
                });
                LogWarning("Video", $"B failed to decode incoming frame ({packet.Encoding}): {decodeError}");
            }

            return;
        }

        UpdateRemoteFpsWindow(DateTimeOffset.Now);
        Dispatcher.Invoke(() =>
        {
            RemoteViewerImage.Source = frame;
            RemoteViewerStatusTextBlock.Text =
                $"Receiving {packet.Width}x{packet.Height}, {_remoteFps} fps, {packet.Encoding}, seq {packet.SequenceId}.";
        });
    }

    private void MessageClientOnStatusChanged(object? sender, string status)
    {
        Dispatcher.Invoke(() =>
        {
            LogInfo("Client", status);

            if (status.StartsWith("Connected", StringComparison.OrdinalIgnoreCase))
            {
                UpdateConnectionState(ConnectionState.Connected);
                RemoteViewerStatusTextBlock.Text = "Connected. Waiting for first frame...";
                return;
            }

            if (status.StartsWith("Disconnected", StringComparison.OrdinalIgnoreCase))
            {
                UpdateConnectionState(ConnectionState.Disconnected);
                ResetRemoteViewer("Disconnected from host.");
            }
        });
    }

    private async Task TrySendPreviewFrameAsync(BitmapSource frame)
    {
        if (_currentRole != AppRole.A || !_messageHost.HasClient || _isSendingVideoFrame)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        if ((now - _lastVideoFrameSentAt).TotalMilliseconds < VideoSendIntervalMs)
        {
            return;
        }

        _isSendingVideoFrame = true;
        try
        {
            var transportFrame = PrepareTransportFrame(frame);
            byte[]? payload = null;
            string? encodeError = null;
            var encoding = VideoFrameEncodings.H264;

            if (_preferH264Encoding)
            {
                if (_frameH264Codec.TryEncodeFrame(transportFrame, H264TargetFps, H264TargetBitrate, out payload, out encodeError) &&
                    payload is not null)
                {
                    _h264EncodeFailureCount = 0;
                }
                else
                {
                    _h264EncodeFailureCount++;
                    LogWarning("Video", $"A failed to encode H.264 frame: {encodeError}");
                    if (_h264EncodeFailureCount >= 3)
                    {
                        _preferH264Encoding = false;
                        LogWarning("Video", "H.264 encoding failed repeatedly; switched to JPEG fallback for compatibility.");
                    }
                }
            }

            if (payload is null)
            {
                if (!_frameImageCodec.TryEncodeJpeg(transportFrame, VideoJpegQuality, out payload, out encodeError) || payload is null)
                {
                    LogWarning("Video", $"A failed to encode JPEG fallback frame: {encodeError}");
                    return;
                }

                encoding = VideoFrameEncodings.Jpeg;
            }

            var packet = new VideoFramePacket(
                SequenceId: _nextVideoFrameSequence++,
                CapturedAt: DateTimeOffset.UtcNow,
                Width: transportFrame.PixelWidth,
                Height: transportFrame.PixelHeight,
                Encoding: encoding,
                Payload: payload);

            if (await _messageHost.SendVideoFrameAsync(packet))
            {
                _lastVideoFrameSentAt = now;
                _videoSendFailureCount = 0;
            }
            else
            {
                _videoSendFailureCount++;
                if (_videoSendFailureCount % 10 == 0)
                {
                    LogWarning("Video", $"A failed to send video frame {packet.SequenceId} ({encoding}, {payload.Length} bytes).");
                }
            }
        }
        finally
        {
            _isSendingVideoFrame = false;
        }
    }

    private static BitmapSource PrepareTransportFrame(BitmapSource source)
    {
        var width = source.PixelWidth;
        var height = source.PixelHeight;
        if (width <= 0 || height <= 0)
        {
            return source;
        }

        var scaleX = (double)MaxTransportWidth / width;
        var scaleY = (double)MaxTransportHeight / height;
        var scale = Math.Min(1.0, Math.Min(scaleX, scaleY));
        if (scale >= 0.999)
        {
            return source;
        }

        var transformed = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        transformed.Freeze();
        return transformed;
    }

    private void UpdateRemoteFpsWindow(DateTimeOffset now)
    {
        if (_remoteFpsWindowStartedAt == DateTimeOffset.MinValue)
        {
            _remoteFpsWindowStartedAt = now;
            _remoteFramesInWindow = 0;
            _remoteFps = 0;
        }

        _remoteFramesInWindow++;
        if ((now - _remoteFpsWindowStartedAt).TotalSeconds >= 1)
        {
            _remoteFps = _remoteFramesInWindow;
            _remoteFramesInWindow = 0;
            _remoteFpsWindowStartedAt = now;
        }
    }

    private void ResetRemoteViewer(string status)
    {
        RemoteViewerImage.Source = null;
        RemoteViewerStatusTextBlock.Text = status;
        _remoteFpsWindowStartedAt = DateTimeOffset.MinValue;
        _remoteFramesInWindow = 0;
        _remoteFps = 0;
    }


    private void RemoteZoomSlider_OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingRemoteZoomUi)
        {
            return;
        }

        ApplyRemoteViewerZoom(e.NewValue, syncSlider: false);
    }

    private void RemoteZoomOutButton_OnClick(object sender, RoutedEventArgs e) =>
        ApplyRemoteViewerZoom(_remoteViewerZoom - RemoteZoomStep, syncSlider: true);

    private void RemoteZoomResetButton_OnClick(object sender, RoutedEventArgs e) =>
        ApplyRemoteViewerZoom(1.0, syncSlider: true);

    private void RemoteZoomInButton_OnClick(object sender, RoutedEventArgs e) =>
        ApplyRemoteViewerZoom(_remoteViewerZoom + RemoteZoomStep, syncSlider: true);

    private void RemoteViewportHeightSlider_OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingRemoteViewportUi)
        {
            return;
        }

        ApplyRemoteViewerViewportHeight(e.NewValue, syncSlider: false);
    }

    private void RemoteFocusModeButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (!_isRemoteFocusMode)
        {
            _isRemoteFocusMode = true;
            _windowStateBeforeFocus = WindowState;
            _leftPanelWidthBeforeFocus = LeftPanelColumn.Width;
            _leftPanelSpacerWidthBeforeFocus = LeftPanelSpacerColumn.Width;

            TopBannerBorder.Visibility = Visibility.Collapsed;
            LeftSidebarPanel.Visibility = Visibility.Collapsed;
            LeftPanelColumn.Width = new GridLength(0);
            LeftPanelSpacerColumn.Width = new GridLength(0);
            MessageDemoBorder.Visibility = Visibility.Collapsed;
            CapturePreviewSection.Visibility = Visibility.Collapsed;
            ActivityLogSection.Visibility = Visibility.Collapsed;

            WindowState = WindowState.Maximized;
            var viewportHeight = Math.Max(680, SystemParameters.WorkArea.Height - 120);
            ApplyRemoteViewerViewportHeight(viewportHeight, syncSlider: true);
            RemoteFocusModeButton.Content = "Exit Focus";
            return;
        }

        _isRemoteFocusMode = false;
        TopBannerBorder.Visibility = Visibility.Visible;
        LeftSidebarPanel.Visibility = Visibility.Visible;
        LeftPanelColumn.Width = _leftPanelWidthBeforeFocus;
        LeftPanelSpacerColumn.Width = _leftPanelSpacerWidthBeforeFocus;
        MessageDemoBorder.Visibility = Visibility.Visible;
        CapturePreviewSection.Visibility = Visibility.Visible;
        ActivityLogSection.Visibility = Visibility.Visible;
        WindowState = _windowStateBeforeFocus;
        ApplyRemoteViewerViewportHeight(RemoteViewportHeightSlider.Value, syncSlider: true);
        RemoteFocusModeButton.Content = "Focus Mode";
    }

    private void RemoteViewerScrollViewer_OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        var delta = e.Delta > 0 ? RemoteZoomStep : -RemoteZoomStep;
        ApplyRemoteViewerZoom(_remoteViewerZoom + delta, syncSlider: true);
        e.Handled = true;
    }

    private void ApplyRemoteViewerZoom(double zoom, bool syncSlider)
    {
        var clamped = Math.Clamp(zoom, RemoteZoomMin, RemoteZoomMax);
        _remoteViewerZoom = clamped;

        if (RemoteViewerScaleTransform is null || RemoteZoomPercentTextBlock is null || RemoteZoomSlider is null)
        {
            return;
        }

        RemoteViewerScaleTransform.ScaleX = clamped;
        RemoteViewerScaleTransform.ScaleY = clamped;
        RemoteZoomPercentTextBlock.Text = $"{clamped * 100:0}%";

        if (syncSlider)
        {
            _isUpdatingRemoteZoomUi = true;
            RemoteZoomSlider.Value = clamped;
            _isUpdatingRemoteZoomUi = false;
        }
    }

    private void ApplyRemoteViewerViewportHeight(double height, bool syncSlider)
    {
        var clamped = Math.Clamp(height, RemoteViewportHeightMin, RemoteViewportHeightMax);
        if (RemoteViewerContainerBorder is null || RemoteViewportHeightTextBlock is null || RemoteViewportHeightSlider is null)
        {
            return;
        }

        RemoteViewerContainerBorder.Height = clamped;
        RemoteViewportHeightTextBlock.Text = $"{clamped:0} px";

        if (syncSlider)
        {
            _isUpdatingRemoteViewportUi = true;
            RemoteViewportHeightSlider.Value = clamped;
            _isUpdatingRemoteViewportUi = false;
        }
    }

    private void ShowOverlayMessage(string content, string source)
    {
        var message = new OverlayMessage(content, DateTimeOffset.Now, source);
        _overlayController.ShowMessage(message);
        RefreshOverlayStatus();
        AddRecentMessage(source, content, message.ReceivedAt);
    }

    private void AddRecentMessage(string source, string text, DateTimeOffset? timestamp = null)
    {
        var time = timestamp ?? DateTimeOffset.Now;
        var preview = $"{time:HH:mm:ss} {source}: {text}";
        _recentMessages.Insert(0, preview);
        TrimCollection(_recentMessages, 6);
    }

    private static void TrimCollection(ObservableCollection<string> items, int maxCount)
    {
        while (items.Count > maxCount)
        {
            items.RemoveAt(items.Count - 1);
        }
    }
}


