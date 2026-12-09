// StatsJsonFile.cs – gemeinsame Dateihilfe für stats-stand.json und hints-report.json
// Zweck: Atomar schreiben (‹datei›.‹Guid›.tmp, Flush auf die Platte, File.Replace/File.Move mit Wiederholungen, Muster von
//        StatsHintSeen) und tolerant lesen: bei gesperrter Datei bis 4 × 25 ms warten, liegt daneben eine ‹datei›.*.tmp (ein
//        Schreiber ersetzt gerade), länger (höchstens 20 × 25 ms). Während File.Replace ist die Datei gemessen höchstens 7 ms am
//        Stück weg oder gesperrt (StatsHintSeen). Lesen wirft nie; Schreiben wirft nur Dateifehler (der Aufrufer fängt sie).
// Stand: 2026-12-02
using ClaudeCockpit.Core.AutoTasks;

namespace ClaudeCockpit.Core.Stats;

internal static class StatsJsonFile
{
    internal const long MaxBytes = 1024 * 1024;
    private const int WaitMs = 25;
    private const int Waits = 4;
    private const int MaxWaits = 20;

    /// <summary>Bytes der Datei; null = fehlt, gesperrt über die Wartezeit hinaus oder größer als <see cref="MaxBytes"/>.</summary>
    internal static byte[]? ReadBytes(string path, Action<int>? wait = null)
    {
        wait ??= Thread.Sleep;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (stream.Length > MaxBytes) return null;
                var bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);
                return bytes;
            }
            catch (Exception e) when (AutoTaskStore.IsFileError(e))
            {
                var missing = e is FileNotFoundException or DirectoryNotFoundException;
                if (attempt >= MaxWaits) return null;
                if (attempt >= Waits && (!missing || (!Replacing(path) && !File.Exists(path)))) return null;
                wait(WaitMs);
            }
        }
    }

    private static bool Replacing(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            return Directory.EnumerateFiles(Path.GetDirectoryName(full)!, Path.GetFileName(full) + ".*.tmp").Any();
        }
        catch (Exception e) when (AutoTaskStore.IsFileError(e))
        {
            return false;
        }
    }

    /// <summary>Schreibt atomar; wirft bei Dateifehlern (die zufällige .tmp wird dann gelöscht).</summary>
    internal static void WriteAtomic(string path, byte[] bytes)
    {
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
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
                    if (File.Exists(path)) File.Replace(tmp, path, null);
                    else File.Move(tmp, path);
                    return;
                }
                catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && attempt < 3)
                {
                    Thread.Sleep(100);
                }
            }
        }
        catch (Exception e) when (AutoTaskStore.IsFileError(e))
        {
            try { File.Delete(tmp); } catch (Exception d) when (AutoTaskStore.IsFileError(d)) { }
            throw;
        }
    }
}
