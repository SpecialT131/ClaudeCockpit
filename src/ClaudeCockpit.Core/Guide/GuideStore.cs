// GuideStore.cs – Lesen und Schreiben von guide.json unter Mutex
// Zweck: Update ist der einzige Weg. Ablauf unter dem benannten Mutex Local\ClaudeCockpit.Guide (höchstens 2 s warten; ein
//        verlassener Mutex zählt als erworben): Datei lesen; fehlt sie → Entscheidung Bestand/neu nach EA12 und neu anlegen; ist sie unlesbar (kaputter Text, fremdes Format ohne
//        „install“) → ebenso neu anlegen (Recovered); ein Lesefehler der Platte (gesperrt, kein Zugriff) überschreibt nie, er
//        wird gemeldet. Danach „change“ anwenden und nur bei einer Änderung (oder neu angelegt) über ‹datei›.‹pid›.tmp, Flush
//        und File.Move(overwrite) schreiben. Eine lesbare Datei bleibt, wie sie ist, solange sich nichts ändert (auch eine neuere
//        Fassung wird nicht „aufgeräumt“). Zwei Prozesse beim allerersten Start: der zweite findet die Entscheidung des ersten.
//        Wirft nie wegen der Platte; Fehlertexte nennen keinen Pfad. Nie auf dem UI-Thread aufrufen.
// Stand: 2026-12-04
using System.Security;
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.Core.Guide;

/// <summary>Ergebnis von <see cref="GuideStore.Update(string, string, DateTime, Func{GuideState, GuideState})"/>: Zustand nach
/// der Änderung (null bei <see cref="Error"/>), ob die Datei neu entstand und ob dafür eine unlesbare ersetzt wurde.</summary>
public sealed record GuideResult(GuideState? State, string? Error, bool Created, bool Recovered);

public static class GuideStore
{
    /// <summary>Name des Mutex, unter dem jedes Cockpit und jede Zentrale guide.json liest und schreibt.</summary>
    public const string MutexName = @"Local\ClaudeCockpit.Guide";

    private static readonly TimeSpan MutexWait = TimeSpan.FromSeconds(2);
    private const int MoveRetries = 3;
    private static readonly TimeSpan MoveRetryDelay = TimeSpan.FromMilliseconds(100);

    /// <summary>Liest, ändert und schreibt <paramref name="path"/> unter dem Mutex (Ablauf im Kopf).
    /// <paramref name="configPath"/> = <c>config.json</c> für EA12; <paramref name="processStartUtc"/> = Startzeit dieses Prozesses.</summary>
    public static GuideResult Update(string path, string configPath, DateTime processStartUtc, Func<GuideState, GuideState> change) =>
        Update(path, configPath, processStartUtc, change, MutexWait);

    /// <summary>Wie <see cref="Update(string, string, DateTime, Func{GuideState, GuideState})"/> mit eigener Wartezeit (Tests).</summary>
    internal static GuideResult Update(string path, string configPath, DateTime processStartUtc, Func<GuideState, GuideState> change, TimeSpan mutexWait)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(configPath);
        ArgumentNullException.ThrowIfNull(change);

        Mutex mutex;
        try
        {
            mutex = new Mutex(initiallyOwned: false, MutexName);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            return Failed(ConfigStore.ReadErrorReason(e));
        }

        using (mutex)
        {
            bool owned;
            try
            {
                owned = mutex.WaitOne(mutexWait);
            }
            catch (AbandonedMutexException)
            {
                owned = true;   // ein Prozess endete, während er schrieb; der Mutex gehört jetzt diesem Thread
            }
            if (!owned) return Failed("ein anderes Cockpit schreibt gerade");
            try
            {
                return UpdateLocked(path, configPath, processStartUtc, change);
            }
            finally
            {
                mutex.ReleaseMutex();
            }
        }
    }

    private static GuideResult Failed(string reason) => new(null, "guide.json: " + reason, false, false);

    private static GuideResult UpdateLocked(string path, string configPath, DateTime processStartUtc, Func<GuideState, GuideState> change)
    {
        GuideState? state = null;
        string? oldJson = null;
        var existed = false;
        try
        {
            string text;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, new System.Text.UTF8Encoding(false), detectEncodingFromByteOrderMarks: true))
                text = reader.ReadToEnd();
            existed = true;
            state = GuideState.FromJson(text);
            oldJson = state?.ToJson();
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            // fehlt: neu anlegen
        }
        catch (Exception e) when (IsFileError(e))
        {
            return Failed(ConfigStore.ReadErrorReason(e));   // gesperrt o. Ä.: nie überschreiben (kein UTF-8 liest StreamReader ersetzend, das Ergebnis ist dann unlesbar)
        }

        var created = !existed;
        var recovered = existed && state is null;
        if (state is null) state = GuideRules.Fresh(GuideRules.DecideInstall(CreationTime(configPath), WindowWritten(path), processStartUtc));

        var next = change(state) ?? state;
        var json = next.ToJson();
        if (!created && !recovered && json == oldJson) return new GuideResult(next, null, false, false);

        var tmp = path + "." + Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".tmp";
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(new System.Text.UTF8Encoding(false).GetBytes(json));
                stream.Flush(flushToDisk: true);
            }
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    File.Move(tmp, path, overwrite: true);
                    break;
                }
                catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && attempt < MoveRetries)
                {
                    Thread.Sleep(MoveRetryDelay);   // Virenscanner oder Indexdienst halten die Datei kurz
                }
            }
            return new GuideResult(next, null, created, recovered);
        }
        catch (Exception e) when (IsFileError(e))
        {
            TryDelete(tmp);
            return Failed(ConfigStore.ReadErrorReason(e));
        }
    }

    /// <summary>Erstellungszeit von config.json (UTC); fehlt die Datei oder ist sie nicht lesbar: null.</summary>
    private static DateTime? CreationTime(string configPath)
    {
        try
        {
            return File.Exists(configPath) ? File.GetCreationTimeUtc(configPath) : null;
        }
        catch (Exception e) when (IsFileError(e))
        {
            return null;
        }
    }

    /// <summary>letzte Schreibzeit von <c>window.json</c> im Ordner von guide.json (UTC); fehlt die Datei oder ist sie nicht lesbar: null.</summary>
    private static DateTime? WindowWritten(string guidePath)
    {
        try
        {
            var window = GuidePaths.WindowFile(guidePath);
            return File.Exists(window) ? File.GetLastWriteTimeUtc(window) : null;
        }
        catch (Exception e) when (IsFileError(e))
        {
            return null;
        }
    }

    private static bool IsFileError(Exception e) =>
        e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or SecurityException;

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (IsFileError(e))
        {
            // bleibt liegen; der nächste Schreibvorgang desselben Prozesses überschreibt ihn
        }
    }
}
