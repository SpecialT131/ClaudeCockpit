// DarkTitleBar.cs – dunkle bzw. helle Titelleiste des Fensters nach der Einstellung theme
// Stand: 2026-10-24
using System.IO;
using System.Runtime.InteropServices;
using ClaudeCockpit.App.Logging;
using Microsoft.Win32;

namespace ClaudeCockpit.App.Platform;

internal static partial class DarkTitleBar
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string AppsUseLightThemeValue = "AppsUseLightTheme";

    /// <summary>Setzt die Titelleiste von <paramref name="hwnd"/> dunkel oder hell.</summary>
    public static void Apply(nint hwnd, bool dark, FileLog log)
    {
        var value = dark ? 1 : 0;
        var hr = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref value, sizeof(int));
        if (hr < 0)
            log.Warn($"Titelleiste konnte nicht {(dark ? "dunkel" : "hell")} gesetzt werden (HRESULT 0x{hr:X8}).");
    }

    /// <summary>Windows-App-Modus: Registrierungswert AppsUseLightTheme (0 = dunkel) oder <c>null</c>, wenn er fehlt.</summary>
    public static int? ReadAppsUseLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue(AppsUseLightThemeValue) is int value ? value : null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);
}
