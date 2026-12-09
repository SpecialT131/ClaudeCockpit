// FrameArrangement.cs – Rahmen der Zentrale: Hauptfenster eines Cockpits ohne Aktivieren in das Rechteck der Zentrale legen
//                       und heben, die Lage davor halten und beim Lösen zurückgeben (oder um 32 px versetzen)
// Stand: 2026-11-22
using System.Runtime.InteropServices;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.App.Platform;

internal sealed unsafe partial class FrameArrangement
{
    private const int SwShowMaximized = 3;
    private const int SwShowNoActivate = 4;
    private const int SwShowMinNoActive = 7;
    private const uint WpfRestoreToMaximized = 0x2;

    private WindowShape? _set;   // nach NormalThenMaximize: so hat das Cockpit es gesetzt (Vergleich für „maximiert“)

    private FrameArrangement(WindowPlacement? before, PixelRect rect)
    {
        Before = before;
        Rect = rect;
    }

    /// <summary>Lage vor dem Rahmen (Arbeitsbereichs-Koordinaten samt „maximiert“, wie window.json); null = keine (Start
    /// mit <c>--cockpit-frame</c>).</summary>
    public WindowPlacement? Before { get; }

    /// <summary>Rechteck des Rahmens (sichtbarer Rahmen in Bildschirm-Pixeln), zuletzt gelegt.</summary>
    public PixelRect Rect { get; private set; }

    /// <summary>Nach dem Lösen wartet „maximiert“ auf das nächste Aktivieren (<see cref="MaximizeIfUnchanged"/>).</summary>
    public bool MaximizePending { get; private set; }

    /// <summary>In den Rahmen legen (Kopf, „Begin“): <paramref name="rect"/> = sichtbarer Rahmen (Bildschirm-Pixel, von
    /// FrameLayout.Check geprüft), <paramref name="before"/> = Lage vor dem Rahmen, <paramref name="raise"/> = danach oben in der
    /// Z-Reihenfolge, <paramref name="keepMinimized"/> = bleibt minimiert. null, wenn Windows die Lage nicht liefert oder nicht übernimmt (dann ist nichts geändert).</summary>
    public static FrameArrangement? Begin(nint hwnd, PixelRect rect, WindowPlacement? before, bool raise, FileLog log,
                                          bool keepMinimized = false)
    {
        ArgumentNullException.ThrowIfNull(log);
        var arrangement = new FrameArrangement(before, rect);
        return arrangement.Place(hwnd, rect, raise, log, keepMinimized) ? arrangement : null;
    }

    /// <summary>Start mit <c>--cockpit-frame</c> (Kopf, „AtStart“): Rechteck ohne Lage davor; gesetzt hat es der Aufrufer.</summary>
    public static FrameArrangement AtStart(PixelRect rect) => new(null, rect);

    /// <summary>Fenster ohne Aktivieren auf <paramref name="rect"/> setzen (Kopf, „Place“), mit <paramref name="raise"/>
    /// danach oben in der Z-Reihenfolge; mit <paramref name="keepMinimized"/>
    /// nur die Normallage, es bleibt minimiert. true = gesetzt (das Rechteck gilt dann als zuletzt gelegt).</summary>
    public bool Place(nint hwnd, PixelRect rect, bool raise, FileLog log, bool keepMinimized = false)
    {
        ArgumentNullException.ThrowIfNull(log);
        var wp = new WindowPlacementNative { length = sizeof(WindowPlacementNative) };
        if (hwnd == 0 || !GetWindowPlacement(hwnd, &wp))
        {
            log.Warn($"Rahmen: nicht gelegt (Lage nicht lesbar, Win32-Fehler {Marshal.GetLastPInvokeError()}).");
            return false;
        }
        var screen = AgentWindowLayout.ScreenOf(ScreenList.Query(), rect);
        wp.length = sizeof(WindowPlacementNative);
        wp.flags = 0;   // auch WPF_RESTORETOMAXIMIZED weg: aus „minimiert“ nach „normal“ (bzw. später beim Wiederherstellen)
        wp.showCmd = keepMinimized ? SwShowMinNoActive : SwShowNoActivate;
        wp.rcNormalPosition = ToNative(BesideRestore.ToWorkspace(rect, screen));
        if (!SetWindowPlacement(hwnd, &wp))
        {
            log.Warn($"Rahmen: nicht gelegt (Win32-Fehler {Marshal.GetLastPInvokeError()}).");
            return false;
        }
        Rect = rect;
        MaximizePending = false;
        _set = null;
        if (keepMinimized)
        {
            // bleibt minimiert (kein SetWindowPos, das es zeigen bzw. heben könnte); den Rand gleicht Fit beim
            // Wiederherstellen aus. Die minimierte Lage ist die letzte eigene, ihre Normallage die des Rahmens.
            if (TryReadShape(hwnd, out var minimized))
            {
                SetShape = minimized;
                FrameNormal = minimized.NormalRect;
            }
            return true;
        }
        // Rand erst jetzt messen (Zustand normal; ein maximiertes Fenster hat einen anderen) und einmal setzen.
        var outer = WindowPosition.OuterRect(hwnd, rect);
        var placed = raise ? WindowPosition.MoveToTopNoActivate(hwnd, outer) : WindowPosition.MoveNoActivate(hwnd, outer);
        if (!placed)
            log.Warn($"Rahmen: Rechteck nicht nachgesetzt (Win32-Fehler {Marshal.GetLastPInvokeError()}; unsichtbarer Rand bleibt sichtbar).");
        RememberSet(hwnd, placed: true);
        return true;
    }

    /// <summary>Letzte eigene Lage im Rahmen: Vergleich
    /// „seitdem unbewegt“ und „Normallage ist der Rahmen“ nach detach oder Lösen von Hand (FrameRestore.AfterFrame). null,
    /// solange noch keine gemessen ist (Start mit --cockpit-frame vor dem ersten Zeigen).</summary>
    public WindowShape? SetShape { get; private set; }

    /// <summary>rcNormalPosition des vollen Rahmens: auch sie zählt in
    /// FrameRestore.AfterFrame als Rahmenrechteck, wenn die letzte eigene Lage „neben“ im Rahmen schmaler war. null, solange
    /// noch keine gemessen ist.</summary>
    public PixelRect? FrameNormal { get; private set; }

    /// <summary>Lage von jetzt als letzte eigene Lage im Rahmen merken (nach Place, Fit und jeder eigenen Lage „neben“ im
    /// Rahmen; nicht minimiert, sonst bleibt die vorige); mit <paramref name="placed"/> (Place, Fit ohne „neben“) auch als
    /// Normallage des vollen Rahmens.</summary>
    public void RememberSet(nint hwnd, bool placed = false)
    {
        if (!TryReadShape(hwnd, out var shape) || shape.Minimized) return;
        SetShape = shape;
        if (placed && !shape.Maximized)
            FrameNormal = shape.NormalRect;
    }

    /// <summary>Nach dem Lösen ohne Lage davor: die gelöste (versetzte) Lage als letzte eigene Lage merken,
    /// auch minimiert (dann zählt ihr Wiederherstellungsrechteck); FrameNormal bleibt der volle Rahmen.</summary>
    public void RememberReleased(nint hwnd)
    {
        if (TryReadShape(hwnd, out var shape))
            SetShape = shape;
    }

    /// <summary>Lage jetzt (GetWindowPlacement, GetWindowRect, IsZoomed, IsIconic); null, wenn nicht lesbar.</summary>
    public static WindowShape? ReadShape(nint hwnd) => TryReadShape(hwnd, out var shape) ? shape : null;

    /// <summary>Randausgleich bzw. DPI-Nachsetzen (Kopf, „Fit“): nur beim normalen, sichtbaren Fenster, nur wenn es nicht
    /// genau auf OuterRect(<see cref="Rect"/>) steht. true = nachgesetzt.</summary>
    public bool Fit(nint hwnd)
    {
        if (hwnd == 0 || WindowPosition.IsMinimized(hwnd) || WindowPosition.IsMaximized(hwnd)) return false;
        var outer = WindowPosition.OuterRect(hwnd, Rect);
        if (ScreenList.WindowRect(hwnd) is { } now && now == outer) return false;
        return WindowPosition.MoveNoActivate(hwnd, outer);
    }

    /// <summary>Nur nach oben in der Z-Reihenfolge, ohne Aktivieren (Kopf, „Raise“).</summary>
    public static bool Raise(nint hwnd) => WindowPosition.RaiseNoActivate(hwnd);

    /// <summary>Aus dem Rahmen lösen (Kopf, „Release“). Liefert den Schritt; null = Windows hat abgelehnt (Warnung im
    /// Protokoll). Danach ist <see cref="MaximizePending"/> gesetzt, wenn „maximiert“ auf das nächste Aktivieren wartet.</summary>
    public FrameReleaseStep? Release(nint hwnd, FileLog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        MaximizePending = false;
        var step = FrameRestore.Decide(Before, WindowPosition.IsMinimized(hwnd), WindowPosition.Foreground() == hwnd);
        var ok = step switch
        {
            FrameReleaseStep.Minimized => PlaceMinimized(hwnd),
            FrameReleaseStep.Offset => MoveOffset(hwnd),
            FrameReleaseStep.Maximize => PlaceBefore(hwnd, SwShowMaximized),   // das Fenster ist das Vordergrundfenster
            FrameReleaseStep.NormalThenMaximize => NormalOverWorkArea(hwnd),
            _ => PlaceBefore(hwnd, SwShowNoActivate),
        };
        if (!ok)
        {
            log.Warn($"Rahmen: nicht zurückgelegt (Win32-Fehler {Marshal.GetLastPInvokeError()}).");
            return null;
        }
        if (step == FrameReleaseStep.NormalThenMaximize && TryReadShape(hwnd, out var middle))
        {
            _set = middle;
            MaximizePending = true;
        }
        return step;
    }

    public bool MaximizeIfUnchanged(nint hwnd, FileLog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        if (!MaximizePending) return false;
        MaximizePending = false;
        if (_set is not { } set || !TryReadShape(hwnd, out var now) || !BesideRestore.Unchanged(set, now))
        {
            log.Info("Rahmen: Cockpit nicht wieder maximiert: vom Owner geändert.");
            return false;
        }
        if (!PlaceBefore(hwnd, SwShowMaximized))
        {
            log.Warn($"Rahmen: Cockpit nicht wieder maximiert (Win32-Fehler {Marshal.GetLastPInvokeError()}).");
            return false;
        }
        log.Info("Rahmen: Cockpit wieder maximiert.");
        return true;
    }

    /// <summary>Solange „maximiert“ wartet (Kopf, „OriginalIfUnchanged“): die Lage davor, wenn das Fenster noch so steht, wie
    /// das Lösen es gesetzt hat; sonst null. Nur lesend.</summary>
    public WindowPlacement? OriginalIfUnchanged(nint hwnd)
    {
        if (!MaximizePending || _set is not { } set || !TryReadShape(hwnd, out var now) || !BesideRestore.Unchanged(set, now))
            return null;
        return Before;
    }

    /// <summary>Lage davor mit <paramref name="showCmd"/> (rcNormalPosition aus <see cref="Before"/>), zweimal wie
    /// WindowPlacementStore.Apply: Landet das Fenster dabei auf einem Bildschirm mit anderer
    /// Skalierung, übernimmt WPF beim ersten Aufruf das Rechteck von WM_DPICHANGED; der zweite setzt die Lage auf dem
    /// richtigen Bildschirm.</summary>
    private bool PlaceBefore(nint hwnd, int showCmd)
    {
        if (Before is not { } before) return false;
        var wp = new WindowPlacementNative { length = sizeof(WindowPlacementNative) };
        if (!GetWindowPlacement(hwnd, &wp)) return false;
        wp.length = sizeof(WindowPlacementNative);
        wp.flags = 0;
        wp.showCmd = showCmd;
        wp.rcNormalPosition = ToNative(RectOf(before));
        return SetWindowPlacement(hwnd, &wp) && SetWindowPlacement(hwnd, &wp);
    }

    /// <summary>Sichtbaren Rahmen ohne Aktivieren auf <paramref name="visible"/> setzen und nachsetzen: wechselte dabei die Skalierung, misst es den Rand neu und setzt einmal nach
    /// (**Annahme** wie bei <see cref="PlaceBefore"/>).</summary>
    private static bool MoveVisible(nint hwnd, PixelRect visible)
    {
        if (!WindowPosition.MoveNoActivate(hwnd, WindowPosition.OuterRect(hwnd, visible))) return false;
        var again = WindowPosition.OuterRect(hwnd, visible);
        if (ScreenList.WindowRect(hwnd) is { } now && now == again) return true;
        return WindowPosition.MoveNoActivate(hwnd, again);
    }

    /// <summary>Minimiert gelöst: nur das Wiederherstellungsrechteck (Lage davor bzw. um den Versatz verschoben), bleibt
    /// minimiert.</summary>
    private bool PlaceMinimized(nint hwnd)
    {
        var wp = new WindowPlacementNative { length = sizeof(WindowPlacementNative) };
        if (!GetWindowPlacement(hwnd, &wp)) return false;
        wp.length = sizeof(WindowPlacementNative);
        if (Before is { } before)
        {
            wp.rcNormalPosition = ToNative(RectOf(before));
            wp.flags = before.Maximized ? WpfRestoreToMaximized : 0;   // mit SW_SHOWMINNOACTIVE: Annahme (Kopf)
        }
        else
        {
            // Ohne Lage davor: das Wiederherstellungsrechteck um denselben Versatz wie der sichtbare Rahmen.
            var moved = FrameRestore.Offset(Rect, AgentWindowLayout.ScreenOf(ScreenList.Query(), Rect));
            var r = wp.rcNormalPosition;
            wp.rcNormalPosition = new RectNative
            {
                left = r.left + (moved.Left - Rect.Left),
                top = r.top + (moved.Top - Rect.Top),
                right = r.right + (moved.Right - Rect.Right),
                bottom = r.bottom + (moved.Bottom - Rect.Bottom),
            };
            wp.flags = 0;
        }
        wp.showCmd = SwShowMinNoActive;
        return SetWindowPlacement(hwnd, &wp);
    }

    /// <summary>Ohne Lage davor: sichtbarer Rahmen nach FrameRestore.Offset, ohne Aktivieren.</summary>
    private bool MoveOffset(nint hwnd)
    {
        var visible = WindowPosition.FrameBounds(hwnd) ?? Rect;
        var target = FrameRestore.Offset(visible, AgentWindowLayout.ScreenOf(ScreenList.Query(), visible));
        return MoveVisible(hwnd, target);
    }

    /// <summary>Vorher maximiert, Fenster nicht aktiv: normal, sichtbarer Rahmen = Arbeitsbereich des Bildschirms der Lage
    /// davor; ohne Bildschirm die Lage davor normal (beides ohne Aktivieren).</summary>
    private bool NormalOverWorkArea(nint hwnd)
    {
        if (Before is not { } before) return false;
        if (AgentWindowLayout.ScreenOf(ScreenList.Query(), RectOf(before)) is not { } screen)
            return PlaceBefore(hwnd, SwShowNoActivate);
        return MoveVisible(hwnd, screen.WorkArea);
    }

    private static PixelRect RectOf(WindowPlacement p) => new(p.Left, p.Top, p.Left + p.Width, p.Top + p.Height);

    /// <summary>Lage jetzt: GetWindowPlacement, GetWindowRect, IsZoomed, IsIconic.</summary>
    private static bool TryReadShape(nint hwnd, out WindowShape shape)
    {
        shape = null!;
        var native = new WindowPlacementNative { length = sizeof(WindowPlacementNative) };
        if (hwnd == 0 || !GetWindowPlacement(hwnd, &native)) return false;
        if (ScreenList.WindowRect(hwnd) is not { } rect) return false;
        var n = native.rcNormalPosition;
        shape = new WindowShape(rect, WindowPosition.IsMaximized(hwnd), WindowPosition.IsMinimized(hwnd),
                                new PixelRect(n.left, n.top, n.right, n.bottom));
        return true;
    }

    private static RectNative ToNative(PixelRect r) => new() { left = r.Left, top = r.Top, right = r.Right, bottom = r.Bottom };

    [StructLayout(LayoutKind.Sequential)]
    private struct RectNative
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointNative
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPlacementNative
    {
        public int length;
        public uint flags;
        public int showCmd;
        public PointNative ptMinPosition;
        public PointNative ptMaxPosition;
        public RectNative rcNormalPosition;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowPlacement(nint hWnd, WindowPlacementNative* lpwndpl);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPlacement(nint hWnd, WindowPlacementNative* lpwndpl);
}
