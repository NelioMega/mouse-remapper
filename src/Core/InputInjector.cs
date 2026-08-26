using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using MouseRemapper.Native;

namespace MouseRemapper.Core;

/// <summary>
/// Envoie les entrées de remplacement, sur un thread dédié.
///
/// Pourquoi un thread à part ? Parce qu'un hook WH_MOUSE_LL est appelé sur le thread qui
/// l'a installé, et que Windows lui accorde un budget de quelques centaines de millisecondes
/// (LowLevelHooksTimeout) avant de le désactiver purement et simplement. Appeler SendInput
/// depuis le callback rentre en plus dans le hook de façon réentrante : c'est le classique
/// « l'appli se fige et la souris devient inutilisable ».
///
/// Ici, le callback se contente de déposer un lot d'INPUT dans la file et rend la main tout
/// de suite. Ce thread-ci fait l'appel bloquant.
/// </summary>
internal sealed class InputInjector : IDisposable
{
    private static readonly int InputSize = Marshal.SizeOf<Win32.INPUT>();

    private readonly BlockingCollection<Win32.INPUT[]> _queue =
        new(new ConcurrentQueue<Win32.INPUT[]>(), boundedCapacity: 512);

    private readonly Thread _worker;

    /// <summary>
    /// Ce qui part réellement chez Windows. Remplaçable pour que les tests puissent vérifier
    /// les entrées produites sans bombarder la machine de vrais clics.
    /// </summary>
    private readonly Func<Win32.INPUT[], uint> _send;

    /// <summary>Passe à zéro quand tout ce qui a été déposé est parti chez Windows.</summary>
    private int _pending;
    private readonly ManualResetEventSlim _drained = new(true);

    public InputInjector(Func<Win32.INPUT[], uint>? send = null)
    {
        _send = send ?? (batch => Win32.SendInput((uint)batch.Length, batch, InputSize));

        _worker = new Thread(Pump)
        {
            IsBackground = true,
            Name = "MouseRemapper.Injector",
            // Au-dessus du normal : une entrée en retard se voit tout de suite à l'écran.
            Priority = ThreadPriority.AboveNormal
        };
        _worker.Start();
    }

    /// <summary>Dépose un lot. Ne bloque jamais : si la file déborde, on jette le plus récent.</summary>
    public void Enqueue(Win32.INPUT[] batch)
    {
        if (batch.Length == 0) return;

        Interlocked.Increment(ref _pending);
        _drained.Reset();

        if (_queue.IsAddingCompleted || !_queue.TryAdd(batch))
        {
            // File pleine (ou arrêt en cours) : mieux vaut perdre un clic que figer la souris.
            if (Interlocked.Decrement(ref _pending) == 0) _drained.Set();
        }
    }

    private void Pump()
    {
        try
        {
            foreach (var batch in _queue.GetConsumingEnumerable())
            {
                try
                {
                    var sent = _send(batch);
                    if (sent != batch.Length)
                    {
                        // Cas courant : une fenêtre élevée a le focus, l'UIPI nous bloque.
                        Debug.WriteLine($"SendInput a refusé {batch.Length - sent} entrée(s), " +
                                        $"erreur {Marshal.GetLastWin32Error()}.");
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Injection : {ex}");
                }
                finally
                {
                    if (Interlocked.Decrement(ref _pending) == 0) _drained.Set();
                }
            }
        }
        catch (ObjectDisposedException) { /* arrêt normal */ }
        catch (InvalidOperationException) { /* arrêt normal */ }
    }

    /// <summary>Attend que la file soit vide. Sert avant de quitter, pour ne pas laisser une touche enfoncée.</summary>
    public void Flush(TimeSpan timeout) => _drained.Wait(timeout);

    public void Dispose()
    {
        try { _queue.CompleteAdding(); } catch (ObjectDisposedException) { }
        _worker.Join(TimeSpan.FromSeconds(1));
        _queue.Dispose();
        _drained.Dispose();
    }
}
