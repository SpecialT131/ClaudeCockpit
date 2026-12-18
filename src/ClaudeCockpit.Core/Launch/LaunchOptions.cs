// LaunchOptions.cs – Start-Argumente des Cockpits: Cockpit-Optionen heraustrennen, Rest unverändert an Claude
// Stand: 2026-12-17
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Texts;
using ClaudeCockpit.Core.Update;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Launch;

public sealed record LaunchOptions(string WorkingDirectory, IReadOnlyList<string> ClaudeArgs)
{
    private const string CockpitPrefix = "--cockpit-";
    internal const string CwdOption = "--cockpit-cwd";
    private const string UnregisterNotificationsOption = "--cockpit-unregister-notifications";
    internal const string ArchiveSourceOption = "--cockpit-archive-source";
    internal const string StartOption = "--cockpit-start";
    internal const string PickFolderOption = "--cockpit-pick-folder";
    internal const string RecentFoldersOption = "--cockpit-recent-folders";
    internal const string FromStartOption = "--cockpit-from-start";
    internal const string ArtifactViewDataOption = "--cockpit-artifact-view-data";
    internal const string TasksDataOption = "--cockpit-tasks-data";
    internal const string TaskClaudeOption = "--cockpit-task-claude";
    internal const string ArtifactCatalogOption = "--cockpit-artifact-catalog";
    internal const string CockpitsDirOption = "--cockpit-cockpits-dir";
    internal const string AgentsProbeOption = "--cockpit-agents-probe";
    internal const string FrameOption = "--cockpit-frame";
    internal const string WindowOption = "--cockpit-window";
    internal const string StatsDataOption = "--cockpit-stats-data";
    internal const string GuideDataOption = "--cockpit-guide-data";
    internal const string UpdateFeedOption = "--cockpit-update-feed";
    internal const string UpdateDataOption = "--cockpit-update-data";
    internal const string UpdateKeyOption = "--cockpit-update-key";
    internal const string ArchiveDefaultOption = "--cockpit-archive-default";
    internal const string ArchiveDefaultFreeOption = "--cockpit-archive-default-free";
    public const string LanguageOption = "--cockpit-language";

    /// <summary>Höchster Wert von <c>--cockpit-archive-default-free</c> in GB (Kopf).</summary>
    private const long MaxArchiveDefaultFreeGb = 1_000_000;

    /// <summary>
    /// <c>--cockpit-unregister-notifications</c>: Die App entfernt die Registrierung für Windows-Benachrichtigungen
    /// und beendet sich, bevor ein Fenster entsteht.
    /// </summary>
    public bool UnregisterNotifications { get; init; }

    /// <summary><c>--cockpit-archive-source <ordner></c>: Claudes Ordner für das Agenten-Archiv (sonst CLAUDE_CONFIG_DIR / USERPROFILE); geht nie an Claude.</summary>
    public string? ArchiveSource { get; init; }

    public bool Central { get; init; }

    /// <summary><c>--cockpit-pick-folder</c>: Zentrale mit sofort geöffnetem Ordnerdialog; setzt auch
    /// <see cref="Central"/>.</summary>
    public bool PickFolder { get; init; }

    /// <summary>Ob <c>--cockpit-cwd</c> angegeben war.</summary>
    public bool CwdGiven { get; init; }

    public bool FromStart { get; init; }

    /// <summary><c>--cockpit-recent-folders &lt;datei&gt;</c>: Ersatz für die Datei der zuletzt benutzten Ordner (absolut); geht nie an Claude.</summary>
    public string? RecentFoldersFile { get; init; }

    /// <summary><c>--cockpit-artifact-view-data &lt;ordner&gt;</c>: Datenordner der Anzeige claude.ai statt
    /// <c>%LOCALAPPDATA%\ClaudeCockpit\WebView2-claude</c>; vollständig und
    /// normalisiert; geht nie an Claude.</summary>
    public string? ArtifactViewData { get; init; }

    /// <summary><c>--cockpit-tasks-data &lt;ordner&gt;</c>: Aufgaben-Datei, Läufe und Mutex des Ausführers unter diesem Ordner; vollständig, normalisiert, echt unter dem Temp-Ordner; geht nie
    /// an Claude.</summary>
    public string? TasksData { get; init; }

    /// <summary><c>--cockpit-task-claude &lt;exe&gt;</c>: Ersatz für <c>claude.exe</c> in Läufen; vollständig, normalisiert, echt unter dem Temp-Ordner; geht nie an Claude.</summary>
    public string? TaskClaude { get; init; }

    /// <summary><c>--cockpit-artifact-catalog &lt;ordner&gt;</c>: Ordner des Artefakt-Verzeichnisses (<c>‹ordner›\catalog.db</c>,
    /// <c>ArtifactCatalogPaths.ForTesting</c>) statt <c>%LOCALAPPDATA%\ClaudeCockpit\artifacts</c>; vollständig, normalisiert, echt unter dem Temp-Ordner; geht nie an Claude.</summary>
    public string? ArtifactCatalog { get; init; }

    /// <summary><c>--cockpit-cockpits-dir &lt;ordner&gt;</c>: Ordner der Statusdateien (<c>CockpitStatusPaths</c>) statt
    /// <c>%LOCALAPPDATA%\ClaudeCockpit\cockpits</c>; vollständig, normalisiert, echt unter
    /// dem Temp-Ordner und nie in den Ordnern des Cockpits (<see cref="CockpitsFolder"/>); geht nie an Claude.</summary>
    public string? CockpitsDir { get; init; }

    /// <summary><c>--cockpit-agents-probe &lt;exe&gt;</c>: Prüfprogramm statt <c>claude.exe</c> nur für <c>claude agents --json</c>
    /// der Zentrale; vollständig, normalisiert, echt unter dem Temp-Ordner, Endung
    /// <c>.exe</c>; unabhängig von <see cref="TasksData"/>; geht nie an Claude.</summary>
    public string? AgentsProbe { get; init; }

    /// <summary><c>--cockpit-stats-data &lt;ordner&gt;</c>: Ordner der Statistik (<c>‹ordner›\stats.db</c>) statt
    /// <c>%LOCALAPPDATA%\ClaudeCockpit\stats</c>; vollständig, normalisiert, echt unter dem
    /// Temp-Ordner und nie in den Ordnern des Cockpits (<see cref="StatsFolder"/>); geht nie an Claude.</summary>
    public string? StatsData { get; init; }

    /// <summary><c>--cockpit-guide-data &lt;ordner&gt;</c>: Ordner von <c>guide.json</c> (<c>GuidePaths</c>) statt
    /// <c>%LOCALAPPDATA%ClaudeCockpit</c>; vollständig, normalisiert, echt unter dem
    /// Temp-Ordner und nie in den Ordnern des Cockpits (<see cref="GuideFolder"/>); geht nie an Claude.</summary>
    public string? GuideData { get; init; }

    /// <summary><c>--cockpit-update-feed http://127.0.0.1:&lt;Port&gt;/</c>: Prüfserver statt GitHub für die Update-Prüfung; wie übergeben, geprüft mit <see cref="UpdateUrlPolicy.TryCreateTestFeed"/>; nur zusammen mit
    /// <see cref="UpdateData"/>; geht nie an Claude.</summary>
    public string? UpdateFeed { get; init; }

    /// <summary><c>--cockpit-update-data &lt;ordner&gt;</c>: Ordner der Update-Dateien (<c>state.json</c>, Setup) statt
    /// <c>%LOCALAPPDATA%\ClaudeCockpit\updates</c> (nur mit <see cref="UpdateFeed"/>); vollständig, normalisiert, echt unter dem Temp-Ordner; geht nie an Claude.</summary>
    public string? UpdateData { get; init; }

    public string? UpdateKey { get; init; }

    /// <summary><c>--cockpit-language de|en</c>: Sprache der Oberfläche vor <c>language</c> in config.json; nur <c>de</c> oder <c>en</c>, höchstens einmal; geht nie an Claude.</summary>
    public UiLanguage? Language { get; init; }

    /// <summary><c>--cockpit-archive-default &lt;ordner&gt;</c>: Standardort des Archivs statt
    /// <c>%LOCALAPPDATA%\ClaudeCockpit\archiv</c>; vollständig, normalisiert, echt unter
    /// dem Temp-Ordner und nie in den Ordnern des Cockpits (<see cref="ArchiveDefaultFolder"/>); geht nie an Claude.</summary>
    public string? ArchiveDefault { get; init; }

    /// <summary><c>--cockpit-archive-default-free &lt;GB&gt;</c>: freier Platz am Standardort, wie ihn die Platzprüfung sehen soll
    /// (nur Rauchtests, Archiv-Standardort, Frage 2 des Plans); ganze Zahl von 0 bis 1 000 000, nur zusammen mit
    /// <see cref="ArchiveDefault"/>; geht nie an Claude.</summary>
    public long? ArchiveDefaultFreeGb { get; init; }

    /// <summary>Ob irgendeine Prüf-Option gesetzt ist – genau die, die <c>HandoffArguments</c> an ein neues Cockpit weiterreicht
    /// (Kopf). Ein Cockpit mit Prüf-Option, aber ohne <see cref="ArchiveDefault"/>, richtet den Standardort nie automatisch ein.</summary>
    public bool HasTestOptions =>
        ArchiveSource is not null || RecentFoldersFile is not null || ArtifactViewData is not null || TasksData is not null
        || TaskClaude is not null || ArtifactCatalog is not null || CockpitsDir is not null || AgentsProbe is not null
        || StatsData is not null || ArchiveDefault is not null || ArchiveDefaultFreeGb is not null || GuideData is not null
        || UpdateFeed is not null || UpdateData is not null || UpdateKey is not null || Language is not null;

    /// <summary><c>--cockpit-frame=links,oben,breite,höhe</c>: Rahmen des Hauptfensters in physischen Pixeln (rechts und unten
    /// ausschließlich, wie <see cref="PixelRect"/>; links und oben auch negativ); die Zentrale startet so ein Cockpit direkt im
    /// Rahmen. Keine Prüf-Option; geht nie an Claude.</summary>
    public PixelRect? Frame { get; init; }

    /// <summary><c>--cockpit-window=links,oben,breite,höhe[,max]</c>: einmalige Lage des Hauptfensters beim Wiederöffnen nach einem
    /// Update. Keine
    /// Prüf-Option; geht nie an Claude; nicht mit <see cref="Frame"/> und nicht mit der Zentrale.</summary>
    public WindowPlacement? Window { get; init; }

    public static LaunchOptions Parse(IReadOnlyList<string> args, string currentDirectory)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentException.ThrowIfNullOrEmpty(currentDirectory);

        var workingDirectory = currentDirectory;
        var unregisterNotifications = false;
        string? archiveSource = null;
        string? recentFolders = null;
        string? artifactViewData = null;
        string? tasksData = null;
        string? taskClaude = null;
        string? artifactCatalog = null;
        string? cockpitsDir = null;
        string? agentsProbe = null;
        string? statsData = null;
        string? archiveDefault = null;
        long? archiveDefaultFree = null;
        string? guideData = null;
        UiLanguage? language = null;
        PixelRect? frame = null;
        WindowPlacement? window = null;
        var central = false;
        var pickFolder = false;
        var cwdGiven = false;
        string? updateFeed = null;
        string? updateData = null;
        string? updateKey = null;
        var fromStart = false;
        var claudeArgs = new List<string>(args.Count);

        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (!arg.StartsWith(CockpitPrefix, StringComparison.Ordinal))
            {
                claudeArgs.Add(arg);
                continue;
            }

            var eq = arg.IndexOf('=');
            var name = eq < 0 ? arg : arg[..eq];
            if (name == UnregisterNotificationsOption)
            {
                if (eq >= 0)
                    throw new LaunchOptionsException($"Die Option „{UnregisterNotificationsOption}“ hat keinen Wert.");
                unregisterNotifications = true;
                continue;
            }
            if (name == FromStartOption)
            {
                if (eq >= 0)
                    throw new LaunchOptionsException($"Die Option „{FromStartOption}“ hat keinen Wert.");
                fromStart = true;
                continue;
            }
            if (name == StartOption || name == PickFolderOption)
            {
                if (eq >= 0)
                    throw new LaunchOptionsException($"Die Option „{name}“ hat keinen Wert.");
                central = true;
                if (name == PickFolderOption) pickFolder = true;
                continue;
            }
            if (name == FrameOption)
            {
                // Nur mit „=“; der Wert im nächsten Argument zählt nie.
                frame = ParseFrame(eq < 0 ? null : arg[(eq + 1)..]);
                continue;
            }
            if (name == WindowOption)
            {
                // Nur mit „=“; der Wert im nächsten Argument zählt nie.
                window = ParseWindow(eq < 0 ? null : arg[(eq + 1)..]);
                continue;
            }
            if (name != CwdOption && name != ArchiveSourceOption && name != RecentFoldersOption && name != ArtifactViewDataOption
                && name != TasksDataOption && name != TaskClaudeOption && name != ArtifactCatalogOption
                && name != CockpitsDirOption && name != AgentsProbeOption && name != StatsDataOption
                && name != ArchiveDefaultOption && name != ArchiveDefaultFreeOption && name != GuideDataOption
                && name != UpdateFeedOption && name != UpdateDataOption && name != UpdateKeyOption && name != LanguageOption)
                throw new LaunchOptionsException(
                    $"Unbekannte Cockpit-Option „{name}“. Bekannt sind nur „{CwdOption} <Pfad>“, „{ArchiveSourceOption} <Ordner>“, „{RecentFoldersOption} <Datei>“, „{ArtifactViewDataOption} <Ordner>“, „{TasksDataOption} <Ordner>“, „{TaskClaudeOption} <Programm>“, „{ArtifactCatalogOption} <Ordner>“, „{CockpitsDirOption} <Ordner>“, „{AgentsProbeOption} <Programm>“, „{StatsDataOption} <Ordner>“, „{ArchiveDefaultOption} <Ordner>“, „{ArchiveDefaultFreeOption} <GB>“, „{GuideDataOption} <Ordner>“, „{UpdateFeedOption} <Adresse>“, „{UpdateDataOption} <Ordner>“, „{UpdateKeyOption} <Base64>“, „{LanguageOption} <de|en>“, „{FrameOption}=<links,oben,breite,höhe>“, „{StartOption}“, „{PickFolderOption}“, „{WindowOption}=<links,oben,breite,höhe[,max]>“, „{FromStartOption}“ und „{UnregisterNotificationsOption}“.");

            string? value = null;
            if (eq >= 0)
                value = arg[(eq + 1)..];
            else if (i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                value = args[++i];

            if (name == ArchiveSourceOption)
            {
                if (string.IsNullOrWhiteSpace(value))
                    throw new LaunchOptionsException($"Bei der Option „{ArchiveSourceOption}“ fehlt der Ordner.");
                archiveSource = ResolveSource(value, currentDirectory);
                continue;
            }

            if (name == ArtifactViewDataOption)
            {
                // nur echt unter dem Temp-Ordner – „abmelden und Daten löschen“ löscht
                // diesen Ordner; außerhalb wäre jeder Ordner ein mögliches Löschziel. Rauchtests nehmen %TEMP%\Cockpit Prüfung.
                artifactViewData = TempOnlyPath(ArtifactViewDataOption, value, "der Ordner");
                continue;
            }

            if (name == TasksDataOption)
            {
                tasksData = TempOnlyPath(TasksDataOption, value, "der Ordner");
                continue;
            }

            if (name == TaskClaudeOption)
            {
                taskClaude = TempOnlyPath(TaskClaudeOption, value, "das Programm");
                continue;
            }

            if (name == ArtifactCatalogOption)
            {
                artifactCatalog = CatalogFolder(value, Path.GetTempPath(), CockpitFolders());
                continue;
            }

            if (name == CockpitsDirOption)
            {
                // sonst schriebe ein Rauchtest Statusdateien in den echten Ordner, und eine echte Zentrale sähe sie.
                cockpitsDir = CockpitsFolder(value, Path.GetTempPath(), CockpitFolders());
                continue;
            }

            if (name == StatsDataOption)
            {
                statsData = StatsFolder(value, Path.GetTempPath(), CockpitFolders());
                continue;
            }

            if (name == GuideDataOption)
            {
                guideData = GuideFolder(value, Path.GetTempPath(), CockpitFolders());
                continue;
            }

            if (name == UpdateFeedOption)
            {
                // nur ein Prüfserver auf 127.0.0.1; sonst fragte ein Rauchtest GitHub.
                if (!UpdateUrlPolicy.TryCreateTestFeed(value, out _))
                    throw new LaunchOptionsException($"{UpdateFeedOption} erwartet http://127.0.0.1:‹Port›/.");
                updateFeed = value;
                continue;
            }

            if (name == UpdateDataOption)
            {
                updateData = TempOnlyPath(UpdateDataOption, value, "der Ordner");
                continue;
            }

            if (name == UpdateKeyOption)
            {
                updateKey = CheckUpdateKey(value);
                continue;
            }

            if (name == ArchiveDefaultOption)
            {
                // sonst legte ein Rauchtest das echte Archiv am Standardort an.
                archiveDefault = ArchiveDefaultFolder(value, Path.GetTempPath(), CockpitFolders());
                continue;
            }

            if (name == LanguageOption)
            {
                if (!UiLanguageRules.TryParse(value, out var parsedLanguage))
                    throw new LaunchOptionsException($"Bei der Option „{LanguageOption}“ muss „de“ oder „en“ stehen (nur für Rauchtests).");
                if (language is not null)
                    throw new LaunchOptionsException($"Die Option „{LanguageOption}“ darf nur einmal vorkommen.");
                language = parsedLanguage;
                continue;
            }

            if (name == ArchiveDefaultFreeOption)
            {
                // Nur Ziffern (kein Vorzeichen, kein Leerraum, keine Tausender), unabhängig von der Kultur.
                if (!long.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var gb)
                    || gb > MaxArchiveDefaultFreeGb)
                    throw new LaunchOptionsException(
                        $"Bei der Option „{ArchiveDefaultFreeOption}“ muss eine ganze Zahl von 0 bis {MaxArchiveDefaultFreeGb.ToString(System.Globalization.CultureInfo.InvariantCulture)} (GB) stehen (nur für Rauchtests).");
                archiveDefaultFree = gb;
                continue;
            }

            if (name == AgentsProbeOption)
            {
                // Regeln wie --cockpit-task-claude, dazu nur eine .exe (der Läufer startet sie ohne Shell).
                var probe = TempOnlyPath(AgentsProbeOption, value, "das Programm");
                if (!string.Equals(Path.GetExtension(probe), ".exe", StringComparison.OrdinalIgnoreCase))
                    throw new LaunchOptionsException($"Bei der Option „{AgentsProbeOption}“ muss das Programm eine .exe sein (nur für Rauchtests).");
                agentsProbe = probe;
                continue;
            }

            if (name == RecentFoldersOption)
            {
                if (string.IsNullOrWhiteSpace(value))
                    throw new LaunchOptionsException($"Bei der Option „{RecentFoldersOption}“ fehlt die Datei.");
                try
                {
                    recentFolders = Path.GetFullPath(value, currentDirectory);
                }
                catch (Exception e) when ((e is ArgumentException or NotSupportedException)
                                          && Path.IsPathFullyQualified(currentDirectory))
                {
                    throw new LaunchOptionsException($"Der Pfad bei der Option „{RecentFoldersOption}“ ist ungültig.");
                }
                continue;
            }

            if (string.IsNullOrWhiteSpace(value))
                throw new LaunchOptionsException($"Bei der Option „{CwdOption}“ fehlt der Pfad des Arbeitsordners.");

            try
            {
                workingDirectory = Path.GetFullPath(value, currentDirectory);
                cwdGiven = true;
            }
            catch (Exception e) when ((e is ArgumentException or NotSupportedException)
                                      && Path.IsPathFullyQualified(currentDirectory))
            {
                // Nur der Wert ist schuld; ein nicht voll qualifiziertes currentDirectory bleibt ein Fehler des
                // Aufrufers (ArgumentException). Der Wert steht nicht in der Meldung (er kann Steuerzeichen enthalten).
                throw new LaunchOptionsException($"Der Pfad bei der Option „{CwdOption}“ ist ungültig.");
            }
        }

        var startName = pickFolder ? PickFolderOption : StartOption;
        if (central && claudeArgs.Count > 0)
            throw new LaunchOptionsException($"„{startName}“ lässt sich nicht mit Argumenten für Claude verbinden.");
        if (central && cwdGiven)
            throw new LaunchOptionsException($"„{startName}“ lässt sich nicht mit „{CwdOption}“ verbinden.");
        if (central && frame is not null)
            throw new LaunchOptionsException($"„{startName}“ lässt sich nicht mit „{FrameOption}“ verbinden.");
        if (central && window is not null)
            throw new LaunchOptionsException($"„{startName}“ lässt sich nicht mit „{WindowOption}“ verbinden.");
        if (frame is not null && window is not null)
            throw new LaunchOptionsException($"„{FrameOption}“ lässt sich nicht mit „{WindowOption}“ verbinden.");
        if (taskClaude is not null && tasksData is null)
            throw new LaunchOptionsException($"„{TaskClaudeOption}“ gilt nur zusammen mit „{TasksDataOption}“ (nur für Rauchtests).");
        if (updateFeed is not null && updateData is null)
            throw new LaunchOptionsException($"{UpdateFeedOption} braucht {UpdateDataOption}.");
        if (updateKey is not null && updateFeed is null)
            throw new LaunchOptionsException($"{UpdateKeyOption} gilt nur zusammen mit {UpdateFeedOption}.");
        if (archiveDefaultFree is not null && archiveDefault is null)
            throw new LaunchOptionsException($"„{ArchiveDefaultFreeOption}“ gilt nur zusammen mit „{ArchiveDefaultOption}“ (nur für Rauchtests).");

        return new LaunchOptions(workingDirectory, claudeArgs.AsReadOnly())
        {
            UnregisterNotifications = unregisterNotifications,
            ArchiveSource = archiveSource,
            Central = central,
            PickFolder = pickFolder,
            CwdGiven = cwdGiven,
            FromStart = fromStart,
            RecentFoldersFile = recentFolders,
            ArtifactViewData = artifactViewData,
            TasksData = tasksData,
            TaskClaude = taskClaude,
            ArtifactCatalog = artifactCatalog,
            CockpitsDir = cockpitsDir,
            AgentsProbe = agentsProbe,
            StatsData = statsData,
            ArchiveDefault = archiveDefault,
            ArchiveDefaultFreeGb = archiveDefaultFree,
            GuideData = guideData,
            UpdateFeed = updateFeed,
            UpdateData = updateData,
            UpdateKey = updateKey,
            Language = language,
            Frame = frame,
            Window = window,
        };
    }

    private static string CheckUpdateKey(string? value)
    {
        var message = $"{UpdateKeyOption} erwartet einen öffentlichen P-256-Schlüssel (Base64).";
        if (string.IsNullOrWhiteSpace(value)) throw new LaunchOptionsException(message);
        try
        {
            _ = new UpdateKey("test", Convert.FromBase64String(value));
        }
        catch (Exception e) when (e is FormatException or ArgumentException)
        {
            throw new LaunchOptionsException(message);
        }
        return value;
    }

    /// <summary>Wert von <c>--cockpit-frame=</c> (<paramref name="value"/> null = ohne „=“): genau vier Ganzzahlen, durch Komma
    /// getrennt, jede innerhalb ±32 767, Breite und Höhe größer als 0; sonst <see cref="LaunchOptionsException"/> ohne den Wert
    /// in der Meldung.</summary>
    private static PixelRect ParseFrame(string? value)
    {
        var form = $"Die Option „{FrameOption}“ braucht die Form „{FrameOption}=links,oben,breite,höhe“ (vier ganze Zahlen in Pixeln, Breite und Höhe größer als 0, jeder Wert innerhalb ±32 767).";
        var parts = value?.Split(',');
        if (parts is not { Length: 4 }) throw new LaunchOptionsException(form);
        var n = new int[4];
        for (var i = 0; i < 4; i++)
        {
            if (!int.TryParse(parts[i], System.Globalization.NumberStyles.AllowLeadingSign,
                    System.Globalization.CultureInfo.InvariantCulture, out n[i]) || n[i] is < -32767 or > 32767)
                throw new LaunchOptionsException(form);
        }
        if (n[2] <= 0 || n[3] <= 0) throw new LaunchOptionsException(form);
        return new PixelRect(n[0], n[1], n[0] + n[2], n[1] + n[3]);
    }

    /// <summary>Wert von <c>--cockpit-window=</c> (<paramref name="value"/> null = ohne „=“): vier Ganzzahlen links, oben, Breite, Höhe
    /// (jede innerhalb ±32 767, Breite und Höhe größer als 0) und optional als fünftes genau <c>max</c>; sonst
    /// <see cref="LaunchOptionsException"/> ohne den Wert in der Meldung.</summary>
    private static WindowPlacement ParseWindow(string? value)
    {
        var form = $"Die Option „{WindowOption}“ braucht die Form „{WindowOption}=links,oben,breite,höhe[,max]“ (vier ganze Zahlen in Pixeln, Breite und Höhe größer als 0, jeder Wert innerhalb ±32 767, optional „max“).";
        var parts = value?.Split(',');
        if (parts is not { Length: 4 or 5 }) throw new LaunchOptionsException(form);
        if (parts.Length == 5 && parts[4] != "max") throw new LaunchOptionsException(form);
        var n = new int[4];
        for (var i = 0; i < 4; i++)
        {
            if (!int.TryParse(parts[i], System.Globalization.NumberStyles.AllowLeadingSign,
                    System.Globalization.CultureInfo.InvariantCulture, out n[i]) || n[i] is < -32767 or > 32767)
                throw new LaunchOptionsException(form);
        }
        if (n[2] <= 0 || n[3] <= 0) throw new LaunchOptionsException(form);
        return new WindowPlacement(n[0], n[1], n[2], n[3], parts.Length == 5);
    }

    /// <summary>Wert einer Prüf-Option, die nur echt unter dem Temp-Ordner gilt (<c>--cockpit-artifact-view-data</c>,
    /// <c>--cockpit-tasks-data</c>, <c>--cockpit-task-claude</c>, <c>--cockpit-artifact-catalog</c>, <c>--cockpit-cockpits-dir</c>,
    /// <c>--cockpit-agents-probe</c>): nach <see cref="ArtifactViewFolders.CheckTempOnly"/>, sonst
    /// <see cref="LaunchOptionsException"/>. <paramref name="noun"/> = „der Ordner“ bzw. „das Programm“ in der Meldung.</summary>
    private static string TempOnlyPath(string option, string? value, string noun, string? tempRoot = null)
    {
        // Nur vollständige Pfade: ein relativer gälte gegen einen Ordner, den der Aufrufer nicht sicher kennt, und die
        // Prüfung der Anzeige (ArtifactViewGuard) nimmt ohnehin nur vollständige an.
        return ArtifactViewFolders.CheckTempOnly(value, tempRoot ?? Path.GetTempPath(), out var full) switch
        {
            TempOnlyProblem.None => full!,
            TempOnlyProblem.Missing => throw new LaunchOptionsException($"Bei der Option „{option}“ fehlt {noun}."),
            TempOnlyProblem.NotFullyQualified => throw new LaunchOptionsException($"Bei der Option „{option}“ muss {noun} ein vollständiger Pfad sein."),
            TempOnlyProblem.Invalid => throw new LaunchOptionsException($"Der Pfad bei der Option „{option}“ ist ungültig."),
            _ => throw new LaunchOptionsException($"Bei der Option „{option}“ muss {noun} unter dem Temp-Ordner liegen (nur für Rauchtests)."),
        };
    }

    /// <summary>Ordner von <c>--cockpit-artifact-catalog</c>: wie <see cref="TempOnlyPath"/>
    /// gegen <paramref name="tempRoot"/>, dazu ausdrücklich nie einer der <paramref name="cockpitFolders"/> oder darunter
    /// (<c>%LOCALAPPDATA%\ClaudeCockpit</c> mit dem echten Verzeichnis, <c>%APPDATA%\ClaudeCockpit</c>) – auch dann, wenn der
    /// Temp-Ordner selbst dort läge; sonst <see cref="LaunchOptionsException"/>.</summary>
    internal static string CatalogFolder(string? value, string tempRoot, IReadOnlyList<string> cockpitFolders) =>
        OutsideCockpitFolders(ArtifactCatalogOption, value, tempRoot, cockpitFolders, "dort liegt das echte Artefakt-Verzeichnis");

    /// <summary>Ordner von <c>--cockpit-cockpits-dir</c>: dieselbe Regel wie <see cref="CatalogFolder"/>
    /// – echt unter <paramref name="tempRoot"/>, nie einer der <paramref name="cockpitFolders"/> oder darunter (dort liegen die
    /// echten Statusdateien in <c>%LOCALAPPDATA%\ClaudeCockpit\cockpits</c>); sonst <see cref="LaunchOptionsException"/>.</summary>
    internal static string CockpitsFolder(string? value, string tempRoot, IReadOnlyList<string> cockpitFolders) =>
        OutsideCockpitFolders(CockpitsDirOption, value, tempRoot, cockpitFolders, "dort liegen die echten Statusdateien");

    /// <summary>Ordner von <c>--cockpit-stats-data</c>: dieselbe Regel wie <see cref="CatalogFolder"/> – echt unter
    /// <paramref name="tempRoot"/>, nie einer der <paramref name="cockpitFolders"/> oder darunter (dort liegt die echte
    /// Statistik); sonst <see cref="LaunchOptionsException"/>.</summary>
    internal static string StatsFolder(string? value, string tempRoot, IReadOnlyList<string> cockpitFolders) =>
        OutsideCockpitFolders(StatsDataOption, value, tempRoot, cockpitFolders, "dort liegt die echte Statistik");

    /// <summary>Ordner von <c>--cockpit-guide-data</c>: dieselbe Regel wie <see cref="CatalogFolder"/> – echt unter
    /// <paramref name="tempRoot"/>, nie einer der <paramref name="cockpitFolders"/> oder darunter (dort liegt die echte
    /// <c>guide.json</c>); sonst <see cref="LaunchOptionsException"/>.</summary>
    internal static string GuideFolder(string? value, string tempRoot, IReadOnlyList<string> cockpitFolders) =>
        OutsideCockpitFolders(GuideDataOption, value, tempRoot, cockpitFolders, "dort liegt der echte Stand der Anleitung");

    /// <summary>Ordner von <c>--cockpit-archive-default</c>: dieselbe Regel wie <see cref="CatalogFolder"/> –
    /// echt unter <paramref name="tempRoot"/>, nie einer der <paramref name="cockpitFolders"/> oder darunter (dort liegt das echte
    /// Archiv, <c>%LOCALAPPDATA%\ClaudeCockpit\archiv</c>); sonst <see cref="LaunchOptionsException"/>.</summary>
    internal static string ArchiveDefaultFolder(string? value, string tempRoot, IReadOnlyList<string> cockpitFolders) =>
        OutsideCockpitFolders(ArchiveDefaultOption, value, tempRoot, cockpitFolders, "dort liegt das echte Archiv");

    /// <summary>Gemeinsame Regel von <see cref="CatalogFolder"/> und <see cref="CockpitsFolder"/>: <see cref="TempOnlyPath"/>
    /// gegen <paramref name="tempRoot"/>, dann weder einer der <paramref name="cockpitFolders"/> noch darunter (ohne Rücksicht
    /// auf Groß/klein); <paramref name="why"/> steht in Klammern in der Meldung.</summary>
    private static string OutsideCockpitFolders(string option, string? value, string tempRoot, IReadOnlyList<string> cockpitFolders, string why)
    {
        ArgumentNullException.ThrowIfNull(cockpitFolders);
        var full = TempOnlyPath(option, value, "der Ordner", tempRoot);
        foreach (var folder in cockpitFolders)
        {
            if (ArtifactViewFolders.Normalize(folder) is not { } cockpit) continue;
            if (string.Equals(ArtifactViewFolders.Normalize(full), cockpit, StringComparison.OrdinalIgnoreCase)
                || ArtifactViewFolders.IsUnderTemp(full, cockpit))   // „echt unter“ gilt für jede Wurzel
                throw new LaunchOptionsException(
                    $"Bei der Option „{option}“ darf der Ordner nicht in einem Ordner des Cockpits liegen ({why}; nur für Rauchtests).");
        }
        return full;
    }

    /// <summary>Die Ordner des Cockpits: <c>%LOCALAPPDATA%\ClaudeCockpit</c> und <c>%APPDATA%\ClaudeCockpit</c> (ohne bekannten
    /// Ordner keiner).</summary>
    private static string[] CockpitFolders() =>
        [.. new[] { Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData }
            .Select(Environment.GetFolderPath)
            .Where(p => !string.IsNullOrEmpty(p))
            .Select(p => Path.Combine(p, "ClaudeCockpit"))];

    // Relativer Wert: gegen das Arbeitsverzeichnis des Cockpits (currentDirectory, wie für Claudes Start) auflösen;
    // unauflösbar bleibt er stehen, ClaudeHome weist ihn dann ab.
    private static string ResolveSource(string value, string currentDirectory)
    {
        if (Path.IsPathFullyQualified(value) || !Path.IsPathFullyQualified(currentDirectory)) return value;
        try
        {
            return Path.GetFullPath(value, currentDirectory);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException)
        {
            return value;
        }
    }
}

/// <summary>Ungültige Cockpit-Option beim Start; die Meldung ist deutsch und nennt die Option.</summary>
public sealed class LaunchOptionsException(string message) : Exception(message);
