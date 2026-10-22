namespace WinPloy.Core.Models;

/// <summary>État d'un poste dans le tableau « Suivi par poste ».</summary>
public static class HostStates
{
    public const string Pending = "EN ATTENTE";
    public const string Running = "EN COURS";
    public const string Ok = "OK";
    public const string Failed = "ECHEC";
    public const string Stopped = "ARRÊTÉ";

    public static bool IsActive(string state) => state is Pending or Running;

    public static bool IsFailure(string state) => state is Failed or Stopped;
}

/// <summary>
/// Joignabilité d'un poste ciblé, affichée en pastille à côté de son nom.
/// Le port WinRM est le critère : c'est la seule joignabilité qui permette de déployer. Le ping ne
/// sert qu'à distinguer un poste éteint d'un poste allumé dont WinRM est fermé.
/// </summary>
public enum HostAvailability
{
    /// <summary>Jamais testé.</summary>
    Unknown,

    /// <summary>Test en cours.</summary>
    Probing,

    /// <summary>Ni WinRM ni ping : poste éteint, débranché ou nom inconnu.</summary>
    Offline,

    /// <summary>Le poste répond au ping, mais son port WinRM est fermé.</summary>
    WinRmClosed,

    /// <summary>Port WinRM ouvert : le poste est déployable.</summary>
    Online,
}

/// <summary>Statut d'un paquet sur un poste (onglet « Détail par paquet »).</summary>
public static class ResultStatus
{
    public const string Ok = "OK";
    public const string Failed = "ECHEC";
    public const string Stopped = "ARRÊTÉ";
}

public enum DeployAction
{
    Install,
    Uninstall,
}

public enum PackageType
{
    WinGet,
    Custom,
}
