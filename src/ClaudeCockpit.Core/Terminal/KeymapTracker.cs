// KeymapTracker.cs – entscheidet, wann die Strg-Tabelle (keymap) neu an die Seite geht
// Zweck: reiner Teil der Erkennung eines Layoutwechsels im Betrieb. Die App
//        fragt das Layout (HKL) des Threads mit dem Tastaturfokus im Cockpit-Fenster ab – das ist im Betrieb das
//        Fenster des WebView2 im Browserprozess, nach dessen Layout Chromium die Tasten auswertet –, beim Aktivieren
//        des Fensters und alle PollInterval, solange es aktiv ist. Hier steht nur, welches Layout zählt und ob daraus
//        eine neue keymap wird.
// Stand: 2026-10-21
namespace ClaudeCockpit.Core.Terminal;

public sealed class KeymapTracker
{
    /// <summary>Abstand der Abfrage, solange das Fenster aktiv ist.</summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(300);

    /// <summary>Die Seite hat mindestens einmal ready von „main“ gemeldet (vorher geht keine keymap aus Observe).</summary>
    public bool HasSeenReady { get; private set; }

    /// <summary>Layout (HKL) der zuletzt gesendeten keymap; null vor dem ersten ready.</summary>
    public long? SentLayout { get; private set; }

    /// <summary>Layout für die keymap beim ready: das des Fokus-Threads, wenn bekannt (≠ 0), sonst das des UI-Threads.</summary>
    public static long LayoutForReady(long focusLayout, long threadLayout) => focusLayout != 0 ? focusLayout : threadLayout;

    /// <summary>
    /// Layout, das die Abfrage beobachten darf: <paramref name="focusThreadLayout"/>, wenn das Fokusfenster einem anderen
    /// Thread als dem UI-Thread des Cockpits gehört (im Betrieb das Fenster des WebView2 im Browserprozess), sonst 0
    /// (nicht bestimmbar). Ein Fokusfenster des eigenen UI-Threads (Hauptfenster, HwndHost des WebView2) zählt nicht.
    /// </summary>
    public static long ObservableLayout(uint focusThread, uint uiThread, long focusThreadLayout) =>
        focusThread != 0 && focusThread != uiThread ? focusThreadLayout : 0;

    /// <summary>Beim ready ist keymap mit <paramref name="layout"/> gesendet worden.</summary>
    public void ReadySent(long layout)
    {
        HasSeenReady = true;
        SentLayout = layout;
    }

    /// <summary>
    /// Layout des Fokus-Threads beobachtet (0 = nicht bestimmbar). true: keymap für dieses Layout senden; es gilt ab
    /// jetzt als gesendet.
    /// </summary>
    public bool Observe(long layout, bool windowOpen)
    {
        if (!windowOpen || !HasSeenReady || layout == 0 || layout == SentLayout)
            return false;
        SentLayout = layout;
        return true;
    }
}
