// UiActivity.cs – „was tut der UI-Thread gerade“: ein fester Name je Abschnitt, lesbar von jedem Thread
// Zweck: Hänger-Diagnose. Antwortet der UI-Thread nicht, nennt der
//        Wächter (UiStallMonitor, App: Hosting/UiStallWatch.cs) den zuletzt gesetzten Abschnitt; ein blockierter UI-Thread schriebe
//        sonst selbst keine Zeile.
// Stand: 2026-12-01
namespace ClaudeCockpit.Core.Diagnostics;

/// <summary>Der aktuelle Abschnitt des UI-Threads (Regeln im Kopf der Datei).</summary>
public static class UiActivity
{
    /// <summary>Kein Abschnitt gesetzt (WPF, WebView2, Fensternachrichten …).</summary>
    public const string None = "ohne Abschnitt";

    private static volatile string s_current = None;
    private static int s_thread;   // gebundener Thread (Environment.CurrentManagedThreadId); 0 = keiner

    /// <summary>Der zuletzt gesetzte Abschnitt; jeder Thread.</summary>
    public static string Current => s_current;

    /// <summary>Ab jetzt zählen nur Abschnitte dieses Threads (der UI-Thread, einmal je Prozess).</summary>
    public static void BindToCurrentThread()
    {
        s_current = None;
        Volatile.Write(ref s_thread, Environment.CurrentManagedThreadId);
    }

    /// <summary>Bindung lösen (Tests).</summary>
    public static void Unbind()
    {
        Volatile.Write(ref s_thread, 0);
        s_current = None;
    }

    /// <summary>Abschnitt betreten; das Dispose stellt den äußeren wieder her.</summary>
    public static Scope Enter(string section)
    {
        if (!OnBoundThread) return default;
        var outer = s_current;
        s_current = section;
        return new Scope(outer);
    }

    /// <summary>Den Abschnitt innerhalb eines Scopes ersetzen.</summary>
    public static void Set(string section)
    {
        if (OnBoundThread) s_current = section;
    }

    private static bool OnBoundThread => Volatile.Read(ref s_thread) == Environment.CurrentManagedThreadId;

    /// <summary>Gültigkeit eines Abschnitts; <c>default</c> tut beim Dispose nichts.</summary>
    public readonly struct Scope : IDisposable
    {
        private readonly string? _outer;

        internal Scope(string outer) => _outer = outer;

        public void Dispose()
        {
            if (_outer is { } outer) s_current = outer;
        }
    }
}
