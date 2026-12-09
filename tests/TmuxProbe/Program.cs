// Program.cs
// Stand: 2026-11-15
using System.Diagnostics;
using System.Text;

namespace TmuxProbe;

internal static class Program
{
    private static int Main(string[] args)
    {
        var start = DateTimeOffset.Now;
        var clock = Stopwatch.StartNew();
        var context = ProbeContext.TryCreate(out var reason);
        if (context is null)
        {
            WriteError($"tmux (Ersatz der Messung E1): {reason}\n");
            return 2;
        }

        using var mutex = new Mutex(false, context.MutexName);
        bool owned;
        try
        {
            owned = mutex.WaitOne(TimeSpan.FromSeconds(2));
        }
        catch (AbandonedMutexException)
        {
            owned = true;
        }
        if (!owned)
        {
            try { CallLog.WriteMutexTimeout(context, args, start, clock.Elapsed); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            WriteError("tmux (Ersatz der Messung E1): Zeitlimit beim Warten auf den Zustand (2 s)\n");
            return 1;
        }

        try
        {
            var (parentPid, parentImage) = NativeProcess.Parent();
            var log = new CallLog(context, args, start, parentPid, parentImage);
            CallResult result;
            try
            {
                var mode = context.ReadMode(out var raw);
                log.Mode = ProbeContext.ModeName(mode);
                log.ModeRaw = raw;
                result = new TmuxRunner(context, mode, log).Run(args);
            }
            catch (Exception ex)
            {
                log.Error = $"{ex.GetType().Name}: {ex.Message}";
                result = new CallResult(1, "", $"tmux (Ersatz der Messung E1): interner Fehler ({ex.GetType().Name})\n");
            }
            WriteOutput(result.Stdout);
            WriteError(result.Stderr);
            try
            {
                log.Append(result, clock.Elapsed);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                WriteError($"tmux (Ersatz der Messung E1): Protokoll nicht geschrieben ({ex.GetType().Name})\n");
            }
            return result.Exit;
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    private static void WriteOutput(string text) => Write(Console.OpenStandardOutput(), text);

    private static void WriteError(string text) => Write(Console.OpenStandardError(), text);

    private static void Write(Stream stream, string text)
    {
        if (text.Length == 0) return;
        try
        {
            using (stream)
            {
                var bytes = new UTF8Encoding(false).GetBytes(text);
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush();
            }
        }
        catch (IOException)
        {
            // Rohr des Aufrufers schon zu: nichts zu tun.
        }
    }
}
