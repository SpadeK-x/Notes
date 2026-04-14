using System.Net;
using System.Net.Sockets;
using System.Text;
using LanScreenShare.Core.Models;
using LanScreenShare.Transport.Messages;

namespace LanScreenShare.Transport;

public sealed class SimpleLanMessageHost : IDisposable
{
    private readonly object _syncRoot = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    private TcpListener? _listener;
    private TcpClient? _client;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoopTask;

    public event EventHandler<string>? MessageReceived;
    public event EventHandler<TextMessagePacket>? TextMessageReceived;
    public event EventHandler<VideoFramePacket>? VideoFrameReceived;
    public event EventHandler<string>? StatusChanged;

    public bool IsListening
    {
        get
        {
            lock (_syncRoot)
            {
                return _listener is not null;
            }
        }
    }

    public bool HasClient
    {
        get
        {
            lock (_syncRoot)
            {
                return _client is { Connected: true };
            }
        }
    }

    public async Task StartAsync(int port, CancellationToken cancellationToken = default)
    {
        lock (_syncRoot)
        {
            if (_listener is not null)
            {
                return;
            }

            _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _listener = new TcpListener(IPAddress.Any, port);
            _listener.Start();
        }

        RaiseStatus($"Host listening on port {port}.");

        _acceptLoopTask = AcceptLoopAsync(_cts!.Token);
        await Task.CompletedTask;
    }

    public Task<bool> SendAsync(string text, CancellationToken cancellationToken = default) =>
        SendTextAsync(text, cancellationToken);

    public Task<bool> SendTextAsync(string text, CancellationToken cancellationToken = default) =>
        SendEnvelopeAsync(PacketLineProtocol.CreateTextMessageEnvelope(text, "A"), cancellationToken);

    public Task<bool> SendVideoFrameAsync(VideoFramePacket frame, CancellationToken cancellationToken = default) =>
        SendEnvelopeAsync(PacketLineProtocol.CreateVideoFrameEnvelope(frame), cancellationToken);

    private async Task<bool> SendEnvelopeAsync(PacketEnvelope envelope, CancellationToken cancellationToken)
    {
        TcpClient? client;
        lock (_syncRoot)
        {
            client = _client;
        }

        if (client is null || !client.Connected)
        {
            return false;
        }

        await _sendLock.WaitAsync(cancellationToken);
        try
        {
            var stream = client.GetStream();
            using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true)
            {
                AutoFlush = true,
            };
            await writer.WriteLineAsync(PacketLineProtocol.SerializeEnvelope(envelope));
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            _sendLock.Release();
        }
    }

    public void Dispose()
    {
        CancellationTokenSource? cts;
        TcpListener? listener;
        TcpClient? client;

        lock (_syncRoot)
        {
            cts = _cts;
            listener = _listener;
            client = _client;

            _cts = null;
            _listener = null;
            _client = null;
        }

        try
        {
            cts?.Cancel();
        }
        catch
        {
        }

        try
        {
            client?.Close();
        }
        catch
        {
        }

        try
        {
            listener?.Stop();
        }
        catch
        {
        }

        _sendLock.Dispose();
    }

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient? acceptedClient = null;
            try
            {
                var listener = _listener;
                if (listener is null)
                {
                    return;
                }

                acceptedClient = await listener.AcceptTcpClientAsync(cancellationToken);
                acceptedClient.NoDelay = true;

                TcpClient? previousClient;
                lock (_syncRoot)
                {
                    previousClient = _client;
                    _client = acceptedClient;
                }

                try
                {
                    previousClient?.Close();
                }
                catch
                {
                }

                RaiseStatus($"Viewer connected: {acceptedClient.Client.RemoteEndPoint}");
                _ = ReceiveLoopAsync(acceptedClient, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (Exception ex)
            {
                RaiseStatus($"Host accept loop error: {ex.Message}");
                if (acceptedClient is not null)
                {
                    try
                    {
                        acceptedClient.Close();
                    }
                    catch
                    {
                    }
                }
            }
        }
    }

    private async Task ReceiveLoopAsync(TcpClient client, CancellationToken cancellationToken)
    {
        try
        {
            using var reader = new StreamReader(client.GetStream(), Encoding.UTF8, leaveOpen: true);
            while (!cancellationToken.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(cancellationToken);
                if (line is null)
                {
                    break;
                }

                if (!TryHandleLine(line))
                {
                    var packet = new TextMessagePacket(new TextMessage(line, DateTimeOffset.UtcNow, "B"));
                    MessageReceived?.Invoke(this, line);
                    TextMessageReceived?.Invoke(this, packet);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            RaiseStatus($"Host receive loop error: {ex.Message}");
        }
        finally
        {
            lock (_syncRoot)
            {
                if (ReferenceEquals(_client, client))
                {
                    _client = null;
                }
            }

            try
            {
                client.Close();
            }
            catch
            {
            }

            RaiseStatus("Viewer disconnected.");
        }
    }

    private bool TryHandleLine(string line)
    {
        if (!PacketLineProtocol.TryParseEnvelope(line, out var envelope) || envelope is null)
        {
            return false;
        }

        if (PacketLineProtocol.TryDeserializeTextMessage(envelope, out var textPacket) && textPacket is not null)
        {
            MessageReceived?.Invoke(this, textPacket.Message.Content);
            TextMessageReceived?.Invoke(this, textPacket);
            return true;
        }

        if (PacketLineProtocol.TryDeserializeVideoFrame(envelope, out var videoPacket) && videoPacket is not null)
        {
            VideoFrameReceived?.Invoke(this, videoPacket);
            return true;
        }

        RaiseStatus($"Host received unsupported packet type: {envelope.Type}");
        return true;
    }

    private void RaiseStatus(string message) => StatusChanged?.Invoke(this, message);
}
