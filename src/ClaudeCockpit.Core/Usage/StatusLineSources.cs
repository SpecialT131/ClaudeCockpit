// StatusLineSources.cs – die wirksame statusLine des Nutzers aus Claudes Einstellungsdateien finden (nur lesend)
// Zweck: Das Cockpit leitet Claudes Statuszeilen-Aufruf an den Befehl des Nutzers weiter. Dazu sucht es
//        in Claudes Rangfolge die höchste Ebene mit statusLine.type = "command" und nicht leerem command:
//        managed > --settings (Flag) > <cwd>\.claude\settings.local.json > <cwd>\.claude\settings.json > <ClaudeHome>\settings.json.
//        Eine Ebene ohne gültige Statuszeile oder mit unlesbarem/kaputtem JSON (auch doppelten Schlüsseln) zählt als fehlend.
//        Kein Zugriff auf Umgebung und Dateisystem: ClaudeHome (CLAUDE_CONFIG_DIR, vgl. Archive/ClaudeHome.cs),
//        der Pfad der managed settings und der Leser kommen von außen.
//        Pfad der managed settings unter Windows: C:\Program Files\ClaudeCode\managed-settings.json (das alte
//        C:\ProgramData\ClaudeCode\managed-settings.json liest Claude nicht mehr). Quelle:
//        https://code.claude.com/docs/en/managed-settings.md, „Deploy a managed settings file“, abgerufen 2026-11-10.
//        Rangfolge laut https://code.claude.com/docs/en/settings.md, „Settings precedence“, abgerufen 2026-11-10.
// Stand: 2026-11-17
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ClaudeCockpit.Core.Usage;

public enum StatusLineSource { Managed, Flag, Local, Project, User }

public sealed record UserStatusLine(string Command, StatusLineSource Source);

/// <param name="ClaudeHome">Claudes Nutzerordner (CLAUDE_CONFIG_DIR oder %USERPROFILE%\.claude), von außen bestimmt.</param>
/// <param name="WorkingDirectory">Arbeitsordner der Sitzung (Projektdateien liegen in <c>.claude</c> darunter).</param>
/// <param name="FlagSettings">Inhalt der Datei hinter <c>--settings</c> (Nutzerangabe), sonst <c>null</c>.</param>
/// <param name="ManagedSettingsPath">Pfad der managed-settings.json.</param>
public sealed record StatusLineInputs(string ClaudeHome, string WorkingDirectory, JsonObject? FlagSettings,
    string ManagedSettingsPath);

public static class StatusLineSources
{
    /// <summary>Die höchste Ebene mit gültiger Statuszeile, sonst <c>null</c>. <paramref name="readFile"/> liefert
    /// <c>null</c> bei fehlender oder unlesbarer Datei.</summary>
    public static UserStatusLine? FindEffective(StatusLineInputs inputs, Func<string, string?> readFile)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(readFile);

        var found = FromObject(ParseFile(inputs.ManagedSettingsPath, readFile), StatusLineSource.Managed)
            ?? FromObject(inputs.FlagSettings, StatusLineSource.Flag)
            ?? FromObject(ParseFile(Path.Combine(inputs.WorkingDirectory, ".claude", "settings.local.json"), readFile),
                StatusLineSource.Local)
            ?? FromObject(ParseFile(Path.Combine(inputs.WorkingDirectory, ".claude", "settings.json"), readFile),
                StatusLineSource.Project)
            ?? FromObject(ParseFile(Path.Combine(inputs.ClaudeHome, "settings.json"), readFile), StatusLineSource.User);
        return found;
    }

    internal static JsonObject? ParseFile(string path, Func<string, string?> readFile)
    {
        string? text;
        try { text = readFile(path); }
        catch (Exception) { return null; }
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            var root = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip }) as JsonObject;
            if (root is not null) Materialize(root);
            return root;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException) { return null; }
    }

    /// <summary>JsonNode füllt Objekte erst beim Zugriff; doppelte Schlüssel oder ein einzelnes Surrogat werfen dann erst
    /// beim Lesen. Hier vollständig durchlaufen, damit die Datei (auch ein Objekt von außen) als fehlend zählt.</summary>
    internal static void Materialize(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var (_, child) in o) Materialize(child);
                break;
            case JsonArray a:
                foreach (var child in a) Materialize(child);
                break;
        }
    }

    private static UserStatusLine? FromObject(JsonObject? settings, StatusLineSource source)
    {
        if (settings is null) return null;
        // Ein von außen übergebenes Objekt (FlagSettings) kann noch ungelesen sein: kaputt = fehlend, nie eine Ausnahme.
        try { Materialize(settings); }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException) { return null; }
        if (settings["statusLine"] is not JsonObject line) return null;
        if (!TryString(line["type"], out var type) || type != "command") return null;
        if (!TryString(line["command"], out var command) || string.IsNullOrWhiteSpace(command)) return null;
        return new UserStatusLine(command, source);
    }

    private static bool TryString(JsonNode? node, out string value)
    {
        value = "";
        if (node is JsonValue v && v.TryGetValue<string>(out var s)) { value = s; return true; }
        return false;
    }
}

public static class StatusLineMode
{
    public const string Auto = "auto", On = "on", Off = "off";

    /// <summary>Soll der Weiterleiter Claudes Statuszeile übernehmen? Nie bei „off“ und nie, wenn die Zeile aus
    /// managed settings stammt (sie geht in Claude vor; der Weiterleiter wirkte nicht). „auto“ nur mit Nutzerzeile.</summary>
    public static bool Forward(string mode, UserStatusLine? user)
    {
        if (user?.Source == StatusLineSource.Managed) return false;
        return mode switch
        {
            On => true,
            Auto => user is not null,
            _ => false,
        };
    }
}
