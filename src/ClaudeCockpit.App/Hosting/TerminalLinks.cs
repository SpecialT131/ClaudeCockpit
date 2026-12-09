// TerminalLinks.cs – Links im Hauptterminal: Pfade prüfen (link-check) und nach ihrem Ziel öffnen (terminal-link-open)
// Stand: 2026-11-25
using System.Windows.Threading;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Session;

namespace ClaudeCockpit.App.Hosting;

internal sealed class TerminalLinks
{
    private readonly Func<CockpitConfig> _config;
    private readonly string _workDir;
    private readonly FileActions _files;
    private readonly Func<string, bool> _showArtifact;
    private readonly FileLog _log;
    private readonly Dispatcher _dispatcher;
    private readonly Func<string, bool> _isWorkfile;
    private readonly TerminalLinkCache _cache = new();
    private readonly SemaphoreSlim _checks = new(2);   // höchstens zwei Prüfungen gleichzeitig

    /// <param name="config">aktuelle Konfiguration (UI-Thread).</param>
    /// <param name="workDir">Arbeitsordner der Sitzung.</param>
    /// <param name="showArtifact">Anzeige claude.ai (Hauptfenster, TryShowArtifactLink).</param>
    public TerminalLinks(Func<CockpitConfig> config, string workDir, FileActions files, Func<string, bool> showArtifact, FileLog log, Func<string, bool>? isWorkfile = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(showArtifact);
        ArgumentNullException.ThrowIfNull(log);
        _config = config;
        _workDir = workDir ?? "";
        _files = files;
        _showArtifact = showArtifact;
        _log = log;
        _isWorkfile = isWorkfile ?? (static _ => false);
        _dispatcher = Dispatcher.CurrentDispatcher;   // angelegt auf dem UI-Thread (MainWindow)
    }

    /// <summary>link-check: prüfen im Thread-Pool, antworten über den Dispatcher an <paramref name="replyTo"/>.</summary>
    public void Check(LinkCheckMessage message, IBridgeSink replyTo)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(replyTo);
        _dispatcher.VerifyAccess();
        _ = CheckAsync(message, replyTo);
    }

    /// <summary>terminal-link-open: Kopf, „Open“.</summary>
    public void Open(TerminalLinkOpenMessage message, IBridgeSink replyTo)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(replyTo);
        _dispatcher.VerifyAccess();
        if (message.Uri is { } uri && !TerminalLinkDecision.IsFileUri(uri))
        {
            OpenWeb(uri, replyTo);
            return;
        }
        var text = message.Uri ?? message.Path ?? "";
        _ = OpenFileAsync(text, replyTo, _config(), _workDir);
    }

    private async Task CheckAsync(LinkCheckMessage message, IBridgeSink replyTo)
    {
        List<LinkCheckItem> items;
        try
        {
            var workDir = _workDir;
            await _checks.WaitAsync().ConfigureAwait(false);
            try
            {
                items = await Task.Run(() => message.Items.Select(text => new LinkCheckItem(text, KindOf(text, workDir))).ToList()).ConfigureAwait(false);
            }
            finally
            {
                _checks.Release();
            }
        }
        catch (Exception ex)
        {
            _log.Error($"Terminal-Link: Prüfung fehlgeschlagen ({ex.GetType().Name}).");   // nie Text oder Pfad
            items = message.Items.Select(text => new LinkCheckItem(text, null)).ToList();   // die Seite wartet auf eine Antwort
        }
        _ = _dispatcher.BeginInvoke(() =>
        {
            try { replyTo.Send(HostMessages.LinkCheckResult(message.Id, items)); }
            catch (Exception ex) { _log.Error($"Terminal-Link: Antwort nicht gesendet ({ex.GetType().Name})."); }
        });
    }

    /// <summary>Art des Eintrags oder null; mit Zwischenspeicher. Läuft im Thread-Pool. Markdown, das die Vorschau nicht zulässt
    /// (außerhalb des Arbeitsordners, kein Workfile), meldet <c>file</c>, damit Hinweis und Aktion übereinstimmen.</summary>
    private string? KindOf(string text, string workDir)
    {
        if (TerminalLinkResolver.Resolve(text, workDir) is not { } link) return null;
        if (_cache.TryGet(link.Path, out var cached)) return cached;
        var kind = TerminalLinkDecision.CheckedKind(TerminalLinkProbe.Kind(link.Path), PreviewAllowed(link.Path, workDir));
        _cache.Set(link.Path, kind);
        return kind;
    }

    private bool PreviewAllowed(string path, string workDir) =>
        SessionPaths.CheckPreview(path, UrlPolicy.CheckLocalPath(workDir), _isWorkfile).Path is not null;

    // Web- und Artefakt-Links: der heutige Weg von LinkOpener; nur die Wahl der Anzeige entscheidet die Weiterleitung.
    private void OpenWeb(string uri, IBridgeSink replyTo)
    {
        var target = TerminalLinkDecision.ForWeb(uri, _config().ArtifactsInApp);
        if (target == TerminalLinkTarget.None)
        {
            _log.Info("Terminal-Link: gesperrt");
            return;
        }
        if (target != TerminalLinkTarget.ArtifactView)
        {
            _log.Info("Terminal-Link: Browser");
            LinkOpener.Open(uri, _files, replyTo, _log, null);
            return;
        }
        // Die Zeile erst, wenn die Anzeige den Link angenommen hat; sonst öffnet LinkOpener den Browser.
        LinkOpener.Open(uri, _files, replyTo, _log, link =>
        {
            var shown = _showArtifact(link);
            _log.Info(shown ? "Terminal-Link: Anzeige" : "Terminal-Link: Browser");
            return shown;
        });
    }
    private async Task OpenFileAsync(string text, IBridgeSink replyTo, CockpitConfig config, string workDir)
    {
        try
        {
            if (TerminalLinkResolver.Resolve(text, workDir) is not { } link)
            {
                _log.Info("Terminal-Link: gesperrt");
                return;
            }
            var kind = await Task.Run(() => TerminalLinkProbe.Kind(link.Path));   // erneut, ohne Zwischenspeicher
            // Ab hier wieder auf dem UI-Thread (Kopf, „Regeln“).
            if (kind is null)
            {
                _log.Info("Terminal-Link: gesperrt");
                return;
            }
            var target = TerminalLinkDecision.ForFile(kind, link.Path, kind != "markdown" || PreviewAllowed(link.Path, workDir), config.LinksFileAction);
            switch (target)
            {
                case TerminalLinkTarget.Preview:
                    _log.Info("Terminal-Link: Vorschau");
                    replyTo.Send(HostMessages.PreviewShow(link.Path, null, null));
                    break;
                case TerminalLinkTarget.Folder:
                    _log.Info("Terminal-Link: Ordner");
                    ShellActions.OpenFolderInExplorer(link.Path, _log);
                    break;
                case TerminalLinkTarget.Editor:
                    _log.Info("Terminal-Link: Editor");
                    _files.OpenInEditor(link.Path, link.Line ?? 1, link.Column ?? 1, replyTo);
                    break;
                case TerminalLinkTarget.Reveal:
                    _log.Info("Terminal-Link: Explorer");
                    _files.Reveal(link.Path, replyTo);
                    break;
                default:
                    _log.Info("Terminal-Link: gesperrt");
                    break;
            }
        }
        catch (Exception ex)
        {
            _log.Error($"Terminal-Link: Öffnen fehlgeschlagen ({ex.GetType().Name}).");
        }
    }
}
