// BesideArrangement.cs
// Stand: 2026-12-06
using System.Runtime.InteropServices;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.App.Platform;

internal sealed unsafe partial class BesideArrangement
{
    private const int SwShowMinimized = 2;
    private const int SwShowMaximized = 3;
    private const int SwShowNoActivate = 4;
    private const int SwShowMinNoActive = 7;
    private const uint WpfRestoreToMaximized = 0x2;

    private readonly WindowPlacementNative _beforeNative; // GetWindowPlacement vor „neben“
    private readonly WindowShape _before;                 // Lage vor „neben“ (Fensterrechteck, Zustand)
    private WindowShape _set;                             // so hat das Cockpit es zuletzt gesetzt

    private BesideArrangement(WindowPlacementNative beforeNative, WindowShape before, WindowShape set)
    {
        _beforeNative = beforeNative;
        _before = before;
        _set = set;
    }

    /// <summary>„maximiert“ wartet auf das nächste Aktivieren des Hauptfensters.</summary>
    public bool MaximizePending { get; private set; }

    /// <summary>Hauptfenster ohne Aktivieren auf <paramref name="mainRect"/> setzen (sichtbarer Rahmen, Bildschirm-Pixel aus
    /// AgentWindowLayout.Choose) und die Lage davor merken (Kopf, „Begin“). <paramref name="previous"/>: ein früheres
    /// „neben“, dessen „maximiert“ noch wartet. null, wenn Windows die Lage nicht liefert oder nicht übernimmt (dann ist
    /// nichts geändert bzw. nichts zurückzustellen).</summary>
    public static BesideArrangement? Begin(nint mainHwnd, PixelRect mainRect, FileLog log, BesideArrangement? previous = null)
    {
        ArgumentNullException.ThrowIfNull(log);
        if (!TryRead(mainHwnd, out var nowNative, out var now))
        {
            log.Warn($"Cockpit nicht schmaler gesetzt: Lage des Hauptfensters nicht lesbar (Win32-Fehler {Marshal.GetLastPInvokeError()}).");
            return null;
        }
        var (beforeNative, before) = (nowNative, now);
        var inherited = previous is { MaximizePending: true } && BesideRestore.Unchanged(previous._set, now);
        if (inherited)
            (beforeNative, before) = (previous!._beforeNative, previous._before);   // ursprünglich maximiert

        var screen = AgentWindowLayout.ScreenOf(ScreenList.Query(), mainRect);
        var wp = nowNative;
        wp.length = sizeof(WindowPlacementNative);
        wp.flags = 0;   // auch WPF_RESTORETOMAXIMIZED weg: aus „minimiert“ wieder nach „normal“
        wp.rcNormalPosition = ToNative(BesideRestore.ToWorkspace(mainRect, screen));
        wp.showCmd = now.Minimized ? SwShowMinNoActive : SwShowNoActivate;
        if (!SetWindowPlacement(mainHwnd, &wp))
        {
            log.Warn($"Cockpit nicht schmaler gesetzt (Win32-Fehler {Marshal.GetLastPInvokeError()}).");
            return null;
        }
        var outer = mainRect;
        if (!now.Minimized)
        {
            // Rand erst jetzt messen (Zustand normal; ein maximiertes Fenster hat einen anderen) und einmal nachsetzen.
            outer = WindowPosition.OuterRect(mainHwnd, mainRect);
            if (!WindowPosition.MoveNoActivate(mainHwnd, outer))
                log.Warn("Cockpit: Rechteck „neben“ nicht nachgesetzt (unsichtbarer Rand bleibt sichtbar).");
        }
        if (!TryRead(mainHwnd, out _, out var set))
            set = now.Minimized ? now with { NormalRect = FromNative(wp.rcNormalPosition) } : new WindowShape(outer, false, false, outer);
        log.Info($"Cockpit schmaler gesetzt (neben dem Agentenfenster): {set.Rect.Right - set.Rect.Left}×{set.Rect.Bottom - set.Rect.Top}, "
                 + $"Rand {mainRect.Left - outer.Left}/{mainRect.Top - outer.Top}/{outer.Right - mainRect.Right}/{outer.Bottom - mainRect.Bottom}, "
                 + $"vorher {StateText(before)}{(inherited ? " (nachgeholtes Maximieren übernommen)" : "")}."); // de: Protokoll
        return new BesideArrangement(beforeNative, before, set);
    }

    /// <summary>Beim Schließen des Agentenfensters (jeder Weg): Lage von vorher zurück, wenn das Hauptfenster noch so
    /// steht, wie das Cockpit es gesetzt hat (Kopf, „RestoreIfUnchanged“). true = zurückgesetzt (bzw. normal, und
    /// „maximiert“ wartet: <see cref="MaximizePending"/>).</summary>
    public bool RestoreIfUnchanged(nint mainHwnd, FileLog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        MaximizePending = false;
        if (!TryRead(mainHwnd, out _, out var now))
        {
            log.Warn($"Cockpit-Größe nicht zurückgesetzt: Lage des Hauptfensters nicht lesbar (Win32-Fehler {Marshal.GetLastPInvokeError()}).");
            return false;
        }
        var step = BesideRestore.Decide(_before, _set, now, WindowPosition.Foreground() == mainHwnd);
        bool ok;
        switch (step)
        {
            case BesideRestoreStep.OwnerChanged:
                log.Info("Cockpit-Größe nicht zurückgesetzt: vom Owner geändert.");
                return false;
            case BesideRestoreStep.Minimized:
                ok = Place(mainHwnd, SwShowMinNoActive);
                break;
            case BesideRestoreStep.Maximize:
                ok = Place(mainHwnd, SwShowMaximized);   // das Hauptfenster ist das Vordergrundfenster
                break;
            case BesideRestoreStep.NormalThenMaximize:
                ok = NormalOverWorkArea(mainHwnd);
                if (ok && TryRead(mainHwnd, out _, out var middle))
                {
                    _set = middle;
                    MaximizePending = true;
                }
                break;
            default:
                ok = WindowPosition.MoveNoActivate(mainHwnd, _before.Rect);
                break;
        }
        if (!ok)
        {
            log.Warn($"Cockpit-Größe nicht zurückgesetzt (Win32-Fehler {Marshal.GetLastPInvokeError()}).");
            return false;
        }
        log.Info(MaximizePending
                     ? "Cockpit-Größe zurückgesetzt; „maximiert“ folgt beim nächsten Aktivieren." // de: Protokoll
                     : "Cockpit-Größe zurückgesetzt."); // de: Protokoll
        return true;
    }

    public bool MaximizeIfUnchanged(nint mainHwnd, FileLog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        if (!MaximizePending) return false;
        MaximizePending = false;
        if (!TryRead(mainHwnd, out _, out var now) || !BesideRestore.Unchanged(_set, now))
        {
            log.Info("Cockpit nicht wieder maximiert: vom Owner geändert.");
            return false;
        }
        if (!Place(mainHwnd, SwShowMaximized))
        {
            log.Warn($"Cockpit nicht wieder maximiert (Win32-Fehler {Marshal.GetLastPInvokeError()}).");
            return false;
        }
        log.Info("Cockpit wieder maximiert.");
        return true;
    }

    public WindowPlacement? OriginalIfUnchanged(nint mainHwnd, FileLog log, bool forFrame = false)
    {
        ArgumentNullException.ThrowIfNull(log);
        if (!forFrame)
            MaximizePending = false;
        if (!TryRead(mainHwnd, out _, out var now) || !BesideRestore.Unchanged(_set, now))
        {
            log.Info(forFrame
                         ? "Rahmen: „neben“ vom Owner geändert; die Lage von jetzt gilt als Lage vor dem Rahmen." // de: Protokoll
                         : "Cockpit-Größe beim Beenden nicht zurückgesetzt: vom Owner geändert."); // de: Protokoll
            return null;
        }
        var r = _beforeNative.rcNormalPosition;
        var maximized = _beforeNative.showCmd == SwShowMaximized
            || (_beforeNative.showCmd == SwShowMinimized && (_beforeNative.flags & WpfRestoreToMaximized) != 0);
        log.Info(forFrame
                     ? "Rahmen: die Lage vor „neben“ gilt als Lage vor dem Rahmen." // de: Protokoll
                     : "Cockpit-Größe zurückgesetzt (beim Beenden: window.json bekommt die Lage von vorher)."); // de: Protokoll
        return new WindowPlacement(r.left, r.top, r.right - r.left, r.bottom - r.top, maximized);
    }

    /// <summary>Gemerkte Lage mit <paramref name="showCmd"/> zurück (rcNormalPosition von vorher).</summary>
    private bool Place(nint hwnd, int showCmd)
    {
        var wp = _beforeNative;
        wp.length = sizeof(WindowPlacementNative);
        wp.flags = 0;
        wp.showCmd = showCmd;
        return SetWindowPlacement(hwnd, &wp);
    }

    /// <summary>Vorher maximiert, Hauptfenster nicht aktiv: normal, sichtbarer Rahmen = Arbeitsbereich seines Bildschirms;
    /// ohne Bildschirm das alte Wiederherstellungsrechteck (beides ohne Aktivieren).</summary>
    private bool NormalOverWorkArea(nint hwnd)
    {
        if (AgentWindowLayout.ScreenOf(ScreenList.Query(), _before.Rect) is not { } screen)
            return Place(hwnd, SwShowNoActivate);
        return WindowPosition.MoveNoActivate(hwnd, WindowPosition.OuterRect(hwnd, screen.WorkArea));
    }

    private static string StateText(WindowShape shape) =>
        shape.Minimized ? "minimiert" : shape.Maximized ? "maximiert" : "normal";

    /// <summary>Lage jetzt: GetWindowPlacement, GetWindowRect, IsZoomed, IsIconic.</summary>
    private static bool TryRead(nint hwnd, out WindowPlacementNative native, out WindowShape shape)
    {
        native = new WindowPlacementNative { length = sizeof(WindowPlacementNative) };
        shape = null!;
        if (hwnd == 0) return false;
        fixed (WindowPlacementNative* p = &native)
        {
            if (!GetWindowPlacement(hwnd, p)) return false;
        }
        if (ScreenList.WindowRect(hwnd) is not { } rect) return false;
        shape = new WindowShape(rect, WindowPosition.IsMaximized(hwnd), WindowPosition.IsMinimized(hwnd), FromNative(native.rcNormalPosition));
        return true;
    }

    private static RectNative ToNative(PixelRect r) => new() { left = r.Left, top = r.Top, right = r.Right, bottom = r.Bottom };

    private static PixelRect FromNative(RectNative r) => new(r.left, r.top, r.right, r.bottom);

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
