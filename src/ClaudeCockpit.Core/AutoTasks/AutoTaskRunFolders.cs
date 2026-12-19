// AutoTaskRunFolders.cs – Ablage der Läufe: task-runs\‹Kennung›\‹JJJJMMTT-hhmmss›\ anlegen, auflisten, aufräumen;
//                         die Datei „seen“
// Stand: 2026-12-18
using System.Globalization;

namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Laufordner unter <c>task-runs</c>. Regeln im Kopf der Datei.</summary>
public static class AutoTaskRunFolders
{
    /// <summary>Datensatz des Laufs (<see cref="AutoTaskRunRecord"/>).</summary>
    public const string RunFile = "run.json";

    /// <summary>Standardausgabe von Claude, unverändert.</summary>
    public const string OutputFile = "output.jsonl";

    /// <summary>Fehlerausgabe von Claude.</summary>
    public const string ErrorFile = "stderr.log";

    /// <summary>Leere Datei: ein Cockpit hat den Lauf gezeigt.</summary>
    public const string SeenFile = "seen";

    private const string StampFormat = "yyyyMMdd-HHmmss";
    private const int StampLength = 15;
    private const int MaxSuffix = 10_000;

    /// <summary>Legt den Ordner eines neuen Laufs an und liefert seinen vollen Pfad; wirft bei einem Datei-Fehler.</summary>
    public static string NewRunFolder(string runsRoot, string taskId, DateTimeOffset start)
    {
        var taskFolder = TaskFolder(runsRoot, taskId);
        var stamp = start.UtcDateTime.ToString(StampFormat, CultureInfo.InvariantCulture);
        for (var n = 1; n <= MaxSuffix; n++)
        {
            var candidate = Path.Combine(taskFolder, n == 1 ? stamp : $"{stamp}-{n}");
            if (Directory.Exists(candidate) || File.Exists(candidate)) continue;
            Directory.CreateDirectory(candidate);
            return candidate;
        }
        throw new IOException("Zu viele Läufe in derselben Sekunde.");   // de: Protokoll
    }

    /// <summary>Laufordner der Aufgabe, neueste zuerst (volle Pfade); fehlt der Ordner oder ist er nicht lesbar: leer.</summary>
    public static IReadOnlyList<string> ListRuns(string runsRoot, string taskId)
    {
        var taskFolder = TaskFolder(runsRoot, taskId);
        string[] folders;
        try
        {
            folders = Directory.GetDirectories(taskFolder);
        }
        catch (Exception e) when (AutoTaskStore.IsFileError(e))
        {
            return [];
        }
        return folders
            .Select(f => (Path: f, Key: SortKey(Path.GetFileName(f))))
            .Where(x => x.Key is not null)
            .OrderByDescending(x => x.Key!.Value.Stamp, StringComparer.Ordinal)
            .ThenByDescending(x => x.Key!.Value.Suffix)
            .Select(x => x.Path)
            .ToArray();
    }

    /// <summary>Löscht alle Läufe außer den <paramref name="keep"/> neuesten und den aktiven; liefert die Zahl der
    /// gelöschten Ordner.</summary>
    public static int Prune(string runsRoot, string taskId, int keep, Func<string, bool> isActive)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(keep, 1);
        ArgumentNullException.ThrowIfNull(isActive);
        var deleted = 0;
        foreach (var folder in ListRuns(runsRoot, taskId).Skip(keep))
        {
            if (isActive(folder)) continue;
            try
            {
                Directory.Delete(folder, recursive: true);
                deleted++;
            }
            catch (Exception e) when (AutoTaskStore.IsFileError(e))
            {
                // eine Datei ist offen (ein Cockpit zeigt den Lauf); beim nächsten Aufräumen wieder
            }
        }
        return deleted;
    }

    /// <summary>Hat <paramref name="runId"/> die Form eines Laufordners (JJJJMMTT-hhmmss, optional -n ab 2 ohne führende
    /// Null), dieselbe Regel wie <see cref="ListRuns"/>? Zum Prüfen und Vergleichen von Kennungen aus Anfragen –
    /// eine Kennung von außen nie zu einem Pfad machen.</summary>
    public static bool IsRunId(string? runId) => runId is not null && SortKey(runId) is not null;

    /// <summary>Start des Laufs aus seiner Kennung: der Name ist der Start in UTC auf die
    /// Sekunde (<see cref="NewRunFolder"/>), ein Zusatz -n derselben Sekunde ändert ihn nicht. Offset 0; keine Laufkennung →
    /// null. Nur vergleichen, nie zu einem Pfad machen.</summary>
    public static DateTimeOffset? StartOf(string? runId)
    {
        if (runId is null || SortKey(runId) is not { } key) return null;
        var stamp = DateTime.ParseExact(key.Stamp, StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
        return new DateTimeOffset(stamp, TimeSpan.Zero);
    }

    /// <summary>Start des Laufs <paramref name="runId"/> der Aufgabe, aber nur wenn es den Laufordner bei dieser Aufgabe gibt
    /// (<see cref="Find"/>) und der Start nicht nach <paramref name="now"/> liegt; sonst null. Ein aufgeräumter Lauf lässt sich nicht mehr erlauben (sichere Richtung).</summary>
    public static DateTimeOffset? StartOfExisting(string runsRoot, string taskId, string? runId, DateTimeOffset now)
    {
        if (StartOf(runId) is not { } start || start > now) return null;
        return Find(runsRoot, taskId, runId!) is null ? null : start;
    }

    /// <summary>Ordner des Laufs <paramref name="runId"/> der Aufgabe, nur über <see cref="ListRuns"/> und den Namen
    /// (ordinal); null, wenn es ihn nicht gibt oder die runId keine Laufkennung ist. Wirft bei ungültiger Kennung der
    /// Aufgabe <see cref="ArgumentException"/> (wie ListRuns).</summary>
    public static string? Find(string runsRoot, string taskId, string runId)
    {
        _ = TaskFolder(runsRoot, taskId);   // ungültige Kennung der Aufgabe: wirft vor jedem Plattenzugriff
        if (!IsRunId(runId)) return null;
        return ListRuns(runsRoot, taskId).FirstOrDefault(f => string.Equals(Path.GetFileName(f), runId, StringComparison.Ordinal));
    }

    /// <summary>Lesbare Datensätze der Läufe ohne Ende (neueste zuerst); unlesbare run.json zählen nicht.</summary>
    public static IReadOnlyList<AutoTaskRunRecord> Unfinished(string runsRoot, string taskId) =>
        ListRuns(runsRoot, taskId)
            .Select(AutoTaskRunRecord.Read)
            .Where(r => r is { Ended: null })
            .Select(r => r!)
            .ToArray();

    /// <summary>Löscht den Ordner der Aufgabe samt allen Läufen; true = gelöscht oder fehlte schon, false = etwas ist offen
    /// oder nicht löschbar (bleibt stehen, ohne Fehler). Nur, wenn kein Lauf mehr ohne Ende ist (Kopf).</summary>
    public static bool DeleteTask(string runsRoot, string taskId)
    {
        var folder = TaskFolder(runsRoot, taskId);
        try
        {
            if (!Directory.Exists(folder)) return true;
            Directory.Delete(folder, recursive: true);
            return true;
        }
        catch (Exception e) when (AutoTaskStore.IsFileError(e))
        {
            return false;
        }
    }

    /// <summary>Hat ein Cockpit den Lauf schon gezeigt?</summary>
    public static bool IsSeen(string runFolder)
    {
        ArgumentNullException.ThrowIfNull(runFolder);
        return File.Exists(Path.Combine(runFolder, SeenFile));
    }

    /// <summary>Legt die leere Datei <see cref="SeenFile"/> an (nie den Ordner); wirft wegen eines Datei-Fehlers nicht.</summary>
    public static void MarkSeen(string runFolder)
    {
        ArgumentNullException.ThrowIfNull(runFolder);
        try
        {
            using var _ = new FileStream(Path.Combine(runFolder, SeenFile), FileMode.OpenOrCreate, FileAccess.Write,
                                         FileShare.ReadWrite | FileShare.Delete);
        }
        catch (Exception e) when (AutoTaskStore.IsFileError(e))
        {
            // Lauf gelöscht oder kein Zugriff: nichts zu markieren
        }
    }

    private static string TaskFolder(string runsRoot, string taskId)
    {
        ArgumentNullException.ThrowIfNull(runsRoot);
        ArgumentNullException.ThrowIfNull(taskId);
        if (!AutoTask.IsValidId(taskId))
            throw new ArgumentException("Die Kennung einer Aufgabe besteht aus 8 Hex-Zeichen.", nameof(taskId));
        return Path.Combine(runsRoot, taskId);
    }

    /// <summary>Zeit und Zusatz eines Laufordners (Zusatz 1 = ohne); null bei einem fremden Namen.</summary>
    private static (string Stamp, int Suffix)? SortKey(string name)
    {
        if (name.Length < StampLength) return null;
        var stamp = name[..StampLength];
        if (!DateTime.TryParseExact(stamp, StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return null;
        if (name.Length == StampLength) return (stamp, 1);
        var rest = name[StampLength..];
        if (rest.Length < 2 || rest[0] != '-' || rest[1] == '0' || rest.AsSpan(1).ContainsAnyExceptInRange('0', '9')) return null;
        return int.TryParse(rest.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var suffix) && suffix >= 2
            ? (stamp, suffix)
            : null;
    }
}
