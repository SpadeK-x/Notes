using System.Net.Sockets;
using System.Text;
using LanScreenShare.Core.Models;
using LanScreenShare.Transport.Messages;

namespace LanScreenShare.Transport;

public sealed class SimpleLanMessageClient : IDisposable
{
    private readonly object _syncRoot = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    private TcpClient? _client;
    private CancellationTokenSource? _cts;
    private Task? _receiveLoopTask;

    public event EventHandler<string>? MessageReceived;
    public event EventHandler<TextMessagePacket>? TextMessageReceived;
    public event EventHandler<VideoFramePacket>? VideoFrameReceived;
    public event EventHandler<string>? StatusChanged;

    public bool IsConnected
    {
        get
        {
            lock (_syncRoot)
            {
                return _client is { Connected: true };
            }
        }
    }

    public async Task<bool> ConnectAsync(string address, int port, CancellationToken cancellationToken = default)
    {
        await DisconnectAsync();

        var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var client = new TcpClient
        {
            NoDelay = true,
        };

        try
        {
            await client.ConnectAsync(address, port, linkedCts.Token);
        }
        catch (Exception ex)
        {
            client.Dispose();
            linkedCts.Dispose();
            RaiseStatus($"Connect failed: {ex.Message}");
            return false;
        }

        lock (_syncRoot)
        {
            _client = client;
            _cts = linkedCts;
        }

        RaiseStatus($"Connected to {address}:{port}.");
        _receiveLoopTask = ReceiveLoopAsync(client, linkedCts.Token);
        return true;
    }

    public Task<bool> SendAsync(string text, CancellationToken cancellationToken = default) =>
        SendTextAsync(text, cancellationToken);

    public Task<bool> SendTextAsync(string text, CancellationToken cancellationToken = default) =>
        SendEnvelopeAsync(PacketLineProtocol.CreateTextMessageEnvelope(text, "B"), cancellationToken);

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

    public async Task DisconnectAsync()
    {
        CancellationTokenSource? cts;
        TcpClient? client;
        Task? receiveLoop;

        lock (_syncRoot)
        {
            cts = _cts;
            client = _client;
            receiveLoop = _receiveLoopTask;

            _cts = null;
            _client = null;
            _receiveLoopTask = null;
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

        if (receiveLoop is not null)
        {
            try
            {
                await receiveLoop;
            }
            catch
            {
            }
        }

        cts?.Dispose();
    }

    public void Dispose()
    {
        try
        {
            DisconnectAsync().GetAwaiter().GetResult();
        }
        catch
        {
        }

        _sendLock.Dispose();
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
                    var packet = new TextMessagePacket(new TextMessage(line, DateTimeOffset.UtcNow, "A"));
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
            RaiseStatus($"Client receive loop error: {ex.Message}");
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

            RaiseStatus("Disconnected from host.");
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

        RaiseStatus($"Client received unsupported packet type: {envelope.Type}");
        return true;
    }

    private void RaiseStatus(string message) => StatusChanged?.Invoke(this, message);
}
