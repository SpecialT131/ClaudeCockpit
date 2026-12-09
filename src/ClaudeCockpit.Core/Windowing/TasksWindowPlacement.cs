// TasksWindowPlacement.cs – Platzwahl für das Fenster „Aufgaben“ (reine Rechnung, ohne Fenster)
// Zweck: Die
//        Regeln sind die des Agentenfensters (AgentWindowPlacement.Choose: 1 „gespeichert“ – tasks-window.json bzw. die
//        eigene Lage dieser Sitzung –, 2 „zweiter Bildschirm“, 3 „neben dem Hauptfenster“, 4 „ohne Bildschirm“) mit den
//        Maßen des Fensters „Aufgaben“. Höchstens ein Fenster je Cockpit, also kein Versatz wie bei den Vorschaufenstern.
// Stand: 2026-11-17
namespace ClaudeCockpit.Core.Windowing;

public static class TasksWindowPlacement
{
    /// <summary>Standardbreite in DIP.</summary>
    public const int DefaultWidth = 1100;
    /// <summary>Standardhöhe in DIP.</summary>
    public const int DefaultHeight = 760;
    /// <summary>Mindestbreite in DIP (wie Archiv- und Agentenfenster).</summary>
    public const int MinWidth = 720;
    /// <summary>Mindesthöhe in DIP.</summary>
    public const int MinHeight = 480;

    private static readonly WindowSizes Sizes = new(DefaultWidth, DefaultHeight, MinWidth, MinHeight);

    /// <summary>Wählt Position und Größe des Fensters „Aufgaben“; <c>Rule</c> nennt die Regel fürs Protokoll.</summary>
    public static (WindowPlacement Placement, string Rule) Choose(
        WindowPlacement? saved, IReadOnlyList<ScreenInfo> screens, PixelRect mainWindow) =>
        AgentWindowPlacement.Choose(saved, screens, mainWindow, Sizes);
}
