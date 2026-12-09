// BesideRestore.cs
// Stand: 2026-11-03
namespace ClaudeCockpit.Core.Windowing;

/// <summary>Lage eines Fensters: Fensterrechteck (GetWindowRect, Bildschirm-Pixel), maximiert, minimiert und
/// Wiederherstellungsrechteck (rcNormalPosition, Arbeitsbereichs-Koordinaten).</summary>
public sealed record WindowShape(PixelRect Rect, bool Maximized, bool Minimized, PixelRect NormalRect);

/// <summary>Schritt beim Zurückstellen des Hauptfensters nach „neben“.</summary>
public enum BesideRestoreStep
{
    OwnerChanged,
    /// <summary>Vorher normal: das alte Fensterrechteck, ohne Aktivieren.</summary>
    Normal,
    /// <summary>Vorher maximiert, Hauptfenster aktiv: sofort maximieren (mit dem alten Wiederherstellungsrechteck).</summary>
    Maximize,
    NormalThenMaximize,
    /// <summary>Vorher minimiert: nur das gemerkte Wiederherstellungsrechteck zurück, ohne Anzeigen.</summary>
    Minimized,
}

/// <summary>Regeln für „neben dem Cockpit“ (Kopf der Datei).</summary>
public static class BesideRestore
{
    /// <summary>Abweichung je Kante, die noch als „unverändert“ gilt (Pixel).</summary>
    public const int Tolerance = 2;

    /// <summary>Größter plausibler unsichtbarer Rand je Seite (Pixel); darüber oder darunter 0 gilt als Messfehler.</summary>
    public const int MaxFrameBorder = 32;

    /// <summary>Fensterrechteck, dessen sichtbarer Rahmen genau <paramref name="visible"/> ist: <paramref name="visible"/>
    /// plus Rand je Seite (<paramref name="windowRect"/> minus <paramref name="frameBounds"/>, gemessen am selben Fenster
    /// im selben Zustand).</summary>
    public static PixelRect Outer(PixelRect visible, PixelRect windowRect, PixelRect frameBounds)
    {
        if (frameBounds.Right <= frameBounds.Left || frameBounds.Bottom <= frameBounds.Top)
            return visible;   // keine Messung
        return new PixelRect(visible.Left - Border(frameBounds.Left - windowRect.Left),
                             visible.Top - Border(frameBounds.Top - windowRect.Top),
                             visible.Right + Border(windowRect.Right - frameBounds.Right),
                             visible.Bottom + Border(windowRect.Bottom - frameBounds.Bottom));
    }

    /// <summary>Rechteck in Bildschirm-Pixeln → Arbeitsbereichs-Koordinaten von <paramref name="screen"/> (Versatz der
    /// Taskleiste oben/links); ohne Bildschirm unverändert.</summary>
    public static PixelRect ToWorkspace(PixelRect screenRect, ScreenInfo? screen)
    {
        if (screen is null) return screenRect;
        var dx = screen.WorkArea.Left - screen.Bounds.Left;
        var dy = screen.WorkArea.Top - screen.Bounds.Top;
        return new PixelRect(screenRect.Left - dx, screenRect.Top - dy, screenRect.Right - dx, screenRect.Bottom - dy);
    }

    /// <summary>true, wenn das Fenster noch so steht, wie das Cockpit es gesetzt hat (Kopf, „Unchanged“).</summary>
    public static bool Unchanged(WindowShape set, WindowShape now)
    {
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(now);
        if (set.Minimized)
            return now.Minimized && Near(set.NormalRect, now.NormalRect);
        return !now.Minimized && !now.Maximized && Near(set.Rect, now.Rect);
    }

    /// <summary>Schritt beim Zurückstellen (Kopf, „Decide“): <paramref name="before"/> = Lage vor „neben“,
    /// <paramref name="set"/> = vom Cockpit gesetzt, <paramref name="now"/> = jetzt; <paramref name="active"/> =
    /// Hauptfenster ist das Vordergrundfenster.</summary>
    public static BesideRestoreStep Decide(WindowShape before, WindowShape set, WindowShape now, bool active)
    {
        ArgumentNullException.ThrowIfNull(before);
        if (!Unchanged(set, now)) return BesideRestoreStep.OwnerChanged;
        if (before.Minimized) return BesideRestoreStep.Minimized;
        if (before.Maximized) return active ? BesideRestoreStep.Maximize : BesideRestoreStep.NormalThenMaximize;
        return BesideRestoreStep.Normal;
    }

    private static bool Near(PixelRect a, PixelRect b) =>
        Math.Abs(a.Left - b.Left) <= Tolerance && Math.Abs(a.Top - b.Top) <= Tolerance
        && Math.Abs(a.Right - b.Right) <= Tolerance && Math.Abs(a.Bottom - b.Bottom) <= Tolerance;

    private static int Border(int value) => value is < 0 or > MaxFrameBorder ? 0 : value;
}
