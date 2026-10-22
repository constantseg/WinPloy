using System.Net.NetworkInformation;
using WinPloy.Core.Deployment;
using WinPloy.Core.Models;
using WinPloy.Core.Properties;

namespace WinPloy.Core.Services;

/// <summary>Ce que la sonde a constaté sur un poste : l'état de la pastille et sa phrase d'infobulle.</summary>
public sealed record HostProbeResult(HostAvailability Availability, string Detail);

/// <summary>Résultat rapporté pour un poste pendant une passe de surveillance.</summary>
public sealed record HostProbeUpdate(string Host, HostProbeResult Result);

/// <summary>
/// Test de joignabilité d'un poste : port WinRM d'abord, ping ensuite.
///
/// L'ordre n'est pas indifférent. Le port WinRM est la seule joignabilité qui permette de déployer,
/// et c'est donc lui qui décide du vert. Le ping ne sert qu'à qualifier l'échec : un poste qui
/// répond au ping sans ouvrir WinRM est allumé mais inutilisable en l'état — pare-feu ou GPO — ce
/// qui ne se corrige pas du tout comme un poste éteint.
/// </summary>
public static class HostProbe
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(2);

    /// <summary>Infobulle d'un poste pendant son test, dans la langue de l'interface.</summary>
    public static string ProbingDetail => Strings.AvailabilityProbing;

    public static async Task<HostProbeResult> ProbeAsync(string host, WinRmOptions winrm, TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (await TcpProbe.IsOpenAsync(host, winrm.Port, timeout, cancellationToken))
        {
            return new HostProbeResult(HostAvailability.Online, string.Format(Strings.AvailabilityOnline, winrm.Label));
        }

        cancellationToken.ThrowIfCancellationRequested();
        return await RespondsToPingAsync(host, timeout)
            ? new HostProbeResult(HostAvailability.WinRmClosed, string.Format(Strings.AvailabilityWinRmClosed, winrm.Label))
            : new HostProbeResult(HostAvailability.Offline, Strings.AvailabilityOffline);
    }

    /// <summary>
    /// Le ping porte son propre délai et n'est pas annulable : son résultat est simplement ignoré
    /// si l'opération a été annulée entre-temps, ce qui coûte au pire la durée du délai.
    /// </summary>
    private static async Task<bool> RespondsToPingAsync(string host, TimeSpan timeout)
    {
        using var ping = new Ping();
        try
        {
            var reply = await ping.SendPingAsync(host, (int)timeout.TotalMilliseconds);
            return reply.Status == IPStatus.Success;
        }
        catch (Exception)
        {
            // Nom introuvable, ICMP interdit, pile réseau indisponible : le poste reste injoignable.
            return false;
        }
    }
}

/// <summary>
/// Surveillance d'une liste de postes.
///
/// Le compte rendu passe par <see cref="IProgress{T}"/>, comme le suivi d'un déploiement :
/// <c>Progress&lt;T&gt;</c> capture le contexte de synchronisation de l'appelant, donc un appel
/// venu de l'interface est rappelé sur le thread de l'interface, poste par poste, sans qu'aucune
/// attente réseau n'y ait lieu.
/// </summary>
public static class HostMonitor
{
    /// <summary>Sondes simultanées. Une liste de postes ciblés en compte rarement plus.</summary>
    public const int MaxParallelProbes = 32;

    public static async Task RefreshAsync(
        IReadOnlyList<string> hosts,
        WinRmOptions winrm,
        TimeSpan timeout,
        IProgress<HostProbeUpdate> progress,
        CancellationToken cancellationToken)
    {
        if (hosts.Count == 0)
        {
            return;
        }

        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Min(MaxParallelProbes, hosts.Count),
            CancellationToken = cancellationToken,
        };

        await Parallel.ForEachAsync(hosts, options, async (host, token) =>
        {
            var result = await HostProbe.ProbeAsync(host, winrm, timeout, token);
            progress.Report(new HostProbeUpdate(host, result));
        });
    }
}
