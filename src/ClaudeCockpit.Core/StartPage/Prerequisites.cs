// Prerequisites.cs – Voraussetzungen der Startseite: Claude Code, WebView2, git, Editor
// Stand: 2026-11-09
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Editors;
using ClaudeCockpit.Core.Git;
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.Core.StartPage;

/// <summary>Eine Zeile der Voraussetzungen. <c>Id</c> ∈ claude, webview2, git, editor; <c>State</c> ∈ ok, missing, warn.</summary>
public sealed record PrerequisiteItem(string Id, string State, string Detail, string? Hint, string? Link);

/// <summary>Messwerte des Hosts. <c>EditorConfigured</c>: <c>editor.preset</c> nicht „auto“ oder <c>editor.path</c> gesetzt.</summary>
public sealed record PrerequisiteInputs(ClaudeLaunch? Claude, string? ClaudeVersion, string? WebView2Version, string? GitPath,
    Version? GitVersion, IReadOnlyList<DetectedEditor> Editors, bool EditorConfigured);

public static class Prerequisites
{
    public const string Ok = "ok";
    public const string Missing = "missing";
    public const string Warn = "warn";

    public static IReadOnlyList<PrerequisiteItem> Build(PrerequisiteInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        return [ClaudeItem(inputs), WebView2Item(inputs), GitItem(inputs), EditorItem(inputs)];
    }

    /// <summary>Ein Editor ist eingestellt: <c>editor.preset</c> ist nicht der Standard
    /// <see cref="CockpitConfig.EditorPresetAuto"/>, oder <c>editor.path</c> ist nicht leer. Wert für
    /// <see cref="PrerequisiteInputs.EditorConfigured"/>.</summary>
    public static bool EditorConfigured(CockpitConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return !string.Equals(config.EditorPreset, CockpitConfig.EditorPresetAuto, StringComparison.Ordinal)
               || !string.IsNullOrWhiteSpace(config.EditorPath);
    }

    /// <summary>Starten darf man, sobald Claude Code gefunden ist.</summary>
    public static bool CanStart(IReadOnlyList<PrerequisiteItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return items.Any(i => i.Id == "claude" && i.State == Ok);
    }

    private static string WithVersion(string? version, string path) =>
        string.IsNullOrWhiteSpace(version) ? path : $"{version} · {path}";

    private static PrerequisiteItem ClaudeItem(PrerequisiteInputs i) =>
        i.Claude is { } launch
            ? new("claude", Ok, WithVersion(i.ClaudeVersion, launch.CmdScript ?? launch.Executable), null, null)
            : new("claude", Missing, HostTexts.PrereqNotFound, HostTexts.PrereqClaudeMissing, HostTexts.PrereqClaudeLink);

    private static PrerequisiteItem WebView2Item(PrerequisiteInputs i) =>
        string.IsNullOrWhiteSpace(i.WebView2Version)
            ? new("webview2", Missing, HostTexts.PrereqNotFound, HostTexts.PrereqWebView2Missing, HostTexts.PrereqWebView2Link)
            : new("webview2", Ok, i.WebView2Version, null, null);

    private static PrerequisiteItem GitItem(PrerequisiteInputs i)
    {
        if (string.IsNullOrWhiteSpace(i.GitPath))
            return new("git", Warn, HostTexts.PrereqNotFound, HostTexts.PrereqGitMissing, HostTexts.PrereqGitLink);
        var version = i.GitVersion is { } v ? VersionText.Format(v) : null;
        var detail = WithVersion(version, i.GitPath);
        return i.GitVersion is { } found && found < GitStatusReader.MinVersion
            ? new("git", Warn, detail, HostTexts.PrereqGitTooOld(found), HostTexts.PrereqGitLink)
            : new("git", Ok, detail, null, null);
    }

    private static PrerequisiteItem EditorItem(PrerequisiteInputs i) =>
        i.Editors.Count > 0
            ? new("editor", Ok, i.Editors[0].DisplayName, null, null)
            : i.EditorConfigured
                ? new("editor", Ok, HostTexts.PrereqEditorConfigured, null, null)
                : new("editor", Warn, HostTexts.PrereqNotFound, HostTexts.PrereqEditorMissing, null);
}
