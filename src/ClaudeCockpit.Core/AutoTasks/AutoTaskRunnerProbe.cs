// AutoTaskRunnerProbe.cs – Wer führt die Aufgaben aus? Wert runner von tasks-state
// Stand: 2026-11-17
namespace ClaudeCockpit.Core.AutoTasks;

public static class AutoTaskRunnerProbe
{
    public static AutoTaskRunnerState Decide(bool self, bool enabledHere, bool mutexFree) =>
        self ? AutoTaskRunnerState.Self
        : !mutexFree ? AutoTaskRunnerState.Other
        : enabledHere ? AutoTaskRunnerState.None
        : AutoTaskRunnerState.Off;

    /// <summary>Ist der Mutex <paramref name="mutexName"/> frei? Kurzer Versuch und sofortige Freigabe auf diesem Thread
    /// (Kopf); ein Fehler beim Öffnen gilt als belegt. Wirft nie (außer <see cref="ArgumentNullException"/>).</summary>
    public static bool IsFree(string mutexName)
    {
        ArgumentNullException.ThrowIfNull(mutexName);
        Mutex mutex;
        try
        {
            mutex = new Mutex(initiallyOwned: false, mutexName);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException
                                       or ArgumentException)
        {
            return false;
        }
        using (mutex)
        {
            bool acquired;
            try
            {
                acquired = mutex.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                acquired = true;   // der vorige Besitzer endete ohne Freigabe: jetzt gehört er diesem Thread
            }
            if (acquired) mutex.ReleaseMutex();
            return acquired;
        }
    }
}
