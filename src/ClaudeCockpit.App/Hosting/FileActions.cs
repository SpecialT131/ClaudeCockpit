// FileActions.cs – Dateien öffnen: im Editor (open-file, file:-Links, editor.openOnEdit, config.json über open-config), im
//                  Explorer (reveal-file) und die Wahl aus „Öffnen mit …“; je Prozess eine, Hauptfenster und
//                  Agentenfenster teilen sie
// Stand: 2026-12-06
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Editors;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.Texts;
using Microsoft.Win32;

namespace ClaudeCockpit.App.Hosting;

internal sealed class FileActions
{

    private enum Target { File, Folder, Missing }

    /// <summary>Was der Hintergrund über Datei und editor.path weiß.</summary>
    private sealed record Probe(Target Target, ResolvedProgram Program);

    private readonly Func<CockpitConfig> _config;
    private readonly string _configPath;
    private readonly EditorDiscovery _discovery;
    private readonly FileLog _log;
    private readonly Dispatcher _dispatcher;
    private readonly string _notepadPath;
    private readonly AutoOpenGate _autoOpenGate = new();
    private readonly EditorChoiceRequests _requests = new();
    private bool _pathMissingShown;            // EditorPathMissing einmal je Sitzung (Prozess)
    private bool _autoOpenPathMissingLogged;   // dasselbe für editor.openOnEdit, nur im Protokoll
    private bool _autoOpenUnclearLogged;       // „kein festgelegter Editor“ (AskEditor, FallbackNotepad) einmal je Sitzung
    private readonly HashSet<string> _autoOpenRefusedLogged = new(StringComparer.Ordinal);   // EditorRefused: je Grund einmal je Sitzung

    /// <param name="config">liefert die aktuelle Konfiguration (UI-Thread).</param>
    /// <param name="configPath">Pfad von config.json für das Speichern der Wahl (StartupState.ConfigPath).</param>
    public FileActions(Func<CockpitConfig> config, string configPath, EditorDiscovery discovery, FileLog log)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrEmpty(configPath);
        ArgumentNullException.ThrowIfNull(discovery);
        ArgumentNullException.ThrowIfNull(log);
        _config = config;
        _configPath = configPath;
        _discovery = discovery;
        _log = log;
        _dispatcher = Dispatcher.CurrentDispatcher;   // angelegt auf dem UI-Thread (MainWindow)
        // Systemordner ohne Umgebungsvariable (wie curl.exe, 4.1 Schritt 5); Decide prüft ihn wie jedes Programm, besteht er
        // die Regeln nicht, gilt Notepad als fehlend (FallbackNotepad ohne Launch).
        _notepadPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe");
    }

    /// <summary>Datei im Editor öffnen (Kopf, „OpenInEditor“); Hinweise als banner an <paramref name="replyTo"/>.</summary>
    public void OpenInEditor(string rawPath, int line, int column, IBridgeSink replyTo)
    {
        ArgumentNullException.ThrowIfNull(replyTo);
        _dispatcher.VerifyAccess();
        if (SessionPaths.CheckFilePath(rawPath) is not { } file)
        {
            _log.Info("Datei öffnen: Pfad gesperrt; nichts geöffnet.");
            replyTo.Send(HostMessages.Banner("info", HostTexts.PathDenied));
            return;
        }
        OpenChecked(file, line, column, _config(), replyTo);
    }

    /// <summary>Datei oder Ordner im Explorer zeigen (markiert).</summary>
    public void Reveal(string rawPath, IBridgeSink replyTo)
    {
        ArgumentNullException.ThrowIfNull(replyTo);
        _dispatcher.VerifyAccess();
        if (SessionPaths.CheckFilePath(rawPath) is not { } path)
        {
            _log.Info("Im Explorer zeigen: Pfad gesperrt; nichts geöffnet.");
            replyTo.Send(HostMessages.Banner("info", HostTexts.PathDenied));
            return;
        }
        RevealChecked(path, replyTo);
    }

    /// <summary><c>file:</c>-Link aus dem Terminal (Ziel nach <c>UrlPolicy.Classify</c>) nach <c>links.fileAction</c>.</summary>
    public void OpenLinkFile(string checkedPath, IBridgeSink replyTo)
    {
        ArgumentNullException.ThrowIfNull(replyTo);
        _dispatcher.VerifyAccess();
        if (SessionPaths.CheckFilePath(checkedPath) is not { } path)
        {
            _log.Info("Link gesperrt (Datenstrom); nichts geöffnet.");   // wie jeder gesperrte file:-Link: kein Hinweis (7)
            return;
        }
        var config = _config();
        if (config.LinksFileAction == "explorer")
            RevealChecked(path, replyTo);
        else
            OpenChecked(path, 1, 1, config, replyTo);
    }

    /// <summary><c>config.json</c> im Editor öffnen (open-config; Kopf, „OpenConfig“); fehlt sie, erst als <c>{}</c> anlegen.</summary>
    public void OpenConfig(IBridgeSink replyTo)
    {
        ArgumentNullException.ThrowIfNull(replyTo);
        _dispatcher.VerifyAccess();
        if (SessionPaths.CheckFilePath(_configPath) is not { } file)
        {
            _log.Info("config.json öffnen: Pfad gesperrt; nichts geöffnet.");
            replyTo.Send(HostMessages.Banner("info", HostTexts.PathDenied));
            return;
        }
        EnsureAndOpenConfig(file, replyTo);
    }

    /// <summary>Antwort der Seite auf <c>editor-choice</c> (Kopf, „EditorChosen“).</summary>
    public void EditorChosen(int request, string choice, IBridgeSink replyTo)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(replyTo);
        _dispatcher.VerifyAccess();
        switch (_requests.Answer(request, choice))
        {
            case { Kind: EditorChoiceKind.UnknownRequest }:
                _log.Warn($"Öffnen mit …: unbekannte Anfrage ({request}); nichts gestartet.");
                break;
            case { Kind: EditorChoiceKind.Cancelled }:
                _log.Info("Öffnen mit … abgebrochen.");
                break;
            case { Kind: EditorChoiceKind.Offered, Request: { } offered, Editor: { } editor }:
                LaunchChosen(offered, editor.ExePath, editor.PresetId, _config(), replyTo);
                break;
            case { Kind: EditorChoiceKind.Other, Request: { } other }:
                var config = _config();
                // Nicht im Ereignis des WebView2: Der modale Dialog betreibt eine eigene Nachrichtenschleife.
                _dispatcher.BeginInvoke(new Action(() => ChooseOtherProgram(other, config, replyTo)));
                break;
            default:   // UnknownChoice: die Kennung ist vom Parser auf a–z 0–9 - begrenzt
                _log.Warn($"Öffnen mit …: unbekannte Wahl „{choice}“; nichts gestartet.");
                break;
        }
    }

    /// <summary>Änderungen, die <c>editor.openOnEdit</c> öffnen soll (Agenten-Takt; Kopf, „AutoOpen“).</summary>
    public void AutoOpen(IReadOnlyList<AutoOpenRequest> requests)
    {
        ArgumentNullException.ThrowIfNull(requests);
        _dispatcher.VerifyAccess();
        if (requests.Count == 0) return;
        var config = _config();
        foreach (var request in _autoOpenGate.Filter(requests, config.EditorOpenOnEdit, DateTimeOffset.UtcNow))
        {
            if (SessionPaths.CheckFilePath(request.Path) is not { } file)
            {
                _log.Info("editor.openOnEdit: Pfad gesperrt; nichts geöffnet.");
                continue;
            }
            AutoOpenChecked(file, request.Line, config);
        }
    }

    // async void: Fortsetzung auf dem UI-Thread, außerhalb des Routers – fängt deshalb selbst (Kopf, „Regeln“).
    private async void OpenChecked(string file, int line, int column, CockpitConfig config, IBridgeSink replyTo)
    {
        try
        {
            var probe = await Task.Run(() => ProbeFile(file, config.EditorPath));
            if (probe.Target == Target.Folder)
            {
                _log.Info("Datei öffnen: ein Ordner; im Explorer gezeigt.");
                ShellActions.RevealInExplorer(file, _log);
                return;
            }
            if (probe.Target == Target.Missing)
            {
                _log.Info("Datei öffnen: Datei nicht gefunden; nichts geöffnet.");
                replyTo.Send(HostMessages.Banner("info", HostTexts.FileNotFound(file)));
                return;
            }
            // Bei custom nicht: Decide sucht dort nie und meldet allein EditorCustomWithoutPath (4B-Notizen, Nr. 3).
            if (EditorCatalog.ShouldReportMissingPath(config.EditorPreset, probe.Program) && !_pathMissingShown)
            {
                _pathMissingShown = true;
                _log.Warn("editor.path nicht gefunden; das Cockpit sucht selbst einen Editor.");
                replyTo.Send(HostMessages.Banner("warn", HostTexts.EditorPathMissing));
            }
            var settings = Settings(config, probe.Program.Path);
            var detected = await _discovery.GetAsync();
            switch (EditorCatalog.Decide(settings, detected, file, line, column, _notepadPath))
            {
                case LaunchEditor { Launch: var launch }:
                    await StartAsync(launch, Label(settings, launch.Exe), replyTo);
                    break;
                case FallbackNotepad { Launch: var notepad }:
                    // Launch.Exe ist der Rückgabewert der Pfadregel aus Decide (5); null = Notepad besteht die Regeln nicht.
                    if (notepad is not null && await Task.Run(() => File.Exists(notepad.Exe)))
                    {
                        await StartAsync(notepad, "notepad", replyTo);
                    }
                    else
                    {
                        _log.Warn("Kein Editor erkannt und kein Notepad: Datei im Explorer gezeigt.");
                        ShellActions.RevealInExplorer(file, _log);
                    }
                    break;
                case AskEditor ask:
                    AskForEditor(file, line, column, ask.Choices, replyTo);
                    break;
                case EditorRefused refused:
                    _log.Info($"Editor nicht gestartet: {refused.Reason}");   // feste Texte aus HostTexts, ohne Pfad
                    replyTo.Send(HostMessages.Banner("warn", refused.Reason));
                    break;
            }
        }
        catch (Exception ex)
        {
            ReportFailure("Datei öffnen", ex, replyTo);   // de: Protokoll
        }
    }

    private void AskForEditor(string file, int line, int column, IReadOnlyList<DetectedEditor> choices, IBridgeSink replyTo)
    {
        var id = _requests.Ask(file, line, column, choices);
        replyTo.Send(HostMessages.EditorChoice(id, choices.Select(c => new EditorOption(c.PresetId, c.DisplayName)).ToArray()));
        _log.Info($"Öffnen mit …: Anfrage {id} ({string.Join(", ", choices.Select(c => c.PresetId))}).");
    }

    /// <summary>Dialog „Anderes Programm …“ (über den Dispatcher angestellt). Wirft nie.</summary>
    private void ChooseOtherProgram(EditorChoiceRequest pending, CockpitConfig config, IBridgeSink replyTo)
    {
        try
        {
            var dialog = new OpenFileDialog
            {
                Title = FileTexts.Current.ChooseProgramTitle,
                Filter = config.EditorAllowScriptLauncher ? FileTexts.Current.ExeAndScriptFilter : FileTexts.Current.ExeFilter,
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                CheckFileExists = true,
                Multiselect = false,
            };
            var owner = DialogOwner();
            var chosen = owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
            if (chosen != true)
            {
                _log.Info("Öffnen mit …: anderes Programm abgebrochen.");
                return;
            }
            // Der Filter ist keine Prüfung (man kann jeden Namen tippen): Pfadregel, Starter und Endung prüfen
            // ResolveProgramPath und Decide in LaunchChosen.
            LaunchChosen(pending, dialog.FileName, presetId: null, config, replyTo);
        }
        catch (Exception ex)
        {
            ReportFailure("Öffnen mit …, anderes Programm", ex, replyTo);   // de: Protokoll
        }
    }

    /// <summary>Gewählten Editor starten und nach gelungenem Start die Wahl speichern (Kopf, „EditorChosen“).</summary>
    private async void LaunchChosen(EditorChoiceRequest pending, string program, string? presetId, CockpitConfig config, IBridgeSink replyTo)
    {
        try
        {
            var (fileThere, resolved) = await Task.Run(() =>
                (File.Exists(pending.File), EditorCatalog.ResolveProgramPath(program, File.Exists)));
            if (!fileThere)
            {
                _log.Info("Öffnen mit …: Datei nicht mehr da; nichts geöffnet.");
                replyTo.Send(HostMessages.Banner("info", HostTexts.FileNotFound(pending.File)));
                return;
            }
            if (resolved.Path is not { } exe)
            {
                _log.Warn("Öffnen mit …: gewähltes Programm nicht gefunden.");
                replyTo.Send(HostMessages.Banner("error", HostTexts.EditorStartFailed));
                return;
            }
            var preset = presetId ?? EditorCatalog.PresetForExe(exe) ?? "custom";
            var settings = new EditorSettings(preset, exe, config.EditorArgs, config.EditorAllowScriptLauncher);
            switch (EditorCatalog.Decide(settings, [], pending.File, pending.Line, pending.Column, _notepadPath))
            {
                case LaunchEditor { Launch: var launch }:
                    if (!await StartAsync(launch, preset, replyTo)) return;
                    var reason = await Task.Run(() => ConfigStore.SaveValues(_configPath,
                        [new("editor.preset", preset), new("editor.path", launch.Exe)]));
                    if (reason is null)
                    {
                        _log.Info($"Wahl des Editors gespeichert ({preset}).");
                    }
                    else
                    {
                        _log.Warn($"Wahl des Editors nicht gespeichert ({reason}).");   // Gründe ohne Pfad (ConfigStore)
                        replyTo.Send(HostMessages.Banner("warn", HostTexts.EditorChoiceNotSaved(reason)));
                    }
                    break;
                case EditorRefused refused:
                    _log.Info($"Öffnen mit …: Editor nicht gestartet: {refused.Reason}");
                    replyTo.Send(HostMessages.Banner("warn", refused.Reason));
                    break;
                default:   // mit Programm entsteht weder AskEditor noch FallbackNotepad
                    _log.Warn("Öffnen mit …: keine Entscheidung für das gewählte Programm; nichts gestartet.");
                    break;
            }
        }
        catch (Exception ex)
        {
            ReportFailure("Öffnen mit …", ex, replyTo);   // de: Protokoll
        }
    }

    /// <summary>config.json anlegen, falls sie fehlt (Hintergrund), dann wie open-file mit Zeile 1 (Kopf, „OpenConfig“).</summary>
    private async void EnsureAndOpenConfig(string file, IBridgeSink replyTo)
    {
        try
        {
            var reason = await Task.Run(() => ConfigStore.EnsureFile(file));
            if (reason is not null)
            {
                _log.Warn($"config.json öffnen: nicht angelegt ({reason}); nichts geöffnet.");   // Gründe ohne Pfad (ConfigStore)
                replyTo.Send(HostMessages.Banner("warn", HostTexts.ConfigNotCreated(reason)));
                return;
            }
            OpenChecked(file, 1, 1, _config(), replyTo);
        }
        catch (Exception ex)
        {
            ReportFailure("config.json öffnen", ex, replyTo);   // de: Protokoll
        }
    }

    private async void RevealChecked(string path, IBridgeSink replyTo)
    {
        try
        {
            if (!await Task.Run(() => File.Exists(path) || Directory.Exists(path)))
            {
                _log.Info("Im Explorer zeigen: Datei nicht gefunden; nichts geöffnet.");
                replyTo.Send(HostMessages.Banner("info", HostTexts.FileNotFound(path)));
                return;
            }
            ShellActions.RevealInExplorer(path, _log);
        }
        catch (Exception ex)
        {
            ReportFailure("Im Explorer zeigen", ex, replyTo);
        }
    }

    private async void AutoOpenChecked(string file, int line, CockpitConfig config)
    {
        try
        {
            var probe = await Task.Run(() => ProbeFile(file, config.EditorPath));
            if (probe.Target != Target.File)
            {
                _log.Info("editor.openOnEdit: keine Datei; nichts geöffnet.");
                return;
            }
            if (EditorCatalog.ShouldReportMissingPath(config.EditorPreset, probe.Program) && !_autoOpenPathMissingLogged)
            {
                _autoOpenPathMissingLogged = true;
                _log.Warn("editor.openOnEdit: editor.path nicht gefunden; das Cockpit sucht selbst einen Editor.");
            }
            var settings = Settings(config, probe.Program.Path);
            var detected = await _discovery.GetAsync();
            switch (EditorCatalog.Decide(settings, detected, file, line, 1, _notepadPath))
            {
                case LaunchEditor { Launch: var launch }:
                    await StartAsync(launch, Label(settings, launch.Exe), replyTo: null);
                    break;
                case EditorRefused refused:
                    // Der Editor ist festgelegt, aber abgelehnt: je Grund einmal je Sitzung, unabhängig
                    // von „kein festgelegter Editor“. Reason ist ein fester Text aus HostTexts, nie ein Pfad.
                    if (_autoOpenRefusedLogged.Add(refused.Reason))
                        _log.Warn($"editor.openOnEdit: Editor nicht gestartet: {refused.Reason}");
                    break;
                default:   // AskEditor, FallbackNotepad: nie ein Dialog, kein Notepad von selbst
                    if (!_autoOpenUnclearLogged)
                    {
                        _autoOpenUnclearLogged = true;
                        _log.Info("editor.openOnEdit: kein festgelegter Editor; nichts geöffnet (nie ein Dialog von selbst).");
                    }
                    break;
            }
        }
        catch (Exception ex)
        {
            ReportFailure("editor.openOnEdit", ex, replyTo: null);
        }
    }

    /// <summary>Hintergrund: Ordner, Datei oder fehlt; dazu editor.path (nur für eine Datei).</summary>
    private static Probe ProbeFile(string file, string? editorPath)
    {
        var target = Directory.Exists(file) ? Target.Folder : File.Exists(file) ? Target.File : Target.Missing;
        var program = target == Target.File
            ? EditorCatalog.ResolveProgramPath(editorPath, File.Exists)
            : new ResolvedProgram(null, false);
        return new Probe(target, program);
    }

    /// <summary>Editor starten (Hintergrund); <c>true</c> bei Erfolg, sonst Hinweis an <paramref name="replyTo"/>.</summary>
    private async Task<bool> StartAsync(EditorLaunch launch, string label, IBridgeSink? replyTo)
    {
        // Erst nach dem Loslassen der Eingabetaste, sonst erreichten ihre Wiederholungen den Editor (HeldKeys, 2b-F6).
        var error = await Task.Run(() =>
        {
            HeldKeys.WaitForEnterRelease("Editor", _log);
            return TryStart(launch);
        });
        if (error is null)
        {
            _log.Info($"Editor gestartet ({label}).");
            return true;
        }
        _log.Error($"Editor nicht gestartet ({label}): {error}.");
        replyTo?.Send(HostMessages.Banner("error", HostTexts.EditorStartFailed));
        return false;
    }

    /// <summary>Startet die <c>.exe</c> ohne Shell (Kopf, „Start“); null = gestartet, sonst Typ und Code.</summary>
    private static string? TryStart(EditorLaunch launch)
    {
        var psi = ToolProcess.Prepare(new ProcessStartInfo(launch.Exe)
        {
            Arguments = string.Join(' ', launch.Args.Select(WindowsCommandLine.Quote)),
            WorkingDirectory = Path.GetDirectoryName(launch.Exe) ?? "",
            CreateNoWindow = EditorCatalog.IsScriptLauncher(launch.Exe),
        }, ToolKind.Editor);   // ohne Shell, Umgebung nur aus ChildEnvironment.ForTool (Kopf)
        try
        {
            using var process = Process.Start(psi);
            return null;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            // Nie ex.Message: Sie nennt das Programm.
            return ToolProcess.DescribeStartError(ex);
        }
    }

    private static EditorSettings Settings(CockpitConfig config, string? program) =>
        new(config.EditorPreset, program, config.EditorArgs, config.EditorAllowScriptLauncher);

    /// <summary>Kennung fürs Protokoll: custom bleibt custom, sonst die Voreinstellung nach dem Namen der .exe, sonst die
    /// eingestellte (bei auto: custom).</summary>
    private static string Label(EditorSettings settings, string exe) =>
        settings.Preset == "custom"
            ? "custom"
            : EditorCatalog.PresetForExe(exe) ?? (settings.Preset == "auto" ? "custom" : settings.Preset);

    /// <summary>Besitzer des Dateidialogs: das aktive Fenster des Cockpits, sonst das sichtbare Hauptfenster.</summary>
    private static Window? DialogOwner()
    {
        if (Application.Current is not { } app) return null;
        return app.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)
            ?? (app.MainWindow is { IsVisible: true } main ? main : null);
    }

    /// <summary>Unerwarteter Fehler: Protokoll mit Typ und Aufrufliste (nie ex.Message), banner „error“ an die Seite.</summary>
    private void ReportFailure(string what, Exception ex, IBridgeSink? replyTo)
    {
        _log.Error($"Fehler bei „{what}“: {ex.GetType().Name}\n{ex.StackTrace}");
        if (replyTo is null) return;
        try
        {
            replyTo.Send(HostMessages.Banner("error", HostTexts.RouterError));
        }
        catch (Exception sinkEx)
        {
            _log.Error($"Hinweis zum Fehler konnte nicht gesendet werden: {sinkEx.GetType().Name}");
        }
    }
}
