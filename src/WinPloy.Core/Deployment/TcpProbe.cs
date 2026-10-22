using System.Net.Sockets;

namespace WinPloy.Core.Deployment;

public static class TcpProbe
{
    /// <summary>
    /// Vrai si une connexion TCP s'ouvre avant le délai. Une annulation vaut « port fermé » :
    /// l'appelant décide ensuite s'il relaie l'annulation.
    /// </summary>
    public static async Task<bool> IsOpenAsync(string host, int port, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        using var client = new TcpClient();
        try
        {
            // Pas de retour au contexte de l'appelant : c'est ce qui rend la version synchrone
            // ci-dessous insensible au thread depuis lequel on l'appelle.
            await client.ConnectAsync(host, port, limit.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Version bloquante, pour le traitement d'un poste qui occupe déjà son propre thread.</summary>
    public static bool IsOpen(string host, int port, TimeSpan timeout, CancellationToken cancellationToken)
        => IsOpenAsync(host, port, timeout, cancellationToken).GetAwaiter().GetResult();
}
