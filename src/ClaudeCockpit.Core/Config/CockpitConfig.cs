// CockpitConfig.cs
// Stand: 2026-12-21
using System.Collections.ObjectModel;

namespace ClaudeCockpit.Core.Config;

public sealed record CockpitConfig
{
    /// <summary>Alle Standardwerte (fehlende Datei, ungültige Datei, fehlende Schlüssel).</summary>
    public static CockpitConfig Default { get; } = new();

    /// <summary>JSON <c>claudePath</c>: fester Pfad zu claude.exe; <c>null</c> = suchen (<c>ClaudeLocator.Find</c>).</summary>
    public string? ClaudePath { get; init; }

    /// <summary>JSON <c>fontFamily</c>: Terminalschrift (CSS-Schriftliste).</summary>
    public string FontFamily { get; init; } = "Cascadia Mono, Cascadia Code, Consolas, monospace";

    /// <summary>JSON <c>fontSize</c>: Schriftgröße, 6–72.</summary>
    public int FontSize { get; init; } = 14;

    /// <summary>JSON <c>scrollback</c>: Zeilen im Verlauf, 0–1 000 000.</summary>
    public int Scrollback { get; init; } = 10000;

    /// <summary>JSON <c>renderer</c>: <c>webgl</c> oder <c>dom</c>.</summary>
    public string Renderer { get; init; } = "webgl";

    /// <summary>JSON <c>unicode11</c>: Zeichenbreiten nach Unicode 11.</summary>
    public bool Unicode11 { get; init; } = true;

    /// <summary>JSON <c>emulateWindowsTerminal</c>: setzt <c>WT_SESSION</c> für Claude (<c>ChildEnvironment.Build</c>).</summary>
    public bool EmulateWindowsTerminal { get; init; } = true;

    /// <summary>JSON <c>useBundledConpty</c>: gebündelte ConPTY statt der Windows-Version.</summary>
    public bool UseBundledConpty { get; init; } = true;

    /// <summary>JSON <c>devTools</c>: WebView2-Entwicklertools.</summary>
    public bool DevTools { get; init; }

    /// <summary>Die erlaubten Werte von <c>theme</c> – die eine Liste für <see cref="ConfigStore"/> und
    /// die Nachricht <c>set-theme</c> (Bridge); unveränderlich.</summary>
    public static IReadOnlyList<string> ThemeValues { get; } = Array.AsReadOnly<string>(["system", "dark", "light"]);

    /// <summary>JSON <c>theme</c>: einer der <see cref="ThemeValues"/>; <c>system</c> folgt dem Windows-App-Modus.</summary>
    public string Theme { get; init; } = "system";

    /// <summary>Die erlaubten Werte von <c>language</c>; unveränderlich.</summary>
    public static IReadOnlyList<string> LanguageValues { get; } = Array.AsReadOnly<string>(["auto", "de", "en"]);

    public string Language { get; init; } = "auto";

    /// <summary>JSON <c>links.fileAction</c>: Strg+Klick auf <c>file://</c> → <c>editor</c> oder <c>explorer</c>.</summary>
    public string LinksFileAction { get; init; } = "editor";

    /// <summary>JSON <c>sidebar.autoOpen</c>: Seitenleiste beim ersten Agenten öffnen.</summary>
    public bool SidebarAutoOpen { get; init; } = true;

    /// <summary>JSON <c>sidebar.autoCloseSeconds</c>: nach dem letzten fertigen Agenten einklappen, 0–86 400 Sekunden;
    /// 0 = nie.</summary>
    public int SidebarAutoCloseSeconds { get; init; } = 60;

    /// <summary>JSON <c>sidebar.width</c>: Breite der Seitenleiste in Pixeln, 300–600.</summary>
    public int SidebarWidth { get; init; } = 380;

    /// <summary>JSON <c>agents.collapseDoneSeconds</c>: fertige Agenten danach zu „+ N fertig“ einklappen, 0–86 400
    /// Sekunden; 0 = nie einklappen.</summary>
    public int AgentsCollapseDoneSeconds { get; init; } = 30;

    /// <summary>JSON <c>agents.markdown</c>: Agententexte der Detailansicht als Markdown mit Syntaxfarben darstellen; <c>false</c> = Klartext wie zuvor.</summary>
    public bool AgentsMarkdown { get; init; } = true;

    /// <summary>JSON <c>agentWindow.tileMinWidth</c>: Mindestbreite einer Kachel im Agentenfenster in Pixeln, 240–1000.</summary>
    public int AgentWindowTileMinWidth { get; init; } = 340;

    /// <summary>JSON <c>agentWindow.tileMinHeight</c>: Mindesthöhe einer Kachel im Agentenfenster in Pixeln, 120–800.</summary>
    public int AgentWindowTileMinHeight { get; init; } = 200;

    /// <summary>JSON <c>workflowIdleSeconds</c>: Ruhe, nach der ein Lauf ohne Fertig-Meldung als fertig gilt, wenn alle
    /// Agenten fertig sind, 1–86 400 Sekunden (0 beendete einen Lauf sofort).</summary>
    public int WorkflowIdleSeconds { get; init; } = 60;

    /// <summary>JSON <c>skipAgentTypes</c>: Agententypen ohne Anzeige; Liste nicht leerer Texte, leer erlaubt.
    /// Gespeichert als <see cref="ValueList"/> (Vergleich nach Inhalt, unveränderliche Kopie).</summary>
    public IReadOnlyList<string> SkipAgentTypes { get; init => field = new ValueList(value); } = new ValueList(["statusline-setup"]);

    /// <summary>JSON <c>notifications.permission</c>: Hinweis bei Freigabe-Anfrage.</summary>
    public bool NotificationsPermission { get; init; } = true;

    /// <summary>JSON <c>notifications.done</c>: Hinweis, wenn Claude fertig ist.</summary>
    public bool NotificationsDone { get; init; } = true;

    /// <summary>JSON <c>notifications.onlyWhenUnfocused</c>: Blinken und Toast nur, wenn das Fenster nicht aktiv ist.</summary>
    public bool NotificationsOnlyWhenUnfocused { get; init; } = true;

    // ---- Automatik, Hinweise, Taskleiste

    /// <summary>JSON <c>monitor.thresholdAgents</c>: Agentenfenster automatisch öffnen, sobald so viele Agenten gleichzeitig
    /// aktiv sind, ganze Zahl 0–100; 0 = nie über die Zahl. Der entfallene Wert <c>"auto"</c>
    /// gilt still als Standard.</summary>
    public int MonitorThresholdAgents { get; init; } = 5;

    /// <summary>JSON <c>monitor.openOnWorkflow</c>: Agentenfenster automatisch öffnen, wenn ein Workflow-Lauf startet.</summary>
    public bool MonitorOpenOnWorkflow { get; init; } = true;

    /// <summary>JSON <c>monitor.singleScreen</c>: ohne freien Bildschirm <c>beside</c> (neben das Cockpit), <c>background</c>
    /// (im Hintergrund hinter dem Cockpit) oder <c>never</c> (nicht automatisch öffnen). Die alten Werte <c>"window"</c> und
    /// <c>"sidebar"</c> gelten still als <c>beside</c>.</summary>
    public string MonitorSingleScreen { get; init; } = "beside";

    /// <summary>JSON <c>monitor.screen</c>: Bildschirm des automatisch geöffneten Fensters – <c>auto</c>, <c>primary</c> oder die Nummer eines Bildschirms als Text. Ausgewertet erst vom Platz.</summary>
    public string MonitorScreen { get; init; } = "auto";

    /// <summary>JSON <c>monitor.idleCloseSeconds</c>: ein automatisch geöffnetes Fenster schließt nach so langer Ruhe, ganze
    /// Zahl 5–3600 Sekunden.</summary>
    public int MonitorIdleCloseSeconds { get; init; } = 60;

    /// <summary>JSON <c>notifications.error</c>: Toast, wenn die Runde der Hauptsitzung oder ein Agent mit Fehler endet.</summary>
    public bool NotificationsError { get; init; } = true;

    /// <summary>JSON <c>notifications.workflow</c>: Toast, wenn ein Gate eines Workflow-Laufs abgeschlossen ist oder ein Lauf
    /// endet.</summary>
    public bool NotificationsWorkflow { get; init; } = true;

    /// <summary>JSON <c>notifications.windows</c>: Windows-Benachrichtigungen (Toasts); <c>false</c> = nie Toasts und nie ein
    /// Eintrag in der Registrierung, nur Hinweisleiste und Blinken.</summary>
    public bool NotificationsWindows { get; init; } = true;

    // ---- Agenten-Archiv

    /// <summary>Grenzen von <c>archive.syncMinutes</c> in Minuten.</summary>
    public const int MinArchiveSyncMinutes = 1, MaxArchiveSyncMinutes = 1440;

    /// <summary>JSON <c>archive.enabled</c>: Archiv an.</summary>
    public bool ArchiveEnabled { get; init; } = true;

    /// <summary>JSON <c>archive.folder</c>: gemeinsamer Ablageort oder <c>null</c>.</summary>
    public string? ArchiveFolder { get; init; }

    /// <summary>JSON <c>archive.projects</c>: Projekte mit eigenem Ablageort; Pfade prüft erst <c>ArchiveLocations</c>.
    /// Gespeichert als <see cref="ValueList{T}"/> (Vergleich nach Inhalt).</summary>
    public IReadOnlyList<ArchiveProject> ArchiveProjects { get; init => field = new ValueList<ArchiveProject>(value); } = new ValueList<ArchiveProject>([]);

    /// <summary>JSON <c>archive.syncMinutes</c>: Takt des Abgleichs in Minuten, 1–1440.</summary>
    public int ArchiveSyncMinutes { get; init; } = 5;

    /// <summary>JSON <c>archive.formerFolders</c>: frühere Ablageorte (Liste nicht leerer Texte); das Cockpit liest sie nur
    /// (Suche, Gepacktes), schreibt dort nichts. Pfade prüft erst <c>ArchiveLocations.CleanFolder</c>.</summary>
    public IReadOnlyList<string> ArchiveFormerFolders { get; init => field = new ValueList(value); } = new ValueList([]);

    /// <summary>JSON <c>taskbar.badge</c>: Abzeichen (Überlagerung) am Taskleistensymbol.</summary>
    public bool TaskbarBadge { get; init; } = true;

    /// <summary>JSON <c>taskbar.progress</c>: Fortschrittsbalken in der Taskleiste aus OSC 7501.</summary>
    public bool TaskbarProgress { get; init; } = true;

    /// <summary>JSON <c>terminal.programStatus</c>: Claudes Abfrage nach OSC 7501 beantworten und seine Meldungen auswerten;
    /// <c>false</c> = keine Antwort, Claude behält sein Statuszeichen im Titel. Geht als
    /// <c>config.terminal.programStatus</c> an die Seite.</summary>
    public bool TerminalProgramStatus { get; init; } = true;


    /// <summary>Die erlaubten Werte von <c>terminal.colorScheme</c>: die eine Liste für <see cref="ConfigStore"/> und die
    /// Nachricht <c>set-term-scheme</c>; unveränderlich.</summary>
    public static IReadOnlyList<string> TerminalColorSchemeValues { get; } = Array.AsReadOnly<string>(["werkbank", "windows"]);

    /// <summary>JSON <c>terminal.colorScheme</c>: Farben des Terminals, <c>werkbank</c> (Standard) oder <c>windows</c>
    /// (Windows Terminal: Campbell und One Half Light); geht als <c>config.terminal.colorScheme</c> an jede Seite.</summary>
    public string TerminalColorScheme { get; init; } = "werkbank";

    /// <summary>JSON <c>terminal.focusView</c>: Fokus-Ansicht (nur Antworten, Bearbeitungen eingeklappt); Standard aus.</summary>
    public bool TerminalFocusView { get; init; }

    /// <summary>JSON <c>terminal.focusViewHint</c>: Hinweis auf die Fokus-Ansicht zeigen; Standard an, einmal ausgeschaltet
    /// über „Nicht mehr fragen“ (<c>focus-view-hint-off</c>).</summary>
    public bool TerminalFocusViewHint { get; init; } = true;

    // ---- Editor, Workfiles, git

    public static IReadOnlyList<string> EditorPresetValues { get; } = Array.AsReadOnly<string>(
        [EditorPresetAuto, "vscode", "vscode-insiders", "cursor", "windsurf", "jetbrains", "visualstudio", "notepadpp", "sublime", "zed",
         "notepad", "custom"]);

    /// <summary>Standard von <c>editor.preset</c>: erkennen (4.5); die Startseite zählt jeden anderen Wert als „eingestellt“.</summary>
    public const string EditorPresetAuto = "auto";

    /// <summary>JSON <c>editor.preset</c>: einer der <see cref="EditorPresetValues"/>; <c>auto</c> = erkennen (4.5).</summary>
    public string EditorPreset { get; init; } = EditorPresetAuto;

    /// <summary>JSON <c>editor.path</c>: fester Pfad zum Editor; <c>null</c> = nach <see cref="EditorPreset"/> suchen.</summary>
    public string? EditorPath { get; init; }

    /// <summary>JSON <c>editor.args</c>: Argumentliste für <c>custom</c> (je Element ein Argument, Platzhalter
    /// <c>{file}</c>, <c>{line}</c>, <c>{column}</c>) oder <c>null</c>. Gespeichert als <see cref="ValueList"/>.</summary>
    public IReadOnlyList<string>? EditorArgs { get; init => field = value is null ? null : new ValueList(value); }

    /// <summary>JSON <c>editor.allowScriptLauncher</c>: <c>.cmd</c>/<c>.bat</c> als Editor erlauben (4.5).</summary>
    public bool EditorAllowScriptLauncher { get; init; }

    /// <summary>JSON <c>editor.openOnEdit</c>: geänderte Dateien selbst öffnen – <c>off</c>, <c>main</c> (nur
    /// Hauptsitzung) oder <c>all</c>.</summary>
    public string EditorOpenOnEdit { get; init; } = "off";

    /// <summary>JSON <c>workfiles.trackReads</c>: gelesene Dateien in den Workfiles anzeigen.</summary>
    public bool WorkfilesTrackReads { get; init; } = true;

    /// <summary>JSON <c>git.enabled</c>: Git-Anzeige (4.6).</summary>
    public bool GitEnabled { get; init; } = true;

    /// <summary>JSON <c>git.path</c>: fester Pfad zu <c>git.exe</c>; <c>null</c> = aus dem PATH.</summary>
    public string? GitPath { get; init; }


    /// <summary>JSON <c>usage.statusLine</c>: Claudes Statuszeile über den Weiterleiter übernehmen – <c>auto</c> nur mit
    /// eigener Statuszeile des Nutzers, <c>on</c> auch ohne (dann fehlen Claudes Tastenhinweise in der Fußzeile),
    /// <c>off</c> nie. Wirkt ab dem nächsten Start.</summary>
    public string UsageStatusLine { get; init; } = "auto";


    /// <summary>JSON <c>artifacts.inApp</c>: Menü ⚙ „Artefakte im Cockpit anzeigen“;
    /// Standard <c>true</c> (seit 2026-11-26); <c>false</c> = alles wie Stufe A (Öffnen im Browser). Wirkt sofort, ohne Neustart; geht als
    /// <c>config.sidebar.artifactsInApp</c> an die Seite.</summary>
    public bool ArtifactsInApp { get; init; } = true;

    // ---- Gruppe „Ganzes Projekt“ im Reiter „Artefakte“

    /// <summary>Die erlaubten Werte von <c>artifacts.projectSort</c> – die eine Liste für <see cref="ConfigStore"/> und die
    /// Nachricht <c>artifacts-project-prefs</c> (Bridge); unveränderlich. Der erste ist der Standard: „Zuletzt“ (letzter
    /// Bezug, neueste oben), „Name“ (A–Z), „Erstellt“ (erster Bezug, neueste oben).</summary>
    public static IReadOnlyList<string> ArtifactsProjectSortValues { get; } = Array.AsReadOnly<string>(["recent", "name", "created"]);

    /// <summary>JSON <c>artifacts.projectSort</c>: Sortierung der Gruppe „Ganzes Projekt“; Standard <c>recent</c>. Geht als
    /// <c>config.sidebar.artifactsProjectSort</c> an die Seite; eine Wahl dort schickt <c>artifacts-project-prefs</c>.</summary>
    public string ArtifactsProjectSort { get; init; } = "recent";

    /// <summary>JSON <c>artifacts.projectOpen</c>: Gruppe „Ganzes Projekt“ aufgeklappt; Standard <c>false</c>. Geht als
    /// <c>config.sidebar.artifactsProjectOpen</c> an die Seite.</summary>
    public bool ArtifactsProjectOpen { get; init; }

    // ---- automatische Aufgaben (Global Constraints „Konfiguration“, „Grenzen“)

    /// <summary>Grenzen von <c>tasks.keepRuns</c>.</summary>
    public const int MinTasksKeepRuns = 1, MaxTasksKeepRuns = 1000;

    /// <summary>JSON <c>tasks.enabled</c>: dieses Cockpit darf Ausführer der automatischen Aufgaben werden (den Mutex des
    /// Ausführers erwerben); <c>false</c> = nie. Das Fenster „Aufgaben“ bleibt. Nicht in der Host-Nachricht
    /// <c>config</c>.</summary>
    public bool TasksEnabled { get; init; } = true;

    /// <summary>JSON <c>tasks.keepRuns</c>: so viele Läufe je Aufgabe bewahrt der Ausführer auf, 1–1000. Nicht in der Host-Nachricht <c>config</c>.</summary>
    public int TasksKeepRuns { get; init; } = 50;

    /// <summary>JSON <c>notifications.tasks</c>: Toast nach dem Ende eines Laufs einer automatischen Aufgabe: Probleme immer, „fertig“ nur mit „Toast auch bei fertig“, „Kontingent erschöpft“
    /// höchstens einmal je Kalendertag (<c>AutoTaskNotices.ShouldToast</c>); nur im ausführenden Cockpit, dazu gelten
    /// <c>notifications.windows</c> und <c>notifications.onlyWhenUnfocused</c>. Wirkt sofort; nicht in der Host-Nachricht
    /// <c>config</c>.</summary>
    public bool NotificationsTasks { get; init; } = true;

    // ---- Wechsel-Automatik

    /// <summary>JSON <c>sessionSwitch.projects</c>: Projekte mit Einträgen der Wechsel-Automatik (Standard leer = überall aus).
    /// Gespeichert als <see cref="ValueList{T}"/> (Vergleich nach Inhalt).</summary>
    public IReadOnlyList<SessionSwitchProject> SessionSwitchProjects { get; init => field = new ValueList<SessionSwitchProject>(value); } = new ValueList<SessionSwitchProject>([]);

    /// <summary><c>false</c> nur, wenn die Liste <c>sessionSwitch.projects</c> in der Datei ungültig war; dann schreibt das Cockpit sie nicht.</summary>
    public bool SessionSwitchProjectsValid { get; init; } = true;

    /// <summary>JSON <c>sessionSwitch.prompt</c>: Folge-Prompt (<c>SessionSwitchPrompt.IsValid</c>) oder <c>null</c> („weiter“ bzw. „continue“ nach Sprache).</summary>
    public string? SessionSwitchPrompt { get; init; }

    /// <summary>JSON <c>sessionSwitch.maxInRow</c>: höchstens so viele Wechsel in Folge ohne Eingabe des Nutzers, 1–20.</summary>
    public int SessionSwitchMaxInRow { get; init; } = 3;

    /// <summary>JSON <c>sessionSwitch.minMinutes</c>: Mindestabstand zwischen zwei Wechseln in Minuten, 1–1440.</summary>
    public int SessionSwitchMinMinutes { get; init; } = 30;

    /// <summary>JSON <c>sessionSwitch.countdownSeconds</c>: Ankündigung vor dem Wechsel in Sekunden, 0–60 (0 = ohne).</summary>
    public int SessionSwitchCountdownSeconds { get; init; } = 10;

    /// <summary>JSON <c>sessionSwitch.quietSeconds</c>: Ruhe in Sekunden vor dem Wechsel, 2–60.</summary>
    public int SessionSwitchQuietSeconds { get; init; } = 5;

    public int SessionSwitchReportPercent { get; init; } = 30;

    /// <summary>JSON <c>sessionSwitch.remindPercent</c>: Schwelle der Erinnerung an den Bericht, ganze Zahl von
    /// <c>reportPercent</c> bis 95 und unter der ersten Wechselstufe; fehlt der Schlüssel, aus <c>reportPercent</c> abgeleitet (Standard 35).</summary>
    public int SessionSwitchRemindPercent { get; init; } = 35;

    /// <summary>JSON <c>sessionSwitch.switchPercents</c>: Stufen der Bitte um den Wechsel, 1 bis 5 ganze Zahlen von
    /// <c>reportPercent</c> bis 95, streng aufsteigend (Standard 40 und 45). Als <see cref="ValueList{T}"/>, damit Neuladen gleich bleibt.</summary>
    public IReadOnlyList<int> SessionSwitchSwitchPercents { get; init => field = new ValueList<int>(value); } = new ValueList<int>([40, 45]);

    /// <summary>JSON <c>sessionSwitch.openReportDays</c>: so viele Tage zählt ein Bericht als offen, 1–90 (Standard 14).</summary>
    public int SessionSwitchOpenReportDays { get; init; } = 14;

    /// <summary>JSON <c>notifications.sessionSwitch</c>: Toast bei Pause und Fehler des Sitzungswechsels.</summary>
    public bool NotificationsSessionSwitch { get; init; } = true;

    /// <summary>JSON <c>updates.autoCheck</c>: automatisch nach Updates suchen; Standard <c>true</c>.</summary>
    public bool UpdatesAutoCheck { get; init; } = true;

    // ---- Aufgaben für Claude

    /// <summary>JSON <c>tasks.mcp</c>: Aufgaben für Claude freigeben – beim Start einer Sitzung im Cockpit den MCP-Server
    /// <c>cockpit-aufgaben</c> über <c>--mcp-config</c> anhängen (<c>McpAttach</c>); Standard <c>false</c>. Gelesen einmal
    /// beim Start (<c>HookSession.Start</c>, wie <c>usage.statusLine</c>): wirkt im nächsten Cockpit und nach „Fortsetzen“
    /// über die Startseite, nicht bei „Neu starten“. Geht als <c>config.sidebar.tasksMcp</c> an die Seite.</summary>
    public bool TasksMcp { get; init; }


    /// <summary>JSON <c>stats.mcp</c>: Statistik für Claude freigeben – beim Start einer Sitzung im Cockpit den MCP-Server
    /// <c>cockpit-statistik</c> über <c>--mcp-config</c> anhängen (<c>McpAttach.CheckStats</c>); Standard <c>false</c>. Gelesen
    /// einmal beim Start. Geht als <c>config.sidebar.statsMcp</c> an
    /// die Seite; eine alte <c>config.json</c> ohne den Schlüssel gilt als aus.</summary>
    public bool StatsMcp { get; init; }


    /// <summary>JSON <c>guide.enabled</c>: Hinweis-Blasen und Leistenhinweise der Anleitung zeigen; Standard <c>true</c>. Wirkt sofort
    /// (jeder <c>ConfigWatcher</c> meldet die Änderung). Geht als <c>config.guide.enabled</c> an die Seiten; „gesehen“ steht nie
    /// in <c>config.json</c>, sondern in <c>guide.json</c> (<c>GuideStore</c>).</summary>
    public bool GuideEnabled { get; init; } = true;

    // ---- Diktat-Knopf

    /// <summary>Die erlaubten Werte von <c>voice.buttonMode</c> – die eine Liste für <see cref="ConfigStore"/> und die Nachricht
    /// <c>voice-button-mode</c> (Bridge); unveränderlich. Der erste ist der Standard.</summary>
    public static IReadOnlyList<string> VoiceButtonModeValues { get; } = Array.AsReadOnly<string>(["hold", "toggle"]);

    /// <summary>JSON <c>voice.buttonMode</c>: <c>hold</c> (Halten zum Sprechen) oder <c>toggle</c> (Klick an, Klick aus) beim
    /// Knopf „🎤“, der Claudes Diktat bedient; Standard <c>hold</c>. Geht als <c>config.voice.buttonMode</c> an die Seite;
    /// die Wahl dort schickt <c>voice-button-mode</c>.</summary>
    public string VoiceButtonMode { get; init; } = "hold";


    /// <summary>Die erlaubten Werte von <c>central.listMode</c> – die eine Liste für <see cref="ConfigStore"/> und die Seite der
    /// Zentrale; unveränderlich. Der erste ist der Standard: „Nach Projekt“, „Nach Zeit“.</summary>
    public static IReadOnlyList<string> CentralListModeValues { get; } = Array.AsReadOnly<string>(["project", "time"]);

    public string CentralListMode { get; init; } = "project";

    /// <summary>Die erlaubten Werte von <c>central.period</c> in der Reihenfolge der Kopfzeile; unveränderlich. Standard ist <c>30d</c>, nicht der erste.</summary>
    public static IReadOnlyList<string> CentralPeriodValues { get; } = Array.AsReadOnly<string>(["today", "7d", "30d", "all"]);

    /// <summary>JSON <c>central.period</c>: Zeitraum der Zentrale (Liste, Artefakte, Statistik; nicht Aufgaben); Standard
    /// <c>30d</c>.</summary>
    public string CentralPeriod { get; init; } = "30d";

    /// <summary>JSON <c>central.onlyActive</c>: Schalter „Nur aktive“ der Zentrale; Standard
    /// <c>false</c>.</summary>
    public bool CentralOnlyActive { get; init; }

    /// <summary>Die erlaubten Werte von <c>central.artifactsSort</c> – wie
    /// <see cref="ArtifactsProjectSortValues"/>: zuletzt, Name, Erstellt; unveränderlich. Der erste ist der Standard.</summary>
    public static IReadOnlyList<string> CentralArtifactsSortValues { get; } = Array.AsReadOnly<string>(["recent", "name", "created"]);

    public string CentralArtifactsSort { get; init; } = "recent";

    /// <summary>Grenzen von <c>central.agentsPoll</c> in Sekunden; dazu ist <c>0</c> (aus) erlaubt.</summary>
    public const int MinCentralAgentsPoll = 15, MaxCentralAgentsPoll = 3600;

    /// <summary>JSON <c>central.agentsPoll</c>: Takt in Sekunden, in dem die Zentrale höchstens <c>claude agents --json</c>
    /// aufruft, nur bei nicht minimierter Zentrale; <c>0</c> = aus, sonst 15–3600; Standard 60. Ausgewertet erst vom
    /// Leser der Zentrale.</summary>
    public int CentralAgentsPoll { get; init; } = 60;

    /// <summary>Grenzen von <c>central.artifactTabsUnloadMinutes</c> in Minuten; dazu ist <c>0</c> (nie entladen) erlaubt.</summary>
    public const int MinCentralArtifactTabsUnloadMinutes = 1, MaxCentralArtifactTabsUnloadMinutes = 1440;

    /// <summary>JSON <c>central.artifactTabsUnloadMinutes</c>: Minuten, nach denen ein verdeckter Reiter
    /// der Anzeige claude.ai in der Zentrale entladen wird; <c>0</c> = nie, sonst 1–1440; Standard 30. Nur der Host liest den
    /// Wert, die Sicht <see cref="ToCentralView"/> trägt ihn nicht.</summary>
    public int CentralArtifactTabsUnloadMinutes { get; init; } = 30;

    public object ToTerminalView() => new
    {
        fontFamily = FontFamily,
        fontSize = FontSize,
        scrollback = Scrollback,
        renderer = Renderer,
        unicode11 = Unicode11,
        theme = Theme,
        programStatus = TerminalProgramStatus,
        colorScheme = TerminalColorScheme,
        focusView = TerminalFocusView,
        focusViewHint = TerminalFocusViewHint,
        fileAction = LinksFileAction,
    };

    public object ToSidebarView() => new
    {
        autoOpen = SidebarAutoOpen,
        autoCloseSeconds = SidebarAutoCloseSeconds,
        width = SidebarWidth,
        artifactsInApp = ArtifactsInApp,
        tasksMcp = TasksMcp,
        statsMcp = StatsMcp,
        artifactsProjectSort = ArtifactsProjectSort,
        artifactsProjectOpen = ArtifactsProjectOpen,
    };

    /// <summary>Teil <c>guide</c> der Host-Nachricht <c>config</c>: <c>enabled</c>.</summary>
    public object ToGuideView() => new { enabled = GuideEnabled };

    public object ToCentralView() => new
    {
        listMode = CentralListMode,
        period = CentralPeriod,
        onlyActive = CentralOnlyActive,
        agentsPoll = CentralAgentsPoll,
        artifactsSort = CentralArtifactsSort,
    };

    /// <summary>Diktat-Teil für <c>HostMessages.Config(...)</c>: <c>buttonMode</c>.</summary>
    public object ToVoiceView() => new
    {
        buttonMode = VoiceButtonMode,
    };

    /// <summary>Agenten-Teil für <c>HostMessages.Config(...)</c>: <c>collapseDoneSeconds</c>, <c>markdown</c>.</summary>
    public object ToAgentsView() => new
    {
        collapseDoneSeconds = AgentsCollapseDoneSeconds,
        markdown = AgentsMarkdown,
    };

    /// <summary>Agentenfenster-Teil für <c>HostMessages.Config(...)</c>: <c>tileMinWidth</c>, <c>tileMinHeight</c>.</summary>
    public object ToAgentWindowView() => new
    {
        tileMinWidth = AgentWindowTileMinWidth,
        tileMinHeight = AgentWindowTileMinHeight,
    };
}

/// <summary>
/// Unveränderliche Kopie einer Textliste, die nach Inhalt vergleicht (Folge der Texte, ordinal). Der vom Record erzeugte
/// Vergleich ruft für eine Eigenschaft vom Typ <c>IReadOnlyList&lt;string&gt;</c> <c>Equals(object)</c> der Instanz auf;
/// mit einer gewöhnlichen Liste wäre jede geladene Konfiguration ungleich <see cref="CockpitConfig.Default"/>.
/// Gleich ist nur eine andere <see cref="ValueList"/>; dafür speichert
/// <see cref="CockpitConfig"/> jede Liste als <see cref="ValueList"/>.
/// </summary>
internal sealed class ValueList(IEnumerable<string> items) : ReadOnlyCollection<string>(items.ToArray())
{
    public override bool Equals(object? obj) =>
        obj is ValueList other && this.SequenceEqual(other, StringComparer.Ordinal);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var item in this)
            hash.Add(item, StringComparer.Ordinal);
        return hash.ToHashCode();
    }
}

/// <summary>Wie <see cref="ValueList"/> für beliebige Elemente (Vergleich nach Inhalt mit dem Standardvergleich des Typs).</summary>
internal sealed class ValueList<T>(IEnumerable<T> items) : ReadOnlyCollection<T>(items.ToArray())
{
    public override bool Equals(object? obj) => obj is ValueList<T> other && this.SequenceEqual(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var item in this)
            hash.Add(item);
        return hash.ToHashCode();
    }
}
