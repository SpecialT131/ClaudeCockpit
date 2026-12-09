// FrameRestore.cs – Regeln ohne Fenster für das Hauptfenster eines Cockpits im Rahmen der Zentrale: welche Lage vor dem
//                   Rahmen gilt (Schachtelung mit „neben“), welcher Schritt beim Lösen, der Versatz ohne gemerkte Lage und
//                   ob ein Wechsel der Skalierung das Fenster auf dem Bildschirm des Rahmens ließ
// Stand: 2026-11-22
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Central;

/// <summary>Schritt beim Lösen aus dem Rahmen (<see cref="FrameRestore.Decide"/>).</summary>
public enum FrameReleaseStep
{
    /// <summary>Das Fenster ist minimiert: nur das Wiederherstellungsrechteck zurück, es bleibt minimiert.</summary>
    Minimized,

    /// <summary>Keine Lage vor dem Rahmen (Start mit <c>--cockpit-frame</c>): um <see cref="FrameRestore.ReleaseOffset"/>
    /// versetzt.</summary>
    Offset,

    /// <summary>Vorher normal: das alte Rechteck, ohne Aktivieren.</summary>
    Normal,

    /// <summary>Vorher maximiert, Fenster aktiv: sofort maximieren.</summary>
    Maximize,

    /// <summary>Vorher maximiert, Fenster nicht aktiv: sofort normal über dem Arbeitsbereich, maximieren beim nächsten
    /// Aktivieren.</summary>
    NormalThenMaximize,
}

/// <summary>Was ein Befehl Frame bzw. FrameStay am Cockpit tut (<see cref="FrameRestore.CommandStep"/>).</summary>
public enum FrameCommandStep
{
    /// <summary>Nichts (FrameStay mit gleichem Rechteck, auch an ein minimiertes Fenster).</summary>
    Nothing,

    /// <summary>Liegt schon so: nur über die Zentrale heben, ohne Aktivieren (Frame).</summary>
    Raise,

    /// <summary>Legen (Frame hebt dabei; FrameStay an ein minimiertes Fenster setzt nur die Normallage,
    /// <see cref="FrameRestore.KeepsMinimized"/>).</summary>
    Place,
}

/// <summary>Regeln für das Hauptfenster im Rahmen der Zentrale (Kopf der Datei).</summary>
public static class FrameRestore
{
    /// <summary>Versatz nach rechts und unten beim Lösen ohne gemerkte Lage, in Pixeln.</summary>
    public const int ReleaseOffset = 32;

    /// <summary>Lage vor dem Rahmen beim Einlegen (Kopf, „BeforeFrame“): <paramref name="framed"/> = liegt schon im Rahmen,
    /// <paramref name="frameBefore"/> = dessen Lage davor, <paramref name="besideOriginal"/> = Lage vor einem laufenden
    /// „neben“ bzw. vor einem wartenden „maximiert“, <paramref name="current"/> = Lage von jetzt.</summary>
    public static WindowPlacement? BeforeFrame(bool framed, WindowPlacement? frameBefore, WindowPlacement? besideOriginal,
                                               WindowPlacement? current) =>
        framed ? frameBefore : besideOriginal ?? current;

    /// <summary>Schritt beim Lösen (Kopf, „Decide“): <paramref name="before"/> = Lage vor dem Rahmen (null = keine),
    /// <paramref name="minimized"/> = das Fenster ist jetzt minimiert, <paramref name="active"/> = es ist das
    /// Vordergrundfenster.</summary>
    public static FrameReleaseStep Decide(WindowPlacement? before, bool minimized, bool active)
    {
        if (minimized) return FrameReleaseStep.Minimized;
        if (before is null) return FrameReleaseStep.Offset;
        if (before.Maximized) return active ? FrameReleaseStep.Maximize : FrameReleaseStep.NormalThenMaximize;
        return FrameReleaseStep.Normal;
    }

    /// <summary>Sichtbarer Rahmen nach dem Lösen ohne gemerkte Lage (Kopf, „Offset“); <paramref name="screen"/> = der
    /// Bildschirm des Rahmens (null = unbekannt).</summary>
    public static PixelRect Offset(PixelRect visible, ScreenInfo? screen)
    {
        var shifted = new PixelRect(visible.Left + ReleaseOffset, visible.Top + ReleaseOffset,
                                    visible.Right + ReleaseOffset, visible.Bottom + ReleaseOffset);
        if (screen is null) return shifted;
        var right = Math.Min(shifted.Right, screen.WorkArea.Right);
        var bottom = Math.Min(shifted.Bottom, screen.WorkArea.Bottom);
        long width = (long)visible.Right - visible.Left, height = (long)visible.Bottom - visible.Top;
        if (2L * (right - shifted.Left) < width || 2L * (bottom - shifted.Top) < height) return shifted;
        return new PixelRect(shifted.Left, shifted.Top, right, bottom);
    }

    /// <summary>Seit der letzten eigenen Lage im Rahmen (<paramref name="set"/>) nicht bewegt (Kopf, „Unmoved“): minimiert mit
    /// gleichem Wiederherstellungsrechteck und ohne Wiederherstellen nach „maximiert“, sonst nicht maximiert und gleiches Fensterrechteck
    /// (je ± BesideRestore.Tolerance).</summary>
    public static bool Unmoved(WindowShape set, WindowShape now, bool restoresMaximized = false)
    {
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(now);
        return now.Minimized
            ? !restoresMaximized && Near(now.NormalRect, set.NormalRect)
            : !now.Maximized && Near(now.Rect, set.Rect);
    }

    /// <summary>Normallage von <paramref name="placement"/> (rcNormalPosition) gleich <paramref name="normal"/> (± Toleranz)?</summary>
    public static bool SameNormal(WindowPlacement placement, PixelRect normal)
    {
        ArgumentNullException.ThrowIfNull(placement);
        return Near(new PixelRect(placement.Left, placement.Top, placement.Left + placement.Width, placement.Top + placement.Height), normal);
    }

    /// <summary>Lage nach dem Rahmen: <paramref name="before"/> = Lage vor dem Rahmen,
    /// <paramref name="setNormal"/> = rcNormalPosition der letzten eigenen Lage im Rahmen, <paramref name="unmoved"/> = seitdem
    /// nicht bewegt, <paramref name="current"/> = Lage jetzt (null = nicht lesbar), <paramref name="frameNormal"/> =
    /// rcNormalPosition des vollen Rahmens. null = keine Lage (window.json bleibt; beim Einlegen keine Lage davor).</summary>
    public static WindowPlacement? AfterFrame(WindowPlacement? before, PixelRect setNormal, bool unmoved, WindowPlacement? current,
                                              PixelRect? frameNormal = null)
    {
        if (unmoved) return before;
        if (current is null) return null;
        if (!SameNormal(current, setNormal) && !(frameNormal is { } frame && SameNormal(current, frame))) return current;
        return before is null ? null : before with { Maximized = current.Maximized };
    }

    public static bool KeepAfterRelease(WindowPlacement? before, FrameReleaseStep? step) => step is null || before is null;

    /// <summary>Was ein Befehl Frame (<paramref name="raise"/>) bzw. FrameStay am Cockpit tut: <paramref name="sameRect"/> = liegt schon im Rahmen mit diesem Rechteck, <paramref name="settled"/> = die
    /// Platzierung ist abgeschlossen bzw. wartet nur auf das Wiederherstellen eines minimiert gelegten Fensters,
    /// <paramref name="minimized"/> = das Fenster ist minimiert.</summary>
    public static FrameCommandStep CommandStep(bool sameRect, bool settled, bool minimized, bool raise)
    {
        if (sameRect && settled)
        {
            if (!minimized) return raise ? FrameCommandStep.Raise : FrameCommandStep.Nothing;
            if (!raise) return FrameCommandStep.Nothing;   // FrameStay: bleibt minimiert, die Normallage ist schon der Rahmen
        }
        return FrameCommandStep.Place;
    }

    /// <summary>Bleibt das Fenster beim Legen minimiert? Nur FrameStay an ein
    /// minimiertes Fenster: dann setzt das Cockpit nur die Normallage (SW_SHOWMINNOACTIVE).</summary>
    public static bool KeepsMinimized(bool raise, bool minimized) => !raise && minimized;

    /// <summary>Rechteck des Cockpits für „neben“ im Rahmen: nur bei
    /// <see cref="AutoLayoutKind.Beside"/> mit Rechteck und wenn das Agentenfenster folgen kann; sonst null (das Cockpit
    /// behält seine Fläche).</summary>
    public static PixelRect? BesideTarget(AutoLayout layout, bool agentCanFollow)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return layout.Kind == AutoLayoutKind.Beside && agentCanFollow ? layout.MainRect : null;
    }

    private static bool Near(PixelRect a, PixelRect b) =>
        Math.Abs(a.Left - b.Left) <= BesideRestore.Tolerance && Math.Abs(a.Top - b.Top) <= BesideRestore.Tolerance
        && Math.Abs(a.Right - b.Right) <= BesideRestore.Tolerance && Math.Abs(a.Bottom - b.Bottom) <= BesideRestore.Tolerance;

    /// <summary>Liegt das Fenster (<paramref name="now"/>, GetWindowRect) nach einem Wechsel der Skalierung noch auf dem
    /// Bildschirm des Rahmens <paramref name="frame"/> (Kopf, „SameScreen“)? Ohne Messung oder Bildschirme false.</summary>
    public static bool SameScreen(IReadOnlyList<ScreenInfo> screens, PixelRect frame, PixelRect? now)
    {
        ArgumentNullException.ThrowIfNull(screens);
        if (now is not { } rect) return false;
        return AgentWindowLayout.ScreenOf(screens, frame) is { } a && AgentWindowLayout.ScreenOf(screens, rect) is { } b
               && a.Bounds == b.Bounds;
    }
}
