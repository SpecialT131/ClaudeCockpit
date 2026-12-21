// StatusLineSetup.cs – Entscheidung beim Start: Weiterleitung der Statuszeile ja oder nein, mit Grund, Hinweis und
//                      Befehlsform
// Zweck: HookSession.Start (App) bestimmt damit nur lesend die wirksame Statuszeile des Nutzers (FindUser), entscheidet
//        nach usage.statusLine (Decide) und wählt die Form von statusLine.command (ChooseCommand). Die App liefert nur
//        Dateizugriff, Pfade und die 8.3-Kurzpfade (GetShortPathNameW); die Regeln stehen hier und sind getestet.
// Stand: 2026-12-21
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Hooks;

namespace ClaudeCockpit.Core.Usage;

/// <summary>Ergebnis von <see cref="StatusLineSetup.Decide"/>: <paramref name="Forward"/> = weiterleiten;
/// <paramref name="Reason"/> = Kennung der Quelle (mit Weiterleitung) bzw. Grund (ohne); <paramref name="Note"/> = Hinweis
/// für die Oberfläche (<see cref="UsageBarsDto.ForwardingNote"/>), mit Weiterleitung null.</summary>
public sealed record StatusLineDecision(bool Forward, string Reason, string? Note)
{
    /// <summary>Protokollzeile (Kopf der Datei, „Protokollzeilen“).</summary>
    public string LogLine => Forward
        ? $"Statuszeile: Weiterleitung an ({Reason})."
        : $"Statuszeile: keine Weiterleitung ({Reason}).";
}

public static class StatusLineSetup
{
    private const string Later = "gilt ab dem nächsten Start des Cockpits.";

    /// <summary>Die Pfade des Cockpits brauchen Anführungszeichen, und ohne Git Bash ruft Claude die Statuszeile über
    /// PowerShell auf.</summary>
    public static StatusLineDecision NeedsQuotes { get; } = new(false, "Pfad braucht Anführungszeichen, keine Git Bash",
        "Keine Weiterleitung der Statuszeile: Der Ordner des Cockpits braucht Anführungszeichen, und ohne Git Bash ruft " +
        "Claude die Statuszeile über PowerShell auf. Abhilfe: Git for Windows installieren; " + Later);

    /// <summary>Ohne Cockpit-Hooks keine Sitzungsdatei, also auch keine Statuszeile des Cockpits.</summary>
    public static StatusLineDecision HooksOff { get; } = new(false, "Cockpit-Hooks aus",
        "Keine Weiterleitung der Statuszeile: Die Cockpit-Hooks sind aus (Hinweis beim Start).");

    /// <summary><c>statusline.json</c> ließ sich nicht schreiben; <paramref name="failure"/> = Typ der Ausnahme.</summary>
    public static StatusLineDecision NotWritten(string failure) => new(false, $"statusline.json nicht geschrieben, {failure}",
        "Keine Weiterleitung der Statuszeile: Ihre Einstellung ließ sich nicht schreiben (Protokoll); " + Later);

    /// <summary>Unerwarteter Fehler beim Vorbereiten; <paramref name="failure"/> = Typ der Ausnahme.</summary>
    public static StatusLineDecision Failed(string failure) => new(false, $"Fehler, {failure}",
        "Keine Weiterleitung der Statuszeile: Fehler beim Einrichten (Protokoll); " + Later);

    /// <summary>Wirksame Statuszeile des Nutzers (Kopf der Datei, „FindUser“). <paramref name="readFile"/> liest eine
    /// Datei (die App übergibt <see cref="SettingsMerge.ReadFile"/>); wirft nie wegen eines Inhalts.</summary>
    /// <param name="claudeHome">Claudes Ordner (CLAUDE_CONFIG_DIR bzw. %USERPROFILE%\.claude); null = unbekannt.</param>
    /// <param name="managedSettingsPath">Pfad der managed-settings.json; null oder leer = keiner.</param>
    public static UserStatusLine? FindUser(IReadOnlyList<string> claudeArgs, string workingDirectory, string? claudeHome,
        string? managedSettingsPath, Func<string, SettingsFileRead> readFile)
    {
        ArgumentNullException.ThrowIfNull(claudeArgs);
        ArgumentNullException.ThrowIfNull(workingDirectory);
        ArgumentNullException.ThrowIfNull(readFile);
        var flag = SettingsMerge.ReadUserSettings(claudeArgs, workingDirectory, readFile);
        var inputs = new StatusLineInputs(claudeHome ?? "", workingDirectory, flag, managedSettingsPath ?? "");
        return StatusLineSources.FindEffective(inputs, path => UrlPolicy.CheckLocalPath(path) is { } checkedPath ? readFile(checkedPath).Text : null);
    }

    /// <summary>Wirksamer Modus von <c>usage.statusLine</c>: Läuft die Übergabe-Routine
    /// des Cockpits ab Start (<paramref name="routineAtStart"/>), braucht sie das Prozent des Kontexts aus der Statuszeile;
    /// dann gilt <c>auto</c> wie <c>on</c>. <c>off</c> und <c>on</c> bleiben, ohne Routine bleibt jeder Wert.</summary>
    public static string EffectiveMode(string mode, bool routineAtStart) =>
        routineAtStart && mode == StatusLineMode.Auto ? StatusLineMode.On : mode;

    /// <summary>Weiterleiten oder nicht, mit Grund und Hinweis (Kopf der Datei, „Decide“). <paramref name="mode"/> =
    /// <c>usage.statusLine</c>; <paramref name="forwarderExists"/> = <c>cockpit-statusline.exe</c> liegt neben dem
    /// Cockpit.</summary>
    public static StatusLineDecision Decide(string mode, UserStatusLine? user, bool forwarderExists)
    {
        if (mode == StatusLineMode.Off)
        {
            return new(false, "usage.statusLine off",
                "Weiterleitung der Statuszeile aus. Einschalten: in config.json „usage.statusLine“ auf „auto“ (mit eigener " +
                "Statuszeile) oder „on“ setzen; " + Later);
        }
        if (user?.Source == StatusLineSource.Managed)
        {
            return new(false, "managed settings gehen vor",
                "Keine Weiterleitung der Statuszeile: Eine Statuszeile aus den verwalteten Einstellungen (managed settings) " +
                "geht in Claude vor; das Cockpit bekommt deshalb keine Werte.");
        }
        if (!StatusLineMode.Forward(mode, user))
        {
            return new(false, "keine eigene Statuszeile",
                "Keine eigene Statuszeile in Claudes Einstellungen. Einschalten: in config.json „usage.statusLine“ auf „on“ " +
                "setzen (Claudes Tastenhinweise in der Fußzeile fehlen dann); " + Later);
        }
        if (!forwarderExists)
        {
            return new(false, "cockpit-statusline.exe fehlt",
                "Keine Weiterleitung der Statuszeile: cockpit-statusline.exe fehlt neben dem Cockpit. Abhilfe: das Setup " +
                "erneut ausführen.");
        }
        return new(true, SourceName(user?.Source), null);
    }

    public static string? ChooseCommand(string forwarderExe, string configPath, Func<(string Exe, string Config)?> shortPaths,
        Func<bool> gitBash)
    {
        ArgumentNullException.ThrowIfNull(forwarderExe);
        ArgumentNullException.ThrowIfNull(configPath);
        ArgumentNullException.ThrowIfNull(shortPaths);
        ArgumentNullException.ThrowIfNull(gitBash);
        if (StatusLineForwarding.CommandFor(forwarderExe, configPath, gitBash: false) is { } plain) return plain;
        if (shortPaths() is { } s && StatusLineForwarding.CommandFor(s.Exe, s.Config, gitBash: false) is { } shortForm) return shortForm;
        return StatusLineForwarding.CommandFor(forwarderExe, configPath, gitBash());
    }

    /// <summary>Kennung der Quelle in der Protokollzeile.</summary>
    private static string SourceName(StatusLineSource? source) => source switch
    {
        StatusLineSource.Flag => "--settings",
        StatusLineSource.Local => "lokal",
        StatusLineSource.Project => "Projekt",
        StatusLineSource.User => "Nutzer",
        StatusLineSource.Managed => "managed",
        _ => "ohne Befehl des Nutzers",
    };
}
