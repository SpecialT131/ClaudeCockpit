// ThreadCpuClock.cs – CPU-Zeit (Kern plus Benutzer) des aufrufenden Threads, Uhr der Drossel des Artefakt-Verzeichnisses
// Zweck: CatalogThrottle
//        (Core) bucht je Datei die verbrauchte CPU-Zeit des lesenden Threads gegen ½ Kern im Mittel. Diese Uhr liefert sie über
//        GetThreadTimes(GetCurrentThread()) – Microsoft-Doku zu GetThreadTimes
//        (learn.microsoft.com/windows/win32/api/processthreadsapi/nf-processthreadsapi-getthreadtimes): lpKernelTime und
//        lpUserTime in 100-ns-Einheiten (FILETIME); GetCurrentThread liefert ein Pseudohandle des aufrufenden Threads, das nicht
//        geschlossen wird. Die Zeiten steigen in Schritten des Zeitgebers des Systems (typisch ≈ 15,6 ms, **Annahme**: nicht hier
//        gemessen); für eine Drossel über Dateien und Sekunden genügt das.
// Stand: 2026-11-23
using System.Runtime.InteropServices;

namespace ClaudeCockpit.App.Hosting;

internal static partial class ThreadCpuClock
{
    [ThreadStatic]
    private static long t_last;   // letzter gelungener Wert dieses Threads (100-ns-Einheiten)

    /// <summary>Kern- plus Benutzerzeit des aufrufenden Threads (Kopf).</summary>
    public static TimeSpan Current()
    {
        if (GetThreadTimes(GetCurrentThread(), out _, out _, out var kernel, out var user) && kernel >= 0 && user >= 0)
            t_last = kernel + user;
        return TimeSpan.FromTicks(t_last);   // 100 ns = ein Tick
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetThreadTimes(nint thread, out long creation, out long exit, out long kernel, out long user);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentThread();
}
