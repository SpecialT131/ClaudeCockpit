// AgentWindowRegistry.cs – Registry der laufenden Cockpits für den Platz des automatisch geöffneten Agentenfensters
// Stand: 2026-11-02
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Windowing;

/// <summary>Ein laufendes Cockpit in der Registry der Agentenfenster.</summary>
/// <param name="Pid">Prozessnummer des Cockpits.</param>
/// <param name="Started">Startzeit des Prozesses; ordnet die Spalten auf einem gemeinsamen freien Bildschirm.</param>
/// <param name="MainScreen">Bounds des Bildschirms, auf dem das Hauptfenster überwiegend liegt.</param>
/// <param name="AutoScreen">Bounds des freien Bildschirms mit dem automatisch geöffneten Agentenfenster, das an der
/// Spaltenaufteilung teilnimmt; sonst null.</param>
public sealed record CockpitEntry(int Pid, DateTimeOffset Started, PixelRect MainScreen, PixelRect? AutoScreen);

/// <summary>Registry der laufenden Cockpits in <see cref="DefaultPath"/> unter dem Mutex <see cref="MutexName"/>. Regeln im Kopf der Datei.</summary>
public static class AgentWindowRegistry
{
    /// <summary>Benannter Mutex, unter dem jedes Cockpit die Registry liest und schreibt.</summary>
    public const string MutexName = @"Local\ClaudeCockpit.AgentWindows";

    /// <summary><c>%LOCALAPPDATA%\ClaudeCockpit\agent-windows.json</c>.</summary>
    public static string DefaultPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeCockpit", "agent-windows.json");

    /// <summary>Größere Dateien gelten als kaputt (ein Eintrag hat etwa 150 Bytes).</summary>
    private const int MaxFileBytes = 64 * 1024;

    private const int MoveRetries = 3;
    private static readonly TimeSpan MoveRetryDelay = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan StartTolerance = TimeSpan.FromSeconds(1);
    private static ReadOnlySpan<byte> Utf8Bom => [0xEF, 0xBB, 0xBF];

    /// <summary>
    /// Ersetzt den eigenen Eintrag <paramref name="own"/>, entfernt tote Einträge (<paramref name="isAlive"/> = false) und
    /// liefert alle Einträge, geordnet nach <see cref="CockpitEntry.Started"/>, dann <see cref="CockpitEntry.Pid"/>;
    /// null, wenn der Mutex nicht binnen <paramref name="mutexWait"/> frei wird oder die Datei nicht lesbar bzw. nicht
    /// schreibbar ist. Synchron (Mutex an den Thread gebunden).
    /// </summary>
    public static IReadOnlyList<CockpitEntry>? Update(
        string path, CockpitEntry own, Func<int, DateTimeOffset, bool> isAlive, TimeSpan mutexWait)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(isAlive);
        IReadOnlyList<CockpitEntry>? result = null;
        WithMutex(mutexWait, () =>
        {
            if (!TryRead(path, out var raw, out var entries)) return;
            var updated = entries
                .Where(e => e.Pid != own.Pid)
                .Where(e => isAlive(e.Pid, e.Started))
                .Append(own)
                .OrderBy(e => e.Started).ThenBy(e => e.Pid)
                .ToArray();
            if (TryWrite(path, raw, updated)) result = updated;
        });
        return result;
    }

    /// <summary>Entfernt die Einträge mit der Nummer <paramref name="pid"/> (beim Beenden des Cockpits). Mutex nicht frei,
    /// Datei fehlt oder ist nicht les- bzw. schreibbar: nichts, keine Ausnahme. Synchron.</summary>
    public static void Remove(string path, int pid, TimeSpan mutexWait)
    {
        ArgumentNullException.ThrowIfNull(path);
        WithMutex(mutexWait, () =>
        {
            if (!TryRead(path, out var raw, out var entries) || raw is null) return;
            if (!entries.Any(e => e.Pid == pid)) return;
            TryWrite(path, raw, entries.Where(e => e.Pid != pid).OrderBy(e => e.Started).ThenBy(e => e.Pid).ToArray());
        });
    }

    /// <summary>Standardprüfung für <c>isAlive</c>: Ein Prozess mit der Nummer <paramref name="pid"/> läuft und ist um
    /// <paramref name="started"/> (± 1 s) gestartet. Startzeit nicht lesbar (Zugriff verweigert) → als lebend werten.</summary>
    public static bool IsAlive(int pid, DateTimeOffset started)
    {
        if (pid <= 0) return false;
        try
        {
            using var process = Process.GetProcessById(pid);
            DateTimeOffset start;
            try
            {
                start = new DateTimeOffset(process.StartTime.ToUniversalTime(), TimeSpan.Zero);
            }
            catch (Exception e) when (e is Win32Exception or NotSupportedException)
            {
                return true;   // läuft, aber die Startzeit ist nicht lesbar (fremder oder geschützter Prozess)
            }
            return (start - started).Duration() <= StartTolerance;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return false;   // kein Prozess mit dieser Nummer, oder er endete gerade
        }
    }

    /// <summary>Führt <paramref name="locked"/> unter dem Mutex aus (höchstens <paramref name="wait"/>; verlassen =
    /// erworben; Freigabe auf demselben Thread). Mutex nicht erhalten oder nicht zu öffnen: nichts.</summary>
    private static void WithMutex(TimeSpan wait, Action locked)
    {
        Mutex mutex;
        try
        {
            mutex = new Mutex(initiallyOwned: false, MutexName);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            return;
        }

        using (mutex)
        {
            bool owned;
            try
            {
                owned = mutex.WaitOne(wait);
            }
            catch (AbandonedMutexException)
            {
                owned = true;   // ein Cockpit endete, während es die Registry schrieb; der Mutex gehört jetzt diesem Thread
            }
            if (!owned) return;
            try
            {
                locked();
            }
            finally
            {
                mutex.ReleaseMutex();
            }
        }
    }

    /// <summary>Liest die Einträge. false nur bei einem Lesefehler (gesperrt, Zugriff verweigert, ungültiger Pfad); eine
    /// fehlende Datei liefert <paramref name="raw"/> = null und keine Einträge, eine kaputte keine Einträge.</summary>
    private static bool TryRead(string path, out byte[]? raw, out List<CockpitEntry> entries)
    {
        entries = [];
        raw = null;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > MaxFileBytes)
            {
                raw = [];   // vorhanden, aber zu groß: gilt als kaputt und wird überschrieben
                return true;
            }
            var buffer = new byte[stream.Length];
            stream.ReadExactly(buffer);
            raw = buffer;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception e) when (IsFileError(e))
        {
            return false;
        }

        ReadOnlyMemory<byte> json = raw;
        if (json.Span.StartsWith(Utf8Bom)) json = json[Utf8Bom.Length..];
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return true;
            foreach (var element in doc.RootElement.EnumerateArray())
            {
                if (TryEntry(element) is { } entry) entries.Add(entry);
            }
        }
        catch (JsonException)
        {
            entries.Clear();   // kein JSON: gilt als leer
        }
        return true;
    }

    /// <summary>Ein Eintrag der Liste; null bei falschen Typen, ungültigem Text, fehlender Startzeit oder Nummer ≤ 0.</summary>
    private static CockpitEntry? TryEntry(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;
        try
        {
            var entry = element.Deserialize<CockpitEntry>(Json.Web);
            return entry is { Pid: > 0 } && entry.Started != default ? entry : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or ArgumentException)
        {
            return null;   // falscher Typ, ungültiges Datum, einsames Ersatzzeichen oder ungültiges UTF-8 im Text
        }
    }

    /// <summary>Schreibt <paramref name="entries"/> atomar; unverändert gegenüber <paramref name="raw"/> → nichts zu tun.
    /// false bei einem Datei-Fehler (die temporäre Datei ist dann gelöscht).</summary>
    private static bool TryWrite(string path, byte[]? raw, IReadOnlyList<CockpitEntry> entries)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(entries, Json.Web);
        if (raw is not null && raw.AsSpan().SequenceEqual(bytes)) return true;
        string? tmp = null;
        try
        {
            tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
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
                    Thread.Sleep(MoveRetryDelay);   // Virenscanner, Editor oder Indexdienst halten die Datei kurz
                }
            }
        }
        catch (Exception e) when (IsFileError(e))
        {
            if (tmp is not null) TryDelete(tmp);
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
            // bleibt liegen; der nächste Lauf legt einen neuen Namen an
        }
    }
}
