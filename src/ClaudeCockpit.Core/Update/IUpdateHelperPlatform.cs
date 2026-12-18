// IUpdateHelperPlatform.cs – die Windows-Seite des Hilfsprogramms cockpit-update.exe
// Stand: 2026-12-17
namespace ClaudeCockpit.Core.Update;

public interface IUpdateHelperPlatform
{
    /// <summary><c>%LOCALAPPDATA%</c>.</summary>
    string LocalAppData { get; }

    /// <summary><c>%LOCALAPPDATA%\ClaudeCockpit\logs</c>.</summary>
    string LogsFolder { get; }

    /// <summary>Prozess-Id und Startzeit (Unix-ms) des Helfers selbst.</summary>
    UpdateProcessRef Self { get; }

    DateTimeOffset Now { get; }

    /// <summary>Hält den Mutex bis <c>Dispose</c>; null, wenn ein anderer ihn schon hält.</summary>
    IDisposable? TryHoldMutex(string name);

    /// <summary>Ob ein Mutex dieses Namens existiert (jemand hält ein Handle).</summary>
    bool MutexExists(string name);

    /// <summary>Öffnet eine Datei zum Lesen mit <c>FileShare.Read</c>; null bei Fehler.</summary>
    Stream? OpenShared(string path);

    /// <summary>Startet <paramref name="exe"/> ohne Shell und wartet; der Exit-Code oder null bei Zeitgrenze.</summary>
    int? RunAndWait(string exe, IReadOnlyList<string> args, TimeSpan timeout);

    /// <summary>Startet <paramref name="exe"/> ohne Shell, ohne zu warten; null, wenn es nicht startete.</summary>
    UpdateProcessRef? Start(string exe, IReadOnlyList<string> args, string workingDirectory);

    /// <summary>Dateiversion von <paramref name="path"/> oder null.</summary>
    UpdateVersion? FileVersion(string path);

    /// <summary>Ob <c>‹cockpitsDir›\‹pid›-*.json</c> (die Statusdatei dieses Prozesses) existiert.</summary>
    bool StatusFileExists(string cockpitsDir, int pid);

    /// <summary>Ob der Prozess mit dieser Kennung und Startzeit noch läuft.</summary>
    bool IsAlive(int pid, long startedMs);

    /// <summary>Schickt den Schließ-Befehl (<c>CentralUpdateClose</c> bei <paramref name="central"/>, sonst <c>UpdateClose</c>) per PostMessage an
    /// das Fenster <paramref name="hwnd"/>, wenn es dem Prozess <paramref name="pid"/> gehört; false, wenn nicht gesendet.</summary>
    bool SendClose(long hwnd, int pid, bool central);

    void Sleep(TimeSpan span);

    void DeleteFile(string path);

    /// <summary>Zeigt eine MessageBox: Fehlersymbol bei <paramref name="isError"/>, sonst Informationssymbol.</summary>
    void ShowMessage(string text, bool isError);

    /// <summary>Schreibt eine Zeile ins Protokoll des Helfers (die Plattform setzt die Uhrzeit davor).</summary>
    void Log(string line);
}
