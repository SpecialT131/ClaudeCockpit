// SessionSettingsFile.cs – Lesen und Ersetzen der Sitzungsdatei fürs Entschärfen (beim Beenden und beim Aufräumen) und
//                          atomares Ersetzen der mcp.json vor „Neu starten“
// Stand: 2026-12-06
using System.Globalization;
using System.IO;
using System.Text;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Hooks;

namespace ClaudeCockpit.App.Hosting;

internal static class SessionSettingsFile
{
    /// <summary>Bezeichnung der Sitzungsdatei in der Warnung von <see cref="Replace"/>.</summary>
    internal const string SettingsLabel = "der Sitzungsdatei";   // de: Protokoll

    /// <summary>Bezeichnung der <c>mcp.json</c> in der Warnung von <see cref="Replace"/>.</summary>
    internal const string McpConfigLabel = "von mcp.json";   // de: Protokoll

    private const int Attempts = 3;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(50);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Inhalt der Sitzungsdatei (höchstens 2 MiB) oder null bei jedem Fehler. Sperrt die Datei nicht. Wirft nie.</summary>
    internal static string? ReadForCleanup(string path)
    {
        try
        {
            return SettingsMerge.ReadFile(path).Text;
        }
        catch (Exception)
        {
            return null;   // ReadFile wirft laut Vertrag nie; Sicherheitsnetz für das Aufräumen
        }
    }

    /// <summary>
    /// Ersetzt die Datei <paramref name="path"/> (Sitzungsdatei oder <c>mcp.json</c>) durch <paramref name="json"/> über
    /// eine Datei daneben (Regeln im Kopf der Datei). <paramref name="label"/> nennt sie in der Warnung zur Hilfsdatei
    /// (<see cref="SettingsLabel"/>, <see cref="McpConfigLabel"/>). true = ersetzt; false = alle Versuche gescheitert,
    /// <paramref name="failure"/> = Typ der letzten Ausnahme.
    /// Wirft nur bei anderen Ausnahmen als <see cref="IOException"/> und <see cref="UnauthorizedAccessException"/>.
    /// </summary>
    internal static bool Replace(string path, string json, string label, FileLog log, out string? failure)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        var temp = path + "." + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + ".tmp";
        var bytes = Utf8.GetBytes(json);
        Exception? last = null;
        for (var attempt = 1; attempt <= Attempts; attempt++)
        {
            try
            {
                // Je Versuch neu schreiben: Das Aufräumen eines anderen Cockpits kann die Hilfsdatei gelöscht haben.
                File.WriteAllBytes(temp, bytes);
                File.Move(temp, path, overwrite: true);
                failure = null;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                last = ex;
                if (attempt < Attempts) Thread.Sleep(RetryDelay);
            }
        }
        try
        {
            File.Delete(temp);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Warn($"Hilfsdatei {label} nicht gelöscht ({ex.GetType().Name}); das Aufräumen löscht sie nach 2 Tagen.");
        }
        failure = last!.GetType().Name;
        return false;
    }
}
