// WebViewFocus.cs – Liegt der Win32-Fokus schon im WebView2? Grundlage für den Fokus nach dem Aktivieren eines Fensters
// Stand: 2026-10-31
using System.Runtime.InteropServices;

namespace ClaudeCockpit.App.Platform;

internal static partial class WebViewFocus
{
    /// <summary>
    /// true, wenn das Fokusfenster des UI-Threads <paramref name="host"/> (das Fenster des WebView2) oder ein Nachfahre
    /// davon ist; false ohne Handle oder ohne Fokus.
    /// </summary>
    public static bool IsWithin(nint host)
    {
        if (host == 0)
            return false;
        var focus = GetFocus();
        return focus != 0 && (focus == host || IsChild(host, focus));
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetFocus();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsChild(nint hWndParent, nint hWnd);
}
