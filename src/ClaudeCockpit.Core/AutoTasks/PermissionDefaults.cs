// PermissionDefaults.cs – der geerbte Freigabemodus (permissions.defaultMode) aus Claudes Einstellungsdateien, nur lesend
// Stand: 2026-11-17
using System.Text.Json.Nodes;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.Core.AutoTasks;

/// <param name="ManagedSettingsPath">Pfad der managed-settings.json; <c>null</c> = Ebene übergehen.</param>
/// <param name="WorkingDirectory">Ordner der Aufgabe (Projektdateien in <c>.claude</c> darunter).</param>
/// <param name="ClaudeHome">Claudes Nutzerordner (CLAUDE_CONFIG_DIR oder %USERPROFILE%\.claude), von außen bestimmt.</param>
public sealed record PermissionInputs(string? ManagedSettingsPath, string WorkingDirectory, string ClaudeHome);

/// <param name="Mode">wirksamer Modus oder <c>null</c> (keine Ebene setzt einen).</param>
/// <param name="Source">Ebene (<see cref="PermissionDefaults.SourceManaged"/> usw.) oder <c>null</c>.</param>
/// <param name="Configured">eingetragener Wert, wenn er vom wirksamen <paramref name="Mode"/> abweicht, sonst <c>null</c>.</param>
public sealed record PermissionDefault(string? Mode, string? Source, string? Configured);

public static class PermissionDefaults
{
    /// <summary>Quelle: managed settings.</summary>
    public const string SourceManaged = "managed";

    /// <summary>Quelle: <c>‹Ordner›\.claude\settings.local.json</c>.</summary>
    public const string SourceLocal = "local";

    /// <summary>Quelle: <c>‹Ordner›\.claude\settings.json</c>.</summary>
    public const string SourceProject = "project";

    /// <summary>Quelle: <c>‹ClaudeHome›\settings.json</c>.</summary>
    public const string SourceUser = "user";

    /// <summary>Der wirksame <c>permissions.defaultMode</c> der höchsten Ebene, die ihn setzt, die Ebene
    /// (<see cref="SourceManaged"/>, <see cref="SourceLocal"/>, <see cref="SourceProject"/>, <see cref="SourceUser"/>, nur
    /// diese Werte) und, wenn der Eintrag nicht wirkt, der eingetragene Wert; keine Ebene → alles <c>null</c>.
    /// <paramref name="readFile"/> liefert <c>null</c> bei fehlender Datei.</summary>
    public static PermissionDefault FindDefaultMode(PermissionInputs inputs, Func<string, string?> readFile)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(readFile);

        (string? Path, string Source)[] levels =
        [
            (inputs.ManagedSettingsPath, SourceManaged),
            (Path.Combine(inputs.WorkingDirectory, ".claude", "settings.local.json"), SourceLocal),
            (Path.Combine(inputs.WorkingDirectory, ".claude", "settings.json"), SourceProject),
            (Path.Combine(inputs.ClaudeHome, "settings.json"), SourceUser),
        ];

        foreach (var (path, source) in levels)
        {
            if (string.IsNullOrEmpty(path) || UrlPolicy.CheckLocalPath(path) is null) continue;
            if (ModeOf(StatusLineSources.ParseFile(path, readFile)) is not { } mode) continue;

            // „auto“ und „bypassPermissions“ wirken in den Projektdateien nicht → eingebauter Standard.
            if (source is SourceLocal or SourceProject && mode is ModeAuto or ModeBypass)
                return new PermissionDefault(ModeDefault, source, mode);

            // Sperrt die managed-Datei bypassPermissions, startet die Sitzung im Standard.
            if (mode == ModeBypass && BypassDisabled(inputs.ManagedSettingsPath, readFile))
                return new PermissionDefault(ModeDefault, source, mode);

            return new PermissionDefault(mode, source, null);
        }
        return new PermissionDefault(null, null, null);
    }

    private const string ModeDefault = "default";
    private const string ModeAuto = "auto";
    private const string ModeBypass = "bypassPermissions";

    private static bool BypassDisabled(string? managedPath, Func<string, string?> readFile)
    {
        if (string.IsNullOrEmpty(managedPath)) return false;
        return StatusLineSources.ParseFile(managedPath, readFile)?["permissions"] is JsonObject permissions
            && permissions["disableBypassPermissionsMode"] is JsonValue value
            && value.TryGetValue<string>(out var text) && text == "disable";
    }

    private static string? ModeOf(JsonObject? settings)
    {
        if (settings?["permissions"] is not JsonObject permissions) return null;
        if (permissions["defaultMode"] is not JsonValue value || !value.TryGetValue<string>(out var mode)) return null;
        return string.IsNullOrWhiteSpace(mode) ? null : mode;
    }
}

