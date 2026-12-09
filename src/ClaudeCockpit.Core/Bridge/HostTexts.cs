// HostTexts.cs – Texte, die der Host bildet: Fenstertitel, Hinweis
//                (notify), „Datei nicht gefunden“ (open-link auf eine fehlende Datei), Hinweise aus dem AgentTracker
//                (TrackerNotice), Fehlertexte der Cockpit-Hooks und die Protokollzeile je Hook-Ereignis
// Stand: 2026-12-07
using System.Globalization;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Git;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Bridge;

public static class HostTexts
{
    /// <summary>Name des Programms im Fenstertitel.</summary>
    public const string AppTitle = "Claude Cockpit";

    /// <summary>Höchstlänge des Terminaltitels im Fenstertitel (mit „…“).</summary>
    public const int MaxTerminalTitle = 200;

    /// <summary>Höchstlänge eines Hinweises aus <c>notify</c> (mit „…“).</summary>
    public const int MaxNotifyText = 300;

    /// <summary>Höchstlänge des Agentennamens im Hinweis <c>agent-error</c> (mit „…“).</summary>
    public const int MaxNoticeName = 80;

    /// <summary>Höchstlänge eines Grundes (<c>reason</c>) im Hinweis bzw. eines Feldes in der Protokollzeile (mit „…“).</summary>
    public const int MaxNoticeReason = 40;

    /// <summary>Höchstlänge des Artefakt-Titels in der Hinweisleiste „Neues Artefakt“ (mit „…“).</summary>
    public const int MaxArtifactTitle = 120;

    /// <summary>Hinweisleiste zu einem neu angelegten Artefakt: „Neues Artefakt: ‹Titel›“, ohne Titel „Neues
    /// Artefakt“.</summary>
    public static string NewArtifactBanner(string? title)
    => CockpitTexts.Current.NewArtifactBanner(Clean(title, MaxArtifactTitle));

    /// <summary>Hinweisleiste zu einer wiederkehrenden Planung von Claude: „Claude plant
    /// „‹Anfang des Prompts›“ ‹Takt in Worten› (nur in dieser Sitzung)“. <paramref name="promptStart"/> aus
    /// AutoTaskDrafts.PromptStart (höchstens 40 Zeichen, ohne Steuerzeichen), <paramref name="schedule"/> aus
    /// AutoTaskSchedule.Describe. Nur für die Hinweisleiste, nie ins Protokoll.</summary>
    public static string KeepCronBanner(string promptStart, string schedule) =>
        CockpitTexts.Current.KeepCronBanner(promptStart, schedule);

    /// <summary>Beschriftung des Aktionsknopfs zu <see cref="KeepCronBanner"/>.</summary>
    public static string KeepCronAction => CockpitTexts.Current.KeepCronAction;

    /// <summary>Hinweisleiste „info“ nach „claude.ai im Cockpit: abmelden und Daten löschen“, wenn der Datenordner gelöscht
    /// ist.</summary>
    public static string ArtifactViewSignedOut => CockpitTexts.Current.ArtifactViewSignedOut;

    /// <summary>Hinweisleiste „warn“ nach dem Abmelden, wenn sich der Datenordner nicht löschen ließ; die Daten sind dann
    /// schon geleert.</summary>
    public static string ArtifactViewSignedOutFolderInUse => CockpitTexts.Current.ArtifactViewSignedOutFolderInUse;

    /// <summary>Hinweisleiste „error“ nach dem Abmelden, wenn sich der Datenordner weder löschen noch leeren ließ.</summary>
    public static string ArtifactViewSignOutIncomplete => CockpitTexts.Current.ArtifactViewSignOutIncomplete;

    /// <summary>„Die Einstellung „Artefakte im Cockpit anzeigen“ wurde nicht gespeichert (&lt;Grund&gt;).“ – Grund aus
    /// <c>ConfigStore.SaveJsonValues</c>.</summary>
    public static string ArtifactsInAppNotSaved(string reason) => SettingsTexts.Current.ArtifactsInAppNotSaved(reason);

    /// <summary>„Die Einstellung „Aufgaben für Claude freigeben“ wurde nicht gespeichert (&lt;Grund&gt;).“ – Grund aus
    /// <c>ConfigStore.SaveJsonValues</c>.</summary>
    public static string TasksMcpNotSaved(string reason) => SettingsTexts.Current.TasksMcpNotSaved(reason);

    /// <summary>„Die Einstellung „Statistik für Claude freigeben“ wurde nicht gespeichert (&lt;Grund&gt;).“ – Grund aus
    /// <c>ConfigStore.SaveJsonValues</c>.</summary>
    public static string StatsMcpNotSaved(string reason) => SettingsTexts.Current.StatsMcpNotSaved(reason);

    /// <summary>„Die Einstellung „Hinweise zur Anleitung“ wurde nicht gespeichert (&lt;Grund&gt;).“ – Grund aus
    /// <c>ConfigStore.SaveJsonValues</c>.</summary>
    public static string GuideNotSaved(string reason) => SettingsTexts.Current.GuideNotSaved(reason);

    /// <summary>„Der Modus des Diktat-Knopfs ließ sich nicht speichern (&lt;Grund&gt;).“ – Grund aus <c>ConfigStore.SaveJsonValues</c>.</summary>
    public static string VoiceButtonModeNotSaved(string reason) =>
        SettingsTexts.Current.VoiceButtonModeNotSaved(reason);

    /// <summary>„Das Aussehen des Terminals ließ sich nicht speichern (&lt;Grund&gt;).“ – Farben des Terminals, Fokus-Ansicht oder ihr
    /// Hinweis; Grund aus <c>ConfigStore.SaveJsonValues</c>.</summary>
    public static string TerminalLookNotSaved(string reason) => SettingsTexts.Current.TerminalLookNotSaved(reason);

    /// <summary>„Die Einstellung „Artefakte: Ganzes Projekt“ wurde nicht gespeichert (&lt;Grund&gt;).“ – Sortierung oder
    /// Auf-/Zugeklappt der Gruppe; Grund aus <c>ConfigStore.SaveJsonValues</c>.</summary>
    public static string ArtifactsProjectNotSaved(string reason) =>
        SettingsTexts.Current.ArtifactsProjectNotSaved(reason);

    /// <summary>„Die Ansicht der Zentrale wurde nicht gespeichert (&lt;Grund&gt;).“ – Ordnung der Liste, Zeitraum oder „Nur
    /// aktive“ (central.listMode, central.period, central.onlyActive); Grund aus <c>ConfigStore.SaveJsonValues</c>.</summary>
    public static string CentralPrefsNotSaved(string reason) =>
        CentralTexts.Current.CentralPrefsNotSaved(reason);

    /// <summary>„<Titel> – Claude Cockpit“; ohne Titel nur „Claude Cockpit“.</summary>
    public static string WindowTitle(string? terminalTitle) => WindowTitle(terminalTitle, 0);

    /// <summary>
    /// Wie <see cref="WindowTitle(string?)"/>, bei offenen Freigaben oder Fragen davor der Zähler „◆ 1 wartet · …“ bzw.
    /// „◆ n warten · …“ (Mehrzahl wie die Überschrift „Frühere Sitzung“ der Seitenleiste); <paramref name="waiting"/> ≤ 0 ohne Zähler.
    /// </summary>
    public static string WindowTitle(string? terminalTitle, int waiting) => WindowTitle(terminalTitle, waiting, false);

    /// <summary>Zeichen „Hauptsitzung arbeitet“ vor dem Fenstertitel.</summary>
    public const string WorkingMark = "✻";

    /// <summary>
    /// Wie <see cref="WindowTitle(string?, int)"/>; arbeitet die Hauptsitzung (<paramref name="working"/>) und wartet
    /// niemand, steht davor „✻ “ – der Zähler der Wartenden geht vor, dann ohne Zeichen. Der Host
    /// übergibt <c>working</c> nur, wenn er den Zustand aus Claudes Meldungen nach OSC 7501 kennt (dann fehlt Claudes eigenes
    /// Zeichen im Terminaltitel).
    /// </summary>
    public static string WindowTitle(string? terminalTitle, int waiting, bool working) =>
        WindowTitle(terminalTitle, waiting, working, null);

    /// <summary>
    /// Wie <see cref="WindowTitle(string?, int, bool)"/>, mit dem Projektnamen vorn:
    /// „‹Ordner› – ‹Titel› – Claude Cockpit“, davor wie bisher „◆ n wartet · “ bzw. „✻ “. So bleibt der Name auch dann
    /// sichtbar, wenn Taskleiste oder Alt+Tab den Titel kürzen. <paramref name="folder"/> ist der Ordnername
    /// (<see cref="FolderName"/>), gesäubert und auf <see cref="MaxFolderName"/> gekürzt; leer oder <c>null</c> wie ohne
    /// Ordner. Gleicht der Terminaltitel dem Ordnernamen (ohne Groß- und
    /// Kleinschreibung), steht der Name nur einmal.
    /// </summary>
    public static string WindowTitle(string? terminalTitle, int waiting, bool working, string? folder)
    {
        var title = Clean(terminalTitle, MaxTerminalTitle);
        var name = Clean(folder, MaxFolderName);
        if (name.Length > 0 && string.Equals(title, name, StringComparison.OrdinalIgnoreCase))
            title = string.Empty;
        var head = name.Length == 0 ? title : title.Length == 0 ? name : $"{name} – {title}";
        var window = head.Length == 0 ? AppTitle : $"{head} – {AppTitle}";
        if (waiting <= 0) return working ? $"{WorkingMark} {window}" : window;
        return $"◆ {WindowTexts.Current.WaitingCount(waiting)} · {window}";
    }

    /// <summary>Höchstlänge des Ordnernamens in den Fenstertiteln (mit „…“).</summary>
    public const int MaxFolderName = 120;

    /// <summary>Titel eines Nebenfensters: „‹Art› – ‹Ordner› – Claude Cockpit“, ohne Ordnernamen (leer, <c>null</c>, nur
    /// Steuerzeichen) „‹Art› – Claude Cockpit“. Der Ordnername wird gesäubert und auf <see cref="MaxFolderName"/>
    /// gekürzt.</summary>
    private static string SideWindowTitle(string kind, string? folder)
    {
        var name = Clean(folder, MaxFolderName);
        return name.Length == 0 ? $"{kind} – {AppTitle}" : $"{kind} – {name} – {AppTitle}";
    }

    /// <summary>Titel des Agentenfensters: „Agenten – &lt;Ordnername&gt; – Claude Cockpit“. Ordnername
    /// = letzter Teil des Arbeitsordners <paramref name="cwd"/>, gesäubert und auf
    /// <see cref="MaxFolderName"/> Zeichen gekürzt; ohne Namen (kein Ordner, Laufwerkswurzel, nur Steuerzeichen) „Agenten –
    /// Claude Cockpit“. Seit 2026-11-14 nach derselben Regel wie die übrigen Nebenfenster.</summary>
    public static string AgentWindowTitle(string? cwd) => SideWindowTitle(WindowTexts.Current.Agents, FolderName(cwd));

    /// <summary>Titel eines Vorschaufensters: „‹Name› – Vorschau – Claude Cockpit“. Name = letzter Teil
    /// des Dateipfads <paramref name="path"/> (<see cref="FolderName"/>: Trenner am Ende zählen nicht, gesäubert, auf
    /// <see cref="MaxFolderName"/> gekürzt); ohne Namen „Vorschau – Claude Cockpit“.</summary>
    public static string PreviewWindowTitle(string? path) => PreviewWindowTitle(path, null);

    /// <summary>Wie <see cref="PreviewWindowTitle(string?)"/>, mit dem Ordnernamen des Cockpits (2026-11-14): „‹Name› –
    /// Vorschau – ‹Ordner› – Claude Cockpit“.</summary>
    public static string PreviewWindowTitle(string? path, string? folder)
    {
        var n = FolderName(path);
        return SideWindowTitle(n.Length == 0 ? WindowTexts.Current.Preview : $"{n} – {WindowTexts.Current.Preview}", folder);
    }

    public static string PreviewDockUnavailable => CockpitTexts.Current.PreviewDockUnavailable;

    /// <summary>Titel des Nutzungsfensters: „Nutzung –
    /// ‹Ordner› – Claude Cockpit“ (Ordnername seit 2026-11-14).</summary>
    public static string UsageWindowTitle(string? folder) => SideWindowTitle(WindowTexts.Current.Usage, folder);

    /// <summary>Titel des Fensters der abgedockten Anzeige claude.ai: „claude.ai –
    /// ‹Ordner› – Claude Cockpit“, ohne den Titel des Artefakts (Daten von Claude); ohne Ordner gleich dem Rückfall
    /// &lt;title&gt; von artifact-window.html. Der Ordnername ist der des Cockpits (seit 2026-11-14), nicht von claude.ai.</summary>
    public static string ArtifactWindowTitle(string? folder) => SideWindowTitle("claude.ai", folder);

    /// <summary>Ersatztitel eines Reiters der Anzeige claude.ai ohne Titel: „Artefakt ‹id›“.</summary>
    public static string ArtifactTabFallbackTitle(string shortId) => WindowTexts.Current.ArtifactTab(shortId);

    /// <summary>„Titel: Text“, „Titel“ oder „Text“; <c>null</c>, wenn beides leer ist.</summary>
    public static string? NotifyBanner(string? title, string? body)
    {
        var t = Clean(title, int.MaxValue);
        var b = Clean(body, int.MaxValue);
        var text = (t.Length, b.Length) switch
        {
            (0, 0) => null,
            (0, _) => b,
            (_, 0) => t,
            _ => $"{t}: {b}",
        };
        return text is null ? null : TextUtil.Clip(text, MaxNotifyText);
    }

    /// <summary>Hinweis, wenn ein <c>file:</c>-Link auf eine Datei zeigt, die es nicht gibt.</summary>
    public static string FileNotFound(string path) => FileTexts.Current.FileNotFound(path);

    /// <summary>Hinweis, wenn die Verarbeitung einer einzelnen Nachricht der Oberfläche eine Ausnahme warf (die Sitzung läuft weiter).</summary>
    public static string RouterError => CockpitTexts.Current.RouterError;

    // ------------------------------------------------------------------ Editor

    /// <summary>Hinweis, wenn ein Pfad die Pfadregel nicht besteht (UNC, Gerätepfad, relativ, Datenstrom; 4.5 Schritt 1).</summary>
    public static string PathDenied => FileTexts.Current.PathDenied;

    /// <summary>Das Programm (<c>editor.path</c>, ein erkannter Editor, die Wahl aus „Anderes Programm …“) besteht die
    /// Pfadregel nicht; <see cref="PathDenied"/> bleibt für die Datei.</summary>
    public static string EditorPathDenied => FileTexts.Current.EditorPathDenied;

    /// <summary><c>.cmd</c>/<c>.bat</c> als Editor ohne <c>editor.allowScriptLauncher</c>.</summary>
    public static string EditorScriptRefused => FileTexts.Current.EditorScriptRefused;

    /// <summary><c>.ps1</c> als Editor, auch mit Erlaubnis.</summary>
    public static string EditorPs1Refused => FileTexts.Current.EditorPs1Refused;

    /// <summary>Skript-Starter erlaubt, aber der Dateiname enthält ein Zeichen, das <c>cmd.exe</c> auswertet (4.5 Schritt 4).</summary>
    public static string EditorBatchChars => FileTexts.Current.EditorBatchChars;

    /// <summary>Programm ohne Endung <c>.exe</c> (und kein erlaubter Skript-Starter).</summary>
    public static string EditorNotExe => FileTexts.Current.EditorNotExe;

    /// <summary><c>editor.preset</c> <c>custom</c> ohne <c>editor.path</c>.</summary>
    public static string EditorCustomWithoutPath => FileTexts.Current.EditorCustomWithoutPath;

    /// <summary><c>editor.preset</c> <c>custom</c> mit einer eigenen <c>editor.args</c> ohne <c>{file}</c>.</summary>
    public static string EditorArgsWithoutFile => FileTexts.Current.EditorArgsWithoutFile;

    /// <summary>Die Datei aus <c>editor.path</c> fehlt; das Cockpit sucht selbst (einmal je Sitzung).</summary>
    public static string EditorPathMissing => FileTexts.Current.EditorPathMissing;

    /// <summary>Der Start des Editors scheiterte (Typ und Code nur im Protokoll).</summary>
    public static string EditorStartFailed => FileTexts.Current.EditorStartFailed;

    /// <summary>„Die Wahl des Editors wurde nicht gespeichert (&lt;Grund&gt;).“ – Grund aus <c>ConfigStore.SaveValues</c>.</summary>
    public static string EditorChoiceNotSaved(string reason) => SettingsTexts.Current.EditorChoiceNotSaved(reason);

    /// <summary>„Das Farbschema wurde nicht gespeichert (&lt;Grund&gt;).“ – Grund aus <c>ConfigStore.SaveValues</c>.</summary>
    public static string ThemeNotSaved(string reason) => SettingsTexts.Current.ThemeNotSaved(reason);

    /// <summary>„Die Einstellungsdatei wurde nicht angelegt (&lt;Grund&gt;).“ – Grund aus <c>ConfigStore.EnsureFile</c>;
    /// <c>open-config</c> öffnet dann nichts.</summary>
    public static string ConfigNotCreated(string reason) => SettingsTexts.Current.ConfigNotCreated(reason);

    // ------------------------------------------------------------------ git

    /// <summary>Zustand <c>no-git</c>: weder <c>git.path</c> noch ein <c>git.exe</c> im <c>PATH</c> taugt.</summary>
    public static string GitNotFound => FileTexts.Current.GitNotFound;


    /// <summary>Zustand <c>too-old</c>: <c>git --version</c> unter <see cref="GitStatusReader.MinVersion"/>.</summary>
    public static string GitTooOld => FileTexts.Current.GitTooOld;

    /// <summary>Zustand <c>error</c>: <c>git status</c> endete mit einem Exit-Code ≠ 0 bzw. (null) nach dem Zeitlimit
    /// <see cref="GitStatusReader.RunTimeout"/> („Zeitlimit 10 s“; Prozessbaum beendet).</summary>
    public static string GitFailed(int? exitCode) => FileTexts.Current.GitFailed(exitCode);

    /// <summary>Zustand <c>error</c>: <c>git status</c> schrieb mehr als <see cref="GitStatusReader.MaxOutputBytes"/>
    /// („32 MiB“) auf stdout.</summary>
    public static string GitFailedTooLarge => FileTexts.Current.GitFailedTooLarge;

    /// <summary>Antwort <c>git-diff</c> ohne Zeilen: Der Diff gegen HEAD ließ sich nicht bilden.</summary>
    public static string GitDiffFailed => FileTexts.Current.GitDiffFailed;

    // ------------------------------------------------------------------ Vorschau und Ordnersuche

    // „außerhalb des Arbeitsordners“ und „Pfad gesperrt“ stehen als SessionPaths.OutsideRoot und SessionPaths.Blocked.

    /// <summary>Grund (<c>reason</c>) einer Vorschau mit Zustand <c>error</c>: Die Datei ist von einem anderen Programm
    /// gesperrt. Die Hinweise zu config.json
    /// (ConfigStore.ReadErrorReason) nutzen nur die Regel, die Texte sind dort eigene deutsche Konstanten.</summary>
    public static string PreviewLocked => FileTexts.Current.PreviewLocked;

    /// <summary>Grund einer Vorschau mit Zustand <c>denied</c>: kein Lesezugriff auf die Datei; die Hinweise zu config.json
    /// (ConfigStore.ReadErrorReason) haben dafür eigene deutsche Konstanten.</summary>
    public static string PreviewNoAccess => FileTexts.Current.PreviewNoAccess;

    /// <summary>Grund einer Vorschau mit Zustand <c>denied</c>: Der Pfad ist ein Ordner.</summary>
    public static string PreviewFolder => FileTexts.Current.PreviewFolder;

    /// <summary>Grund einer Vorschau mit Zustand <c>error</c> bei jedem anderen Lesefehler.</summary>
    public static string PreviewUnreadable => FileTexts.Current.PreviewUnreadable;

    /// <summary>Fehler der Ordnersuche, wenn der Arbeitsordner die Pfadregel nicht besteht.</summary>
    public static string SearchRootDenied => FileTexts.Current.SearchRootDenied;

    /// <summary>Fehler der Ordnersuche, wenn sich der Arbeitsordner nicht auflisten lässt.</summary>
    public static string SearchRootUnreadable => FileTexts.Current.SearchRootUnreadable;

    /// <summary>Fehler der Ordnersuche nach einer unerwarteten Ausnahme im Durchlauf.</summary>
    public static string SearchFailed => FileTexts.Current.SearchFailed;

    // ------------------------------------------------------------------ Hinweise und Cockpit-Hooks

    /// <summary>Hinweis beim <c>Stop</c> der Hauptsitzung.</summary>
    public static string DoneText => CockpitTexts.Current.DoneText;

    /// <summary>Hinweis beim <c>Stop</c> der Hauptsitzung, während Agenten der Hauptsitzung laufen: „Claude wartet auf
    /// ‹n› Agenten“, auch bei einem („… auf 1 Agenten“); kleinere Zahlen als 1 gelten als 1.</summary>
    public static string WaitingForAgents(int count) => CockpitTexts.Current.WaitingForAgents(count);

    /// <summary>Warnung, wenn der HookServer nicht startet.</summary>
    public static string HookServerFailed => CockpitTexts.Current.HookServerFailed;

    /// <summary>Warnung, wenn die Sitzungsdatei nicht geschrieben werden kann.</summary>
    public static string SessionFileFailed => CockpitTexts.Current.SessionFileFailed;

    /// <summary>„Agent „<Name>“ mit Fehler beendet“; ohne Namen „Ein Agent ist mit Fehler beendet“.</summary>
    public static string AgentError(string? name)
    => CockpitTexts.Current.AgentError(Clean(name, MaxNoticeName));

    /// <summary>„Sitzung beendet (<Grund>)“; ohne Grund „Sitzung beendet“.</summary>
    public static string SessionEnded(string? reason)
    => CockpitTexts.Current.SessionEnded(Clean(reason, MaxNoticeReason));

    public static (string Level, string Text)? NoticeBanner(TrackerNotice notice, bool windowActive, bool notifyDone)
    {
        ArgumentNullException.ThrowIfNull(notice);
        switch (notice.Kind)
        {
            case "done":
                if (windowActive && notifyDone) return ("info", DoneText);
                return null;
            case "agents-running":
                if (windowActive && notifyDone) return ("info", WaitingForAgents(notice.Count));
                return null;
            case "agent-error":
                return ("error", AgentError(notice.Name));
            case "session-end":
                if (notice.Reason is "clear" or "resume") return null;
                return ("info", SessionEnded(notice.Reason));
            default:
                return null;
        }
    }

    /// <summary>
    /// Protokollzeile je Hook-Ereignis, nur für wenige Ereignisse: <c>SessionStart</c> mit <c>source</c>,
    /// <c>SessionEnd</c> mit <c>reason</c>, <c>Notification</c> mit <c>notification_type</c> – „Hook SessionStart
    /// angekommen (startup).“, ohne Feld „Hook SessionStart angekommen.“; sonst null (nie Inhalte ins Protokoll).
    /// Ein Ereignis einer Hintergrund-Sitzung (<see cref="HookEvent.Origin"/> fremd) nennt sie dahinter: „Hook
    /// SessionStart angekommen (fork; Hintergrund e111df78).“, ohne Feld „(Hintergrund e111df78)“, ohne gültige
    /// Kurzkennung „Hintergrund ohne Kurzkennung“.
    /// </summary>
    public static string? HookLogLine(HookEvent e)
    {
        ArgumentNullException.ThrowIfNull(e);
        string? value;
        switch (e.EventName)   // nur diese drei Namen kommen in die Zeile
        {
            case "SessionStart": value = e.Source; break;
            case "SessionEnd": value = e.Reason; break;
            case "Notification": value = e.NotificationType; break;
            default: return null;
        }
        var v = Clean(value, MaxNoticeReason);
        if (e.Origin.IsForeign)
        {
            var job = HookOrigin.IsValidJobId(e.Origin.JobId) ? $"Hintergrund {e.Origin.JobId}" : "Hintergrund ohne Kurzkennung";
            v = v.Length == 0 ? job : $"{v}; {job}";
        }
        return v.Length == 0 ? $"Hook {e.EventName} angekommen." : $"Hook {e.EventName} angekommen ({v}).";
    }

    // ------------------------------------------------------------------ Windows-Benachrichtigungen

    /// <summary>Höchstlänge des Titels eines Toasts.</summary>
    public const int MaxToastTitle = 100;

    /// <summary>Höchstlänge des Textes eines Toasts.</summary>
    public const int MaxToastBody = 200;

    /// <summary>Höchstlänge des Ordnernamens im Titel eines Toasts (mit „…“), damit der Rest lesbar bleibt.</summary>
    public const int MaxToastFolder = 30;

    /// <summary>Höchstlänge eines Namens (Agent, Workflow, Gate) in einem Toast (mit „…“).</summary>
    public const int MaxToastName = 30;

    /// <summary>Hinweis, wenn Windows-Benachrichtigungen ausgeschaltet sind.</summary>
    public static string NotificationsOffBanner => CockpitTexts.Current.NotificationsOffBanner;

    // ------------------------------------------------------------------ Absturz des Browserprozesses

    /// <summary>Hinweis (banner „info“) im ersten Handschlag der Hauptseite nach dem Neuaufbau.</summary>
    public static string RebuiltBanner => CockpitTexts.Current.RebuiltBanner;

    /// <summary>Text der Ersatzanzeige (WPF), wenn kein Neuaufbau mehr erlaubt ist (<see cref="BrowserRecovery"/>) oder er
    /// scheitert.</summary>
    public static string RecoveryFailedText => CockpitTexts.Current.RecoveryFailedText;

    /// <summary>Knopf der Ersatzanzeige: Neuaufbau ohne die Zählung von <see cref="BrowserRecovery"/>.</summary>
    public static string RecoveryRetryButton => CockpitTexts.Current.RecoveryRetryButton;

    /// <summary>Ordnername des Arbeitsordners <paramref name="cwd"/> wie im Titel des Agentenfensters: letzter Teil (Trenner
    /// am Ende zählen nicht), gesäubert, auf <see cref="MaxFolderName"/> gekürzt; ohne Namen leer.
    /// Die Texte der Toasts erwarten ihn als <c>folder</c>.</summary>
    public static string FolderName(string? cwd) =>
        string.IsNullOrEmpty(cwd) ? string.Empty : Clean(Path.GetFileName(cwd.TrimEnd('\\', '/')), MaxFolderName);


    /// <summary>Hinweis, wenn Claude Code fehlt.</summary>
    public static string PrereqClaudeMissing => CentralTexts.Current.PrereqClaudeMissing;

    /// <summary>Anleitung zur Installation von Claude Code.</summary>
    public const string PrereqClaudeLink = "https://code.claude.com/docs/en/setup";

    /// <summary>Hinweis, wenn git fehlt.</summary>
    public static string PrereqGitMissing => CentralTexts.Current.PrereqGitMissing;

    /// <summary>Hinweis zu einem git unter <see cref="GitStatusReader.MinVersion"/> („git 2.44.0 ist zu alt (ab 2.45).“).</summary>
    public static string PrereqGitTooOld(Version found) => CentralTexts.Current.PrereqGitTooOld(found);

    /// <summary>Download von git für Windows.</summary>
    public const string PrereqGitLink = "https://git-scm.com/downloads/win";

    /// <summary>Hinweis, wenn weder ein Editor gefunden noch einer eingestellt ist.</summary>
    public static string PrereqEditorMissing => CentralTexts.Current.PrereqEditorMissing;

    /// <summary>Hinweis, wenn die WebView2-Laufzeit fehlt (Annahme des Entwurfs: das Cockpit läuft ohne sie nicht an).</summary>
    public static string PrereqWebView2Missing => CentralTexts.Current.PrereqWebView2Missing;

    /// <summary>Anleitung zur WebView2-Laufzeit.</summary>
    public const string PrereqWebView2Link = "https://developer.microsoft.com/microsoft-edge/webview2/";

    /// <summary>Kurztext der Zeile, wenn nichts gefunden wurde.</summary>
    public static string PrereqNotFound => CentralTexts.Current.PrereqNotFound;

    /// <summary>Kurztext der Zeile, wenn der Editor eingestellt, aber nicht erkannt ist.</summary>
    public static string PrereqEditorConfigured => CentralTexts.Current.PrereqEditorConfigured;

    // ------------------------------------------------------------------ Übergabe an ein neues Cockpit

    /// <summary>Hinweis, wenn der Ordner aus <c>start-open</c> fehlt (oder kein vollständiger Pfad ist); der Pfad steht nur
    /// im Hinweis, nie im Protokoll.</summary>
    public static string StartFolderNotFound(string path) => CentralTexts.Current.StartFolderNotFound(path);

    /// <summary>Hinweis, wenn unter den gezogenen Dateien kein Ordner war (<c>start-drop</c>).</summary>
    public static string StartDropNoFolder => CentralTexts.Current.StartDropNoFolder;

    /// <summary>Titel des Ordnerdialogs von „Ordner öffnen …“ (<c>start-pick</c>; Satz aus dem Kopf der Startseite).</summary>
    public static string StartPickTitle => CentralTexts.Current.StartPickTitle;

    /// <summary>Hinweis, wenn das neue Cockpit nicht startet bzw. vor seinem Fenster endet; das Fenster bleibt offen.</summary>
    public static string HandoffFailed => CentralTexts.Current.HandoffFailed;

    /// <summary>
    /// Titel des Toasts zu einem Ereignis: „‹Ordner› · …“ mit <paramref name="folder"/> aus
    /// <see cref="FolderName"/> (leer: ohne „‹Ordner› · “). <c>WaitStarted</c> wie <see cref="WaitToast"/>,
    /// <c>MainDone</c> „Claude ist fertig“, <c>MainFailed</c> „Claude: Fehler“, <c>AgentEnded</c> „Agent „‹Name›“ mit Fehler
    /// beendet“ (andere Endzustände „fertig“, „gestoppt“, „beendet“), <c>GateDone</c> „Workflow ‹Name› · Gate „‹Gate›“
    /// abgeschlossen“, <c>RunEnded</c> „Workflow ‹Name› fertig“ bzw. „mit Fehler beendet“, „gestoppt“. Höchstens
    /// <see cref="MaxToastTitle"/> Zeichen; <c>RunStarted</c> und <c>WaitEnded</c> haben keinen Toast →
    /// <see cref="ArgumentException"/>.
    /// </summary>
    public static string ToastTitle(SessionEvent e, string folder)
    {
        ArgumentNullException.ThrowIfNull(e);
        var subject = e.Kind switch
        {
            SessionEventKind.WaitStarted => WaitSubject(e.AgentId, e.Name, e.WaitKind),
            SessionEventKind.MainDone => DoneText,
            SessionEventKind.MainFailed => "Claude: Fehler",
            SessionEventKind.AgentEnded => AgentEndedSubject(e.Name, e.State),
            SessionEventKind.GateDone => GateSubject(e.RunName, e.GateTitle),
            SessionEventKind.RunEnded => $"{Workflow(e.RunName)} {EndVerb(e.State)}",
            _ => throw NoToast(e.Kind),
        };
        return ToastTitleText(folder, subject);
    }

    /// <summary>
    /// Text des Toasts zu einem Ereignis oder null: <c>WaitStarted</c> „‹Werkzeug› ‹Kurzform der
    /// Eingabe›“ bzw. bei einer Frage die Frage; <c>MainDone</c> null; <c>MainFailed</c> und <c>AgentEnded</c> der Grund,
    /// falls bekannt; <c>GateDone</c> „‹fertig›/‹gesamt› Agenten · weiter mit „‹nächstes Gate›““; <c>RunEnded</c> „‹n›
    /// Agenten · ‹Dauer›“ (<see cref="ToastDuration"/>). Höchstens <see cref="MaxToastBody"/> Zeichen; <c>RunStarted</c> und
    /// <c>WaitEnded</c> → <see cref="ArgumentException"/>.
    /// </summary>
    public static string? ToastBody(SessionEvent e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return e.Kind switch
        {
            SessionEventKind.WaitStarted => WaitBody(e.WaitKind, e.Tool, e.Summary, 0),
            SessionEventKind.MainDone => null,
            SessionEventKind.MainFailed or SessionEventKind.AgentEnded => NullIfEmpty(Clean(e.Reason, MaxToastBody)),
            SessionEventKind.GateDone => GateBody(e.Done, e.Total, e.NextGate),
            SessionEventKind.RunEnded => RunEndedBody(e.Total, e.DurationMs),
            _ => throw NoToast(e.Kind),
        };
    }

    /// <summary>
    /// Der eine Toast <c>wait</c> für alle Wartenden: Titel nach dem jüngsten Wartenden
    /// <paramref name="newest"/> – Hauptsitzung (<c>AgentId</c> null) „Claude wartet auf deine Freigabe“ bzw. „Claude hat
    /// eine Frage“, ein Agent „Agent „‹Name›“ wartet auf deine Freigabe“ bzw. „… hat eine Frage“, eine Hintergrund-Sitzung
    /// „‹Name› wartet auf deine Freigabe“ bzw. „‹Name› hat eine Frage“; Text „‹Werkzeug›
    /// ‹Kurzform›“ bzw. die Frage, mit <paramref name="others"/> &gt; 0 dazu „ · + ‹n› weitere“. Ohne Werkzeug und
    /// Kurzform (Rückfall aus <c>Notification</c>) nur „+ ‹n› weitere“ oder null.
    /// </summary>
    public static (string Title, string? Body) WaitToast(AttentionItem newest, int others, string folder)
    {
        ArgumentNullException.ThrowIfNull(newest);
        return (ToastTitleText(folder, WaitSubject(newest.AgentId, newest.Name, newest.Kind)),
                WaitBody(newest.Kind, newest.Tool, newest.Summary, others));
    }

    /// <summary>Toast „Agentenfenster bereit“: „‹Ordner› · Agentenfenster bereit“, Text „‹n›
    /// Agenten laufen“ (1: „1 Agent läuft“; negativ wie 0).</summary>
    public static (string Title, string Body) AgentWindowReadyToast(int active, string folder) =>
        (ToastTitleText(folder, "Agentenfenster bereit"), AgentsRunning(active));

    /// <summary>Hinweis im Cockpit statt des Toasts „Agentenfenster bereit“, wenn ein Fenster des Cockpits im Vordergrund
    /// ist: „Agentenfenster bereit – ‹n› Agenten laufen.“ (1: „1 Agent läuft.“; negativ
    /// wie 0).</summary>
    public static string AgentWindowReadyBanner(int active) => CockpitTexts.Current.AgentWindowReadyBanner(active);

    // ---- Archivfenster

    /// <summary>Titel des Archivfensters (Entwurf Agenten-Archiv, 5.1): „Archiv – ‹Ordner› – Claude Cockpit“ (Ordnername
    /// des Cockpits, dem das Fenster gehört, seit 2026-11-14; der Inhalt bleibt das ganze Archiv).</summary>
    public static string ArchiveWindowTitle(string? folder) => SideWindowTitle(WindowTexts.Current.Archive, folder);

    /// <summary>Titel des Fensters „Aufgaben“: „Aufgaben – ‹Ordner› – Claude Cockpit“
    /// (Ordnername des Cockpits, dem das Fenster gehört, wie beim Archiv; der Inhalt sind alle Aufgaben).</summary>
    public static string TasksWindowTitle(string? folder) => SideWindowTitle(WindowTexts.Current.Tasks, folder);

    // ---- Zentrale

    /// <summary>Titel des Fensters der Zentrale: fest, ohne Ordner (sie gehört keinem Arbeitsordner).</summary>
    public static string CentralWindowTitle => $"{WindowTexts.Current.Hub} – {AppTitle}";

    /// <summary>Hinweis (<c>banner</c> an die Zentrale), wenn „Fortsetzen“ eine Sitzung trifft, die außerhalb des Cockpits
    /// offen ist: Die Zentrale startet nichts.</summary>
    public static string CentralSessionElsewhere => CentralTexts.Current.CentralSessionElsewhere;

    /// <summary>Hinweis, wenn „Fortsetzen“ eine laufende Hintergrund-Sitzung trifft: Die Zentrale startet nichts.</summary>
    public static string CentralSessionInBackground => CentralTexts.Current.CentralSessionInBackground;

    /// <summary>Hinweis, wenn „Fortsetzen“ oder „Nebeneinander“ eine verwaiste Hintergrund-Sitzung trifft
    /// (<c>OpenKind.Gone</c>, CentralGoneSessions): Die Zentrale startet nichts. Der Kasten der Seite
    /// (wwwroot/js/central-detail-view.js) nennt dazu die Kennung.</summary>
    public static string CentralSessionGone => CentralTexts.Current.CentralSessionGone;

    /// <summary>Hinweis, wenn „Fortsetzen“ eine Sitzung trifft, deren Ordner die Zentrale nicht kennt: Die Zentrale startet nichts. Wortlaut wie der Kasten „Ordner
    /// unbekannt“ der Seite.</summary>
    public static string CentralSessionNoFolder => CentralTexts.Current.CentralSessionNoFolder;

    /// <summary>Ersatzanzeige (WPF) der Zentrale, wenn nach einem Absturz des Browserprozesses kein Neuaufbau mehr erlaubt ist. Anders als <see cref="RecoveryFailedText"/> ohne „Claude läuft
    /// weiter“: Die Zentrale hat kein Claude; die Cockpits laufen in eigenen Prozessen weiter. Knopf:
    /// <see cref="RecoveryRetryButton"/>.</summary>
    public static string CentralRecoveryFailedText => CentralTexts.Current.CentralRecoveryFailedText;

    /// <summary>Ersatzanzeige (WPF) der Zentrale, wenn die WebView2-Runtime fehlt:
    /// Satz wie im Hauptfenster (MainWindow.xaml, RuntimeMissingPanel), Knopf <see cref="WebView2DownloadButton"/> öffnet
    /// <see cref="WebView2DownloadUrl"/> im Browser (UrlPolicy).</summary>
    public static string WebView2MissingText => CockpitTexts.Current.WebView2MissingText;

    /// <summary>Knopf der Ersatzanzeige ohne WebView2-Runtime (wie im Hauptfenster).</summary>
    public static string WebView2DownloadButton => CockpitTexts.Current.WebView2DownloadButton;

    /// <summary>Seite zum Herunterladen der WebView2-Runtime (Hauptfenster und Zentrale; geöffnet nur über UrlPolicy).</summary>
    public const string WebView2DownloadUrl = "https://developer.microsoft.com/microsoft-edge/webview2/";

    /// <summary>Hinweisleiste (<c>banner</c> „info“) der Zentrale, wenn sie einen Start verwirft, weil ein anderer noch läuft.</summary>
    public static string CentralStartBusy => CentralTexts.Current.CentralStartBusy;

    public static string CentralArtifactUnknown => CentralTexts.Current.CentralArtifactUnknown;

    /// <summary>Hinweis der Zentrale, wenn sich beim Öffnen des Archivfensters kein Ablageort lesen lässt.</summary>
    public static string CentralArchiveUnreadable => CentralTexts.Current.CentralArchiveUnreadable;

    /// <summary>Hinweisleiste (<c>banner</c> „error“) der Hauptseite, wenn „◈ Zentrale“ (<c>central-open</c>) keine Zentrale
    /// starten konnte oder der neue Prozess ohne Fenster mit einem Fehler endete.</summary>
    public static string CentralOpenFailed => CockpitTexts.Current.CentralOpenFailed;

    /// <summary>Hinweisleiste im Cockpit, wenn „Als Reiter in der Zentrale öffnen“ endgültig scheitert.</summary>
    public static string ArtifactTabToCentralFailed => CockpitTexts.Current.ArtifactTabToCentralFailed;

    /// <summary>Hinweisleiste (<c>banner</c> „info“) der Hauptseite: ein weiterer Klick auf ein Artefakt, dessen Sprung in die Zentrale
    /// auf das Loslassen von Strg wartet (Mehrfachklick, 2026-12-01; CentralArtifactFlights, einmal je Sprung,
    /// <see cref="HostMessages.ArtifactCentralWaitScope"/>). Ohne Titel und Link.</summary>
    public static string ArtifactCentralWait => CockpitTexts.Current.ArtifactCentralWait;

    public static string CentralOpenInvalidOptions => CockpitTexts.Current.CentralOpenInvalidOptions;

    /// <summary>Ersatzanzeige (WPF) der Zentrale nach einem anderen Fehler, nach dem der Rahmen das Fenster sonst schlösse. Knopf: <see cref="RecoveryRetryButton"/>.</summary>
    public static string CentralDisplayFailedText => CentralTexts.Current.CentralDisplayFailedText;

    // ---- Rahmen der Zentrale: banner an die Zentrale

    /// <summary>„info“: Strg+Klick über die Grenze des Nebeneinanders (<paramref name="columns"/> = höchstens so viele Spalten
    /// passen in den Rahmen).</summary>
    public static string CentralSideFull(int columns) => CentralTexts.Current.CentralSideFull(columns);

    /// <summary>„info“: Strg+Klick auf eine Sitzung, die außerhalb des Cockpits läuft (Quelle „Terminal“).</summary>
    public static string CentralSideTerminal => CentralTexts.Current.CentralSideTerminal;

    /// <summary>„info“: Strg+Klick auf eine laufende Hintergrund-Sitzung.</summary>
    public static string CentralSideBackground => CentralTexts.Current.CentralSideBackground;

    /// <summary>„info“: Strg+Klick auf eine Sitzung ohne bekannten Ordner.</summary>
    public static string CentralSideNoFolder => CentralTexts.Current.CentralSideNoFolder;

    /// <summary>„info“: Der Rahmen wurde schmaler, die Spalte <paramref name="column"/> liegt jetzt dahinter im Rahmen
    /// (FramePlan.Shrink; eine Spalte).</summary>
    public static string CentralFrameShrunk(int column) => CentralTexts.Current.CentralFrameShrunk(column);

    public static string CentralFrameShrunk(int first, int last) => CentralTexts.Current.CentralFrameShrunk(first, last);

    /// <summary>„warn“: Ein Befehl „lösen“ bzw. „in den Rahmen“ erreichte das Cockpit nicht.</summary>
    public static string CentralFrameNoAnswer => CentralTexts.Current.CentralFrameNoAnswer;

    /// <summary>„warn“: Das Rechteck des Rahmens liegt auf keinem Bildschirm oder ist kleiner als 600 × 400 DIP. Nichts bewegt sich, nichts kommt nach vorn.</summary>
    public static string CentralFrameRefused => CentralTexts.Current.CentralFrameRefused;

    public static string CentralFrameStartOutside => CentralTexts.Current.CentralFrameStartOutside;

    /// <summary>„info“: Strg+Klick bzw. Strg+Leertaste, wenn nur eine Spalte in den Rahmen passt.</summary>
    public static string CentralSideTooNarrow => CentralTexts.Current.CentralSideTooNarrow;

    /// <summary>„info“ bzw. error von git-diff: open-file, reveal-file oder git-diff aus dem Bereich „Dateien“ mit einem Pfad
    /// außerhalb des Ordners der Auswahl.</summary>
    public static string CentralFileOutsideFolder => CentralTexts.Current.CentralFileOutsideFolder;

    /// <summary>„info“ bzw. error von search und reason von preview: Nachricht des Bereichs „Dateien“, solange kein Bereich
    /// „Dateien“ gezeigt oder kein Ordner bekannt ist.</summary>
    public static string CentralFilesUnavailable => CentralTexts.Current.CentralFilesUnavailable;

    // ---- Fenster „Aufgaben“: Hinweise (banner) und Formfehler (task-save-errors)

    /// <summary>task-save, Feld „_“: AutoTaskStore.Update fand den Mutex der Aufgaben-Datei belegt (Wortlaut des Plans).</summary>
    public const string TasksFileBusy = "Aufgaben-Datei gerade belegt oder nicht lesbar (zu groß?) – bitte erneut speichern";

    /// <summary>Pausieren, Aktivieren oder Löschen: Aufgaben-Datei belegt.</summary>
    public const string TasksFileBusyAction = "Aufgaben-Datei gerade belegt – bitte noch einmal versuchen.";

    /// <summary>Ändern unmöglich: Die Aufgaben-Datei ist als Ganzes unlesbar (sie bleibt unverändert).</summary>
    public const string TasksFileUnreadable = "Die Aufgaben-Datei ist unlesbar und bleibt unverändert – erst nach einer Reparatur lässt sich wieder etwas ändern.";

    /// <summary>task-save, Feld „name“: Namen sind eindeutig ohne Groß-/Kleinschreibung (Global Constraints).</summary>
    public const string TaskNameTaken = "Eine Aufgabe mit diesem Namen gibt es schon.";

    /// <summary>Die Aufgabe der Nachricht steht nicht mehr in der Aufgaben-Datei.</summary>
    public const string TaskGone = "Die Aufgabe gibt es nicht mehr.";

    /// <summary>„Erlauben …“ bei einer Aufgabe mit
    /// dem Vermerk „bitte prüfen“.</summary>
    public const string TaskNeedsReview = "Von Claude geändert – erst im Fenster „Aufgaben“ prüfen und aktivieren.";

    public const string TaskNeedsReviewBefore = "Von Claude geändert – erst im Fenster „Aufgaben“ prüfen und fortsetzen.";

    /// <summary>Wortlaut von <see cref="TaskNeedsReview"/> in der Zentrale, die kein Fenster „Aufgaben“ hat;
    /// der Knopf heißt dort „Aktivieren“.</summary>
    public const string CentralTaskNeedsReview = "Erst prüfen und aktivieren – Claude hat den Auftrag geändert.";

    /// <summary>Wortlaut von <see cref="TaskReviewStale"/> in der Zentrale.</summary>
    public const string CentralTaskReviewStale =
        "Claude hat die Aufgabe inzwischen erneut geändert – bitte den neuen Auftrag ansehen und dann aktivieren.";

    /// <summary>„Im Gespräch fortsetzen“ trifft ein Gespräch, das in einem anderen Programm
    /// offen ist; die Zentrale setzt es nicht ein zweites Mal fort.</summary>
    public const string CentralTaskElsewhere =
        "Dieses Gespräch ist schon in einem anderen Programm offen – die Zentrale setzt es nicht ein zweites Mal fort.";

    /// <summary>„Geprüft, aktivieren“ einer Aufgabe mit „bitte prüfen“ ohne den Stand, den das Fenster
    /// gezeigt hat (Claude hat sie seitdem erneut geändert, oder die Seite schickte keinen Stand).</summary>
    public const string TaskReviewStale = "Claude hat die Aufgabe inzwischen erneut geändert – bitte den neuen Auftrag ansehen und dann aktivieren.";

    /// <summary>nie ändern, nur erkennen.</summary>
    public const string TaskReviewStaleBefore = "Claude hat die Aufgabe inzwischen erneut geändert – bitte den neuen Auftrag ansehen und dann fortsetzen.";

    /// <summary>„Erlauben und erneut starten“ im Detail eines Laufs, nach dem Claude
    /// den Auftrag geändert hat (oder ohne bekannten Start des Laufs). Der Ausweg gilt auch für aktive Aufgaben.</summary>
    public const string TaskAllowStale = "Claude hat den Auftrag nach diesem Lauf geändert – bitte den neuen Auftrag ansehen und die Aufgabe erneut starten oder die Regel im Formular eintragen.";

    /// <summary>Der Lauf der Nachricht steht nicht mehr unter den Laufordnern der Aufgabe.</summary>
    public const string TaskRunGone = "Den Lauf gibt es nicht mehr.";

    /// <summary>„Im Gespräch fortsetzen“ ohne beendeten Lauf mit einer Sitzung in GUID-Form.</summary>
    public const string TaskNotResumable = "Dieser Lauf lässt sich nicht im Gespräch fortsetzen: Er ist nicht beendet oder hat keine Sitzung.";

    /// <summary>Der Ordner der Aufgabe fehlt oder ist kein lokaler Ordner (nur im Hinweis, nie im Protokoll).</summary>
    public static string TaskFolderMissing(string folder) => $"Der Ordner der Aufgabe fehlt: {TextUtil.Clip(TextUtil.Flatten(folder), 300)}";

    /// <summary>Eine Anfrage an den Ausführer lag nach 10 s noch da; das Fenster hat sie zurückgenommen.</summary>
    public const string TasksNotPickedUp = "Kein Cockpit führt Aufgaben aus: Die Anfrage wurde in 10 s nicht abgeholt und zurückgenommen.";

    /// <summary>Ein Ausführer ist da, hat die Anfrage aber in 2 min (AutoTaskPickUp.MaxWait) nicht
    /// abgeholt; das Fenster hat sie zurückgenommen.</summary>
    public const string TasksNotPickedUpByRunner = "Der Ausführer hat die Anfrage in 2 Minuten nicht abgeholt; sie wurde zurückgenommen – bitte noch einmal versuchen.";

    /// <summary>Die Anfrage an den Ausführer ließ sich nicht schreiben (Datei-Fehler).</summary>
    public const string TasksRequestFailed = "Die Anfrage an den Ausführer ließ sich nicht schreiben; Einzelheiten stehen im Protokoll.";

    /// <summary>„Im Gespräch fortsetzen“: Das neue Cockpit startete nicht.</summary>
    public const string TaskContinueFailed = "Das neue Cockpit ließ sich nicht starten; Einzelheiten stehen im Protokoll.";

    /// <summary>Speichern, Pausieren, Aktivieren, Löschen oder Lesen scheiterte an etwas anderem als dem Mutex.</summary>
    public const string TasksChangeFailed = "Das ging nicht; Einzelheiten stehen im Protokoll.";

    /// <summary>Hinweis vor open-file/reveal-file des Archivs, wenn es die Datei nicht mehr gibt; nur der Name.</summary>
    public static string ArchiveFileGone(string name) => ArchiveTexts.Current.ArchiveFileGone(name);

    public static string ArchivePackFailed => ArchiveTexts.Current.ArchivePackFailed;
    public static string ArchiveOpenPackedFailed => ArchiveTexts.Current.ArchiveOpenPackedFailed;
    public static string ArchiveMoveFailed => ArchiveTexts.Current.ArchiveMoveFailed;

    /// <summary>config.json ließ sich beim Ändern der Ablageorte nicht schreiben (Grund von ConfigStore, ohne Pfad).</summary>
    public static string ArchiveLocationsNotSaved(string reason) => CockpitTexts.Current.ArchiveLocationsNotSaved(reason);

    public static string ArchiveMoved(int files) => ArchiveTexts.Current.ArchiveMoved(files);

    /// <summary>Verschoben, aber config.json ließ sich auch beim zweiten Versuch nicht schreiben: das
    /// Archiv liegt am Ziel, config.json zeigt noch auf den alten Ort.</summary>
    public static string ArchiveMovedNotSaved(string target, string reason) => ArchiveTexts.Current.ArchiveMovedNotSaved(target, reason);

    /// <summary>„Ja“ auf die Frage beim Ordnerwechsel, aber am Ziel reicht der Platz beim erneuten Lesen nicht mehr (Größe +
    /// 2 GiB, ArchiveMoveRules.CanMove): nichts verschoben, nichts geschrieben.</summary>
    public static string ArchiveMoveNoRoom => ArchiveTexts.Current.ArchiveMoveNoRoom;

    /// <summary>Beschriftung des Knopfs der Hinweisleiste „zu wenig Platz für das Archiv“: öffnet direkt die Ordnerwahl von Windows.</summary>
    public static string ArchiveChooseFolderAction => CockpitTexts.Current.ArchiveChooseFolderAction;

    /// <summary>„‹n› Agenten laufen“ bzw. „1 Agent läuft“ (negativ wie 0).</summary>
    private static string AgentsRunning(int active)
    => CockpitTexts.Current.AgentsRunning(active);

    /// <summary>Dauer im Toast eines Laufendes: unter einer Minute „‹s› s“, sonst „‹m› min“.</summary>
    public static string ToastDuration(long ms)
    {
        var seconds = Math.Max(0, ms) / 1000;
        return seconds < 60
            ? string.Create(CultureInfo.InvariantCulture, $"{seconds} s")
            : string.Create(CultureInfo.InvariantCulture, $"{seconds / 60} min");
    }

    private static ArgumentException NoToast(SessionEventKind kind) =>
        new($"Zu {kind} gibt es keinen Toast (Entwurf 3b, 5.3).", "e");

    /// <summary>„‹Ordner› · ‹Betreff›“ (Ordner auf <see cref="MaxToastFolder"/> gekürzt), alles auf <see cref="MaxToastTitle"/>.</summary>
    private static string ToastTitleText(string? folder, string subject)
    {
        var f = Clean(folder, MaxToastFolder);
        return Clean(f.Length == 0 ? subject : $"{f} · {subject}", MaxToastTitle);
    }

    /// <summary>„Agent „‹Name›““ (auf <see cref="MaxToastName"/> gekürzt) bzw. ohne Namen „Ein Agent“.</summary>
    private static string AgentLabel(string? name)
    {
        var n = Clean(name, MaxToastName);
        return n.Length == 0 ? "Ein Agent" : $"Agent „{n}“";
    }

    /// <summary>Name einer wartenden Hintergrund-Sitzung in Warteliste und Toast: „Hintergrund-Sitzung ‹Kurzkennung›“, ohne gültige Kurzkennung (<see cref="HookOrigin.IsValidJobId"/>)
    /// „Hintergrund-Sitzung“.</summary>
    public static string BackgroundName(string? jobId) =>
        CockpitTexts.Current.BackgroundName(HookOrigin.IsValidJobId(jobId) ? jobId : null);

    /// <summary>Betreff des Toasts „wartet“: Hauptsitzung (<paramref name="agentId"/> null) „Claude …“, Hintergrund-Sitzung
    /// „‹Name› …“ ohne „Agent „…““, sonst
    /// „Agent „‹Name›“ …“.</summary>
    private static string WaitSubject(string? agentId, string? name, string? kind)
    {
        var question = kind == "question";
        if (agentId is null) return question ? "Claude hat eine Frage" : "Claude wartet auf deine Freigabe";
        if (agentId.StartsWith(BackgroundSessionDto.AttentionPrefix, StringComparison.Ordinal))
        {
            var n = Clean(name, MaxToastName);
            if (n.Length == 0) n = CockpitTexts.Current.BackgroundName(null);
            return question ? $"{n} hat eine Frage" : $"{n} wartet auf deine Freigabe";
        }
        return question ? $"{AgentLabel(name)} hat eine Frage" : $"{AgentLabel(name)} wartet auf deine Freigabe";
    }

    private static string? WaitBody(string? kind, string? tool, string? summary, int others)
    {
        var main = kind == "question" ? Clean(summary, int.MaxValue) : Clean($"{tool} {summary}", int.MaxValue);
        if (others <= 0) return NullIfEmpty(Clean(main, MaxToastBody));
        var more = string.Create(CultureInfo.InvariantCulture, $"+ {others} weitere");
        if (main.Length == 0) return more;
        const string separator = " · ";
        return Clean(main, MaxToastBody - separator.Length - more.Length) + separator + more;
    }

    /// <summary>Ein Agent ist beendet: „Agent „‹Name›“ mit Fehler beendet“, ohne Namen wie
    /// <see cref="AgentError"/> „Ein Agent ist mit Fehler beendet“.</summary>
    private static string AgentEndedSubject(string? name, string? state)
    {
        var n = Clean(name, MaxToastName);
        return n.Length == 0 ? $"Ein Agent ist {EndVerb(state)}" : $"Agent „{n}“ {EndVerb(state)}";
    }

    private static string EndVerb(string? state) => state switch
    {
        "done" => "fertig",
        "error" => "mit Fehler beendet",
        "stopped" => "gestoppt",
        _ => "beendet",
    };

    /// <summary>„Workflow ‹Name›“ (auf <see cref="MaxToastName"/> gekürzt) bzw. ohne Namen „Workflow“.</summary>
    private static string Workflow(string? runName)
    {
        var n = Clean(runName, MaxToastName);
        return n.Length == 0 ? "Workflow" : $"Workflow {n}";
    }

    private static string GateSubject(string? runName, string? gateTitle)
    {
        var gate = Clean(gateTitle, MaxToastName);
        return gate.Length == 0 ? $"{Workflow(runName)} · Gate abgeschlossen" : $"{Workflow(runName)} · Gate „{gate}“ abgeschlossen";
    }

    private static string? GateBody(int? done, int? total, string? nextGate)
    {
        var parts = new List<string>(2);
        if (done is { } d && total is { } t) parts.Add(string.Create(CultureInfo.InvariantCulture, $"{d}/{t} Agenten"));
        var next = Clean(nextGate, MaxToastName);
        if (next.Length > 0) parts.Add($"weiter mit „{next}“");
        return parts.Count == 0 ? null : Clean(string.Join(" · ", parts), MaxToastBody);
    }

    private static string? RunEndedBody(int? total, long? durationMs)
    {
        var parts = new List<string>(2);
        if (total is { } t) parts.Add(t == 1 ? "1 Agent" : string.Create(CultureInfo.InvariantCulture, $"{t} Agenten"));
        if (durationMs is { } ms) parts.Add(ToastDuration(ms));
        return parts.Count == 0 ? null : Clean(string.Join(" · ", parts), MaxToastBody);
    }

    private static string? NullIfEmpty(string s) => s.Length == 0 ? null : s;

    /// <summary>Steuerzeichen weg, glätten, kürzen.</summary>
    private static string Clean(string? text, int max) => TextUtil.CleanLine(text, max);
}
