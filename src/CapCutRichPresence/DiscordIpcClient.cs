using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CapCutRichPresence;

internal sealed class DiscordActivity
{
    [JsonPropertyName("type")]
    public int Type { get; init; } = 0;

    [JsonPropertyName("details")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Details { get; init; }

    [JsonPropertyName("state")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? State { get; init; }

    [JsonPropertyName("timestamps")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DiscordTimestamps? Timestamps { get; init; }
}

internal sealed class DiscordTimestamps
{
    [JsonPropertyName("start")]
    public long? Start { get; init; }
}

internal sealed class DiscordIpcClient :
    IAsyncDisposable
{
    private const int OpcodeHandshake = 0;
    private const int OpcodeFrame = 1;
    private const int OpcodeClose = 2;
    private const int OpcodePing = 3;
    private const int OpcodePong = 4;

    private readonly SemaphoreSlim _ioLock =
        new(1, 1);

    private NamedPipeClientStream? _pipe;

    public bool IsConnected =>
        _pipe is { IsConnected: true };

    public async Task<bool> ConnectAsync(
        string applicationId,
        CancellationToken cancellationToken)
    {
        await _ioLock.WaitAsync(
            cancellationToken);

        try
        {
            await DisposePipeAsync();

            for (var i = 0; i < 10; i++)
            {
                cancellationToken
                    .ThrowIfCancellationRequested();

                var pipe =
                    new NamedPipeClientStream(
                        ".",
                        $"discord-ipc-{i}",
                        PipeDirection.InOut,
                        PipeOptions.Asynchronous);

                try
                {
                    await pipe.ConnectAsync(
                        250,
                        cancellationToken);

                    var handshake =
                        JsonSerializer.Serialize(
                            new
                            {
                                v = 1,
                                client_id =
                                    applicationId
                            });

                    await WritePacketAsync(
                        pipe,
                        OpcodeHandshake,
                        handshake,
                        cancellationToken);

                    var ready =
                        await ReadPacketAsync(
                            pipe,
                            cancellationToken);

                    if (ready.Opcode != OpcodeFrame ||
                        !PayloadIsReady(
                            ready.Payload))
                    {
                        await pipe.DisposeAsync();
                        continue;
                    }

                    _pipe = pipe;
                    return true;
                }
                catch (OperationCanceledException)
                {
                    await pipe.DisposeAsync();
                    throw;
                }
                catch
                {
                    await pipe.DisposeAsync();
                }
            }

            return false;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task<bool> SetActivityAsync(
        DiscordActivity? activity,
        CancellationToken cancellationToken)
    {
        await _ioLock.WaitAsync(
            cancellationToken);

        try
        {
            if (_pipe is not
                { IsConnected: true } pipe)
            {
                return false;
            }

            var nonce =
                Guid.NewGuid().ToString();

            var payload =
                JsonSerializer.Serialize(
                    new
                    {
                        cmd = "SET_ACTIVITY",
                        args = new
                        {
                            pid =
                                Environment.ProcessId,
                            activity
                        },
                        nonce
                    });

            try
            {
                await WritePacketAsync(
                    pipe,
                    OpcodeFrame,
                    payload,
                    cancellationToken);

                return await ReadUntilNonceAsync(
                    pipe,
                    nonce,
                    cancellationToken);
            }
            catch
            {
                await DisposePipeAsync();
                return false;
            }
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _ioLock.WaitAsync();

        try
        {
            await DisposePipeAsync();
        }
        finally
        {
            _ioLock.Release();
            _ioLock.Dispose();
        }
    }

    private static bool PayloadIsReady(
        string payload)
    {
        try
        {
            using var json =
                JsonDocument.Parse(payload);

            var root = json.RootElement;

            return root.TryGetProperty(
                       "evt",
                       out var evt)
                   && evt.GetString()?.Equals(
                       "READY",
                       StringComparison.OrdinalIgnoreCase)
                   == true;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<bool>
        ReadUntilNonceAsync(
            NamedPipeClientStream pipe,
            string nonce,
            CancellationToken cancellationToken)
    {
        for (var i = 0; i < 20; i++)
        {
            var packet =
                await ReadPacketAsync(
                    pipe,
                    cancellationToken);

            if (packet.Opcode == OpcodePing)
            {
                await WritePacketAsync(
                    pipe,
                    OpcodePong,
                    packet.Payload,
                    cancellationToken);

                continue;
            }

            if (packet.Opcode == OpcodeClose)
                return false;

            if (packet.Opcode != OpcodeFrame)
                continue;

            try
            {
                using var json =
                    JsonDocument.Parse(
                        packet.Payload);

                var root = json.RootElement;

                if (root.TryGetProperty(
                        "evt",
                        out var evt)
                    && evt.GetString()?.Equals(
                        "ERROR",
                        StringComparison.OrdinalIgnoreCase)
                    == true)
                {
                    return false;
                }

                if (root.TryGetProperty(
                        "nonce",
                        out var responseNonce)
                    && responseNonce.GetString()
                    == nonce)
                {
                    return true;
                }
            }
            catch
            {
            }
        }

        return false;
    }

    private static async Task WritePacketAsync(
        Stream stream,
        int opcode,
        string payload,
        CancellationToken cancellationToken)
    {
        var body =
            Encoding.UTF8.GetBytes(payload);

        var header = new byte[8];

        BinaryPrimitives
            .WriteInt32LittleEndian(
                header.AsSpan(0, 4),
                opcode);

        BinaryPrimitives
            .WriteInt32LittleEndian(
                header.AsSpan(4, 4),
                body.Length);

        await stream.WriteAsync(
            header.AsMemory(),
            cancellationToken);

        await stream.WriteAsync(
            body.AsMemory(),
            cancellationToken);

        await stream.FlushAsync(
            cancellationToken);
    }

    private static async Task<
        (int Opcode, string Payload)>
        ReadPacketAsync(
            Stream stream,
            CancellationToken cancellationToken)
    {
        var header = new byte[8];

        await ReadExactlyAsync(
            stream,
            header,
            cancellationToken);

        var opcode =
            BinaryPrimitives
                .ReadInt32LittleEndian(
                    header.AsSpan(0, 4));

        var length =
            BinaryPrimitives
                .ReadInt32LittleEndian(
                    header.AsSpan(4, 4));

        if (length < 0 ||
            length > 1024 * 1024)
        {
            throw new InvalidDataException(
                $"Discord IPC devolvió un tamaño inválido: {length}");
        }

        var body = new byte[length];

        await ReadExactlyAsync(
            stream,
            body,
            cancellationToken);

        return (
            opcode,
            Encoding.UTF8.GetString(body));
    }

    private static async Task ReadExactlyAsync(
        Stream stream,
        byte[] buffer,
        CancellationToken cancellationToken)
    {
        var offset = 0;

        while (offset < buffer.Length)
        {
            var read =
                await stream.ReadAsync(
                    buffer.AsMemory(offset),
                    cancellationToken);

            if (read == 0)
            {
                throw new EndOfStreamException(
                    "Discord cerró la conexión IPC.");
            }

            offset += read;
        }
    }

    private async Task DisposePipeAsync()
    {
        if (_pipe is null)
            return;

        try
        {
            await _pipe.DisposeAsync();
        }
        catch
        {
        }
        finally
        {
            _pipe = null;
        }
    }
}
