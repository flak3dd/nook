using System.Buffers;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Nook.Core.Models;

namespace Nook.Portable.Core;

public sealed class PortableIpcRequest
{
    [JsonPropertyName("action")]
    public string Action { get; set; } = string.Empty;

    [JsonPropertyName("target")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Target { get; set; }

    [JsonPropertyName("label")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Label { get; set; }

    [JsonPropertyName("vaultPath")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? VaultPath { get; set; }

    [JsonPropertyName("format")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Format { get; set; }

    [JsonPropertyName("redact")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Redact { get; set; }

    [JsonPropertyName("localContent")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LocalContent { get; set; }

    [JsonPropertyName("includeQr")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? IncludeQr { get; set; }
}

public sealed class PortableIpcResponse
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("error")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Error { get; set; }

    [JsonPropertyName("payloadJson")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PayloadJson { get; set; }

    public static PortableIpcResponse Success(object? payload = null) => new()
    {
        Ok = true,
        PayloadJson = payload is null ? null : JsonSerializer.Serialize(payload)
    };

    public static PortableIpcResponse Failure(string error) => new()
    {
        Ok = false,
        Error = error
    };
}

/// <summary>
/// A list response includes only the folder for each note and the number of endpoints.
/// Its document-shaped JSON remains compatible with the existing CLI text summary.
/// It deliberately contains no note titles, bodies, labels, secrets, or endpoint details.
/// </summary>
public static class PortableIpcListProjection
{
    public static object Create(VaultDocument document) => new
    {
        notes = document.Notes.Select(note => new { folder = note.NormalizedFolder }).ToArray(),
        quickLaunchItems = document.QuickLaunchItems.Select(_ => new { }).ToArray()
    };
}

/// <summary>
/// Protocol limits are UTF-8 bytes per newline-delimited JSON frame, excluding the newline.
/// A single connection carries one request and one response.
/// </summary>
public static class PortableIpcProtocol
{
    public const int MaxRequestFrameBytes = 256 * 1024;
    public const int MaxResponseFrameBytes = 4 * 1024 * 1024;
    internal static readonly TimeSpan ExchangeTimeout = TimeSpan.FromSeconds(15);
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly byte[] Newline = [(byte)'\n'];

    internal static async Task<string?> ReadFrameAsync(Stream stream, int maxBytes, CancellationToken cancellationToken)
    {
        using var frame = new MemoryStream();
        var buffer = new byte[4096];
        while (true)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                if (frame.Length == 0) return null;
                throw new InvalidDataException("Incomplete IPC frame.");
            }

            var newline = Array.IndexOf(buffer, (byte)'\n', 0, read);
            var count = newline < 0 ? read : newline;
            if (count > maxBytes - frame.Length) throw new InvalidDataException("IPC frame exceeds the size limit.");
            frame.Write(buffer, 0, count);
            if (newline < 0) continue;

            var length = checked((int)frame.Length);
            var bytes = frame.GetBuffer();
            if (length > 0 && bytes[length - 1] == '\r') length--;
            return StrictUtf8.GetString(bytes, 0, length);
        }
    }

    internal static byte[] SerializeFrame<T>(T value, int maxBytes)
    {
        var buffer = new LimitedBufferWriter(maxBytes);
        using var writer = new Utf8JsonWriter(buffer);
        JsonSerializer.Serialize(writer, value);
        writer.Flush();
        return buffer.ToArray();
    }

    internal static async Task WriteFrameAsync(Stream stream, byte[] frame, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await stream.WriteAsync(frame.AsMemory(), cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(Newline.AsMemory(), cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    // The serializer cannot grow an outbound frame beyond its limit. Some otherwise valid
    // near-limit frames may be rejected because Utf8JsonWriter reserves space in advance.
    private sealed class LimitedBufferWriter(int limit) : IBufferWriter<byte>
    {
        private byte[] _buffer = new byte[Math.Min(4096, limit)];
        private int _written;

        public void Advance(int count)
        {
            if (count < 0 || count > _buffer.Length - _written || count > limit - _written)
                throw new InvalidDataException("IPC frame exceeds the size limit.");
            _written += count;
        }

        public Memory<byte> GetMemory(int sizeHint = 0) { Ensure(sizeHint); return _buffer.AsMemory(_written); }
        public Span<byte> GetSpan(int sizeHint = 0) { Ensure(sizeHint); return _buffer.AsSpan(_written); }
        public byte[] ToArray() => _buffer.AsSpan(0, _written).ToArray();

        private void Ensure(int sizeHint)
        {
            if (sizeHint < 0) throw new ArgumentOutOfRangeException(nameof(sizeHint));
            sizeHint = Math.Max(sizeHint, 1);
            if (sizeHint > limit - _written) throw new InvalidDataException("IPC frame exceeds the size limit.");
            if (sizeHint <= _buffer.Length - _written) return;
            var required = _written + sizeHint;
            Array.Resize(ref _buffer, Math.Min(limit, Math.Max(required, _buffer.Length * 2)));
        }
    }
}

/// <summary>
/// Optional local named-pipe IPC for an already-unlocked portable vault. CurrentUserOnly
/// narrows the OS-user boundary; it does not authenticate the CLI, prevent pipe impersonation,
/// or protect secrets from another process running as the same user.
/// </summary>
public sealed class PortableIpcServer : IDisposable
{
    private readonly string _pipeName;
    private readonly Func<PortableIpcRequest, PortableIpcResponse> _handler;
    private readonly CancellationTokenSource _cts = new();
    private Task? _loopTask;
    private bool _disposed;

    public PortableIpcServer(string pipeName, Func<PortableIpcRequest, PortableIpcResponse> handler)
    {
        _pipeName = pipeName;
        _handler = handler;
    }

    public void Start()
    {
        if (_loopTask is not null || _disposed) return;
        var token = _cts.Token;
        _loopTask = Task.Run(() => ListenLoopAsync(token));
    }

    private async Task ListenLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.InOut,
                    maxNumberOfServerInstances: 4,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

                await server.WaitForConnectionAsync(token).ConfigureAwait(false);
                var activeServer = server;
                server = null;
                // Always schedule disposal, even when revocation races with acceptance.
                _ = Task.Run(() => HandleClientAsync(activeServer, token));
            }
            catch (OperationCanceledException)
            {
                server?.Dispose();
                break;
            }
            catch
            {
                server?.Dispose();
                try { await Task.Delay(150, token).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
            }
        }
    }

    private async Task HandleClientAsync(NamedPipeServerStream stream, CancellationToken serverToken)
    {
        using (stream)
        using (var exchange = CancellationTokenSource.CreateLinkedTokenSource(serverToken))
        {
            exchange.CancelAfter(PortableIpcProtocol.ExchangeTimeout);
            var token = exchange.Token;
            try
            {
                PortableIpcResponse resp;
                try
                {
                    var line = await PortableIpcProtocol.ReadFrameAsync(stream, PortableIpcProtocol.MaxRequestFrameBytes, token).ConfigureAwait(false);
                    if (string.IsNullOrWhiteSpace(line)) return;
                    var req = JsonSerializer.Deserialize<PortableIpcRequest>(line);
                    token.ThrowIfCancellationRequested();
                    resp = req is null ? PortableIpcResponse.Failure("Invalid IPC request.") : _handler(req);
                }
                catch (Exception ex) when (ex is InvalidDataException or JsonException or DecoderFallbackException)
                {
                    resp = PortableIpcResponse.Failure("Invalid or oversized IPC request frame.");
                }

                token.ThrowIfCancellationRequested();
                byte[] frame;
                try { frame = PortableIpcProtocol.SerializeFrame(resp, PortableIpcProtocol.MaxResponseFrameBytes); }
                catch (InvalidDataException)
                {
                    frame = PortableIpcProtocol.SerializeFrame(
                        PortableIpcResponse.Failure("IPC response exceeds the size limit."), PortableIpcProtocol.MaxResponseFrameBytes);
                }
                await PortableIpcProtocol.WriteFrameAsync(stream, frame, token).ConfigureAwait(false);
            }
            catch
            {
                // Revoked, timed out, disconnected, or otherwise invalid: do not send data.
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        // Do not synchronously wait for a handler: it may be waiting on the UI dispatcher.
        // Tokens are captured by workers; cancellation prevents writes after revocation.
        _cts.Cancel();
    }
}

public static class PortableIpcClient
{
    public static PortableIpcResponse? TrySend(string pipeName, PortableIpcRequest request, int timeoutMs = 200)
    {
        try { return TrySendAsync(pipeName, request, timeoutMs).GetAwaiter().GetResult(); }
        catch { return null; }
    }

    private static async Task<PortableIpcResponse?> TrySendAsync(string pipeName, PortableIpcRequest request, int timeoutMs)
    {
        var requestFrame = PortableIpcProtocol.SerializeFrame(request, PortableIpcProtocol.MaxRequestFrameBytes);
        using var timeout = new CancellationTokenSource(PortableIpcProtocol.ExchangeTimeout);
        using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await client.ConnectAsync(timeoutMs, timeout.Token).ConfigureAwait(false);
        await PortableIpcProtocol.WriteFrameAsync(client, requestFrame, timeout.Token).ConfigureAwait(false);
        var responseFrame = await PortableIpcProtocol.ReadFrameAsync(client, PortableIpcProtocol.MaxResponseFrameBytes, timeout.Token).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(responseFrame) ? null : JsonSerializer.Deserialize<PortableIpcResponse>(responseFrame);
    }
}
