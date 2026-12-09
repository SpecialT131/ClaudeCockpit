// LowPriorityThread.cs – Hintergrund-Thread im Hintergrundmodus von Windows (Archiv, Nutzung, Aufgaben)
// Zweck: Aus ArchiveService herausgelöst, damit Archiv und Nachlesen der Nutzung
//        (UsageReportService) denselben Weg gehen; das Archiv verhält sich genau wie vorher.
//        Start legt einen Hintergrund-Thread an (IsBackground, Name, ThreadPriority.BelowNormal vor dem Start); als erstes
//        im Thread SetThreadPriority(GetCurrentThread(), THREAD_MODE_BACKGROUND_BEGIN), gleich danach wieder
//        THREAD_PRIORITY_BELOW_NORMAL, nach dem Ende des Rumpfs END. Microsoft-Doku zu SetThreadPriority
//        (learn.microsoft.com/windows/win32/api/processthreadsapi/nf-processthreadsapi-setthreadpriority, Stand der Seite
//        2025-07-01): THREAD_PRIORITY_* wirken nur auf die CPU; BEGIN senkt die Ressourcenpriorität (CPU, E/A, Speicher),
//        END stellt sie „wie vor dem Eintritt“ wieder her; nur für den eigenen Thread, scheitert, wenn er schon im
//        Hintergrundmodus ist.
//        Warum BelowNormal nach BEGIN: BEGIN setzt die CPU auf Basis 4, GetThreadPriority meldet dann −4 –
//        kein gültiger Wert für SetThreadPriority. Die CLR hebt einen Thread unter Normal für jede Garbage Collection,
//        die er auslöst, auf NORMAL und setzt danach den gemerkten Wert zurück (dotnet/runtime release/10.0,
//        src/coreclr/vm/threadsuspend.cpp, Commit 51d7001: ThreadSuspend::SuspendRuntime „If this thread is running at
//        low priority, boost its priority“, RestartEE „we restore it here“). SetThreadPriority(−4) scheitert (Fehler 87),
//        der Thread blieb ab der ersten GC auf NORMAL (gemessen mit .NET 10.0.14: relativ 0, E/A und Speicher weiter
//        sehr niedrig; Bericht Stufe D des Archivs, Fix 4). Mit BELOW_NORMAL merkt sich die CLR −1 und stellt es wieder
//        her; E/A- und Speicherpriorität des Hintergrundmodus bleiben (gemessen über ≈ 85 GCs).
//        Die Doku warnt vor geteilten Sperren im Hintergrundmodus („minimize sharing resources such as critical sections …
//        otherwise priority inversions can occur“): Der Rumpf liefert Protokollzeilen und Ergebnisse über eine
//        Warteschlange bzw. den Thread-Pool aus (ArchiveService, UsageReportService, AutoTaskRunner). Auch warn darf
//        deshalb nur einreihen.
//        LeaveBackground: Muss ein solcher Thread doch eine geteilte
//        Sperre halten – der Ausführer der Aufgaben hält in AutoTaskStore.Update den Mutex der Aufgaben-Datei aller
//        Cockpits samt Schreiben und Spülen auf die Platte –, verlässt er den Hintergrundmodus dafür kurz: END, beim
//        Dispose des Ergebnisses wieder BEGIN und danach BELOW_NORMAL. Nur auf einem Thread, der über Start im
//        Hintergrundmodus läuft (Merker je Thread); sonst, auf einem anderen Thread oder wenn END scheitert, tut der Bereich
//        nichts. Dispose nur auf demselben Thread (ein anderer kann den Modus nicht ändern), mehrfach aufrufbar.
//        Warnungen: „‹name›: Hintergrundmodus nicht verfügbar (Fehler ‹n›).“ und „‹name›: CPU-Priorität „unter normal“
//        nicht gesetzt (Fehler ‹n›).“ (beim Archiv mit name „Archiv“ wörtlich wie vorher); bei LeaveBackground
//        „‹name›: Hintergrundmodus nicht verlassen (Fehler ‹n›).“ und „‹name›: Hintergrundmodus nicht wieder aufgenommen
//        (Fehler ‹n›).“.
// Stand: 2026-12-06
using System.Runtime.InteropServices;

namespace ClaudeCockpit.App.Hosting;

internal static partial class LowPriorityThread
{
    private const int ThreadModeBackgroundBegin = 0x00010000;
    private const int ThreadModeBackgroundEnd = 0x00020000;
    private const int ThreadPriorityBelowNormal = -1;

    /// <summary>Läuft der aufrufende Thread über <see cref="Start"/> im Hintergrundmodus?</summary>
    [ThreadStatic]
    private static bool t_background;

    /// <summary>Startet <paramref name="body"/> auf einem neuen Hintergrund-Thread namens <paramref name="name"/> im
    /// Hintergrundmodus von Windows (Kopf). <paramref name="warn"/> bekommt die Warnungen, wenn Windows einen Schritt
    /// ablehnt (auf dem neuen Thread; nur einreihen). Eine Ausnahme aus <paramref name="body"/> beendet den Prozess – der
    /// Rumpf fängt selbst.</summary>
    public static Thread Start(string name, Action body, Action<string>? warn = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(body);
        var thread = new Thread(() => Run(name, body, warn)) { IsBackground = true, Name = name, Priority = ThreadPriority.BelowNormal };
        thread.Start();
        return thread;
    }

    /// <summary>Verlässt den Hintergrundmodus des aufrufenden Threads bis zum <c>Dispose</c> des Ergebnisses. Nur auf einem Thread aus <see cref="Start"/>;
    /// sonst ohne Wirkung. <paramref name="warn"/> wie bei <see cref="Start"/> (nur einreihen).</summary>
    public static IDisposable LeaveBackground(Action<string>? warn = null)
    {
        if (!t_background) return NoScope.Instance;
        if (!SetThreadPriority(GetCurrentThread(), ThreadModeBackgroundEnd))
        {
            warn?.Invoke($"{ThreadName()}: Hintergrundmodus nicht verlassen (Fehler {Marshal.GetLastPInvokeError()}).");   // de: Protokoll
            return NoScope.Instance;
        }
        t_background = false;
        return new ForegroundScope(Environment.CurrentManagedThreadId, warn);
    }

    private static void Run(string name, Action body, Action<string>? warn)
    {
        t_background = SetThreadPriority(GetCurrentThread(), ThreadModeBackgroundBegin);
        if (!t_background)
            warn?.Invoke($"{name}: Hintergrundmodus nicht verfügbar (Fehler {Marshal.GetLastPInvokeError()}).");   // de: Protokoll
        // nach BEGIN wieder ein gültiger Wert (−1), sonst hebt die erste GC dieses Threads die CPU auf NORMAL (Kopf).
        if (!SetThreadPriority(GetCurrentThread(), ThreadPriorityBelowNormal))
            warn?.Invoke($"{name}: CPU-Priorität „unter normal“ nicht gesetzt (Fehler {Marshal.GetLastPInvokeError()}).");   // de: Protokoll
        try
        {
            body();
        }
        finally
        {
            if (t_background) SetThreadPriority(GetCurrentThread(), ThreadModeBackgroundEnd);
            t_background = false;
        }
    }

    private static string ThreadName() => Thread.CurrentThread.Name ?? "Thread";

    /// <summary>Bereich außerhalb des Hintergrundmodus; Dispose kehrt zurück.</summary>
    private sealed class ForegroundScope(int threadId, Action<string>? warn) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed || Environment.CurrentManagedThreadId != threadId) return;   // nur der eigene Thread
            _disposed = true;
            if (SetThreadPriority(GetCurrentThread(), ThreadModeBackgroundBegin))
                t_background = true;
            else
                warn?.Invoke($"{ThreadName()}: Hintergrundmodus nicht wieder aufgenommen (Fehler {Marshal.GetLastPInvokeError()}).");   // de: Protokoll
            if (!SetThreadPriority(GetCurrentThread(), ThreadPriorityBelowNormal))
                warn?.Invoke($"{ThreadName()}: CPU-Priorität „unter normal“ nicht gesetzt (Fehler {Marshal.GetLastPInvokeError()}).");   // de: Protokoll
        }
    }

    private sealed class NoScope : IDisposable
    {
        public static readonly NoScope Instance = new();

        public void Dispose()
        {
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetThreadPriority(nint thread, int priority);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentThread();
}
