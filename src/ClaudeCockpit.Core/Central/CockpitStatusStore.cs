// CockpitStatusStore.cs – Statusdateien je Cockpit schreiben, lesen, löschen; Lebendigkeit eines Eintrags
// Zweck: Jedes Cockpit
//        und die Zentrale schreiben ihre eigene Datei ‹ordner›\‹pid›-‹startMs›.json (CockpitStatusPaths) und löschen
//        sie beim Beenden; die Zentrale liest alle und entfernt tote. Kein gemeinsamer Mutex: Jeder Prozess schreibt nur
//        seine eigene Datei, und jede Datei wird als Ganzes ersetzt.
//        Write meldet sein Ergebnis als StatusWriteResult, eine nicht
//        lesbare Startzeit gilt als tot, ReadAll mit deleteDead räumt alte temporäre Dateien weg; Lesen, atomares
//        Schreiben und die Prüfung des Kontingents nutzt auch CentralQuota (internal).
// Stand: 2026-12-17
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Central;

/// <summary>Ergebnis von <see cref="CockpitStatusStore.Write"/>.</summary>
public enum StatusWriteResult
{
    /// <summary>Die Datei trägt jetzt diesen Eintrag.</summary>
    Written,

    /// <summary>Die Datei trug schon diesen Eintrag (abgesehen von <c>updated</c>); nichts geschrieben.</summary>
    Unchanged,

    /// <summary>Über <see cref="CockpitStatusStore.MaxBytes"/>; nichts geschrieben, die alte Datei bleibt.</summary>
    TooLarge,

    /// <summary>Dateifehler; nichts geschrieben, die temporäre Datei ist gelöscht.</summary>
    Failed,
}

/// <summary>Statusdateien je Cockpit. Regeln im Kopf der Datei.</summary>
public static class CockpitStatusStore
{
    /// <summary>Größere Dateien gelten als fremd oder kaputt (ein voller Eintrag hat etwa 1 KB).</summary>
    public const int MaxBytes = 65536;

    private const int MoveRetries = 3;
    private const string TempExtension = ".tmp";
    private static readonly TimeSpan MoveRetryDelay = TimeSpan.FromMilliseconds(100);
    internal static readonly TimeSpan StartTolerance = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan StaleTempAge = TimeSpan.FromMinutes(1);
    private static ReadOnlySpan<byte> Utf8Bom => [0xEF, 0xBB, 0xBF];

    /// <summary>Schreibt <paramref name="status"/> nach <c>‹folder›\‹pid›-‹startMs›.json</c>, wenn er sich gegenüber der
    /// Datei geändert hat (updated zählt nicht).</summary>
    public static StatusWriteResult Write(string folder, CockpitStatus status)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(status);
        if (!IsWellFormed(status))
            throw new ArgumentException("Eintrag unvollständig: Art, Zustand, Nummer > 0, Startzeit ≥ 0 und gültiges Kontingent.", nameof(status));

        var path = Path.Combine(folder, CockpitStatusPaths.FileName(status.Pid, status.Started));
        var bytes = JsonSerializer.SerializeToUtf8Bytes(status, Json.Web);
        if (bytes.Length > MaxBytes) return StatusWriteResult.TooLarge;
        if (ReadSmallFile(path) is { } raw && Parse(raw) is { } old
            && raw.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(status with { Updated = old.Updated }, Json.Web)))
            return StatusWriteResult.Unchanged;
        return TryWriteAtomic(path, bytes) ? StatusWriteResult.Written : StatusWriteResult.Failed;
    }

    /// <summary>Alle lebenden Einträge im Ordner <paramref name="folder"/>, geordnet nach Started, dann Pid; tote und
    /// temporäre Dateien älter als 1 min mit <paramref name="deleteDead"/> gelöscht.</summary>
    public static IReadOnlyList<CockpitStatus> ReadAll(string folder, Func<int, long, bool> isAlive, bool deleteDead)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(isAlive);
        string[] files;
        try
        {
            files = Directory.GetFiles(folder);
        }
        catch (Exception e) when (IsFileError(e))
        {
            return [];   // Ordner fehlt, ist eine Datei oder nicht lesbar
        }

        var result = new List<CockpitStatus>();
        foreach (var path in files)
        {
            var name = Path.GetFileName(path);
            if (!CockpitStatusPaths.TryParseFileName(name, out var pid, out var started))
            {
                if (deleteDead && IsStaleTemp(path, name)) TryDelete(path);
                continue;
            }
            if (!isAlive(pid, started))
            {
                if (deleteDead) TryDelete(path);
                continue;
            }
            if (ReadSmallFile(path) is not { } raw || Parse(raw) is not { } status) continue;
            if (status.Pid != pid || status.Started != started) continue;
            result.Add(status);
        }
        result.Sort(static (a, b) => a.Started != b.Started ? a.Started.CompareTo(b.Started) : a.Pid.CompareTo(b.Pid));
        return result;
    }

    /// <summary>Löscht <c>‹folder›\‹pid›-‹startMs›.json</c> (beim Beenden). Fehlt sie oder ist sie gesperrt: nichts.</summary>
    public static void Delete(string folder, int pid, long startedMs)
    {
        ArgumentNullException.ThrowIfNull(folder);
        TryDelete(Path.Combine(folder, CockpitStatusPaths.FileName(pid, startedMs)));
    }

    /// <summary>Standardprüfung für <c>isAlive</c>: Prozess <paramref name="pid"/> läuft und ist um
    /// <paramref name="startedMs"/> (± 1 s) gestartet. Anders als <see cref="Windowing.AgentWindowRegistry.IsAlive"/>
    /// gilt eine nicht lesbare Startzeit als tot: Ein Cockpit läuft unter demselben Benutzer und ist nie
    /// geschützt, seine Startzeit ist also immer lesbar; ist sie es nicht, gehört die Nummer einem fremden, geschützten
    /// Prozess, und das Cockpit dieser Datei ist beendet.</summary>
    public static bool IsAlive(int pid, long startedMs)
    {
        DateTimeOffset started;
        try
        {
            started = DateTimeOffset.FromUnixTimeMilliseconds(startedMs);
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
        return ProcessStartUtc(pid) is { } start && (start - started).Duration() <= StartTolerance;
    }

    /// <summary>Startzeit des Prozesses <paramref name="pid"/> in UTC; null, wenn keiner mit dieser Nummer läuft oder
    /// seine Startzeit nicht lesbar ist (Zugriff verweigert, geschützter Prozess).</summary>
    internal static DateTimeOffset? ProcessStartUtc(int pid)
    {
        if (pid <= 0) return null;
        try
        {
            using var process = Process.GetProcessById(pid);
            return new DateTimeOffset(process.StartTime.ToUniversalTime(), TimeSpan.Zero);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception
                                      or NotSupportedException)
        {
            return null;   // kein Prozess mit dieser Nummer, er endete gerade, oder die Startzeit ist nicht lesbar
        }
    }

    /// <summary>Kontingent mit einer Fenster-Liste ohne null und mit Namen (auch gegen null aus einer fremden Datei, trotz
    /// der Nullable-Angaben); gemeinsam mit <see cref="CentralQuota"/>.</summary>
    internal static bool IsValidQuota(StatusQuota quota) =>
        quota.Windows is not null && quota.Windows.All(w => w?.Name is not null);

    /// <summary>Höchstens <see cref="MaxBytes"/> aus <paramref name="path"/>; fehlt, nicht lesbar oder zu groß → null.</summary>
    internal static byte[]? ReadSmallFile(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > MaxBytes) return null;
            var buffer = new byte[stream.Length];
            stream.ReadExactly(buffer);
            return buffer;
        }
        catch (Exception e) when (IsFileError(e))
        {
            return null;
        }
    }

    /// <summary>Die Bytes ohne eine UTF-8-BOM am Anfang.</summary>
    internal static ReadOnlySpan<byte> WithoutBom(byte[] raw)
    {
        ReadOnlySpan<byte> json = raw;
        return json.StartsWith(Utf8Bom) ? json[Utf8Bom.Length..] : json;
    }

    /// <summary>Atomar wie <c>AutoTaskStore.WriteAtomic</c>, aber ohne <c>Flush(flushToDisk: true)</c>; false bei einem
    /// Dateifehler (die temporäre Datei ist dann gelöscht).</summary>
    internal static bool TryWriteAtomic(string path, byte[] bytes)
    {
        var tmp = path + "." + Guid.NewGuid().ToString("N") + TempExtension;
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);   // ohne Spülen auf die Platte (Ressourcen vor Tempo)
            }
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    File.Move(tmp, path, overwrite: true);
                    return true;
                }
                catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && attempt < MoveRetries)
                {
                    Thread.Sleep(MoveRetryDelay);   // Virenscanner, Indexdienst oder die lesende Zentrale halten die Datei kurz
                }
            }
        }
        catch (Exception e) when (IsFileError(e))
        {
            TryDelete(tmp);
            return false;
        }
    }

    /// <summary>Pflichtfelder vorhanden (auch gegen null aus einer fremden Datei, trotz der Nullable-Angaben).</summary>
    private static bool IsWellFormed(CockpitStatus status) =>
        status.Kind is not null
        && status.State is not null
        && status.Pid > 0
        && status.Started >= 0
        && (status.Quota is null || IsValidQuota(status.Quota));

    /// <summary>Eintrag aus den Bytes einer Datei (BOM überlesen); kein gültiger Eintrag → null.</summary>
    private static CockpitStatus? Parse(byte[] raw)
    {
        try
        {
            var status = JsonSerializer.Deserialize<CockpitStatus>(WithoutBom(raw), Json.Web);
            return status is not null && IsWellFormed(status) ? status : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or ArgumentException
                                      or NotSupportedException)
        {
            return null;   // kein JSON, falscher Typ, ungültiges Datum, einsames Ersatzzeichen oder ungültiges UTF-8
        }
    }

    /// <summary>Eine Datei <c>*.tmp</c>, deren Schreibzeit mehr als <see cref="StaleTempAge"/> zurückliegt.</summary>
    private static bool IsStaleTemp(string path, string name)
    {
        if (!name.EndsWith(TempExtension, StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            return DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > StaleTempAge;
        }
        catch (Exception e) when (IsFileError(e))
        {
            return false;
        }
    }

    private static bool IsFileError(Exception e) =>
        e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException
            or System.Security.SecurityException;

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (IsFileError(e))
        {
            // bleibt liegen; tote Einträge entfernt der nächste Lesevorgang mit deleteDead
        }
    }
}
