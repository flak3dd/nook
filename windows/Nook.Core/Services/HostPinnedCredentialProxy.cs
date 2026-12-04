using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Nook.Core.Models;

namespace Nook.Core.Services;

public sealed record ProxyPolicy(
    string Token,
    DateTimeOffset ExpiresAt,
    IReadOnlyList<string> AllowedHosts,
    bool AllowNoteEndpointHosts = false,
    bool AllowLoopbackHttp = true,
    IReadOnlyList<string>? AllowedFolders = null);

public sealed record ProxyRequestEvaluation(
    bool Allowed,
    int StatusCode,
    string? ErrorMessage,
    Uri? TargetUri,
    Dictionary<string, string> ResolvedHeaders,
    List<string> SubstitutedSecrets,
    bool SecretsResolved);

/// <summary>
/// Host-pinned, blind local HTTP credential proxy (<c>127.0.0.1</c> only).
/// <list type="bullet">
///   <item><description>Requires constant-time 256-bit <c>X-Nook-Proxy-Token</c> authentication.</description></item>
///   <item><description>Enforces session TTL expiration.</description></item>
///   <item><description>Enforces explicit host pinning and HTTPS (or explicitly pinned localhost) BEFORE resolving any <c>{{ nook://... }}</c> header placeholders.</description></item>
///   <item><description>Scrubs substituted secrets (raw, Base64, Base64Url, URL-encoded, JSON-escaped) from upstream response bodies and headers.</description></item>
///   <item><description>Disables upstream HTTP redirects so credentials cannot be redirected to unpinned hosts.</description></item>
/// </list>
/// </summary>
public static class HostPinnedCredentialProxy
{
    public const string TokenHeaderName = "X-Nook-Proxy-Token";
    public const string TargetUrlHeaderName = "X-Nook-Target-Url";
    public const string RedactionMarker = "[REDACTED_BY_NOOK_PROXY]";

    private static readonly HashSet<string> StrippedRequestHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        TokenHeaderName,
        TargetUrlHeaderName,
        "Host",
        "Connection",
        "Keep-Alive",
        "Proxy-Connection",
        "Proxy-Authenticate",
        "Proxy-Authorization",
        "Transfer-Encoding",
        "TE",
        "Trailer",
        "Upgrade",
        "Accept-Encoding",
        "Content-Length"
    };

    private static readonly HashSet<string> StrippedResponseHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Connection",
        "Keep-Alive",
        "Transfer-Encoding",
        "Content-Length",
        "Content-Encoding"
    };

    public static string GenerateProxyToken()
    {
        Span<byte> bytes = stackalloc byte[32]; // 256-bit CSPRNG token
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public static bool ValidateTokenConstantTime(string expectedToken, string? providedToken)
    {
        if (string.IsNullOrEmpty(expectedToken) || string.IsNullOrEmpty(providedToken))
        {
            return false;
        }

        // Fixed-length SHA-256 digest comparison via CryptographicOperations.FixedTimeEquals
        // avoids leaking token length or prefix timing.
        var expectedDigest = SHA256.HashData(Encoding.UTF8.GetBytes(expectedToken));
        var providedDigest = SHA256.HashData(Encoding.UTF8.GetBytes(providedToken));
        return CryptographicOperations.FixedTimeEquals(expectedDigest, providedDigest);
    }

    public static HashSet<string> ExtractNotePinnedHosts(IEnumerable<NoteItem> notes)
    {
        var hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var note in notes.Where(n => !n.IsTrashed))
        {
            foreach (var entry in note.Secrets)
            {
                if (entry.IsMaskedByDefault || string.IsNullOrWhiteSpace(entry.Value)) continue;
                var label = entry.Label.Trim().ToUpperInvariant();
                var looksLikeEndpoint = label.Contains("URL", StringComparison.Ordinal) ||
                                        label.Contains("URI", StringComparison.Ordinal) ||
                                        label.Contains("ENDPOINT", StringComparison.Ordinal) ||
                                        label.Contains("HOST", StringComparison.Ordinal) ||
                                        label.Contains("DOMAIN", StringComparison.Ordinal) ||
                                        label.Contains("SERVER", StringComparison.Ordinal);
                if (!looksLikeEndpoint) continue;

                if (TryExtractHost(entry.Value, out var host))
                {
                    hosts.Add(host);
                }
            }
        }
        return hosts;
    }

    public static ProxyRequestEvaluation EvaluateRequest(
        ProxyPolicy policy,
        IEnumerable<NoteItem> notes,
        string? targetUrl,
        IReadOnlyDictionary<string, string> headers,
        DateTimeOffset? now = null)
    {
        var ts = now ?? DateTimeOffset.UtcNow;

        // 1. TTL check BEFORE resolving any secrets
        if (ts >= policy.ExpiresAt)
        {
            return Deny(401, "Proxy session TTL has expired.");
        }

        // 2. Constant-time 256-bit token authentication BEFORE resolving any secrets
        TryGetHeaderIgnoreCase(headers, TokenHeaderName, out var providedToken);
        if (!ValidateTokenConstantTime(policy.Token, providedToken))
        {
            return Deny(401, $"Missing or invalid {TokenHeaderName} header.");
        }

        // 3. Parse destination URI
        var effectiveTarget = !string.IsNullOrWhiteSpace(targetUrl) ? targetUrl.Trim() : null;
        if (effectiveTarget is null && TryGetHeaderIgnoreCase(headers, TargetUrlHeaderName, out var hdrTarget))
        {
            effectiveTarget = hdrTarget.Trim();
        }

        if (string.IsNullOrWhiteSpace(effectiveTarget) ||
            !Uri.TryCreate(effectiveTarget, UriKind.Absolute, out var targetUri) ||
            string.IsNullOrWhiteSpace(targetUri.Host))
        {
            return Deny(400, $"Missing or invalid absolute target URL (supply {TargetUrlHeaderName} header or absolute request URI).");
        }

        if (!string.IsNullOrEmpty(targetUri.UserInfo))
        {
            return Deny(403, "Target URLs containing embedded userinfo are forbidden.");
        }

        var normalizedHost = NormalizeHost(targetUri.IdnHost);
        var scheme = targetUri.Scheme.ToLowerInvariant();
        if (scheme != "https")
        {
            var allowedHttp = scheme == "http" && policy.AllowLoopbackHttp && IsLoopbackHost(normalizedHost);
            if (!allowedHttp)
            {
                return Deny(403, $"Refusing non-HTTPS destination '{targetUri.Scheme}://{normalizedHost}'. Only HTTPS (or explicitly pinned localhost) is allowed.");
            }
        }

        // 4. Host-pinning check BEFORE resolving ANY {{ nook://... }} secret placeholders
        var allowedHosts = BuildEffectiveAllowedHosts(policy, notes, headers);
        if (allowedHosts.Count == 0 || !allowedHosts.Contains(normalizedHost))
        {
            return Deny(403, $"Destination host '{normalizedHost}' is not in the pinned host allowlist.");
        }

        // 5. All security checks passed — now resolve {{ nook://... }} placeholders inside headers
        var resolvedHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var substitutedSecrets = new List<string>();
        var notesList = notes as IList<NoteItem> ?? notes.ToList();

        foreach (var (name, value) in headers)
        {
            if (StrippedRequestHeaders.Contains(name)) continue;

            var refs = TemplateInjectionEngine.ExtractReferences(value);
            if (refs.Count == 0)
            {
                resolvedHeaders[name] = value;
                continue;
            }

            try
            {
                var rendered = TemplateInjectionEngine.Render(
                    value,
                    notesList,
                    allowMissing: false,
                    maskValues: false,
                    now: ts,
                    allowedFolders: policy.AllowedFolders);

                resolvedHeaders[name] = rendered.RenderedText;

                // Track individual resolved secret values for response scrubbing
                foreach (var r in refs)
                {
                    if (TemplateInjectionEngine.TryResolveSingleReference(
                            r.RawToken,
                            notesList,
                            ts,
                            policy.AllowedFolders,
                            out var secretVal,
                            out _,
                            out _,
                            out _) &&
                        !string.IsNullOrEmpty(secretVal))
                    {
                        substitutedSecrets.Add(secretVal);
                    }
                }
            }
            catch (TemplateInjectionException ex)
            {
                return Deny(400, ex.Message);
            }
        }

        return new ProxyRequestEvaluation(
            Allowed: true,
            StatusCode: 200,
            ErrorMessage: null,
            TargetUri: targetUri,
            ResolvedHeaders: resolvedHeaders,
            SubstitutedSecrets: substitutedSecrets.Distinct(StringComparer.Ordinal).ToList(),
            SecretsResolved: substitutedSecrets.Count > 0);
    }

    public static string ScrubSecrets(string content, IEnumerable<string> secrets)
    {
        if (string.IsNullOrEmpty(content)) return content;

        var variants = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in secrets)
        {
            if (string.IsNullOrEmpty(raw) || raw.Length < 4) continue;
            variants.Add(raw);

            var utf8 = Encoding.UTF8.GetBytes(raw);
            var b64 = Convert.ToBase64String(utf8);
            if (b64.Length >= 4) variants.Add(b64);

            var b64Url = b64.TrimEnd('=').Replace('+', '-').Replace('/', '_');
            if (b64Url.Length >= 4) variants.Add(b64Url);

            var uriEscaped = Uri.EscapeDataString(raw);
            if (uriEscaped.Length >= 4)
            {
                variants.Add(uriEscaped);
                var lowerPercent = LowercasePercentEncodings(uriEscaped);
                if (lowerPercent != uriEscaped) variants.Add(lowerPercent);
            }

            var webUrlEncoded = WebUtility.UrlEncode(raw);
            if (!string.IsNullOrEmpty(webUrlEncoded) && webUrlEncoded.Length >= 4)
            {
                variants.Add(webUrlEncoded);
                var lowerWeb = LowercasePercentEncodings(webUrlEncoded);
                if (lowerWeb != webUrlEncoded) variants.Add(lowerWeb);
            }

            var jsonEscaped = JavaScriptEncoder.Default.Encode(raw);
            if (jsonEscaped.Length >= 4) variants.Add(jsonEscaped);
        }

        if (variants.Count == 0) return content;

        var result = content;
        foreach (var candidate in variants.OrderByDescending(v => v.Length))
        {
            if (result.Contains(candidate, StringComparison.Ordinal))
            {
                result = result.Replace(candidate, RedactionMarker, StringComparison.Ordinal);
            }
        }
        return result;
    }

    public static string BuildCliCommand(IReadOnlyList<string> pinnedHosts, int ttlSeconds = 900, int port = 0, string cliBinary = "nook")
    {
        var sb = new StringBuilder();
        sb.Append(string.IsNullOrWhiteSpace(cliBinary) ? "nook" : cliBinary.Trim());
        sb.Append(" proxy");
        foreach (var h in pinnedHosts.Where(x => !string.IsNullOrWhiteSpace(x)))
        {
            sb.Append(" --allow-host ").Append(NormalizeHost(h));
        }
        if (ttlSeconds > 0)
        {
            sb.Append(" --ttl ").Append(ttlSeconds);
        }
        if (port > 0)
        {
            sb.Append(" --port ").Append(port);
        }
        return sb.ToString();
    }

    internal static bool ShouldStripResponseHeader(string headerName) =>
        StrippedResponseHeaders.Contains(headerName);

    private static HashSet<string> BuildEffectiveAllowedHosts(
        ProxyPolicy policy,
        IEnumerable<NoteItem> notes,
        IReadOnlyDictionary<string, string> headers)
    {
        var hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var h in policy.AllowedHosts)
        {
            if (TryExtractHost(h, out var normalized))
            {
                hosts.Add(normalized);
            }
        }

        if (policy.AllowNoteEndpointHosts)
        {
            var notesList = notes as IList<NoteItem> ?? notes.ToList();
            var referencedNotes = new List<NoteItem>();
            foreach (var (_, value) in headers)
            {
                foreach (var r in TemplateInjectionEngine.ExtractReferences(value))
                {
                    referencedNotes.AddRange(TemplateInjectionEngine.FindCandidateNotesForReference(r, notesList, policy.AllowedFolders));
                }
            }

            // If request references specific notes, only trust endpoints declared on those notes;
            // otherwise fall back to non-masked endpoints across allowed notes.
            var sourceNotes = referencedNotes.Count > 0 ? referencedNotes : notesList;
            foreach (var host in ExtractNotePinnedHosts(sourceNotes))
            {
                hosts.Add(host);
            }
        }

        return hosts;
    }

    private static bool TryExtractHost(string raw, out string normalizedHost)
    {
        normalizedHost = string.Empty;
        var trimmed = raw.Trim();
        if (string.IsNullOrEmpty(trimmed)) return false;

        if (trimmed.Contains("://", StringComparison.Ordinal))
        {
            if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.IdnHost))
            {
                normalizedHost = NormalizeHost(uri.IdnHost);
                return true;
            }
            return false;
        }

        if (Uri.TryCreate($"https://{trimmed}", UriKind.Absolute, out var synthetic) && !string.IsNullOrWhiteSpace(synthetic.IdnHost))
        {
            normalizedHost = NormalizeHost(synthetic.IdnHost);
            return true;
        }

        return false;
    }

    private static string NormalizeHost(string host) => host.Trim().TrimEnd('.').ToLowerInvariant();

    private static bool IsLoopbackHost(string normalizedHost) =>
        normalizedHost is "localhost" or "127.0.0.1" or "::1" or "[::1]";

    private static bool TryGetHeaderIgnoreCase(IReadOnlyDictionary<string, string> headers, string name, out string value)
    {
        foreach (var kv in headers)
        {
            if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                value = kv.Value;
                return true;
            }
        }
        value = string.Empty;
        return false;
    }

    private static string LowercasePercentEncodings(string input)
    {
        if (!input.Contains('%', StringComparison.Ordinal)) return input;
        var chars = input.ToCharArray();
        for (var i = 0; i < chars.Length - 2; i++)
        {
            if (chars[i] == '%')
            {
                chars[i + 1] = char.ToLowerInvariant(chars[i + 1]);
                chars[i + 2] = char.ToLowerInvariant(chars[i + 2]);
                i += 2;
            }
        }
        return new string(chars);
    }

    private static ProxyRequestEvaluation Deny(int statusCode, string errorMessage) => new(
        Allowed: false,
        StatusCode: statusCode,
        ErrorMessage: errorMessage,
        TargetUri: null,
        ResolvedHeaders: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
        SubstitutedSecrets: [],
        SecretsResolved: false);
}

/// <summary>
/// Loopback-only (<c>127.0.0.1</c>) async <see cref="TcpListener"/> host-pinned blind credential proxy server.
/// </summary>
public sealed class HostPinnedCredentialProxyServer : IAsyncDisposable
{
    private const int MaxRequestHeaderBytes = 64 * 1024;
    private const int MaxRequestBodyBytes = 10 * 1024 * 1024;

    private readonly VaultDocument _document;
    private readonly ProxyPolicy _policy;
    private readonly TcpListener _listener;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly CancellationTokenSource _cts = new();
    private Task? _acceptLoopTask;

    public int BoundPort { get; private set; }
    public string BaseUrl => $"http://127.0.0.1:{BoundPort}";
    public ProxyPolicy Policy => _policy;

    public HostPinnedCredentialProxyServer(
        VaultDocument document,
        ProxyPolicy policy,
        int port = 0,
        HttpMessageHandler? upstreamHandler = null)
    {
        _document = document;
        _policy = policy;
        // Strictly bind to IPv4 loopback 127.0.0.1 — NEVER 0.0.0.0 / IPAddress.Any.
        _listener = new TcpListener(IPAddress.Loopback, port);

        if (upstreamHandler is not null)
        {
            _httpClient = new HttpClient(upstreamHandler, disposeHandler: false);
            _ownsHttpClient = true;
        }
        else
        {
            var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.All,
                PooledConnectionLifetime = TimeSpan.FromMinutes(2)
            };
            _httpClient = new HttpClient(handler, disposeHandler: true);
            _ownsHttpClient = true;
        }
        _httpClient.Timeout = TimeSpan.FromSeconds(60);
    }

    public void Start()
    {
        _listener.Start();
        BoundPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptLoopTask = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    public async Task RunUntilExpiredOrCancelledAsync(CancellationToken cancellationToken)
    {
        Start();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _cts.Token);
        var remaining = _policy.ExpiresAt - DateTimeOffset.UtcNow;
        if (remaining <= TimeSpan.Zero) return;

        try
        {
            await Task.Delay(remaining, linked.Token);
        }
        catch (OperationCanceledException)
        {
            // Normal cancellation
        }
        finally
        {
            await DisposeAsync();
        }
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient? client = null;
            try
            {
                client = await _listener.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => HandleClientAsync(client, ct), ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                if (ct.IsCancellationRequested) break;
            }
            catch
            {
                client?.Dispose();
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            client.ReceiveTimeout = 15_000;
            client.SendTimeout = 15_000;
            await using var stream = client.GetStream();

            var parsed = await ReadHttpRequestAsync(stream, ct);
            if (parsed is null)
            {
                await WriteJsonErrorAsync(stream, 400, "Bad Request", "Malformed HTTP request.", ct);
                return;
            }

            var targetUrl = parsed.RequestTarget.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                            parsed.RequestTarget.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                ? parsed.RequestTarget
                : null;

            var eval = HostPinnedCredentialProxy.EvaluateRequest(_policy, _document.Notes, targetUrl, parsed.Headers);
            if (!eval.Allowed || eval.TargetUri is null)
            {
                var reason = eval.StatusCode switch
                {
                    401 => "Unauthorized",
                    403 => "Forbidden",
                    _ => "Bad Request"
                };
                await WriteJsonErrorAsync(stream, eval.StatusCode, reason, eval.ErrorMessage ?? "Request denied.", ct);
                return;
            }

            using var upstreamReq = new HttpRequestMessage(new HttpMethod(parsed.Method), eval.TargetUri);
            if (parsed.Body.Length > 0)
            {
                upstreamReq.Content = new ByteArrayContent(parsed.Body);
            }

            foreach (var (hName, hValue) in eval.ResolvedHeaders)
            {
                if (!upstreamReq.Headers.TryAddWithoutValidation(hName, hValue))
                {
                    upstreamReq.Content ??= new ByteArrayContent([]);
                    upstreamReq.Content.Headers.TryAddWithoutValidation(hName, hValue);
                }
            }

            try
            {
                using var upstreamResp = await _httpClient.SendAsync(upstreamReq, HttpCompletionOption.ResponseContentRead, ct);
                var respBytes = await upstreamResp.Content.ReadAsByteArrayAsync(ct);

                var respHeaders = new List<(string Name, string Value)>();
                foreach (var h in upstreamResp.Headers)
                {
                    if (HostPinnedCredentialProxy.ShouldStripResponseHeader(h.Key)) continue;
                    var joined = string.Join(", ", h.Value);
                    respHeaders.Add((h.Key, HostPinnedCredentialProxy.ScrubSecrets(joined, eval.SubstitutedSecrets)));
                }
                foreach (var h in upstreamResp.Content.Headers)
                {
                    if (HostPinnedCredentialProxy.ShouldStripResponseHeader(h.Key)) continue;
                    var joined = string.Join(", ", h.Value);
                    respHeaders.Add((h.Key, HostPinnedCredentialProxy.ScrubSecrets(joined, eval.SubstitutedSecrets)));
                }

                // Scrub response body (always scrub UTF-8 text payloads and any body when secrets were substituted)
                var finalBody = respBytes;
                if (eval.SubstitutedSecrets.Count > 0 && respBytes.Length > 0)
                {
                    var text = Encoding.UTF8.GetString(respBytes);
                    var scrubbed = HostPinnedCredentialProxy.ScrubSecrets(text, eval.SubstitutedSecrets);
                    if (!string.Equals(text, scrubbed, StringComparison.Ordinal))
                    {
                        finalBody = Encoding.UTF8.GetBytes(scrubbed);
                    }
                }

                await WriteRawHttpResponseAsync(
                    stream,
                    (int)upstreamResp.StatusCode,
                    upstreamResp.ReasonPhrase ?? "OK",
                    respHeaders,
                    finalBody,
                    ct);
            }
            catch (Exception ex)
            {
                var safeErr = HostPinnedCredentialProxy.ScrubSecrets(ex.Message, eval.SubstitutedSecrets);
                await WriteJsonErrorAsync(stream, 502, "Bad Gateway", $"Upstream request failed: {safeErr}", ct);
            }
        }
    }

    private sealed record ParsedHttpRequest(
        string Method,
        string RequestTarget,
        Dictionary<string, string> Headers,
        byte[] Body);

    private static async Task<ParsedHttpRequest?> ReadHttpRequestAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new List<byte>(4096);
        var chunk = new byte[4096];
        var headerEnd = -1;

        while (headerEnd < 0)
        {
            var read = await stream.ReadAsync(chunk, ct);
            if (read == 0) return null;
            for (var i = 0; i < read; i++) buffer.Add(chunk[i]);
            if (buffer.Count > MaxRequestHeaderBytes) return null;
            headerEnd = FindHeaderDelimiter(buffer);
        }

        var headerText = Encoding.ASCII.GetString(buffer.Take(headerEnd).ToArray());
        var lines = headerText.Split("\r\n", StringSplitOptions.None);
        if (lines.Length == 0) return null;

        var requestLineParts = lines[0].Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (requestLineParts.Length < 2) return null;

        var method = requestLineParts[0].Trim().ToUpperInvariant();
        var requestTarget = requestLineParts[1].Trim();

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i < lines.Length; i++)
        {
            var colon = lines[i].IndexOf(':');
            if (colon <= 0) continue;
            var key = lines[i][..colon].Trim();
            var val = lines[i][(colon + 1)..].Trim();
            headers[key] = val;
        }

        var contentLength = 0;
        if (headers.TryGetValue("Content-Length", out var clRaw) && int.TryParse(clRaw, out var parsedCl))
        {
            if (parsedCl < 0 || parsedCl > MaxRequestBodyBytes) return null;
            contentLength = parsedCl;
        }

        var bodyStart = headerEnd + 4;
        var bodyBytes = new byte[contentLength];
        var alreadyRead = Math.Min(contentLength, Math.Max(0, buffer.Count - bodyStart));
        for (var i = 0; i < alreadyRead; i++) bodyBytes[i] = buffer[bodyStart + i];

        var offset = alreadyRead;
        while (offset < contentLength)
        {
            var n = await stream.ReadAsync(bodyBytes.AsMemory(offset, contentLength - offset), ct);
            if (n == 0) break;
            offset += n;
        }

        return new ParsedHttpRequest(method, requestTarget, headers, bodyBytes);
    }

    private static int FindHeaderDelimiter(List<byte> buf)
    {
        for (var i = 0; i <= buf.Count - 4; i++)
        {
            if (buf[i] == '\r' && buf[i + 1] == '\n' && buf[i + 2] == '\r' && buf[i + 3] == '\n')
            {
                return i;
            }
        }
        return -1;
    }

    private static async Task WriteJsonErrorAsync(NetworkStream stream, int statusCode, string reason, string message, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { error = message, status = statusCode }));
        await WriteRawHttpResponseAsync(
            stream,
            statusCode,
            reason,
            [("Content-Type", "application/json; charset=utf-8")],
            body,
            ct);
    }

    private static async Task WriteRawHttpResponseAsync(
        NetworkStream stream,
        int statusCode,
        string reason,
        List<(string Name, string Value)> headers,
        byte[] body,
        CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.Append($"HTTP/1.1 {statusCode} {reason}\r\n");
        foreach (var (name, value) in headers)
        {
            var safeVal = value.Replace("\r", string.Empty).Replace("\n", string.Empty);
            sb.Append($"{name}: {safeVal}\r\n");
        }
        sb.Append($"Content-Length: {body.Length}\r\n");
        sb.Append("Connection: close\r\n\r\n");

        var headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
        await stream.WriteAsync(headerBytes, ct);
        if (body.Length > 0)
        {
            await stream.WriteAsync(body, ct);
        }
        await stream.FlushAsync(ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (!_cts.IsCancellationRequested)
        {
            _cts.Cancel();
        }
        try { _listener.Stop(); } catch { }
        if (_acceptLoopTask is not null)
        {
            try { await _acceptLoopTask.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
        }
        if (_ownsHttpClient) _httpClient.Dispose();
        _cts.Dispose();
    }
}
