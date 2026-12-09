// WindowPosition.cs – Fenster platzieren und in der Z-Reihenfolge einordnen, ohne zu aktivieren; Mauszeiger über einem
//                     Fenster; Vordergrundfenster
// Stand: 2026-11-21
using System.Runtime.InteropServices;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.App.Platform;

internal static partial class WindowPosition
{
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoOwnerZOrder = 0x0200;
    private const uint GaRoot = 2;
    private const nint HwndTop = 0;

    /// <summary>Setzt das Fensterrechteck (wie GetWindowRect) ohne Aktivieren und ohne die Z-Reihenfolge zu ändern; ein
    /// verstecktes Fenster bleibt versteckt. false ohne Handle, bei leerem Rechteck oder wenn Windows ablehnt.</summary>
    public static bool MoveNoActivate(nint hwnd, PixelRect rect)
    {
        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;
        if (hwnd == 0 || width <= 0 || height <= 0) return false;
        return SetWindowPos(hwnd, 0, rect.Left, rect.Top, width, height, SwpNoActivate | SwpNoZOrder | SwpNoOwnerZOrder);
    }

    /// <summary>Legt <paramref name="hwnd"/> in der Z-Reihenfolge direkt hinter <paramref name="behind"/>, ohne Lage und
    /// Größe zu ändern und ohne zu aktivieren. false ohne Handles oder wenn Windows ablehnt.</summary>
    public static bool PlaceBehind(nint hwnd, nint behind)
    {
        if (hwnd == 0 || behind == 0) return false;
        return SetWindowPos(hwnd, behind, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    /// <summary>Legt das Kindfenster <paramref name="hwnd"/> über seine Geschwister (HWND_TOP), ohne Lage und Größe zu ändern
    /// und ohne zu aktivieren. false ohne
    /// Handle oder wenn Windows ablehnt.</summary>
    public static bool BringChildToTop(nint hwnd)
    {
        if (hwnd == 0) return false;
        return SetWindowPos(hwnd, HwndTop, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    /// <summary>Setzt das Fensterrechteck (wie GetWindowRect) eines obersten Fensters ohne Aktivieren und legt es dabei in
    /// der Z-Reihenfolge nach oben. false ohne Handle, bei leerem Rechteck oder wenn Windows
    /// ablehnt.</summary>
    public static bool MoveToTopNoActivate(nint hwnd, PixelRect rect)
    {
        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;
        if (hwnd == 0 || width <= 0 || height <= 0) return false;
        return SetWindowPos(hwnd, HwndTop, rect.Left, rect.Top, width, height, SwpNoActivate);
    }

    /// <summary>Legt das oberste Fenster <paramref name="hwnd"/> in der Z-Reihenfolge nach oben (HWND_TOP), ohne Lage und
    /// Größe zu ändern und ohne zu aktivieren (Rahmen der Zentrale: ein Cockpit schon im Rahmen und sein Agentenfenster
    /// „neben“ dem Cockpit im Rahmen). aus einem
    /// Prozess, der nicht vorn liegt, liegt das eigene Fenster danach über dem Vordergrundfenster eines anderen Prozesses (nicht
    /// „topmost“), und der Vordergrund bleibt derselbe. false ohne Handle oder wenn Windows ablehnt.</summary>
    public static bool RaiseNoActivate(nint hwnd)
    {
        if (hwnd == 0) return false;
        return SetWindowPos(hwnd, HwndTop, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    /// <summary>true, wenn der Mauszeiger über einem sichtbaren Teil von <paramref name="hwnd"/> oder eines seiner
    /// Kindfenster steht (auch des Browsers im WebView2); ein Fenster davor zählt nicht. Ohne Handle false.</summary>
    public static bool IsPointerOver(nint hwnd)
    {
        if (hwnd == 0 || !GetCursorPos(out var point)) return false;
        var under = WindowFromPoint(point);
        return under != 0 && GetAncestor(under, GaRoot) == hwnd;
    }

    /// <summary>Das Vordergrundfenster (0, wenn keines; etwa während eines Wechsels).</summary>
    public static nint Foreground() => GetForegroundWindow();

    /// <summary>Fenster ist maximiert (IsZoomed). Ohne Handle false.</summary>
    public static bool IsMaximized(nint hwnd) => hwnd != 0 && IsZoomed(hwnd);

    /// <summary>Fenster ist minimiert (IsIconic). Ohne Handle false.</summary>
    public static bool IsMinimized(nint hwnd) => hwnd != 0 && IsIconic(hwnd);

    /// <summary>Fenster ist angedockt (IsWindowArranged, Windows 10 1903+; fehlt die Funktion: false). Ohne Handle
    /// false.</summary>
    public static bool IsArranged(nint hwnd)
    {
        if (hwnd == 0) return false;
        try
        {
            return IsWindowArranged(hwnd);
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>true, wenn <paramref name="hwnd"/> in der Z-Reihenfolge vor <paramref name="other"/> liegt (GetWindow mit
    /// GW_HWNDNEXT ab <paramref name="hwnd"/> erreicht <paramref name="other"/>; begrenzte Schleife). Nur lesend, für die
    /// Selbstprüfung nach dem Zeigen im Hintergrund.</summary>
    public static bool IsAbove(nint hwnd, nint other)
    {
        if (hwnd == 0 || other == 0) return false;
        var next = GetWindow(hwnd, GwHwndNext);
        for (var i = 0; next != 0 && i < MaxZOrderSteps; i++)
        {
            if (next == other) return true;
            next = GetWindow(next, GwHwndNext);
        }
        return false;
    }

    /// <summary>Für WM_WINDOWPOSCHANGING (<paramref name="windowPos"/> = lParam, ein WINDOWPOS): Zeigt Windows das Fenster
    /// gerade (SWP_SHOWWINDOW) und würde es dabei in der Z-Reihenfolge einordnen, bleibt es, wo es steht (SWP_NOZORDER
    /// dazu). ShowWindow(SW_SHOWNA) ordnet ein oberstes Fenster sonst ganz oben ein. true = geändert.
    /// Ändert nichts anderes, aktiviert nie.</summary>
    public static unsafe bool KeepZOrderOnShow(nint windowPos)
    {
        if (windowPos == 0) return false;
        var pos = (WindowPosNative*)windowPos;
        if ((pos->Flags & SwpShowWindow) == 0 || (pos->Flags & SwpNoZOrder) != 0) return false;
        pos->Flags |= SwpNoZOrder;
        return true;
    }

    /// <summary>WINDOWPOS.flags aus dem lParam von WM_WINDOWPOSCHANGED (<paramref name="windowPos"/>; nur lesend); ohne Zeiger
    /// null. die Zentrale folgt nur, wenn Lage oder Größe sich änderten
    /// (CentralFrameBook.MovesOrSizes).</summary>
    public static unsafe uint? WindowPosFlags(nint windowPos) => windowPos == 0 ? null : ((WindowPosNative*)windowPos)->Flags;

    /// <summary>Sichtbarer Rahmen des Fensters in Bildschirm-Pixeln (DWMWA_EXTENDED_FRAME_BOUNDS, ohne den unsichtbaren
    /// Rand); null ohne Handle oder wenn DWM ablehnt.</summary>
    public static unsafe PixelRect? FrameBounds(nint hwnd)
    {
        if (hwnd == 0) return null;
        RectNative rect;
        try
        {
            if (DwmGetWindowAttribute(hwnd, DwmwaExtendedFrameBounds, &rect, sizeof(RectNative)) != 0) return null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
        return new PixelRect(rect.Left, rect.Top, rect.Right, rect.Bottom);
    }

    /// <summary>Fensterrechteck, dessen sichtbarer Rahmen genau <paramref name="visible"/> ist (BesideRestore.Outer mit
    /// GetWindowRect und dem sichtbaren Rahmen von jetzt). Das Fenster muss sichtbar sein und im Zustand „normal“ stehen
    /// (der Rand gilt für diesen Zustand); ohne Messung <paramref name="visible"/> selbst.</summary>
    public static PixelRect OuterRect(nint hwnd, PixelRect visible)
    {
        if (ScreenList.WindowRect(hwnd) is not { } window || FrameBounds(hwnd) is not { } frame) return visible;
        return BesideRestore.Outer(visible, window, frame);
    }

    private const uint DwmwaExtendedFrameBounds = 9;
    private const uint SwpShowWindow = 0x0040;
    private const uint GwHwndNext = 2;
    private const int MaxZOrderSteps = 100_000;

    /// <summary>WINDOWPOS (winuser.h): hwnd, hwndInsertAfter, x, y, cx, cy, flags.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPosNative
    {
        public nint Hwnd;
        public nint InsertAfter;
        public int X;
        public int Y;
        public int Cx;
        public int Cy;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RectNative
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointNative
    {
        public int X;
        public int Y;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsZoomed(nint hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowArranged(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial nint GetWindow(nint hWnd, uint uCmd);

    [LibraryImport("dwmapi.dll")]
    private static unsafe partial int DwmGetWindowAttribute(nint hwnd, uint dwAttribute, void* pvAttribute, int cbAttribute);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out PointNative lpPoint);

    [LibraryImport("user32.dll")]
    private static partial nint WindowFromPoint(PointNative point);

    [LibraryImport("user32.dll")]
    private static partial nint GetAncestor(nint hwnd, uint gaFlags);

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();
}
