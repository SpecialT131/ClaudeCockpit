// SerialRelay.cs – Übergabe in Reihenfolge an genau einen Verbraucher auf dem Thread-Pool
// Zweck: Ein Thread im Hintergrundmodus (ArtifactCatalogService) gibt Protokollzeilen und Nachrichten an die Seite ab, ohne
//        selbst eine geteilte Sperre zu halten (Kopf von LowPriorityThread.cs): Post reiht ein (ConcurrentQueue) und startet
//        einen Verbraucher auf dem Thread-Pool (normale Priorität), wenn keiner läuft. Der Verbraucher arbeitet der Reihe nach
//        ab; so erreichen die Zeilen eines Laufs das Protokoll in der Reihenfolge, in der sie entstanden, und die Nachrichten den Dispatcher ebenso.
// Stand: 2026-11-19
using System.Collections.Concurrent;

namespace ClaudeCockpit.Core.Logging;

public sealed class SerialRelay<T>
{
    private readonly ConcurrentQueue<T> _queue = new();
    private readonly Action<T> _handler;
    private int _draining;   // 1 = ein Verbraucher läuft

    /// <param name="handler">Verarbeitet einen Eintrag auf dem Thread-Pool, nie zwei zugleich. Vertrag: Der Rückruf fängt seine
    /// Fehler selbst (und schreibt sie bei Bedarf ins Protokoll); was er wirft, wird ohne Spur verworfen, die Übergabe läuft
    /// mit dem nächsten Eintrag weiter.</param>
    public SerialRelay(Action<T> handler) => _handler = handler ?? throw new ArgumentNullException(nameof(handler));

    /// <summary>Nur für Tests: läuft im Verbraucher, wenn die Schlange leer ist, unmittelbar vor der Freigabe (ein Post darin
    /// trifft genau die Lücke, die das erneute Nachsehen schließt).</summary>
    internal Action? BeforeRelease { get; init; }

    /// <summary>Reiht <paramref name="item"/> ein; startet einen Verbraucher, wenn keiner läuft. Wirft nie (außer ohne Speicher).</summary>
    public void Post(T item)
    {
        _queue.Enqueue(item);
        if (Interlocked.CompareExchange(ref _draining, 1, 0) == 0)
            ThreadPool.UnsafeQueueUserWorkItem(static relay => relay.Drain(), this, preferLocal: false);
    }

    private void Drain()
    {
        while (true)
        {
            while (_queue.TryDequeue(out var item))
            {
                try
                {
                    _handler(item);
                }
                catch
                {
                    // Kopf: ein Fehler des Rückrufs hält die übrigen Einträge nicht auf
                }
            }
            BeforeRelease?.Invoke();
            // Voller Zaun: erst freigeben, dann die Schlange noch einmal ansehen.
            Interlocked.Exchange(ref _draining, 0);
            if (_queue.IsEmpty || Interlocked.CompareExchange(ref _draining, 1, 0) != 0) return;
        }
    }
}
