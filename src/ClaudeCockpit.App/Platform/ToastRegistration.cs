// ToastRegistration.cs – Eintrag des Cockpits in der Registrierung für Windows-Benachrichtigungen: anlegen und entfernen
// Stand: 2026-11-09
using ClaudeCockpit.App.Logging;
using Microsoft.Win32;
using Windows.UI.Notifications;

namespace ClaudeCockpit.App.Platform;

internal static class ToastRegistration
{
    /// <summary>AppUserModelID der Toasts des Cockpits.</summary>
    public const string AppId = "ClaudeCockpit";

    /// <summary>Name, den Windows über den Toasts und in den Einstellungen zeigt.</summary>
    public const string DisplayName = "Claude Cockpit";

    /// <summary>Unter HKCU: der einzige Schlüssel, den das Cockpit anlegt.</summary>
    public const string AppUserModelIdKey = @"Software\Classes\AppUserModelId\" + AppId;

    /// <summary>Unter HKCU: legt Windows selbst an (Schalter der Benachrichtigungen); entfernt nur Unregister.</summary>
    public const string NotificationSettingsKey = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\" + AppId;

    private const string DisplayNameValue = "DisplayName";

    /// <summary>
    /// Legt <see cref="AppUserModelIdKey"/> mit <c>DisplayName</c> an, wenn Schlüssel oder Wert fehlen.
    /// True, wenn der Eintrag danach da ist; wirft nie.
    /// </summary>
    public static bool EnsureRegistered(FileLog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        try
        {
            using (var existing = Registry.CurrentUser.OpenSubKey(AppUserModelIdKey))
            {
                if (existing?.GetValue(DisplayNameValue) is string name && name.Length > 0)
                    return true;
            }

            using var key = Registry.CurrentUser.CreateSubKey(AppUserModelIdKey, writable: true);
            key.SetValue(DisplayNameValue, DisplayName, RegistryValueKind.String);
            log.Info($@"Registrierung angelegt: HKCU\{AppUserModelIdKey} (Windows-Benachrichtigungen).");
            return true;
        }
        catch (Exception ex)
        {
            // Registrierungsfehler (SecurityException, UnauthorizedAccessException, IOException …) – wirft nie.
            log.Warn($"Registrierung nicht angelegt ({Describe(ex)}); keine Windows-Benachrichtigungen.");
            return false;
        }
    }

    /// <summary>
    /// Leert die Mitteilungszentrale des Cockpits und löscht beide Schlüssel. True, wenn danach keiner mehr da ist
    /// (auch, wenn nichts da war); wirft nie.
    /// </summary>
    public static bool Unregister(FileLog log)
    {
        ArgumentNullException.ThrowIfNull(log);

        var cleared = true;
        try
        {
            ToastNotificationManager.History.Clear(AppId);
        }
        catch (Exception ex)
        {
            // WinRT meldet Fehler als COMException u. a.; ohne Eintrag kann Windows das Leeren ablehnen.
            cleared = false;
            log.Warn($"Mitteilungszentrale nicht geleert ({Describe(ex)}).");
        }

        var appIdResult = DeleteKey(AppUserModelIdKey, log);
        var settingsResult = DeleteKey(NotificationSettingsKey, log);
        if (appIdResult is null || settingsResult is null)
        {
            log.Error("Registrierung nicht vollständig entfernt (Windows-Benachrichtigungen).");
            return false;
        }

        log.Info($@"Registrierung entfernt (Windows-Benachrichtigungen): HKCU\{AppUserModelIdKey} {Found(appIdResult.Value)}, "
                 + $@"HKCU\{NotificationSettingsKey} {Found(settingsResult.Value)}; Mitteilungszentrale "
                 + (cleared ? "geleert." : "nicht geleert."));
        return true;
    }

    /// <summary>Löscht den Schlüssel samt Unterschlüsseln: true = war da, false = fehlte, null = Fehler.</summary>
    private static bool? DeleteKey(string path, FileLog log)
    {
        try
        {
            bool existed;
            using (var key = Registry.CurrentUser.OpenSubKey(path))
                existed = key is not null;
            Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
            return existed;
        }
        catch (Exception ex)
        {
            // Registrierungsfehler (SecurityException, UnauthorizedAccessException, IOException …) – wirft nie.
            log.Error($@"Schlüssel HKCU\{path} nicht gelöscht ({Describe(ex)}).");
            return null;
        }
    }

    private static string Found(bool existed) => existed ? "gelöscht" : "fehlte";

    private static string Describe(Exception ex) => $"{ex.GetType().Name}, HRESULT 0x{ex.HResult:X8}";
}
