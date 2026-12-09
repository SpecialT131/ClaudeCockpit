// CentralWindowPlacement.cs – Platzwahl für das Fenster der Zentrale (reine Rechnung, ohne Fenster)
// Stand: 2026-11-20
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Central;

public static class CentralWindowPlacement
{
    /// <summary>Standardbreite in DIP.</summary>
    public const int DefaultWidth = 1200;
    /// <summary>Standardhöhe in DIP.</summary>
    public const int DefaultHeight = 800;
    /// <summary>Mindestbreite in DIP.</summary>
    public const int MinWidth = 1024;
    /// <summary>Mindesthöhe in DIP.</summary>
    public const int MinHeight = 640;

    private static readonly WindowSizes Sizes = new(DefaultWidth, DefaultHeight, MinWidth, MinHeight);

    /// <summary>Wählt Position und Größe des Fensters der Zentrale; <c>Rule</c> nennt die Regel fürs Protokoll
    /// („ohne Bildschirm“, „gespeichert“, „Hauptbildschirm“).</summary>
    public static (WindowPlacement Placement, string Rule) Choose(WindowPlacement? saved, IReadOnlyList<ScreenInfo> screens)
    {
        ArgumentNullException.ThrowIfNull(screens);
        if (screens.Count == 0)
            return (new WindowPlacement(100, 100, DefaultWidth, DefaultHeight, false), "ohne Bildschirm");
        if (AgentWindowPlacement.Saved(saved, screens, Sizes) is { } kept)
            return (kept, "gespeichert");

        var host = screens.FirstOrDefault(s => s.Primary) ?? screens[0];
        var area = host.WorkArea;
        var areaWidth = area.Right - area.Left;
        var areaHeight = area.Bottom - area.Top;
        var width = Math.Min(Math.Max(AgentWindowPlacement.Scaled(DefaultWidth, host.Scale), AgentWindowPlacement.Scaled(MinWidth, host.Scale)), areaWidth);
        var height = Math.Min(Math.Max(AgentWindowPlacement.Scaled(DefaultHeight, host.Scale), AgentWindowPlacement.Scaled(MinHeight, host.Scale)), areaHeight);
        return (new WindowPlacement(area.Left + (areaWidth - width) / 2, area.Top + (areaHeight - height) / 2, width, height, false),
                "Hauptbildschirm");
    }

    /// <summary>Mindestgröße in DIP für das Fenster mit dem Rechteck <paramref name="rect"/> (Pixel; Kopf, „Mindestgröße“):
    /// <see cref="MinWidth"/> × <see cref="MinHeight"/>, höchstens der Arbeitsbereich des Bildschirms, auf dem das Fenster am
    /// meisten liegt (sonst der Hauptbildschirm, sonst der erste), in DIP dieses Bildschirms abgerundet; ohne Bildschirm die
    /// festen Maße.</summary>
    public static (double Width, double Height) MinSizeFor(PixelRect rect, IReadOnlyList<ScreenInfo> screens)
    {
        ArgumentNullException.ThrowIfNull(screens);
        if (screens.Count == 0) return (MinWidth, MinHeight);
        var host = AgentWindowPlacement.Largest(screens, rect) ?? screens.FirstOrDefault(s => s.Primary) ?? screens[0];
        var scale = double.IsFinite(host.Scale) && host.Scale > 0 ? host.Scale : 1.0;
        var area = host.WorkArea;
        return (Math.Min(MinWidth, Math.Max(0, Math.Floor((area.Right - area.Left) / scale))),
                Math.Min(MinHeight, Math.Max(0, Math.Floor((area.Bottom - area.Top) / scale))));
    }
}
