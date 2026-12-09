// AgentWindowPlacement.cs – Platzwahl für das Agentenfenster (reine Rechnung, ohne Fenster)
// Zweck: Das Agentenfenster (1200 × 800, nicht maximiert) liegt
//        bevorzugt auf dem zweiten Bildschirm; die App ruft Choose mit der gespeicherten Position (agent-window.json), den
//        Bildschirmen (ScreenList) und dem Rechteck des Hauptfensters. Die Regeln sind die des Workflow-Fensters ohne den Versatz je weiteres Fenster: Es gibt höchstens eines je
//        Cockpit.
// Stand: 2026-12-06
namespace ClaudeCockpit.Core.Windowing;

/// <summary>Ein Bildschirm: Gesamtfläche, Arbeitsbereich (ohne Taskleiste) und ob es der Hauptbildschirm ist.</summary>
/// <param name="Scale">Skalierungsfaktor des Bildschirms (1.0 = 96 DPI, 1.5 = 144 DPI); Pixel = DIP × Scale.</param>
public sealed record ScreenInfo(PixelRect Bounds, PixelRect WorkArea, bool Primary, double Scale = 1.0);

/// <summary>Standard- und Mindestgröße eines Fensters in DIP.</summary>
internal readonly record struct WindowSizes(int DefaultWidth, int DefaultHeight, int MinWidth, int MinHeight);

public static class AgentWindowPlacement
{
    /// <summary>Standardbreite in DIP; in Pixeln des Zielbildschirms <c>ceil(DefaultWidth × Scale)</c>.</summary>
    public const int DefaultWidth = 1200;
    /// <summary>Standardhöhe in DIP; in Pixeln <c>ceil(DefaultHeight × Scale)</c>.</summary>
    public const int DefaultHeight = 800;
    /// <summary>Mindestbreite des Fensters in geräteunabhängigen Einheiten; in Pixeln des Bildschirms: <c>ceil(MinWidth × Scale)</c>.</summary>
    public const int MinWidth = 720;
    /// <summary>Mindesthöhe des Fensters in DIP; in Pixeln <c>ceil(MinHeight × Scale)</c>.</summary>
    public const int MinHeight = 480;
    /// <summary>So viel Platz neben dem Hauptfenster muss mindestens bleiben, damit das Fenster dorthin kommt.</summary>
    public const int MinSideWidth = 600;

    /// <summary>Wählt Position und Größe; <c>Rule</c> nennt die Regel fürs Protokoll („gespeichert“, „zweiter
    /// Bildschirm“, „neben dem Hauptfenster“, „ohne Bildschirm“).</summary>
    public static (WindowPlacement Placement, string Rule) Choose(
        WindowPlacement? saved, IReadOnlyList<ScreenInfo> screens, PixelRect mainWindow) =>
        Choose(saved, screens, mainWindow, AgentSizes);

    /// <summary>Standard- und Mindestgröße des Agentenfensters (DIP).</summary>
    internal static readonly WindowSizes AgentSizes = new(DefaultWidth, DefaultHeight, MinWidth, MinHeight);

    /// <summary>Dieselben Regeln mit den Maßen eines anderen Fensters; <c>MinSideWidth</c> bleibt für alle gleich.</summary>
    internal static (WindowPlacement Placement, string Rule) Choose(
        WindowPlacement? saved, IReadOnlyList<ScreenInfo> screens, PixelRect mainWindow, WindowSizes sizes)
    {
        ArgumentNullException.ThrowIfNull(screens);

        if (screens.Count == 0)
            return (new WindowPlacement(100, 100, sizes.DefaultWidth, sizes.DefaultHeight, false), "ohne Bildschirm");

        if (Saved(saved, screens, sizes) is { } kept)
            return (kept, "gespeichert");

        var mainScreen = Largest(screens, mainWindow);   // dort liegt das Hauptfenster überwiegend (null ohne Schnitt)
        var second = screens.Where(s => !s.Primary && !ReferenceEquals(s, mainScreen))
                            .OrderBy(s => s.Bounds.Left).ThenBy(s => s.Bounds.Top).FirstOrDefault();
        if (second is not null)
        {
            var wa2 = second.WorkArea;
            var w2 = FitWidth(Scaled(sizes.DefaultWidth, second.Scale), wa2, second.Scale, sizes);
            var h2 = FitHeight(Scaled(sizes.DefaultHeight, second.Scale), wa2, second.Scale, sizes);
            return (Clamp(wa2.Left + (wa2.Right - wa2.Left - w2) / 2, wa2.Top + (wa2.Bottom - wa2.Top - h2) / 2, w2, h2, wa2, second.Scale, sizes),
                    "zweiter Bildschirm");
        }

        var host = mainScreen ?? screens.FirstOrDefault(s => s.Primary) ?? screens[0];
        var area = host.WorkArea;
        var defaultWidth = Scaled(sizes.DefaultWidth, host.Scale);
        var height = Scaled(sizes.DefaultHeight, host.Scale);
        int left, width;
        var spaceRight = area.Right - mainWindow.Right;
        var spaceLeft = mainWindow.Left - area.Left;
        // Ab Skalierung > 1 muss der Platz die skalierte Mindestbreite tragen; bei 1.0 gilt MinSideWidth.
        var minSide = host.Scale > 1.0 ? Math.Max(MinSideWidth, Scaled(sizes.MinWidth, host.Scale)) : MinSideWidth;
        if (spaceRight >= minSide)
        {
            width = Math.Min(defaultWidth, spaceRight);
            left = mainWindow.Right;
        }
        else if (spaceLeft >= minSide)
        {
            width = Math.Min(defaultWidth, spaceLeft);
            left = mainWindow.Left - width;
        }
        else
        {
            width = Math.Min(defaultWidth, area.Right - area.Left);
            left = area.Right - width;
        }
        return (Clamp(left, mainWindow.Top, width, height, area, host.Scale, sizes), "neben dem Hauptfenster"); // de: Protokoll
    }

    /// <summary>Regel 1 „gespeichert“ (Kopf der Datei): <paramref name="saved"/> liegt auf einem der Bildschirme
    /// (<see cref="WindowPlacement.IsOnAnyScreen"/> über die Bounds) → maximiert unverändert, sonst in den Arbeitsbereich
    /// des Bildschirms mit dem größten Schnitt geklemmt; null ohne Lage oder abseits aller Bildschirme (auch ohne
    /// Bildschirme). Auch für die eigene Lage dieser Sitzung beim Öffnen von Hand (AgentWindowManualPlacement, Regel 1).</summary>
    internal static WindowPlacement? Saved(WindowPlacement? saved, IReadOnlyList<ScreenInfo> screens) =>
        Saved(saved, screens, AgentSizes);

    /// <summary><see cref="Saved(WindowPlacement?, IReadOnlyList{ScreenInfo})"/> mit den Mindestmaßen eines anderen Fensters.</summary>
    internal static WindowPlacement? Saved(WindowPlacement? saved, IReadOnlyList<ScreenInfo> screens, WindowSizes sizes)
    {
        ArgumentNullException.ThrowIfNull(screens);
        if (saved is null || !saved.IsOnAnyScreen(screens.Select(s => s.Bounds))) return null;
        if (saved.Maximized) return saved;
        var rect = new PixelRect(saved.Left, saved.Top, saved.Left + saved.Width, saved.Top + saved.Height);
        var scr = Largest(screens, rect) ?? screens[0];
        return Clamp(saved.Left, saved.Top, saved.Width, saved.Height, scr.WorkArea, scr.Scale, sizes);
    }

    /// <summary>Maß in DIP als Pixel des Bildschirms: <c>ceil(dip × scale)</c>; ein ungültiger Faktor zählt als 1.0.</summary>
    internal static int Scaled(int dip, double scale) =>
        (int)Math.Ceiling(dip * (double.IsFinite(scale) && scale > 0 ? scale : 1.0) - 1e-9);

    /// <summary>Breite in den Grenzen: mindestens die skalierte Mindestbreite, höchstens die Breite des Arbeitsbereichs.</summary>
    private static int FitWidth(int width, PixelRect area, double scale, WindowSizes sizes) =>
        Math.Min(Math.Max(width, Scaled(sizes.MinWidth, scale)), area.Right - area.Left);

    /// <summary>Höhe in den Grenzen: mindestens die skalierte Mindesthöhe, höchstens die Höhe des Arbeitsbereichs.</summary>
    private static int FitHeight(int height, PixelRect area, double scale, WindowSizes sizes) =>
        Math.Min(Math.Max(height, Scaled(sizes.MinHeight, scale)), area.Bottom - area.Top);

    /// <summary>Größe in die Grenzen (<see cref="FitWidth"/>, <see cref="FitHeight"/>), dann in den Arbeitsbereich klemmen
    /// (links/oben gewinnen, wenn das Fenster nicht passt).</summary>
    private static WindowPlacement Clamp(int left, int top, int width, int height, PixelRect area, double scale, WindowSizes sizes)
    {
        width = FitWidth(width, area, scale, sizes);
        height = FitHeight(height, area, scale, sizes);
        var l = Math.Max(area.Left, Math.Min(left, area.Right - width));
        var t = Math.Max(area.Top, Math.Min(top, area.Bottom - height));
        return new WindowPlacement(l, t, width, height, false);
    }

    /// <summary>Bildschirm mit dem größten Schnitt mit <paramref name="rect"/> (Bounds); null ohne Schnitt.</summary>
    internal static ScreenInfo? Largest(IReadOnlyList<ScreenInfo> screens, PixelRect rect)
    {
        ScreenInfo? best = null;
        long bestArea = 0;
        foreach (var s in screens)
        {
            long w = Math.Min(rect.Right, s.Bounds.Right) - (long)Math.Max(rect.Left, s.Bounds.Left);
            long h = Math.Min(rect.Bottom, s.Bounds.Bottom) - (long)Math.Max(rect.Top, s.Bounds.Top);
            if (w <= 0 || h <= 0) continue;
            if (w * h > bestArea) { best = s; bestArea = w * h; }
        }
        return best;
    }
}
