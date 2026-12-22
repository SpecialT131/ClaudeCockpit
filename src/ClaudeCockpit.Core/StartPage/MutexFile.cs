// MutexFile.cs – eine kleine Textdatei unter einem benannten Mutex lesen, ändern und atomar schreiben
// Zweck: Gemeinsamer Unterbau der Ordnerliste (RecentFolderStore) und der ausgeblendeten Projekte (HiddenProjectStore);
//        am 2026-12-22 aus RecentFolderStore herausgezogen, Verhalten gleich.
//        Muster: AgentWindowRegistry.Update.
// Stand: 2026-12-22
using System.Text;

namespace ClaudeCockpit.Core.StartPage;

/// <summary>Kleine Textdatei unter einem benannten Mutex (Regeln im Kopf der Datei).</summary>
internal static class MutexFile
{
    private const int MoveRetries = 3;
    private static readonly TimeSpan MoveRetryDelay = TimeSpan.FromMilliseconds(100);
    private static ReadOnlySpan<byte> Utf8Bom => [0xEF, 0xBB, 0xBF];

    /// <summary>Liest <paramref name="path"/> unter dem Mutex, wendet <paramref name="change"/> an (Text oder null:
    /// fehlt oder zu groß) und schreibt das Ergebnis. false: Mutex nicht binnen <paramref name="wait"/> frei, Datei nicht
    /// lesbar oder nicht schreibbar. Synchron (Mutex an den Thread gebunden).</summary>
    internal static bool Update(string path, string mutexName, TimeSpan wait, int maxBytes, Func<string?, string> change)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(mutexName);
        ArgumentNullException.ThrowIfNull(change);
        var written = false;
        WithMutex(mutexName, wait, () =>
        {
            if (!TryRead(path, maxBytes, out var raw, out var text)) return;
            var updated = change(text);
            ArgumentNullException.ThrowIfNull(updated, nameof(change));
            written = TryWrite(path, raw, updated);
        });
        return written;
    }

    /// <summary>Der Text aus <paramref name="path"/>, ohne Mutex; fehlt, nicht lesbar oder zu groß → null.</summary>
    internal static string? Read(string path, int maxBytes)
    {
        ArgumentNullException.ThrowIfNull(path);
        return TryRead(path, maxBytes, out _, out var text) ? text : null;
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
                owned = true;   // ein Cockpit endete, während es die Datei schrieb; der Mutex gehört jetzt diesem Thread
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

    /// <summary>Liest die Datei. false nur bei einem Lesefehler (gesperrt, Zugriff verweigert, ein Ordner, ungültiger
    /// Pfad); eine fehlende Datei liefert <paramref name="raw"/> = null, eine zu große <paramref name="raw"/> = leer, beide
    /// <paramref name="text"/> = null.</summary>
    private static bool TryRead(string path, int maxBytes, out byte[]? raw, out string? text)
    {
        text = null;
        raw = null;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > maxBytes)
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
        text = Encoding.UTF8.GetString(bytes);
        return true;
    }

    /// <summary>Schreibt <paramref name="text"/> atomar; unverändert gegenüber <paramref name="raw"/> → nichts zu tun.
    /// false bei einem Datei-Fehler (die temporäre Datei ist dann gelöscht).</summary>
    private static bool TryWrite(string path, byte[]? raw, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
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
