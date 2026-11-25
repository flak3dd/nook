using System.Diagnostics;
using System.Net.Sockets;
using Nook.Core.Models;

namespace Nook.Core.Services;

public enum EndpointReachability
{
    Checking,
    Online,
    Offline
}

public readonly record struct EndpointHealthStatus(EndpointReachability State, int LatencyMs = 0)
{
    public static EndpointHealthStatus Checking() => new(EndpointReachability.Checking);
    public static EndpointHealthStatus Online(int ms) => new(EndpointReachability.Online, Math.Max(1, ms));
    public static EndpointHealthStatus Offline() => new(EndpointReachability.Offline);
}

public sealed class EndpointProbeService
{
    public async Task<EndpointHealthStatus> ProbeAsync(QuickLaunchItem item, int timeoutMs = 2200, CancellationToken ct = default)
    {
        var target = item.ProbeEndpoint;
        if (target is null) return EndpointHealthStatus.Offline();

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);

        using var tcp = new TcpClient();
        var sw = Stopwatch.StartNew();
        try
        {
            await tcp.ConnectAsync(target.Value.Host, target.Value.Port, cts.Token);
            sw.Stop();
            return EndpointHealthStatus.Online((int)Math.Max(1, sw.ElapsedMilliseconds));
        }
        catch
        {
            return EndpointHealthStatus.Offline();
        }
    }
}
