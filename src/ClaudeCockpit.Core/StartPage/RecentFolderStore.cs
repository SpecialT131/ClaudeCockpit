// RecentFolderStore.cs – Datei der gemeinsamen Ordnerliste unter einem benannten Mutex
// Zweck: Alle Cockpits des Benutzers teilen
//        %LOCALAPPDATA%\ClaudeCockpit\recent-folders.json (Rauchtests eine eigene Datei über --cockpit-recent-folders);
//        jedes trägt bei jedem Start von Claude seinen Ordner ein, Startseite und Sprungliste lesen sie. Nie config.json.
//        Muster: AgentWindowRegistry.Update. Format und Logik der Liste: RecentFolders.
// Stand: 2026-11-09
using System.Text;

namespace ClaudeCockpit.Core.StartPage;

/// <summary>Datei der Ordnerliste unter dem Mutex <see cref="MutexName"/>. Regeln im Kopf der
/// Datei.</summary>
public static class RecentFolderStore
{
    /// <summary>Benannter Mutex, unter dem jedes Cockpit die Ordnerliste liest, ändert und schreibt.</summary>
    public const string MutexName = @"Local\ClaudeCockpit.RecentFolders";

    private const string FileName = "recent-folders.json";
    private const int MoveRetries = 3;
    private static readonly TimeSpan MoveRetryDelay = TimeSpan.FromMilliseconds(100);
    private static ReadOnlySpan<byte> Utf8Bom => [0xEF, 0xBB, 0xBF];

    /// <summary><c>‹localAppData›\ClaudeCockpit\recent-folders.json</c>.</summary>
    public static string DefaultPath(string localAppData)
    {
        ArgumentNullException.ThrowIfNull(localAppData);
        return Path.Combine(localAppData, "ClaudeCockpit", FileName);
    }

    /// <summary>Die Liste aus <paramref name="path"/>, ohne Mutex; fehlt, nicht lesbar, kaputt oder zu groß → leer.</summary>
    public static IReadOnlyList<RecentFolder> Read(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return TryRead(path, out _, out var folders) ? folders : [];
    }

    /// <summary>
    /// Liest die Liste unter dem Mutex <see cref="MutexName"/>, wendet <paramref name="change"/> an, schreibt sie und
    /// liefert das Ergebnis; null, wenn der Mutex nicht binnen <paramref name="mutexWait"/> frei wird oder die Datei
    /// nicht lesbar bzw. nicht schreibbar ist. Synchron (Mutex an den Thread gebunden).
    /// </summary>
    public static IReadOnlyList<RecentFolder>? Update(
        string path, Func<IReadOnlyList<RecentFolder>, IReadOnlyList<RecentFolder>> change, TimeSpan mutexWait) =>
        Update(path, change, mutexWait, MutexName);

    /// <summary>Wie die öffentliche Überladung, aber unter dem Mutex <paramref name="mutexName"/> (nur Tests).</summary>
    internal static IReadOnlyList<RecentFolder>? Update(
        string path, Func<IReadOnlyList<RecentFolder>, IReadOnlyList<RecentFolder>> change, TimeSpan mutexWait,
        string mutexName)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(mutexName);
        IReadOnlyList<RecentFolder>? result = null;
        WithMutex(mutexName, mutexWait, () =>
        {
            if (!TryRead(path, out var raw, out var folders)) return;
            var updated = change(folders);
            ArgumentNullException.ThrowIfNull(updated, nameof(change));
            if (TryWrite(path, raw, updated)) result = updated;
        });
        return result;
    }

    /// <summary>Führt <paramref name="locked"/> unter dem Mutex aus (höchstens <paramref name="wait"/>; verlassen =
    /// erworben; Freigabe auf demselben Thread). Mutex nicht erhalten oder nicht zu öffnen: nichts.</summary>
    private static void WithMutex(string name, TimeSpan wait, Action locked)
    {
        Mutex mutex;
        try
        {
            mutex = new Mutex(initiallyOwned: false, name);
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
                owned = true;   // ein Cockpit endete, während es die Liste schrieb; der Mutex gehört jetzt diesem Thread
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

    /// <summary>Liest die Liste. false nur bei einem Lesefehler (gesperrt, Zugriff verweigert, ein Ordner, ungültiger
    /// Pfad); eine fehlende Datei liefert <paramref name="raw"/> = null und eine leere Liste, eine kaputte oder zu große
    /// eine leere Liste.</summary>
    private static bool TryRead(string path, out byte[]? raw, out IReadOnlyList<RecentFolder> folders)
    {
        folders = [];
        raw = null;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > RecentFolders.MaxJsonLength)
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

        ReadOnlySpan<byte> bytes = raw;
        if (bytes.StartsWith(Utf8Bom)) bytes = bytes[Utf8Bom.Length..];
        folders = RecentFolders.FromJson(Encoding.UTF8.GetString(bytes));
        return true;
    }

    /// <summary>Schreibt <paramref name="folders"/> atomar; unverändert gegenüber <paramref name="raw"/> → nichts zu tun.
    /// false bei einem Datei-Fehler (die temporäre Datei ist dann gelöscht).</summary>
    private static bool TryWrite(string path, byte[]? raw, IReadOnlyList<RecentFolder> folders)
    {
        var bytes = Encoding.UTF8.GetBytes(RecentFolders.ToJson(folders));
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
