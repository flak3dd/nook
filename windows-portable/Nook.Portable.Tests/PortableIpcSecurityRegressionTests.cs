using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Nook.Core.Models;
using Nook.Portable.Core;
using Xunit;

namespace Nook.Portable.Tests;

public sealed class PortableIpcSecurityRegressionTests
{
    private static string PipeName() => $"n{Guid.NewGuid():N}"[..21];

    [Fact]
    public void ListProjection_ContainsOnlyFoldersAndCounts_AndSupportsCliSummary()
    {
        var document = new VaultDocument
        {
            Notes =
            [
                new NoteItem
                {
                    Title = "private-title-marker",
                    Body = "private-body-marker",
                    Folder = " production ",
                    Secrets = [new SecretEntry { Label = "private-label-marker", Value = "private-value-marker" }]
                },
                new NoteItem { Title = "another-private-title", Folder = null }
            ],
            QuickLaunchItems = [new QuickLaunchItem { Title = "private-endpoint-title", Address = "private-endpoint-address" }]
        };

        var json = JsonSerializer.Serialize(PortableIpcListProjection.Create(document));
        Assert.DoesNotContain("private-", json);
        using var parsed = JsonDocument.Parse(json);
        Assert.Equal(new[] { "notes", "quickLaunchItems" }, parsed.RootElement.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal(new[] { "folder" }, parsed.RootElement.GetProperty("notes")[0].EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Empty(parsed.RootElement.GetProperty("quickLaunchItems")[0].EnumerateObject());

        // Existing non-JSON CLI deserializes as VaultDocument and counts/groups these fields.
        var summary = JsonSerializer.Deserialize<VaultDocument>(json)!;
        Assert.Equal(2, summary.Notes.Count);
        Assert.Equal("production", summary.Notes[0].NormalizedFolder);
        Assert.Null(summary.Notes[1].NormalizedFolder);
        Assert.Single(summary.QuickLaunchItems);
    }

    [Fact]
    public async Task LivePipe_RoundTripsUtf8AndRejectsOversizedRequest()
    {
        var name = PipeName();
        var handled = 0;
        using var server = new PortableIpcServer(name, request =>
        {
            Interlocked.Increment(ref handled);
            return PortableIpcResponse.Success(new { request.Target });
        });
        server.Start();

        var response = await Task.Run(() => PortableIpcClient.TrySend(name, new PortableIpcRequest { Action = "ping", Target = "🍵 東京" }, 3000));
        Assert.NotNull(response);
        Assert.True(response.Ok);
        Assert.Equal("🍵 東京", JsonDocument.Parse(response.PayloadJson!).RootElement.GetProperty("Target").GetString());

        using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await client.ConnectAsync(3000, timeout.Token);
        var oversized = Enumerable.Repeat((byte)'x', PortableIpcProtocol.MaxRequestFrameBytes + 1).ToArray();
        await client.WriteAsync(oversized, timeout.Token);
        await client.FlushAsync(timeout.Token);
        using var reader = new StreamReader(client, Encoding.UTF8, false, 4096, leaveOpen: true);
        var failure = JsonSerializer.Deserialize<PortableIpcResponse>((await reader.ReadLineAsync(timeout.Token))!);
        Assert.NotNull(failure);
        Assert.False(failure.Ok);
        Assert.Contains("oversized", failure.Error!);
        Assert.Equal(1, Volatile.Read(ref handled));
    }

    [Fact]
    public async Task OversizedServerResponse_IsReplacedWithSmallFailure()
    {
        var name = PipeName();
        using var server = new PortableIpcServer(name, _ => new PortableIpcResponse
        {
            Ok = true,
            PayloadJson = new string('s', PortableIpcProtocol.MaxResponseFrameBytes + 1)
        });
        server.Start();

        var response = await Task.Run(() => PortableIpcClient.TrySend(name, new PortableIpcRequest { Action = "test" }, 3000));
        Assert.NotNull(response);
        Assert.False(response.Ok);
        Assert.Contains("size limit", response.Error!);
        Assert.Null(response.PayloadJson);
    }

    [Fact]
    public async Task Client_RejectsOversizedResponseFromUntrustedPipePeer()
    {
        var name = PipeName();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var peer = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var peerTask = Task.Run(async () =>
        {
            try
            {
                await peer.WaitForConnectionAsync(timeout.Token);
                using var reader = new StreamReader(peer, Encoding.UTF8, false, 4096, leaveOpen: true);
                await reader.ReadLineAsync(timeout.Token);
                var chunk = Enumerable.Repeat((byte)'x', 16 * 1024).ToArray();
                for (var written = 0; written <= PortableIpcProtocol.MaxResponseFrameBytes; written += chunk.Length)
                    await peer.WriteAsync(chunk, timeout.Token);
                await peer.WriteAsync(new byte[] { (byte)'\n' }, timeout.Token);
                await peer.FlushAsync(timeout.Token);
            }
            catch (IOException) { /* The client closes as soon as the frame exceeds its limit. */ }
        });

        var response = await Task.Run(() => PortableIpcClient.TrySend(name, new PortableIpcRequest { Action = "test" }, 3000));
        Assert.Null(response);
        await peerTask.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task DisposedServer_DoesNotSendResponseFromHandlerAlreadyInFlight()
    {
        var name = PipeName();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var server = new PortableIpcServer(name, _ =>
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(10));
            return PortableIpcResponse.Success(new { value = "revoked-secret-marker" });
        });
        server.Start();
        var client = Task.Run(() => PortableIpcClient.TrySend(name, new PortableIpcRequest { Action = "get" }, 3000));
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
            server.Dispose();
        }
        finally { release.Set(); }
        Assert.Null(await client.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void Client_DoesNotSendOversizedRequest()
    {
        var response = PortableIpcClient.TrySend(PipeName(), new PortableIpcRequest
        {
            Action = "diff-env",
            LocalContent = new string('x', PortableIpcProtocol.MaxRequestFrameBytes + 1)
        }, 100);
        Assert.Null(response);
    }
}
