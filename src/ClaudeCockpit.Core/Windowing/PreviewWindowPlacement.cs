// PreviewWindowPlacement.cs – Platzwahl für ein Vorschaufenster (reine Rechnung, ohne Fenster)
// Zweck: Die Regeln sind die des Agentenfensters (AgentWindowPlacement.Choose:
//        1 „gespeichert“, 2 „zweiter Bildschirm“, 3 „neben dem Hauptfenster“, 4 „ohne Bildschirm“) mit den Maßen
//        1000 × 800 DIP (Standard) und 480 × 320 DIP (Minimum). Dazu der Versatz je weiteres offenes Fenster: Jedes
//        Vorschaufenster hat eine Platznummer n (die kleinste freie unter den offenen, das erste 0; das Hauptfenster wählt
//        sie), damit sich mehrere nicht genau überdecken.
// Stand: 2026-11-08
namespace ClaudeCockpit.Core.Windowing;

public static class PreviewWindowPlacement
{
    /// <summary>Standardbreite in DIP.</summary>
    public const int DefaultWidth = 1000;
    /// <summary>Standardhöhe in DIP.</summary>
    public const int DefaultHeight = 800;
    /// <summary>Mindestbreite in DIP.</summary>
    public const int MinWidth = 480;
    /// <summary>Mindesthöhe in DIP.</summary>
    public const int MinHeight = 320;
    /// <summary>Versatz je Platznummer in DIP.</summary>
    public const int Offset = 32;

    private static readonly WindowSizes Sizes = new(DefaultWidth, DefaultHeight, MinWidth, MinHeight);

    /// <summary>Wählt Position und Größe des Vorschaufensters mit der Platznummer <paramref name="slot"/> (≥ 0);
    /// <c>Rule</c> nennt die Regel fürs Protokoll, bei einem Versatz mit dem Zusatz „, versetzt ‹slot›“.</summary>
    public static (WindowPlacement Placement, string Rule) Choose(
        WindowPlacement? saved, IReadOnlyList<ScreenInfo> screens, PixelRect mainWindow, int slot)
    {
        ArgumentNullException.ThrowIfNull(screens);
        var (basis, rule) = AgentWindowPlacement.Choose(saved, screens, mainWindow, Sizes);
        if (slot <= 0 || basis.Maximized) return (basis, rule);

        var rect = new PixelRect(basis.Left, basis.Top, basis.Left + basis.Width, basis.Top + basis.Height);
        var screen = AgentWindowPlacement.Largest(screens, rect);
        if (screen is null) return (basis, rule);
        var distance = (long)slot * AgentWindowPlacement.Scaled(Offset, screen.Scale);
        var wa = screen.WorkArea;
        var x = Shift(basis.Left, basis.Width, distance, wa.Left, wa.Right);
        var y = Shift(basis.Top, basis.Height, distance, wa.Top, wa.Bottom);
        if (x == basis.Left && y == basis.Top) return (basis, rule);
        return (basis with { Left = x, Top = y }, $"{rule}, versetzt {slot}");
    }

    /// <summary>Platznummer eines neuen Vorschaufensters: die kleinste Zahl ≥ 0, die
    /// keins der offenen Fenster (<paramref name="taken"/>) trägt.</summary>
    public static int FreeSlot(IEnumerable<int> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        var used = taken.ToHashSet();
        var slot = 0;
        while (used.Contains(slot)) slot++;
        return slot;
    }

    /// <summary>Eine Achse: nach hinten (+), wenn das Fenster noch ganz in den Arbeitsbereich passt, sonst nach vorn (−),
    /// wenn es dort nicht über den Anfang hinausragt, sonst unverändert.</summary>
    private static int Shift(int start, int length, long distance, int areaStart, int areaEnd)
    {
        if (start + distance + length <= areaEnd) return (int)(start + distance);
        if (start - distance >= areaStart) return (int)(start - distance);
        return start;
    }
}
