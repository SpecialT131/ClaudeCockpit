// StartupState.cs – was beim Start feststeht: Arbeitsordner, Konfiguration, gefundenes Claude, geladene ConPTY,
//                    Cockpit-Hooks (HookSession), Startplan und die Fehler, die als banner („error“) erscheinen
// Stand: 2026-12-17
using System.Globalization;
using System.IO;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Guide;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.StartPage;
using ClaudeCockpit.Core.Texts;
using ClaudeCockpit.Pty.Native;

namespace ClaudeCockpit.App.Hosting;

internal sealed record StartupState(
    string WorkingDirectory,
    CockpitConfig Config,
    IReadOnlyList<string> ConfigWarnings,
    ClaudeLaunch? Claude,
    ConPtyApi? ConPty,
    HookSession? Hooks,
    LaunchPlan? Plan,
    IReadOnlyList<string> Errors,
    string? ArchiveSource = null,
    LaunchOptions? Options = null,
    StartMode Mode = StartMode.Session,
    string RecentFoldersPath = "",
    AutoTaskPaths? TaskPaths = null)
{
    /// <summary>Meldung, wenn kein Claude gefunden wurde.</summary>
    public static string ClaudeNotFoundText => CockpitTexts.Current.ClaudeNotFound;

    /// <summary>Pfad der Konfiguration: <c>%APPDATA%\ClaudeCockpit\config.json</c>.</summary>
    public static string ConfigPath =>
        ConfigStore.DefaultPath(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));

    /// <summary>Ordner der Statusdateien (Kopf, „Zentrale“): <c>--cockpit-cockpits-dir</c> bzw.
    /// <c>%LOCALAPPDATA%\ClaudeCockpit\cockpits</c>; null bei ungültigen Cockpit-Optionen oder ohne voll qualifizierten
    /// Ordner (LOCALAPPDATA fehlt).</summary>
    public string? CockpitsFolder
    {
        get
        {
            if (Options is not { } options) return null;
            var folder = options.CockpitsDir
                         ?? CockpitStatusPaths.Default(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            return Path.IsPathFullyQualified(folder) ? folder : null;
        }
    }

    /// <summary>Pfad von <c>guide.json</c>: <c>--cockpit-guide-data</c> bzw.
    /// <c>%LOCALAPPDATA%\ClaudeCockpit\guide.json</c>; null bei ungültigen Cockpit-Optionen oder ohne voll qualifizierten Ordner
    /// (LOCALAPPDATA fehlt).</summary>
    public string? GuideFilePath
    {
        get
        {
            if (Options is null) return null;
            var path = GuidePaths.File(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Options.GuideData);
            return Path.IsPathFullyQualified(path) ? path : null;
        }
    }

    /// <summary>Vermittler der Anleitung dieses Prozesses; legt <c>App.OnStartup</c> gleich nach
    /// <see cref="Prepare"/> an und startet ihn (Thread-Pool). Null nur in Tests ohne App.</summary>
    public GuideHost? Guide { get; set; }

    /// <summary>Standardort des Archivs (Kopf, „Archiv-Standardort“): <c>--cockpit-archive-default</c> bzw.
    /// <c>%LOCALAPPDATA%\ClaudeCockpit\archiv</c>; einmal beim Anlegen gerechnet, die einzige Stelle der App.</summary>
    public string ArchiveDefaultFolder { get; } =
        ArchiveDefaultPlace.Folder(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Options?.ArchiveDefault);

    /// <summary>Ob dieses Cockpit den Standardort automatisch einrichten darf; false bei ungültigen Cockpit-Optionen.</summary>
    public bool ArchiveAutoDefault => ArchiveDefaultPlace.AutoAllowed(Options);

    /// <summary>Freier Platz am Standardort aus <c>--cockpit-archive-default-free</c> in Bytes (GB × 2^30); null ohne Option.</summary>
    public long? ArchiveDefaultFreeBytes => Options?.ArchiveDefaultFreeGb is { } gb ? gb * (1L << 30) : null;

    public static StartupState Prepare(IReadOnlyList<string> args, FileLog log)
    {
        var errors = new List<string>();
        var parentEnvironment = ChildEnvironment.FromCurrentProcess(); // einmal gelesen: Startplan und Protokollzeile

        var workingDirectory = Environment.CurrentDirectory;
        LaunchOptions? options = null;
        try
        {
            options = LaunchOptions.Parse(args, workingDirectory);
            workingDirectory = options.WorkingDirectory;
        }
        catch (LaunchOptionsException ex)
        {
            errors.Add(ex.Message);
            log.Error("Ungültige Cockpit-Option: " + ex.Message);
        }
        // Zentrale oder Sitzung.
        var mode = options is null
            ? StartMode.Session
            : StartModeRules.Decide(options, ProgramDirectory(), Environment.SystemDirectory);
        if (mode == StartMode.Central)
            log.Info($"Zentrale: keine Sitzung (gestartet in „{workingDirectory}“).");
        else
            log.Info($"Arbeitsordner: „{workingDirectory}“.");
        var recentFolders = options?.RecentFoldersFile
            ?? RecentFolderStore.DefaultPath(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        log.Info($"Ordnerliste: „{recentFolders}“{(options?.RecentFoldersFile is null ? "" : " (Prüf-Option)")}.");
        LogArchiveDefault(options, log);
        var taskPaths = TaskPathsFor(options, log);

        var configPath = ConfigPath;
        var loaded = ConfigStore.Load(configPath);
        log.Info($"Konfiguration: „{configPath}“ ({loaded.Warnings.Count} Warnung(en)).");
        foreach (var warning in loaded.Warnings)
            log.Warn(warning);
        var config = loaded.Config;
        SetLanguage(options, config, log);

        var claude = ClaudeLocator.Find(
            config.ClaudePath,
            Environment.GetEnvironmentVariable("PATH"),
            Environment.GetEnvironmentVariable("USERPROFILE"),
            Environment.GetEnvironmentVariable("ComSpec"));
        if (claude is null)
        {
            if (mode == StartMode.Session)   // Zentrale: nur in den Voraussetzungen
                errors.Add(ClaudeNotFoundText);
            log.Error("Claude Code wurde nicht gefunden (Einstellung claudePath, PATH, nativer Installer, npm).");
        }
        else
        {
            log.Info($"Claude: „{ClaudePath(claude)}“ (Quelle: {claude.Source}).");
            if (claude.ViaCmd)
                log.Warn("Rückfall über cmd.exe – %, ^, & in Argumenten können sich ändern.");
        }

        ConPtyApi? conPty = null;
        try
        {
            conPty = ConPtyApi.Load(AppContext.BaseDirectory, config.UseBundledConpty);
            log.Info($"{conPty.Variant.Description}, Release-Export: {(conPty.HasRelease ? "ja" : "nein")} (useBundledConpty: {config.UseBundledConpty}).");
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException or BadImageFormatException)
        {
            errors.Add(CockpitTexts.Current.ConPtyFailed(ex.Message));
            log.Error("ConPTY konnte nicht geladen werden.", ex);
        }

        HookSession? hooks = null;
        LaunchPlan? plan = null;
        if (mode == StartMode.Session && options is not null && claude is not null && conPty is not null)
        {
            hooks = HookSession.Start(config, workingDirectory, options.ClaudeArgs, log, taskPaths, options.TasksData,
                                      options.StatsData, options.CockpitsDir);
            plan = LaunchPlanner.Create(options, hooks.ClaudeArgs, claude, config, parentEnvironment, Guid.NewGuid);
            LogRemovedVariables(ChildEnvironment.Sanitize(parentEnvironment).Removed, log);
        }

        return new StartupState(workingDirectory, config, loaded.Warnings, claude, conPty, hooks, plan, errors, options?.ArchiveSource,
                                options, mode, recentFolders, taskPaths);
    }

    /// <summary>Sprache nach Prüf-Option, <c>config.json</c> und Windows (der einzige Ort, an dem <c>config.Language</c> gelesen wird); auch für
    /// den Hinweis der Startsperre. Setzt nichts.</summary>
    internal static UiLanguage LanguageOf(LaunchOptions? options, CockpitConfig config) =>
        UiLanguageRules.Resolve(options?.Language, config.Language, CultureInfo.CurrentUICulture);

    /// <summary>Löst Sprache und Formatkultur dieses Prozesses auf, setzt sie einmal (<see cref="UiText.SetProcess"/>)
    /// und schreibt eine Protokollzeile. Der einzige Ort, an dem <c>config.Language</c> gelesen wird.</summary>
    private static void SetLanguage(LaunchOptions? options, CockpitConfig config, FileLog log)
    {
        var uiCulture = CultureInfo.CurrentUICulture;
        var language = LanguageOf(options, config);
        var formatCulture = UiLanguageRules.FormatCulture(language, CultureInfo.CurrentCulture);
        UiText.SetProcess(language, formatCulture);
        var source = options?.Language is not null ? "Prüf-Option"   // de: Protokoll
            : UiLanguageRules.TryParse(config.Language, out _) ? "config.json"
            : $"Windows {uiCulture.Name}";
        log.Info($"Sprache {UiLanguageRules.Code(language)} ({source}), Formate {formatCulture.Name}.");
    }

    /// <summary>Protokollzeile zum Standardort des Archivs (Kopf, „Archiv-Standardort“), nie mit Pfad: nur bei
    /// <c>--cockpit-archive-default</c> oder wenn Prüf-Optionen ihn ausschließen; ohne Prüf-Option und bei ungültigen Optionen keine.</summary>
    private static void LogArchiveDefault(LaunchOptions? options, FileLog log)
    {
        if (options is null) return;
        if (options.ArchiveDefault is not null)
            log.Info("Archiv: Standardort aus --cockpit-archive-default (Prüf-Option).");
        else if (!ArchiveDefaultPlace.AutoAllowed(options))
            log.Info("Archiv: kein automatischer Standardort (Prüf-Optionen ohne --cockpit-archive-default).");
    }

    /// <summary>Orte der automatischen Aufgaben: Prüf-Ordner oder die des Benutzers;
    /// null bei ungültigen Cockpit-Optionen. Schreibt die Protokollzeilen (nur Pfade des Cockpits, nie Inhalte).</summary>
    private static AutoTaskPaths? TaskPathsFor(LaunchOptions? options, FileLog log)
    {
        if (options is null)
        {
            log.Info("Aufgaben: keine Ausführung (ungültige Cockpit-Option).");
            return null;
        }
        var paths = options.TasksData is { } data
            ? AutoTaskPaths.ForTesting(data)
            : AutoTaskPaths.Default(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        log.Info($"Aufgaben: „{paths.TasksFile}“, Läufe „{paths.RunsRoot}“{(paths.Testing ? " (Prüf-Option)" : "")}.");
        if (options.TaskClaude is { } probe)
            log.Info($"Aufgaben: Ersatz für claude.exe „{probe}“ (Prüf-Option).");
        return paths;
    }

    /// <summary>Ordner des Programms: der von <see cref="Environment.ProcessPath"/>, ersatzweise
    /// <see cref="AppContext.BaseDirectory"/>.</summary>
    internal static string ProgramDirectory() =>
        (Environment.ProcessPath is { } exe ? Path.GetDirectoryName(exe) : null) ?? AppContext.BaseDirectory;

    /// <summary>Inhalt von <c>session.info</c>.</summary>
    public object SessionInfo() => new
    {
        version = VersionText.Format(typeof(StartupState).Assembly.GetName().Version),
        cwd = WorkingDirectory,
        claudePath = Claude is null ? null : ClaudePath(Claude),
        claudeSource = Claude?.Source,
        conpty = ConPty?.Variant.Description,
        osBuild = Environment.OSVersion.Version.Build,
        hookPort = Hooks?.Port,
    };

    /// <summary>Pfad von Claude: beim Rückfall über cmd.exe der Starter, sonst das Programm.</summary>
    private static string ClaudePath(ClaudeLaunch claude) => claude.CmdScript ?? claude.Executable;

    /// <summary>Eine Zeile mit den Namen der Variablen, die ChildEnvironment für Claude entfernt; nie Werte.</summary>
    private static void LogRemovedVariables(IReadOnlyList<string> removed, FileLog log) =>
        log.Info(removed.Count == 0
            ? "Umgebung für Claude: keine geerbten Kennungen entfernt."   // de: Protokoll
            : $"Umgebung für Claude: {removed.Count} geerbte Kennung(en) entfernt: {string.Join(", ", removed)}.");   // de: Protokoll
}
