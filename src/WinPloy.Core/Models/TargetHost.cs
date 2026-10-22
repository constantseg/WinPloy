using CommunityToolkit.Mvvm.ComponentModel;
using WinPloy.Core.Properties;

namespace WinPloy.Core.Models;

/// <summary>
/// Poste de la liste « Postes ciblés ». Porte le nom, qui ne change jamais, et sa joignabilité,
/// qui change dans le temps : la pastille de l'interface suit cette propriété.
/// </summary>
public sealed partial class TargetHost : ObservableObject
{
    public TargetHost(string name) => Name = name;

    public string Name { get; }

    [ObservableProperty]
    private HostAvailability _availability = HostAvailability.Unknown;

    /// <summary>Phrase affichée en infobulle : ce que la sonde a constaté.</summary>
    [ObservableProperty]
    private string _availabilityDetail = Strings.AvailabilityNotProbed;

    /// <summary>Le nom reste le libellé du poste partout où l'objet est affiché tel quel.</summary>
    public override string ToString() => Name;
}
