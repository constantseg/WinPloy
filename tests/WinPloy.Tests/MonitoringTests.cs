using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using WinPloy.Core.Deployment;
using WinPloy.Core.Models;
using WinPloy.Core.Services;

namespace WinPloy.Tests;

/// <summary>
/// Écouteur sur la boucle locale : un port réellement ouvert, puis réellement fermé, sans réseau
/// ni domaine.
/// </summary>
internal sealed class LocalPort : IDisposable
{
    private readonly TcpListener _listener;

    public LocalPort()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
    }

    public int Port { get; }

    public void Dispose() => _listener.Stop();
}

internal sealed class ProbeCollector : IProgress<HostProbeUpdate>
{
    public ConcurrentBag<HostProbeUpdate> Updates { get; } = [];

    /// <summary>Collecte synchrone : un Progress&lt;T&gt; rapporterait en différé, donc sans garantie pour le test.</summary>
    public void Report(HostProbeUpdate value) => Updates.Add(value);
}

public class TcpProbeTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    [Fact]
    public async Task IsOpenAsync_OpenPort_IsTrue()
    {
        using var port = new LocalPort();

        Assert.True(await TcpProbe.IsOpenAsync("127.0.0.1", port.Port, Timeout, CancellationToken.None));
    }

    [Fact]
    public async Task IsOpenAsync_ClosedPort_IsFalse()
    {
        int closed;
        using (var port = new LocalPort())
        {
            closed = port.Port;
        }

        Assert.False(await TcpProbe.IsOpenAsync("127.0.0.1", closed, Timeout, CancellationToken.None));
    }

    [Fact]
    public async Task IsOpenAsync_CancelledToken_IsFalseAndDoesNotThrow()
    {
        using var port = new LocalPort();
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();

        Assert.False(await TcpProbe.IsOpenAsync("127.0.0.1", port.Port, Timeout, stop.Token));
    }

    /// <summary>La version bloquante sert toujours au traitement d'un poste : son comportement ne change pas.</summary>
    [Fact]
    public void IsOpen_StillAnswersSynchronously()
    {
        using var port = new LocalPort();

        Assert.True(TcpProbe.IsOpen("127.0.0.1", port.Port, Timeout, CancellationToken.None));
    }
}

public class HostProbeTests
{
    [Fact]
    public async Task ProbeAsync_WinRmPortOpen_IsOnline()
    {
        using var port = new LocalPort();
        var winrm = new WinRmOptions(port.Port, false, false);

        var result = await HostProbe.ProbeAsync("127.0.0.1", winrm, HostProbe.DefaultTimeout, CancellationToken.None);

        Assert.Equal(HostAvailability.Online, result.Availability);
        Assert.Contains(winrm.Label, result.Detail);
    }

    [Fact]
    public async Task ProbeAsync_WinRmPortClosed_DoesNotClaimOnline()
    {
        int closed;
        using (var port = new LocalPort())
        {
            closed = port.Port;
        }

        var result = await HostProbe.ProbeAsync("127.0.0.1", new WinRmOptions(closed, false, false), HostProbe.DefaultTimeout, CancellationToken.None);

        // Le repli dépend de la réponse au ping de la machine qui exécute les tests : les deux
        // issues sont correctes, pas la troisième.
        Assert.NotEqual(HostAvailability.Online, result.Availability);
        Assert.Contains(result.Availability, new[] { HostAvailability.WinRmClosed, HostAvailability.Offline });
        Assert.NotEmpty(result.Detail);
    }

    /// <summary>Les phrases de l'infobulle suivent la langue de l'interface.</summary>
    [Fact]
    public async Task ProbeAsync_Detail_FollowsTheInterfaceLanguage()
    {
        using var port = new LocalPort();
        var winrm = new WinRmOptions(port.Port, false, false);

        var french = await HostProbe.ProbeAsync("127.0.0.1", winrm, HostProbe.DefaultTimeout, CancellationToken.None);
        Assert.StartsWith("WinRM joignable", french.Detail);
        Assert.Equal("Test en cours…", HostProbe.ProbingDetail);

        await TestCultureAsync("en-US", async () =>
        {
            var english = await HostProbe.ProbeAsync("127.0.0.1", winrm, HostProbe.DefaultTimeout, CancellationToken.None);
            Assert.StartsWith("WinRM reachable", english.Detail);
            Assert.Equal("Testing…", HostProbe.ProbingDetail);
        });
    }

    private static async Task TestCultureAsync(string culture, Func<Task> action)
    {
        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
        try
        {
            await action();
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previous;
        }
    }
}

public class HostMonitorTests
{
    [Fact]
    public async Task RefreshAsync_ReportsOneResultPerHost()
    {
        using var port = new LocalPort();
        var collector = new ProbeCollector();

        await HostMonitor.RefreshAsync(
            ["127.0.0.1", "127.0.0.2"],
            new WinRmOptions(port.Port, false, false),
            TimeSpan.FromSeconds(2),
            collector,
            CancellationToken.None);

        Assert.Equal(2, collector.Updates.Count);
        Assert.Contains(collector.Updates, u => u.Host == "127.0.0.1" && u.Result.Availability == HostAvailability.Online);
        Assert.Contains(collector.Updates, u => u.Host == "127.0.0.2");
    }

    [Fact]
    public async Task RefreshAsync_NoHost_DoesNothing()
    {
        var collector = new ProbeCollector();

        await HostMonitor.RefreshAsync([], WinRmOptions.Default, TimeSpan.FromSeconds(1), collector, CancellationToken.None);

        Assert.Empty(collector.Updates);
    }

    [Fact]
    public async Task RefreshAsync_Cancelled_Throws()
    {
        var collector = new ProbeCollector();
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => HostMonitor.RefreshAsync(
            ["PC1"],
            WinRmOptions.Default,
            TimeSpan.FromSeconds(1),
            collector,
            stop.Token));
    }
}

public class TargetHostTests
{
    [Fact]
    public void NewTargetHost_IsUnknown_AndKeepsItsNameAsLabel()
    {
        var host = new TargetHost("PC1");

        Assert.Equal("PC1", host.Name);
        Assert.Equal("PC1", host.ToString());
        Assert.Equal(HostAvailability.Unknown, host.Availability);
        Assert.Equal("État non encore testé.", host.AvailabilityDetail);
    }
}
