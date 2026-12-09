// ArtifactWindowPlacement.cs – Platzwahl für das Fenster der abgedockten Anzeige claude.ai (reine Rechnung, ohne Fenster)
// Zweck: Die Regeln sind die
//        des Agentenfensters (AgentWindowPlacement.Choose: 1 „gespeichert“ – artifact-window.json bzw. die eigene Lage dieser
//        Sitzung –, 2 „zweiter Bildschirm“, 3 „neben dem Hauptfenster“, 4 „ohne Bildschirm“) mit den Maßen 1000 × 800 DIP
//        (Standard, wie das Vorschaufenster) und 480 × 320 DIP. Höchstens ein Fenster je Cockpit,
//        also kein Versatz wie bei den Vorschaufenstern.
// Stand: 2026-11-12
namespace ClaudeCockpit.Core.Windowing;

public static class ArtifactWindowPlacement
{
    /// <summary>Standardbreite in DIP.</summary>
    public const int DefaultWidth = 1000;
    /// <summary>Standardhöhe in DIP.</summary>
    public const int DefaultHeight = 800;
    /// <summary>Mindestbreite in DIP.</summary>
    public const int MinWidth = 480;
    /// <summary>Mindesthöhe in DIP.</summary>
    public const int MinHeight = 320;

    private static readonly WindowSizes Sizes = new(DefaultWidth, DefaultHeight, MinWidth, MinHeight);

    /// <summary>Wählt Position und Größe des Fensters der Anzeige; <c>Rule</c> nennt die Regel fürs Protokoll.</summary>
    public static (WindowPlacement Placement, string Rule) Choose(
        WindowPlacement? saved, IReadOnlyList<ScreenInfo> screens, PixelRect mainWindow) =>
        AgentWindowPlacement.Choose(saved, screens, mainWindow, Sizes);
}
