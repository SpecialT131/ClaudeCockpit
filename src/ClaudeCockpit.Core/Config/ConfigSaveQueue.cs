// ConfigSaveQueue.cs – speichert einen Wert (die Farbwahl der Oberfläche) im Hintergrund; ein Lauf zur Zeit, die neueste
//                      Wahl gewinnt
// Zweck: Der Host wendet eine Wahl aus „⚙“ sofort an und
//        speichert sie danach mit ConfigStore.SaveValues – das blockiert bis 2 s (Mutex) und gehört nie auf den UI-Thread.
//        Bei einer schnellen Folge (dunkel, hell, wie Windows) soll zuletzt die neueste Wahl in config.json stehen.
// Stand: 2026-10-26
namespace ClaudeCockpit.Core.Config;

public sealed class ConfigSaveQueue
{
    private readonly Func<string, string?> _save;
    private readonly Action<string, string?, bool> _completed;
    private readonly object _gate = new();
    private string? _pending;         // der wartende Wert (null = keiner)
    private bool _running;            // ein Lauf ist auf dem Threadpool
    private TaskCompletionSource _idle;

    /// <param name="save">speichert einen Wert; null = gespeichert, sonst ein kurzer Grund (Hintergrund-Thread).</param>
    /// <param name="completed">nach jedem Speichern: Wert, Grund (null = gespeichert), ob schon ein neuerer wartet
    /// (Hintergrund-Thread).</param>
    public ConfigSaveQueue(Func<string, string?> save, Action<string, string?, bool> completed)
    {
        ArgumentNullException.ThrowIfNull(save);
        ArgumentNullException.ThrowIfNull(completed);
        _save = save;
        _completed = completed;
        _idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _idle.SetResult();   // ohne Auftrag frei
    }

    /// <summary>Wert speichern lassen (Kopf, „Ablauf“); kehrt sofort zurück.</summary>
    public void Request(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        lock (_gate)
        {
            _pending = value;
            if (_running) return;   // der laufende Lauf nimmt ihn als Nächstes
            _running = true;
            _idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        _ = Task.Run(Run);
    }

    /// <summary>Erfüllt, sobald kein Lauf mehr aktiv ist (Tests; ohne Auftrag sofort).</summary>
    public Task WhenIdle()
    {
        lock (_gate)
            return _idle.Task;
    }

    private void Run()
    {
        TaskCompletionSource idle;
        while (true)
        {
            string value;
            lock (_gate)
            {
                if (_pending is null)
                {
                    _running = false;
                    idle = _idle;
                    break;
                }
                value = _pending;
                _pending = null;
            }

            string? reason;
            try
            {
                reason = _save(value);
            }
            catch (Exception e)
            {
                reason = $"Fehler {e.GetType().Name}";
            }

            bool superseded;
            lock (_gate)
                superseded = _pending is not null;
            try
            {
                _completed(value, reason, superseded);
            }
            catch (Exception)
            {
                // verworfen: Der Rückruf meldet nur (Protokoll, Hinweis); ein Fehler dort hält die Schlange nicht an.
            }
        }
        idle.TrySetResult();
    }
}
