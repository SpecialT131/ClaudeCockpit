// PrerequisiteProbe.cs – misst die Voraussetzungen der Zentrale: Claude Code, WebView2, git, Editor
// Stand: 2026-11-21
using System.Diagnostics;
using System.IO;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.StartPage;
using Microsoft.Web.WebView2.Core;

namespace ClaudeCockpit.App.Hosting;

/// <summary>Misst die Voraussetzungen der Zentrale (Kopf). Ein Objekt je Fenster der Zentrale; <see cref="RunAsync"/> darf
/// mehrfach und überlappend laufen.</summary>
internal sealed class PrerequisiteProbe(FileLog log, EditorDiscovery discovery)
{
    /// <summary>Zeitlimit von <c>git --version</c> in der Prüfung.</summary>
    internal static readonly TimeSpan GitVersionTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Ein Lauf nach dem Kopf mit <paramref name="config"/> (der aktuellen Konfiguration des Fensters).</summary>
    public async Task<IReadOnlyList<PrerequisiteItem>> RunAsync(CockpitConfig config, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(config);
        var watch = Stopwatch.StartNew();
        var claudeTask = Task.Run(() => ProbeClaudeAsync(config, token), token);
        var webView2Task = Task.Run(WebView2Version, token);
        var gitTask = Task.Run(() => ProbeGitAsync(config, token), token);
        var editorsTask = discovery.GetAsync();   // endet nie mit einer Ausnahme (EditorDiscovery)
        await Task.WhenAll(claudeTask, webView2Task, gitTask, editorsTask).WaitAsync(token).ConfigureAwait(false);

        var (claude, claudeVersion) = await claudeTask.ConfigureAwait(false);
        var (gitPath, gitVersion) = await gitTask.ConfigureAwait(false);
        var items = Prerequisites.Build(new PrerequisiteInputs(claude, claudeVersion, await webView2Task.ConfigureAwait(false),
            gitPath, gitVersion, await editorsTask.ConfigureAwait(false), Prerequisites.EditorConfigured(config)));
        log.Info($"Voraussetzungen geprüft: {string.Join(", ", items.Select(i => $"{i.Id} {i.State}"))} ({watch.ElapsedMilliseconds} ms).");
        return items;
    }

    /// <summary>Wird Claude Code gefunden? Nur die Suche, ohne Versionslauf. Wirft nie.</summary>
    public bool CanFindClaude(CockpitConfig config) => FindClaude(config) is not null;

    /// <summary>Die Suche nach Claude Code mit der Konfiguration <paramref name="config"/> (Kopf); nicht gefunden → null. Wirft
    /// nie; nicht auf dem UI-Thread (Dateisystem).</summary>
    internal ClaudeLaunch? FindClaude(CockpitConfig config)
    {
        try
        {
            return ClaudeLocator.Find(
                config.ClaudePath,
                Environment.GetEnvironmentVariable("PATH"),
                Environment.GetEnvironmentVariable("USERPROFILE"),
                Environment.GetEnvironmentVariable("ComSpec"));
        }
        catch (Exception ex)
        {
            log.Warn($"Voraussetzungen: Suche nach Claude Code gescheitert ({ex.GetType().Name}).");
            return null;
        }
    }

    private async Task<(ClaudeLaunch? Claude, string? Version)> ProbeClaudeAsync(CockpitConfig config, CancellationToken token)
    {
        var claude = FindClaude(config);
        if (claude is null || claude.ViaCmd) return (claude, null);   // nicht gefunden, oder über cmd.exe: keine Version (Kopf)

        var runner = new ClaudeCliRunner(claude, Path.GetDirectoryName(claude.Executable) ?? "", log);
        var run = await runner.RunAsync(ClaudeCliArgs.Version, ClaudeCliArgs.VersionTimeout, token).ConfigureAwait(false);
        if (run.Ok) return (claude, ClaudeCliArgs.VersionLine(run.StdOut));
        log.Info($"Voraussetzungen: claude --version {ClaudeCliRunner.Describe(run, ClaudeCliArgs.VersionTimeout)}.");
        return (claude, null);
    }

    private string? WebView2Version()
    {
        try
        {
            return CoreWebView2Environment.GetAvailableBrowserVersionString(null);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            return null;
        }
        catch (Exception ex)
        {
            log.Warn($"Voraussetzungen: Version der WebView2-Runtime nicht lesbar ({ex.GetType().Name}).");
            return null;
        }
    }

    private async Task<(string? Path, Version? Version)> ProbeGitAsync(CockpitConfig config, CancellationToken token)
    {
        try
        {
            var (exe, _) = GitService.FindProgram(config.GitPath);
            if (exe is null) return (null, null);
            var (version, _, _) = await GitService.QueryVersionAsync(exe, log, token, GitVersionTimeout).ConfigureAwait(false);
            return version is null ? (null, null) : (exe, version);   // wie die Git-Anzeige: ohne git-Version kein git
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.Warn($"Voraussetzungen: Prüfung von git gescheitert ({ex.GetType().Name}).");
            return (null, null);
        }
    }
}
