// CentralMutex.cs – benannter Mutex der Zentrale: höchstens eine Zentrale je Benutzer (bzw. je Prüf-Ordner der Statusdateien)
// Stand: 2026-11-20
namespace ClaudeCockpit.App.Platform;

internal static class CentralMutex
{
    /// <summary>Legt den Mutex <paramref name="name"/> an, wenn es ihn noch nicht gibt: dann das Handle (bis Dispose bzw.
    /// Prozessende), sonst null. Wartet nie.</summary>
    /// <exception cref="WaitHandleCannotBeOpenedException">ein gleichnamiges Objekt anderer Art</exception>
    /// <exception cref="UnauthorizedAccessException">kein Zugriff auf das Objekt</exception>
    /// <exception cref="System.IO.IOException">Fehler von Windows beim Anlegen</exception>
    /// <exception cref="ArgumentException">ungültiger Name</exception>
    public static IDisposable? TryAcquire(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        var mutex = new Mutex(initiallyOwned: false, name, out var createdNew);
        if (createdNew) return mutex;
        mutex.Dispose();
        return null;
    }
}
