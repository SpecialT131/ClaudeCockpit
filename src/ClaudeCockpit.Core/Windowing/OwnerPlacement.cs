// OwnerPlacement.cs
// Stand: 2026-11-08
namespace ClaudeCockpit.Core.Windowing;

public enum OwnerPlacementChange
{
    None,
    /// <summary>Maximiert (Doppelklick auf den Titel, Win+↑, an den oberen Rand gezogen).</summary>
    Maximized,
    /// <summary>Angedockt (Win+←/→, an einen Rand gezogen, Snap-Layout).</summary>
    Snapped,
    /// <summary>Verschoben oder in der Größe geändert (auch auf einen anderen Bildschirm).</summary>
    Moved,
}

public static class OwnerPlacement
{
    public static OwnerPlacementChange Detect(PixelRect? lastSet, PixelRect? now, bool maximized, bool minimized,
                                              bool snapped, bool ownPlacement, bool setMaximized = false)
    {
        if (ownPlacement || minimized) return OwnerPlacementChange.None;
        if (maximized && !setMaximized) return OwnerPlacementChange.Maximized;   // selbst maximiert: Vergleich unten
        if (!maximized && snapped) return OwnerPlacementChange.Snapped;          // „maximiert“ geht „angedockt“ vor
        if (lastSet is not { } set || now is not { } current) return OwnerPlacementChange.None;
        return Near(set, current) ? OwnerPlacementChange.None : OwnerPlacementChange.Moved;
    }

    /// <summary>Lage für die eigene Lage dieser Sitzung beim Schließen (Kopf, „AtClose“): <paramref name="normal"/> =
    /// GetWindowPlacement (rcNormalPosition, samt „maximiert“), <paramref name="windowRect"/> = GetWindowRect (null = nicht
    /// lesbar), <paramref name="arranged"/> = angedockt (IsWindowArranged), <paramref name="screens"/> = Bildschirme.</summary>
    public static WindowPlacement AtClose(WindowPlacement normal, PixelRect? windowRect, bool arranged,
                                          IReadOnlyList<ScreenInfo> screens)
    {
        ArgumentNullException.ThrowIfNull(normal);
        ArgumentNullException.ThrowIfNull(screens);
        if (!arranged || windowRect is not { } rect) return normal;
        var r = BesideRestore.ToWorkspace(rect, AgentWindowPlacement.Largest(screens, rect));
        return new WindowPlacement(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, false);
    }

    private static bool Near(PixelRect a, PixelRect b) =>
        Math.Abs(a.Left - b.Left) <= BesideRestore.Tolerance && Math.Abs(a.Top - b.Top) <= BesideRestore.Tolerance
        && Math.Abs(a.Right - b.Right) <= BesideRestore.Tolerance && Math.Abs(a.Bottom - b.Bottom) <= BesideRestore.Tolerance;
}
