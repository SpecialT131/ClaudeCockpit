// ScreenList.cs – Bildschirme (Gesamtfläche, Arbeitsbereich, Hauptbildschirm) und Fensterrechteck in Pixeln
// Stand: 2026-10-30
using System.Runtime.InteropServices;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.App.Platform;

internal static unsafe partial class ScreenList
{
    private const uint MonitorInfoFPrimary = 1;
    private const int MdtEffectiveDpi = 0;

    /// <summary>Alle Bildschirme mit Gesamtfläche, Arbeitsbereich und Hauptbildschirm-Merkmal (Pixel).</summary>
    public static IReadOnlyList<ScreenInfo> Query()
    {
        var screens = new List<ScreenInfo>();
        var handle = GCHandle.Alloc(screens);
        try
        {
            EnumDisplayMonitors(0, 0, &OnMonitor, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }
        return screens;
    }

    /// <summary>Rechteck des Fensters in Bildschirm-Pixeln; <c>null</c> ohne Handle oder wenn Windows es nicht liefert.</summary>
    public static PixelRect? WindowRect(nint hwnd)
    {
        if (hwnd == 0) return null;
        RectNative rect;
        return GetWindowRect(hwnd, &rect) ? ToPixelRect(rect) : null;
    }

    [UnmanagedCallersOnly]
    private static int OnMonitor(nint monitor, nint hdc, RectNative* rect, nint data)
    {
        var screens = (List<ScreenInfo>)GCHandle.FromIntPtr(data).Target!;
        var info = new MonitorInfoNative { cbSize = sizeof(MonitorInfoNative) };
        if (GetMonitorInfoW(monitor, &info))
        {
            screens.Add(new ScreenInfo(ToPixelRect(info.rcMonitor), ToPixelRect(info.rcWork), (info.dwFlags & MonitorInfoFPrimary) != 0, ScaleOf(monitor)));
        }
        else
        {
            var bounds = ToPixelRect(*rect);
            screens.Add(new ScreenInfo(bounds, bounds, bounds.Left == 0 && bounds.Top == 0, ScaleOf(monitor)));
        }
        return 1; // weiter aufzählen
    }

    /// <summary>Skalierungsfaktor des Bildschirms (wirksame DPI / 96); 1.0 bei jedem Fehler. Wirft nie.</summary>
    private static double ScaleOf(nint monitor)
    {
        try
        {
            uint dpiX = 0, dpiY = 0;
            if (GetDpiForMonitor(monitor, MdtEffectiveDpi, &dpiX, &dpiY) == 0 && dpiX > 0)
                return dpiX / 96.0;
        }
        catch (Exception)
        {
            // fehlende DLL oder Einsprungstelle: Rückfall
        }
        return 1.0;
    }

    private static PixelRect ToPixelRect(RectNative r) => new(r.left, r.top, r.right, r.bottom);

    [StructLayout(LayoutKind.Sequential)]
    private struct RectNative
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfoNative
    {
        public int cbSize;
        public RectNative rcMonitor;
        public RectNative rcWork;
        public uint dwFlags;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayMonitors(nint hdc, nint lprcClip, delegate* unmanaged<nint, nint, RectNative*, nint, int> lpfnEnum, nint dwData);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfoW(nint hMonitor, MonitorInfoNative* lpmi);

    [LibraryImport("shcore.dll")]
    private static partial int GetDpiForMonitor(nint hmonitor, int dpiType, uint* dpiX, uint* dpiY);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint hWnd, RectNative* lpRect);
}
