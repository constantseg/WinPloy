using System.Diagnostics;
using System.Net;
using System.Text;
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
public sealed record RemoteAdminCommand(string FileName, IReadOnlyList<string> Arguments)
{
    /// <summary>
    /// La même commande sous forme de ligne, pour être relue ou tapée à la main. Le lancement, lui,
    /// passe toujours par <see cref="Arguments"/> : cette ligne n'est jamais interprétée par WinPloy.
    /// </summary>
    public string ToCommandLine()
        => string.Join(" ", Arguments.Prepend(FileName).Select(RemoteAdminService.QuoteArgument));

    /// <summary>
    /// Texte à coller dans Win+R sur un autre poste. L'Explorateur ouvre lui-même un chemin : pour
    /// lui, le chemin seul suffit, tel qu'on le tape d'habitude (<c>\\poste\c$</c>).
    /// </summary>
    public string ToRunDialogText()
        => FileName.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) && Arguments.Count == 1
            ? RemoteAdminService.QuoteArgument(Arguments[0])
            : ToCommandLine();
}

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
    /// Actions qui se rejouent telles quelles depuis Win+R sur un autre poste. La session PowerShell
    /// en est exclue : elle dépend des réglages WinRM et du compte de cette instance de WinPloy.
    /// </summary>
    public static bool SupportsRunDialog(RemoteAdminAction action)
        => action is RemoteAdminAction.Rdp or RemoteAdminAction.AdminShare or RemoteAdminAction.Assistance;

    /// <summary>
    /// Chemin complet du programme, ou null s'il n'existe pas sur cette machine. C'est le cas de
    /// msra.exe sur Windows Server tant que la fonctionnalité « Assistance à distance » n'est pas
    /// installée : mieux vaut le savoir avant de lancer que traduire l'exception après coup.
    /// </summary>
    public static string? FindProgram(string fileName) => FindProgram(fileName, ProgramDirectories());

    internal static string? FindProgram(string fileName, IEnumerable<string> directories)
    {
        if (Path.IsPathRooted(fileName))
        {
            return File.Exists(fileName) ? fileName : null;
        }

        return directories
            .Select(directory => directory.Trim().Trim('"'))
            .Where(directory => directory.Length > 0)
            .Select(directory => Path.Combine(directory, fileName))
            .FirstOrDefault(File.Exists);
    }

    /// <summary>
    /// Dossiers où Windows cherche un programme : système, Windows, puis le PATH. Un processus
    /// 32 bits sur un Windows 64 bits voit System32 redirigé vers SysWOW64, où certains outils
    /// manquent : il passe alors par Sysnative, qui désigne le vrai System32.
    /// </summary>
    private static IEnumerable<string> ProgramDirectories()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        yield return Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess
            ? Path.Combine(windows, "Sysnative")
            : Environment.SystemDirectory;
        yield return windows;

        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            yield return directory;
        }
    }

    /// <summary>
    /// Lance la commande. <c>ArgumentList</c> fait citer chaque argument par .NET et aucun
    /// interpréteur de commandes n'intervient ; un échec remonte en exception plutôt que dans une
    /// boîte de dialogue du système, pour partir dans le journal de WinPloy.
    ///
    /// Le programme est lancé par son chemin complet quand il est trouvé : un fichier du même nom
    /// posé dans le dossier de WinPloy ne peut pas passer avant l'outil de Windows.
    /// </summary>
    public static void Launch(RemoteAdminCommand command)
    {
        var info = new ProcessStartInfo(FindProgram(command.FileName) ?? command.FileName) { UseShellExecute = false };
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

    /// <summary>
    /// Argument cité selon les règles de la ligne de commande Windows (<c>CommandLineToArgvW</c>),
    /// celles qu'applique aussi <c>ArgumentList</c> : guillemets seulement s'il le faut, et barres
    /// obliques inverses doublées devant un guillemet.
    /// </summary>
    internal static string QuoteArgument(string argument)
    {
        if (argument.Length > 0 && argument.IndexOfAny([' ', '\t', '"']) < 0)
        {
            return argument;
        }

        var quoted = new StringBuilder("\"");
        var backslashes = 0;
        foreach (var c in argument)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }

            // Devant un guillemet, les barres qui précèdent sont doublées et le guillemet échappé.
            quoted.Append('\\', c == '"' ? backslashes * 2 + 1 : backslashes).Append(c);
            backslashes = 0;
        }

        // Devant le guillemet fermant aussi, sinon la dernière barre l'échapperait.
        return quoted.Append('\\', backslashes * 2).Append('"').ToString();
    }

    /// <summary>Littéral PowerShell entre apostrophes, comme <c>ConvertTo-Literal</c> dans RemoteAction.ps1.</summary>
    internal static string Literal(string value) => "'" + value.Replace("'", "''") + "'";
}
