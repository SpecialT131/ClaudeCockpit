// CockpitMutex.cs – benannter Mutex „ClaudeCockpit.Running“, den jedes laufende Cockpit bis zum Prozessende hält
// Zweck: Das Setup nennt den Namen in AppMutex. Läuft ein
//        Cockpit, bitten Setup und Deinstallation, alle Cockpits zu schließen, und beenden nichts; still brechen sie
//        mit Exit-Code 1 ab, ohne etwas zu ändern.
// Stand: 2026-11-20
using ClaudeCockpit.App.Logging;

namespace ClaudeCockpit.App.Platform;

internal static class CockpitMutex
{
    /// <summary>Name des Mutex, den das Setup in <c>AppMutex</c> prüft (installer\ClaudeCockpit.iss).</summary>
    public const string Name = "ClaudeCockpit.Running";

    private static Mutex? s_running;

    /// <summary>Öffnet bzw. erzeugt den Mutex und hält ihn bis zum Prozessende; wartet nie und wirft nie.</summary>
    public static void Acquire(FileLog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        if (s_running is not null)
            return;
        try
        {
            s_running = new Mutex(initiallyOwned: false, Name);
            log.Info($"Mutex {Name} gehalten (Setup erkennt laufende Cockpits).");
        }
        catch (Exception ex) when (ex is WaitHandleCannotBeOpenedException or UnauthorizedAccessException or System.IO.IOException)
        {
            log.Warn($"Mutex {Name} nicht angelegt ({ex.GetType().Name}: {ex.Message}); das Setup erkennt dieses Cockpit nicht.");
        }
    }
}
