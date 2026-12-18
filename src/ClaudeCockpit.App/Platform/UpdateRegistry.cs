// UpdateRegistry.cs – liest den Installationsort aus der Deinstallations-Registrierung des Setups
// Zweck: HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\‹appId›_is1,
//        Wert „InstallLocation“ (Inno Setup). Nur lesen; wirft nie (jede Ausnahme, fehlender Schlüssel oder Wert anderer Art → null).
//        Die Entscheidung trifft UpdateSetup.Decide im Kern.
// Stand: 2026-12-17
using ClaudeCockpit.Core.Update;
using Microsoft.Win32;

namespace ClaudeCockpit.App.Platform;

internal static class UpdateRegistry
{
    public static string? InstallLocation(string appId)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(UpdateInstallation.UninstallKey(appId), writable: false);
            return key?.GetValue("InstallLocation") as string;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
