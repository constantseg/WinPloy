using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WinPloy.Views;

/// <summary>
/// Commande secondaire d'une entrée de menu, déclenchée par un clic droit sur l'entrée elle-même.
/// Elle reçoit le même paramètre que la commande principale (<see cref="MenuItem.CommandParameter"/>).
///
/// WPF active une entrée de menu au relâchement du bouton droit comme du gauche : laissé faire, un
/// clic droit lancerait l'action principale. Le relâchement est donc intercepté avant l'entrée
/// (événement Preview) et marqué traité, puis le menu est refermé comme après un clic ordinaire.
/// </summary>
public static class MenuItemRightClick
{
    public static readonly DependencyProperty CommandProperty = DependencyProperty.RegisterAttached(
        "Command", typeof(ICommand), typeof(MenuItemRightClick), new PropertyMetadata(null, OnCommandChanged));

    public static ICommand? GetCommand(DependencyObject element) => (ICommand?)element.GetValue(CommandProperty);

    public static void SetCommand(DependencyObject element, ICommand? value) => element.SetValue(CommandProperty, value);

    private static void OnCommandChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not MenuItem item)
        {
            return;
        }

        // Retrait puis ajout : le gestionnaire n'est jamais branché deux fois sur la même entrée.
        item.PreviewMouseRightButtonUp -= OnRightButtonUp;
        if (e.NewValue is not null)
        {
            item.PreviewMouseRightButtonUp += OnRightButtonUp;
        }
    }

    private static void OnRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        var item = (MenuItem)sender;
        if (GetCommand(item) is not { } command)
        {
            return;
        }

        e.Handled = true;

        // Commande et paramètre lus avant la fermeture : ils sont liés à la cible du menu, que la
        // fermeture peut défaire. Le menu se ferme d'abord, pour qu'une boîte de dialogue ouverte
        // par la commande ne passe pas dessous.
        var parameter = item.CommandParameter;
        CloseMenu(item);
        if (command.CanExecute(parameter))
        {
            command.Execute(parameter);
        }
    }

    private static void CloseMenu(MenuItem item)
    {
        DependencyObject? current = item;
        while (current is not null and not ContextMenu)
        {
            current = ItemsControl.ItemsControlFromItemContainer(current);
        }

        if (current is ContextMenu menu)
        {
            menu.IsOpen = false;
        }
    }
}
