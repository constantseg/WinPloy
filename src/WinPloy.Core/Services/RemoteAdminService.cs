using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;
using WinPloy.Core.Deployment;
using WinPloy.Core.Properties;

namespace WinPloy.Core.Services;

/// <summary>Geste d'administration lancé sur un poste depuis le menu contextuel.</summary>
public enum RemoteAdminAction
{
    /// <summary>Bureau à distance.</summary>
    Rdp,

    /// <summary>Partage administratif C$ dans l'Explorateur.</summary>
    AdminShare,

    /// <summary>Assistance à distance Windows.</summary>
    Assistance,

    /// <summary>Session PowerShell distante, par le même canal WinRM que le déploiement.</summary>
    PowerShell,
}

/// <summary>Programme à lancer et ses arguments, un par élément : jamais une ligne de commande.</summary>
public sealed record RemoteAdminCommand(string FileName, IReadOnlyList<string> Arguments);

/// <summary>
/// Lance les outils d'administration de Windows sur un poste. Rien n'est réinventé ici : chaque
/// action se résume à passer les bons arguments au programme natif qui fait déjà le travail.
///
/// La construction de la commande est séparée du lancement pour pouvoir être vérifiée par les
/// tests sans rien exécuter. Les libellés des actions appartiennent à l'interface, pas ici.
/// </summary>
public static class RemoteAdminService
{
    // Nom de poste NetBIOS ou DNS. Le nom vient de l'Active Directory ou de la saisie : tout ce
    // qui n'est pas un nom est refusé avant de construire la moindre commande.
    private static readonly Regex HostNamePattern = new(@"^[A-Za-z0-9][A-Za-z0-9._-]*$", RegexOptions.Compiled);

    public static bool IsValidHostName(string? host)
        => host is { Length: > 0 } name
            && name.Length <= 253
            && (HostNamePattern.IsMatch(name) || IPAddress.TryParse(name, out _));

    /// <summary>
    /// Commande à lancer pour ce poste. <paramref name="userName"/> est le compte réglé dans
    /// WinPloy, ou null pour le contexte courant ; seule la session PowerShell l'exploite.
    /// </summary>
    public static RemoteAdminCommand Build(RemoteAdminAction action, string host, WinRmOptions winrm, string? userName)
    {
        if (!IsValidHostName(host))
        {
            throw new ArgumentException(string.Format(Strings.AdminHostNameInvalid, host), nameof(host));
        }

        return action switch
        {
            RemoteAdminAction.Rdp => new RemoteAdminCommand("mstsc.exe", [$"/v:{host}"]),
            RemoteAdminAction.AdminShare => new RemoteAdminCommand("explorer.exe", [$@"\\{host}\c$"]),
            RemoteAdminAction.Assistance => new RemoteAdminCommand("msra.exe", ["/offerra", host]),
            RemoteAdminAction.PowerShell => new RemoteAdminCommand(
                "powershell.exe",
                ["-NoExit", "-NoProfile", "-Command", EnterSession(host, winrm, userName)]),
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };
    }

    /// <summary>
    /// Lance la commande. <c>ArgumentList</c> fait citer chaque argument par .NET et aucun
    /// interpréteur de commandes n'intervient ; un échec remonte en exception plutôt que dans une
    /// boîte de dialogue du système, pour partir dans le journal de WinPloy.
    /// </summary>
    public static void Launch(RemoteAdminCommand command)
    {
        var info = new ProcessStartInfo(command.FileName) { UseShellExecute = false };
        foreach (var argument in command.Arguments)
        {
            info.ArgumentList.Add(argument);
        }
        using var process = Process.Start(info);
    }

    /// <summary>
    /// Expression <c>Enter-PSSession</c>, en un seul argument. Elle reprend les réglages WinRM de
    /// WinPloy : la session ouverte à la main est exactement celle qu'emprunte un déploiement.
    ///
    /// Le mot de passe n'apparaît jamais : c'est <c>Get-Credential</c>, dans la fenêtre native, qui
    /// le demande, avec le compte déjà rempli.
    /// </summary>
    private static string EnterSession(string host, WinRmOptions winrm, string? userName)
    {
        var parts = new List<string> { $"Enter-PSSession -ComputerName {Literal(host)} -Port {winrm.Port}" };
        if (winrm.UseSsl)
        {
            parts.Add("-UseSSL");
            if (winrm.SkipCertificateCheck)
            {
                parts.Add("-SessionOption (New-PSSessionOption -SkipCACheck -SkipCNCheck)");
            }
        }
        if (!string.IsNullOrWhiteSpace(userName))
        {
            var message = string.Format(Strings.AdminCredentialPrompt, userName, host);
            parts.Add($"-Credential (Get-Credential -UserName {Literal(userName)} -Message {Literal(message)})");
        }
        return string.Join(" ", parts);
    }

    /// <summary>Littéral PowerShell entre apostrophes, comme <c>ConvertTo-Literal</c> dans RemoteAction.ps1.</summary>
    internal static string Literal(string value) => "'" + value.Replace("'", "''") + "'";
}
