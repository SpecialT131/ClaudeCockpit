// ConfigStore.cs – Pfad und Laden von config.json
// Stand: 2026-12-22
using System.Globalization;
using System.Security;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.SessionSwitch;
using ClaudeCockpit.Core.StartPage;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Config;

/// <summary>Ergebnis von <see cref="ConfigStore.Load"/>: gültige Einstellungen und deutsche Warnungen (je ein Satz).</summary>
public sealed record ConfigLoadResult(CockpitConfig Config, IReadOnlyList<string> Warnings);

public static class ConfigStore
{
    private const int MinFontSize = 6, MaxFontSize = 72;
    private const int MinScrollback = 0, MaxScrollback = 1_000_000;
    private const int MinSidebarWidth = 300, MaxSidebarWidth = 600;
    // Zeiten in Sekunden höchstens ein Tag: Größere Werte sind praktisch „nie“, und das sagt 0 schon, wo es erlaubt ist.
    private const int MaxSeconds = 86_400;
    // workflowIdleSeconds ab 1: 0 beendete einen Lauf ohne Fertig-Meldung sofort, sobald alle Agenten fertig sind.
    private const int MinWorkflowIdleSeconds = 1;
    // Kachelgröße des Agentenfensters in Pixeln.
    private const int MinTileWidth = 240, MaxTileWidth = 1000;
    private const int MinTileHeight = 120, MaxTileHeight = 800;
    // Automatik des Agentenfensters: Schwelle 0–100 Agenten (0 = nie über die
    // Zahl), Schließen nach 5–3600 s Ruhe, Bildschirmnummern 1–16.
    private const int MaxThresholdAgents = 100;
    private const int MinIdleCloseSeconds = 5, MaxIdleCloseSeconds = 3600;
    private const int MaxScreenNumber = 16;

    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary><c>&lt;appDataFolder&gt;\ClaudeCockpit\config.json</c>; <paramref name="appDataFolder"/> = <c>%APPDATA%</c> (Roaming).</summary>
    public static string DefaultPath(string appDataFolder) => Path.Combine(appDataFolder, "ClaudeCockpit", "config.json");

    public static ConfigLoadResult Load(string path)
    {
        string text;
        try
        {
            text = ReadAllText(path);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return new ConfigLoadResult(CockpitConfig.Default, []);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException
                                      or ArgumentException or SecurityException)
        {
            return Fallback($"Die Konfiguration „{path}“ konnte nicht gelesen werden ({ReadErrorReason(e)}); es gelten die Standardwerte.");
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(text, ParseOptions);
        }
        catch (JsonException e)
        {
            var line = e.LineNumber is { } n ? $" (Zeile {n + 1})" : "";
            return Fallback($"Die Konfiguration „{path}“ ist kein gültiges JSON{line}; es gelten die Standardwerte.");
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return Fallback($"Die Konfiguration „{path}“ enthält kein JSON-Objekt; es gelten die Standardwerte.");

            var r = new ValueReader(root, Path.GetFileName(path));
            var d = CockpitConfig.Default;
            var switchProjects = r.SessionSwitchProjectList("sessionSwitch.projects", out var switchProjectsValid);
            var reportPercent = r.Int("sessionSwitch.reportPercent", d.SessionSwitchReportPercent, 1, 95);
            r.SessionSwitchLevels(reportPercent, out var remindPercent, out var switchPercents);
            var config = new CockpitConfig
            {
                ClaudePath = r.OptionalText("claudePath"),
                FontFamily = r.Text("fontFamily", d.FontFamily),
                FontSize = r.Int("fontSize", d.FontSize, MinFontSize, MaxFontSize),
                Scrollback = r.Int("scrollback", d.Scrollback, MinScrollback, MaxScrollback),
                Renderer = r.OneOf("renderer", d.Renderer, "webgl", "dom"),
                Unicode11 = r.Bool("unicode11", d.Unicode11),
                EmulateWindowsTerminal = r.Bool("emulateWindowsTerminal", d.EmulateWindowsTerminal),
                UseBundledConpty = r.Bool("useBundledConpty", d.UseBundledConpty),
                DevTools = r.Bool("devTools", d.DevTools),
                Theme = r.OneOf("theme", d.Theme, [.. CockpitConfig.ThemeValues]),
                Language = r.OneOf("language", d.Language, [.. CockpitConfig.LanguageValues]),
                LinksFileAction = r.OneOf("links.fileAction", d.LinksFileAction, "editor", "explorer"),
                SidebarAutoOpen = r.Bool("sidebar.autoOpen", d.SidebarAutoOpen),
                SidebarAutoCloseSeconds = r.Int("sidebar.autoCloseSeconds", d.SidebarAutoCloseSeconds, 0, MaxSeconds),
                SidebarWidth = r.Int("sidebar.width", d.SidebarWidth, MinSidebarWidth, MaxSidebarWidth),
                AgentsCollapseDoneSeconds = r.Int("agents.collapseDoneSeconds", d.AgentsCollapseDoneSeconds, 0, MaxSeconds),
                AgentsMarkdown = r.Bool("agents.markdown", d.AgentsMarkdown),
                AgentWindowTileMinWidth = r.Int("agentWindow.tileMinWidth", d.AgentWindowTileMinWidth, MinTileWidth, MaxTileWidth),
                AgentWindowTileMinHeight = r.Int("agentWindow.tileMinHeight", d.AgentWindowTileMinHeight, MinTileHeight, MaxTileHeight),
                WorkflowIdleSeconds = r.Int("workflowIdleSeconds", d.WorkflowIdleSeconds, MinWorkflowIdleSeconds, MaxSeconds),
                SkipAgentTypes = r.TextList("skipAgentTypes", d.SkipAgentTypes),
                NotificationsPermission = r.Bool("notifications.permission", d.NotificationsPermission),
                NotificationsDone = r.Bool("notifications.done", d.NotificationsDone),
                NotificationsOnlyWhenUnfocused = r.Bool("notifications.onlyWhenUnfocused", d.NotificationsOnlyWhenUnfocused),
                MonitorThresholdAgents = r.IntOrOld("monitor.thresholdAgents", d.MonitorThresholdAgents, 0, MaxThresholdAgents, "auto"),
                MonitorOpenOnWorkflow = r.Bool("monitor.openOnWorkflow", d.MonitorOpenOnWorkflow),
                MonitorSingleScreen = r.OneOfOrOld("monitor.singleScreen", d.MonitorSingleScreen, ["beside", "background", "never"],
                                                   ("window", "beside"), ("sidebar", "beside")),
                MonitorScreen = r.Screen("monitor.screen", d.MonitorScreen, MaxScreenNumber),
                MonitorIdleCloseSeconds = r.Int("monitor.idleCloseSeconds", d.MonitorIdleCloseSeconds, MinIdleCloseSeconds, MaxIdleCloseSeconds),
                NotificationsError = r.Bool("notifications.error", d.NotificationsError),
                NotificationsWorkflow = r.Bool("notifications.workflow", d.NotificationsWorkflow),
                NotificationsWindows = r.Bool("notifications.windows", d.NotificationsWindows),
                ArchiveEnabled = r.Bool("archive.enabled", d.ArchiveEnabled),
                ArchiveFolder = r.OptionalText("archive.folder"),
                ArchiveProjects = r.ProjectList("archive.projects", d.ArchiveProjects),
                ArchiveSyncMinutes = r.Int("archive.syncMinutes", d.ArchiveSyncMinutes, CockpitConfig.MinArchiveSyncMinutes, CockpitConfig.MaxArchiveSyncMinutes),
                ArchiveFormerFolders = r.TextList("archive.formerFolders", d.ArchiveFormerFolders),
                TaskbarBadge = r.Bool("taskbar.badge", d.TaskbarBadge),
                TaskbarProgress = r.Bool("taskbar.progress", d.TaskbarProgress),
                TerminalProgramStatus = r.Bool("terminal.programStatus", d.TerminalProgramStatus),
                TerminalColorScheme = r.OneOf("terminal.colorScheme", d.TerminalColorScheme, [.. CockpitConfig.TerminalColorSchemeValues]),
                TerminalFocusView = r.Bool("terminal.focusView", d.TerminalFocusView),
                TerminalFocusViewHint = r.Bool("terminal.focusViewHint", d.TerminalFocusViewHint),
                EditorPreset = r.OneOf("editor.preset", d.EditorPreset, [.. CockpitConfig.EditorPresetValues]),
                EditorPath = r.OptionalText("editor.path"),
                EditorArgs = r.OptionalTextList("editor.args"),
                EditorAllowScriptLauncher = r.Bool("editor.allowScriptLauncher", d.EditorAllowScriptLauncher),
                EditorOpenOnEdit = r.OneOf("editor.openOnEdit", d.EditorOpenOnEdit, "off", "main", "all"),
                WorkfilesTrackReads = r.Bool("workfiles.trackReads", d.WorkfilesTrackReads),
                GitEnabled = r.Bool("git.enabled", d.GitEnabled),
                GitPath = r.OptionalText("git.path"),
                UsageStatusLine = r.OneOf("usage.statusLine", d.UsageStatusLine, "auto", "on", "off"),
                ArtifactsInApp = r.Bool("artifacts.inApp", d.ArtifactsInApp),
                ArtifactsProjectSort = r.OneOf("artifacts.projectSort", d.ArtifactsProjectSort, [.. CockpitConfig.ArtifactsProjectSortValues]),
                ArtifactsProjectOpen = r.Bool("artifacts.projectOpen", d.ArtifactsProjectOpen),
                TasksEnabled = r.Bool("tasks.enabled", d.TasksEnabled),
                TasksKeepRuns = r.Int("tasks.keepRuns", d.TasksKeepRuns, CockpitConfig.MinTasksKeepRuns, CockpitConfig.MaxTasksKeepRuns),
                NotificationsTasks = r.Bool("notifications.tasks", d.NotificationsTasks),
                SessionSwitchProjects = switchProjects,
                SessionSwitchProjectsValid = switchProjectsValid,
                SessionSwitchPrompt = r.SessionSwitchPromptText("sessionSwitch.prompt"),
                SessionSwitchMaxInRow = r.Int("sessionSwitch.maxInRow", d.SessionSwitchMaxInRow, 1, 20),
                SessionSwitchMinMinutes = r.Int("sessionSwitch.minMinutes", d.SessionSwitchMinMinutes, 1, 1440),
                SessionSwitchCountdownSeconds = r.Int("sessionSwitch.countdownSeconds", d.SessionSwitchCountdownSeconds, 0, 60),
                SessionSwitchQuietSeconds = r.Int("sessionSwitch.quietSeconds", d.SessionSwitchQuietSeconds, 2, 60),
                SessionSwitchReportPercent = reportPercent,
                SessionSwitchRemindPercent = remindPercent,
                SessionSwitchSwitchPercents = switchPercents,
                SessionSwitchOpenReportDays = r.Int("sessionSwitch.openReportDays", d.SessionSwitchOpenReportDays, 1, 90),
                NotificationsSessionSwitch = r.Bool("notifications.sessionSwitch", d.NotificationsSessionSwitch),
                UpdatesAutoCheck = r.Bool("updates.autoCheck", d.UpdatesAutoCheck),
                TasksMcp = r.Bool("tasks.mcp", d.TasksMcp),
                StatsMcp = r.Bool("stats.mcp", d.StatsMcp),
                GuideEnabled = r.Bool("guide.enabled", d.GuideEnabled),
                VoiceButtonMode = r.OneOf("voice.buttonMode", d.VoiceButtonMode, [.. CockpitConfig.VoiceButtonModeValues]),
                CentralListMode = r.OneOf("central.listMode", d.CentralListMode, [.. CockpitConfig.CentralListModeValues]),
                CentralPeriod = r.OneOf("central.period", d.CentralPeriod, [.. CockpitConfig.CentralPeriodValues]),
                CentralOnlyActive = r.Bool("central.onlyActive", d.CentralOnlyActive),
                CentralArtifactsSort = r.OneOf("central.artifactsSort", d.CentralArtifactsSort, [.. CockpitConfig.CentralArtifactsSortValues]),
                CentralAgentsPoll = r.ZeroOrInt("central.agentsPoll", d.CentralAgentsPoll, CockpitConfig.MinCentralAgentsPoll, CockpitConfig.MaxCentralAgentsPoll),
                CentralArtifactTabsUnloadMinutes = r.ZeroOrInt("central.artifactTabsUnloadMinutes", d.CentralArtifactTabsUnloadMinutes, CockpitConfig.MinCentralArtifactTabsUnloadMinutes, CockpitConfig.MaxCentralArtifactTabsUnloadMinutes),
            };
            return new ConfigLoadResult(config, r.Warnings);
        }
    }

    private static ConfigLoadResult Fallback(string warning) => new(CockpitConfig.Default, [warning]);

    /// <summary>Benannter Mutex, unter dem jedes Cockpit config.json schreibt.</summary>
    internal const string ConfigMutexName = @"Local\ClaudeCockpit.Config";

    /// <summary>So lange wartet ein Cockpit auf ein anderes, das gerade schreibt.</summary>
    private static readonly TimeSpan MutexWait = TimeSpan.FromSeconds(2);

    private const int MoveRetries = 3;
    private static readonly TimeSpan MoveRetryDelay = TimeSpan.FromMilliseconds(100);
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static ReadOnlySpan<byte> Utf8Bom => [0xEF, 0xBB, 0xBF];

    /// <summary>
    /// Setzt Werte (<c>"editor.preset"</c>, <c>"theme"</c> …) in der Datei <paramref name="path"/> (Ablauf im Kopf). null =
    /// gespeichert, sonst ein kurzer deutscher Grund ohne Pfad (für <c>HostTexts.EditorChoiceNotSaved</c> bzw.
    /// <c>HostTexts.ThemeNotSaved</c>). Wartet bis 2 s auf ein anderes Cockpit; nie auf dem UI-Thread aufrufen.
    /// </summary>
    public static string? SaveValues(string path, IReadOnlyList<KeyValuePair<string, string?>> values) =>
        SaveValues(path, values, MutexWait);

    /// <summary>Wie <see cref="SaveValues(string, IReadOnlyList{KeyValuePair{string, string}})"/> mit beliebigen JSON-Werten
    /// (Zahl, Objektliste wie <c>archive.projects</c>); Mutex, Probe und atomares Ersetzen gleich.</summary>
    public static string? SaveJsonValues(string path, IReadOnlyList<KeyValuePair<string, JsonNode?>> values) =>
        SaveJsonValues(path, values, MutexWait);

    /// <summary>Wie <see cref="SaveValues(string, IReadOnlyList{KeyValuePair{string, string}})"/> mit eigener Wartezeit (Tests
    /// mit vielen gleichzeitigen Schreibern).</summary>
    internal static string? SaveValues(string path, IReadOnlyList<KeyValuePair<string, string?>> values, TimeSpan mutexWait)
    {
        ArgumentNullException.ThrowIfNull(values);
        return SaveJsonValues(path, ToNodes(values), mutexWait);
    }

    private static KeyValuePair<string, JsonNode?>[] ToNodes(IReadOnlyList<KeyValuePair<string, string?>> values) =>
        [.. values.Select(v => new KeyValuePair<string, JsonNode?>(v.Key, v.Value is null ? null : JsonValue.Create(v.Value)))];

    /// <summary>Wie <see cref="SaveJsonValues(string, IReadOnlyList{KeyValuePair{string, JsonNode}})"/> mit eigener Wartezeit.</summary>
    internal static string? SaveJsonValues(string path, IReadOnlyList<KeyValuePair<string, JsonNode?>> values, TimeSpan mutexWait)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(values);
        var name = Path.GetFileName(path);
        return WithConfigMutex(name, mutexWait, () => SaveLocked(path, name, values));
    }

    /// <summary>
    /// Legt eine fehlende config.json als <c>{}</c> mit Zeilenende an (für <c>open-config</c>; Ablauf im Kopf). null = die
    /// Datei war da oder ist jetzt da, sonst ein kurzer deutscher Grund ohne Pfad (für <c>HostTexts.ConfigNotCreated</c>).
    /// Überschreibt nie. Wartet bis 2 s auf ein anderes Cockpit; nie auf dem UI-Thread aufrufen.
    /// </summary>
    public static string? EnsureFile(string path) => EnsureFile(path, MutexWait);

    /// <summary>Wie <see cref="EnsureFile(string)"/> mit eigener Wartezeit (Tests).</summary>
    internal static string? EnsureFile(string path, TimeSpan mutexWait)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (File.Exists(path)) return null;   // der Normalfall: nichts zu tun, auch kein Warten auf ein anderes Cockpit
        var name = Path.GetFileName(path);
        return WithConfigMutex(name, mutexWait, () => EnsureLocked(path, name));
    }

    /// <summary>
    /// Führt <paramref name="locked"/> unter dem Mutex <see cref="ConfigMutexName"/> aus (höchstens
    /// <paramref name="wait"/> warten; ein verlassener Mutex zählt als erworben; Freigabe auf demselben Thread, deshalb
    /// synchron). Ergebnis von <paramref name="locked"/>, sonst ein Grund (<paramref name="name"/> = Dateiname).
    /// </summary>
    private static string? WithConfigMutex(string name, TimeSpan wait, Func<string?> locked)
    {
        Mutex mutex;
        try
        {
            mutex = new Mutex(initiallyOwned: false, ConfigMutexName);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            return $"{name}: {ReadErrorReason(e)}";
        }

        using (mutex)
        {
            bool owned;
            try
            {
                owned = mutex.WaitOne(wait);
            }
            catch (AbandonedMutexException)
            {
                owned = true;   // ein Cockpit endete, während es schrieb; der Mutex gehört jetzt diesem Thread
            }
            if (!owned) return "ein anderes Cockpit schreibt gerade";
            try
            {
                return locked();
            }
            finally
            {
                mutex.ReleaseMutex();
            }
        }
    }

    private static string? EnsureLocked(string path, string name)
    {
        if (File.Exists(path)) return null;   // ein anderes Cockpit legte sie an, während dieses wartete
        var tmp = TempName(path);
        try
        {
            WriteTemp(path, tmp, bom: false, "{}\n"u8);
            File.Move(tmp, path, overwrite: false);
            return null;
        }
        catch (Exception e) when (IsFileError(e))
        {
            TryDelete(tmp);
            // Inzwischen da (ein Editor oder ein Cockpit ohne Mutex legte sie an): nichts überschrieben, das Ziel ist erreicht.
            return File.Exists(path) ? null : $"{name}: {ReadErrorReason(e)}";
        }
    }

    private static string? SaveLocked(string path, string name, IReadOnlyList<KeyValuePair<string, JsonNode?>> values)
    {
        // 1. Lesen; fehlt die Datei oder ihr Ordner, entsteht ein neues Objekt.
        byte[]? raw;
        try
        {
            raw = ReadAllBytes(path);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            raw = null;
        }
        catch (Exception e) when (IsFileError(e))
        {
            return $"{name}: {ReadErrorReason(e)}";
        }

        string? text = null;
        var bom = false;
        if (raw is not null)
        {
            if (raw is [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..]) return $"{name} ist nicht UTF-8";   // UTF-16/32 mit BOM
            bom = raw.AsSpan().StartsWith(Utf8Bom);
            var start = bom ? Utf8Bom.Length : 0;
            try
            {
                text = StrictUtf8.GetString(raw, start, raw.Length - start);
            }
            catch (DecoderFallbackException)
            {
                return $"{name} ist nicht UTF-8";
            }
        }

        // 2. Ändern und mit den Regeln von Load prüfen – erst dann schreiben.
        var updated = ConfigEdit.SetJsonValues(text, values);
        if (updated is null) return $"{name} ist kein JSON-Objekt";
        if (!ReadsBack(updated, values, name)) return $"{name}: die Änderung ließ sich nicht prüfen";

        // 3. Daneben schreiben, dann ersetzen (atomar auf demselben Laufwerk).
        var tmp = TempName(path);
        try
        {
            WriteTemp(path, tmp, bom, StrictUtf8.GetBytes(updated));
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    File.Move(tmp, path, overwrite: true);
                    return null;
                }
                catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && attempt < MoveRetries)
                {
                    Thread.Sleep(MoveRetryDelay);   // Virenscanner, Editor oder Indexdienst halten die Datei kurz
                }
            }
        }
        catch (Exception e) when (IsFileError(e))
        {
            TryDelete(tmp);
            return $"{name}: {ReadErrorReason(e)}";
        }
    }

    /// <summary>Die Probe: Der neue Text muss mit <see cref="ParseOptions"/> ein Objekt sein, und jeder Schlüssel liefert
    /// über denselben Weg wie <see cref="Load"/> den gesetzten Wert (bei mehrfach genannten den letzten).</summary>
    private static bool ReadsBack(string text, IReadOnlyList<KeyValuePair<string, JsonNode?>> values, string fileName)
    {
        try
        {
            using var doc = JsonDocument.Parse(text, ParseOptions);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            var reader = new ValueReader(doc.RootElement, fileName);
            foreach (var (key, expected) in values.GroupBy(v => v.Key, StringComparer.Ordinal).Select(g => g.Last()))
            {
                if (!reader.TryFind(key, out var value)) return false;
                var same = expected is null
                    ? value.ValueKind == JsonValueKind.Null
                    : JsonNode.DeepEquals(expected, JsonNode.Parse(value.GetRawText()));
                if (!same) return false;
            }
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Name der Datei, die neben <paramref name="path"/> entsteht: <c>config.json.&lt;Guid&gt;.tmp</c> (der
    /// <c>ConfigWatcher</c> ignoriert sie; eine Stelle für den Namen). Der Aufrufer erzeugt ihn vor dem <c>try</c>, damit
    /// <see cref="TryDelete"/> ihn auch nach einem Fehler in <see cref="WriteTemp"/> kennt.</summary>
    private static string TempName(string path) => path + "." + Guid.NewGuid().ToString("N") + ".tmp";

    /// <summary>Legt den Ordner von <paramref name="path"/> an und schreibt <paramref name="tmp"/> neu (CreateNew, ohne
    /// Mitleser), mit BOM falls verlangt, auf die Platte gespült. Das Ersetzen der Zieldatei bleibt beim Aufrufer.</summary>
    private static void WriteTemp(string path, string tmp, bool bom, ReadOnlySpan<byte> content)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        using var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        if (bom) stream.Write(Utf8Bom);
        stream.Write(content);
        stream.Flush(flushToDisk: true);
    }

    private static bool IsFileError(Exception e) =>
        e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or SecurityException;

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (IsFileError(e))
        {
            // bleibt liegen; ein späteres Speichern nimmt einen neuen Namen
        }
    }

    /// <summary>Rohe Bytes mit denselben Freigaben wie <see cref="ReadAllText"/>.</summary>
    private static byte[] ReadAllBytes(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    // de: Protokoll
    private const string ReadReasonNoAccess = "kein Zugriff";
    private const string ReadReasonLocked = "von einem anderen Programm gesperrt";

    /// <summary>Kurzer deutscher Grund ohne Pfad. ConfigStore teilt mit der Vorschau nur noch die Regel. Sonst
    /// Typ und HRESULT statt <see cref="Exception.Message"/>: Die Meldung ist je nach Windows-Sprache lokalisiert.
    /// <c>internal</c> für die Tests.</summary>
    internal static string ReadErrorReason(Exception e) =>
        FileErrors.IsNoAccess(e) ? ReadReasonNoAccess
        : FileErrors.IsLocked(e) ? ReadReasonLocked
        : string.Create(CultureInfo.InvariantCulture, $"Fehler {e.GetType().Name}, HRESULT 0x{e.HResult:X8}");

    /// <summary>
    /// Liest die Datei, während ein Editor sie offen hält: <c>FileShare.ReadWrite</c>, dazu
    /// <c>FileShare.Delete</c>, damit ein Editor sie beim Speichern ersetzen darf. BOM (UTF-8/UTF-16)
    /// wird erkannt, sonst UTF-8.
    /// </summary>
    private static string ReadAllText(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// Liest einzelne Schlüssel mit Typprüfung; ungültig → Standardwert und Warnung. Schlüssel mit Punkt
    /// (<c>links.fileAction</c>) liegen in einem Unterobjekt; ist der Abschnitt kein Objekt, gibt es
    /// eine Warnung je Abschnitt und Standardwerte für alle seine Schlüssel.
    /// </summary>
    private sealed class ValueReader(JsonElement root, string fileName)
    {
        private readonly Dictionary<string, JsonElement?> _sections = new(StringComparer.Ordinal);

        public List<string> Warnings { get; } = [];

        /// <summary>Text oder <c>null</c>; leer bzw. nur Leerraum gilt als <c>null</c> (wie fehlend).</summary>
        public string? OptionalText(string key)
        {
            if (!TryFind(key, out var v) || v.ValueKind == JsonValueKind.Null) return null;
            if (v.TryGetString(out var s))
                return string.IsNullOrWhiteSpace(s) ? null : s;
            Invalid(key, v, "Text oder null", "null");
            return null;
        }

        public string Text(string key, string fallback)
        {
            if (!TryFind(key, out var v)) return fallback;
            if (v.TryGetString(out var s) && !string.IsNullOrWhiteSpace(s)) return s;
            Invalid(key, v, "nicht leerer Text", Quote(fallback));
            return fallback;
        }

        public int Int(string key, int fallback, int min, int max) =>
            TryFind(key, out var v) ? IntValue(key, v, fallback, min, max) : fallback;

        /// <summary>
        /// Wie <see cref="Int"/>; dazu ein entfallener Text (<paramref name="old"/>, genaue Schreibweise), der still als
        /// <paramref name="fallback"/> gilt, damit alte Dateien ohne Hinweis gültig bleiben. Die Warnung nennt ihn nicht als
        /// erlaubt.
        /// </summary>
        public int IntOrOld(string key, int fallback, int min, int max, string old)
        {
            if (!TryFind(key, out var v)) return fallback;
            if (v.TryGetString(out var s) && string.Equals(s, old, StringComparison.Ordinal)) return fallback;
            return IntValue(key, v, fallback, min, max);
        }

        /// <summary>
        /// Ganze Zahl <c>0</c> (aus) oder von <paramref name="min"/> bis <paramref name="max"/>; sonst Standardwert und Warnung,
        /// die beide Möglichkeiten nennt, kein Klemmen.
        /// </summary>
        public int ZeroOrInt(string key, int fallback, int min, int max)
        {
            if (!TryFind(key, out var v)) return fallback;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) && (n == 0 || (n >= min && n <= max))) return n;
            Invalid(key, v, $"0 oder ganze Zahl von {Num(min)} bis {Num(max)}", Num(fallback));
            return fallback;
        }

        private int IntValue(string key, JsonElement v, int fallback, int min, int max)
        {
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) && n >= min && n <= max) return n;
            Invalid(key, v, $"ganze Zahl von {Num(min)} bis {Num(max)}", Num(fallback));
            return fallback;
        }

        public bool Bool(string key, bool fallback)
        {
            if (!TryFind(key, out var v)) return fallback;
            if (v.ValueKind is JsonValueKind.True or JsonValueKind.False) return v.GetBoolean();
            Invalid(key, v, "true oder false", fallback ? "true" : "false");
            return fallback;
        }

        /// <summary>Einer der erlaubten Texte, genaue Schreibweise (<c>"WebGL"</c> ist ungültig).</summary>
        public string OneOf(string key, string fallback, params string[] allowed)
        {
            if (!TryFind(key, out var v)) return fallback;
            if (v.TryGetString(out var s) && allowed.Contains(s, StringComparer.Ordinal))
                return s;
            Invalid(key, v, Choice(allowed), Quote(fallback));
            return fallback;
        }

        /// <summary>
        /// Wie <see cref="OneOf"/>; dazu entfallene Texte (genaue Schreibweise), die still auf einen erlaubten Wert abbilden,
        /// damit alte Dateien ohne Hinweis gültig bleiben. Die Warnung nennt sie nicht als erlaubt.
        /// </summary>
        public string OneOfOrOld(string key, string fallback, string[] allowed, params (string Old, string Value)[] old)
        {
            if (!TryFind(key, out var v)) return fallback;
            if (v.TryGetString(out var s))
            {
                if (allowed.Contains(s, StringComparer.Ordinal)) return s;
                foreach (var (o, value) in old)
                    if (string.Equals(s, o, StringComparison.Ordinal)) return value;
            }
            Invalid(key, v, Choice(allowed), Quote(fallback));
            return fallback;
        }

        /// <summary>
        /// Bildschirm: <c>"auto"</c> oder <c>"primary"</c> (genaue Schreibweise)
        /// oder eine Nummer von 1 bis <paramref name="maxScreen"/> – als JSON-Zahl oder als Text aus ASCII-Ziffern ohne
        /// Vorzeichen, Leerraum und führende Null. Geliefert als Text (<c>2</c> und <c>"2"</c> → <c>"2"</c>).
        /// </summary>
        public string Screen(string key, string fallback, int maxScreen)
        {
            if (!TryFind(key, out var v)) return fallback;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) && n >= 1 && n <= maxScreen) return Num(n);
            if (v.TryGetString(out var s))
            {
                if (s is "auto" or "primary") return s;
                if (s.Length is > 0 and <= 9 && s[0] != '0' && s.All(char.IsAsciiDigit)
                    && int.Parse(s, NumberStyles.None, CultureInfo.InvariantCulture) <= maxScreen)
                    return s;
            }
            Invalid(key, v, $"„auto“, „primary“ oder ganze Zahl von 1 bis {Num(maxScreen)}", Quote(fallback));
            return fallback;
        }

        /// <summary>
        /// JSON-Array aus nicht leeren Texten (je Element streng über <c>TryGetString</c>, nicht nur Leerraum); ein leeres
        /// Array ist erlaubt. Ein einziges ungültiges Element macht die ganze Liste ungültig: Standardwert und Warnung.
        /// </summary>
        public IReadOnlyList<string> TextList(string key, IReadOnlyList<string> fallback)
        {
            if (!TryFind(key, out var v)) return fallback;
            if (Texts(v) is { } items) return items;
            Invalid(key, v, "Liste nicht leerer Texte", JsonList(fallback));
            return fallback;
        }
        /// <summary>
        /// JSON-Array aus Objekten mit den nicht leeren Texten <c>path</c> und <c>folder</c> (je streng über
        /// <c>TryGetString</c>); leer erlaubt. Ein ungültiges Element macht die ganze Liste ungültig: Standardwert und Warnung.
        /// Die Pfade selbst prüft erst <c>ArchiveLocations</c>.
        /// </summary>
        public IReadOnlyList<ArchiveProject> ProjectList(string key, IReadOnlyList<ArchiveProject> fallback)
        {
            if (!TryFind(key, out var v)) return fallback;
            if (v.ValueKind == JsonValueKind.Array)
            {
                var items = new List<ArchiveProject>(v.GetArrayLength());
                foreach (var item in v.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object
                        || !item.TryGet("path", out var p) || !p.TryGetString(out var path) || string.IsNullOrWhiteSpace(path)
                        || !item.TryGet("folder", out var f) || !f.TryGetString(out var folder) || string.IsNullOrWhiteSpace(folder))
                    {
                        items = null;
                        break;
                    }
                    items.Add(new ArchiveProject(path, folder));
                }
                if (items is not null) return items;
            }
            Invalid(key, v, "Liste von Objekten mit nicht leerem path und folder", "die leere Liste");
            return fallback;
        }

        /// <summary>
        /// <c>sessionSwitch.projects</c>: JSON-Array aus Objekten mit nicht leerem <c>path</c> (streng über <c>TryGetString</c>),
        /// optional <c>auto</c>, <c>routine</c>, <c>ownRoutine</c> (nur echte Booleans, fehlt = false) und <c>folder</c>
        /// (nicht leerer Text). Ein ungültiges Element macht die Liste ungültig: leere Liste, Warnung und
        /// <paramref name="valid"/> = false. Doppelte Pfade: das erste Element gilt.
        /// </summary>
        public IReadOnlyList<SessionSwitchProject> SessionSwitchProjectList(string key, out bool valid)
        {
            valid = true;
            if (!TryFind(key, out var v)) return [];
            if (v.ValueKind == JsonValueKind.Array)
            {
                var items = new List<SessionSwitchProject>(v.GetArrayLength());
                foreach (var item in v.EnumerateArray())
                {
                    string? folder = null;
                    if (item.ValueKind != JsonValueKind.Object
                        || !item.TryGet("path", out var p) || !p.TryGetString(out var path) || string.IsNullOrWhiteSpace(path)
                        || !OptionalFlag(item, "auto", out var auto) || !OptionalFlag(item, "routine", out var routine)
                        || !OptionalFlag(item, "ownRoutine", out var own)
                        || (item.TryGet("folder", out var f) && (!f.TryGetString(out folder) || string.IsNullOrWhiteSpace(folder))))
                    {
                        items = null;
                        break;
                    }
                    if (!items.Any(x => RecentFolders.SamePath(x.Path, path)))
                        items.Add(new SessionSwitchProject(path, auto, routine, own, folder));
                }
                if (items is not null) return items;
            }
            Invalid(key, v, "Liste von Objekten mit nicht leerem path, optional auto, routine, ownRoutine (true oder false) und folder (nicht leerer Text)",
                "die leere Liste");
            valid = false;
            return [];
        }

        /// <summary>
        /// <c>sessionSwitch.switchPercents</c> und <c>sessionSwitch.remindPercent</c>. Reihenfolge: zuerst die
        /// Wechselstufen (1–5 ganze Zahlen von <paramref name="report"/> bis 95, streng aufsteigend), dann die Erinnerung (ganze Zahl
        /// von <paramref name="report"/> bis 95, ungültig: nur dieser Schlüssel Standard mit Warnung; liegt eine gültige Erinnerung nicht unter der ersten geltenden Stufe, beide Standard mit eigener Warnung). Standard bei
        /// <paramref name="report"/> bis 35: 35 und 40, 45; darüber <paramref name="report"/> und <c>report+5</c>, <c>report+10</c> (höchstens 95,
        /// ohne Doppelte). Der abgeleitete Wert der Erinnerung liegt nie hinter der ersten Stufe. Warnung nur für gesetzte ungültige Werte.
        /// </summary>
        public void SessionSwitchLevels(int report, out int remind, out IReadOnlyList<int> switches)
        {
            var defaultSwitches = report <= 35
                ? new List<int> { 40, 45 }
                : new[] { Math.Min(report + 5, 95), Math.Min(report + 10, 95) }.Distinct().ToList();
            var defaultRemind = report <= 35 ? 35 : report;
            var allowed = $"ganze Zahl von {Num(report)} bis 95";

            const string switchKey = "sessionSwitch.switchPercents";
            List<int>? setSwitches = null;
            if (TryFind(switchKey, out var sv))
            {
                setSwitches = SwitchLevelList(sv, report);
                if (setSwitches is null)
                    Invalid(switchKey, sv, $"Liste von 1 bis 5 streng aufsteigenden Zahlen, je {allowed}", $"[{string.Join(", ", defaultSwitches)}]");
            }
            var actual = setSwitches ?? defaultSwitches;

            const string remindKey = "sessionSwitch.remindPercent";
            int? setRemind = null;
            if (TryFind(remindKey, out var rv))
            {
                if (rv.ValueKind == JsonValueKind.Number && rv.TryGetInt32(out var n) && n >= report && n <= 95) setRemind = n;
                else Invalid(remindKey, rv, allowed, Num(Math.Min(defaultRemind, actual[0])));
            }

            if (setRemind is { } sr && sr >= actual[0])
            {
                Warnings.Add($"{fileName}: „{remindKey}“ = {Num(sr)} liegt nicht unter der ersten Wechselstufe {Num(actual[0])} („{switchKey}“); "
                             + $"es gelten die Standardwerte {Num(Math.Min(defaultRemind, defaultSwitches[0]))} und [{string.Join(", ", defaultSwitches)}].");
                remind = Math.Min(defaultRemind, defaultSwitches[0]);
                switches = defaultSwitches;
                return;
            }
            remind = setRemind ?? Math.Min(defaultRemind, actual[0]);
            switches = actual;
        }

        private static List<int>? SwitchLevelList(JsonElement v, int report)
        {
            if (v.ValueKind != JsonValueKind.Array) return null;
            var count = v.GetArrayLength();
            if (count is < 1 or > 5) return null;
            var items = new List<int>(count);
            foreach (var item in v.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out var n) || n < report || n > 95) return null;
                if (items.Count > 0 && n <= items[^1]) return null;
                items.Add(n);
            }
            return items;
        }

        private static bool OptionalFlag(JsonElement item, string name, out bool value)
        {
            value = false;
            if (!item.TryGet(name, out var v)) return true;
            if (v.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return false;
            value = v.GetBoolean();
            return true;
        }

        /// <summary>
        /// <c>sessionSwitch.prompt</c>: fehlt oder <c>null</c> → <c>null</c> ohne Warnung; sonst nur ein Text nach
        /// <c>SessionSwitchPrompt.IsValid</c>, alles andere → <c>null</c> und Warnung (den Text nennt sie nicht).
        /// </summary>
        public string? SessionSwitchPromptText(string key)
        {
            if (!TryFind(key, out var v) || v.ValueKind == JsonValueKind.Null) return null;
            if (v.TryGetString(out var s) && SessionSwitchPrompt.IsValid(s)) return s;
            Warnings.Add($"{fileName}: „{key}“ ist ungültig (erlaubt: null oder ein Text mit 1 bis {SessionSwitchPrompt.MaxLength} Zeichen in einer Zeile ohne Steuerzeichen, "
                         + "der mit einem Buchstaben oder einer Ziffer beginnt); es gilt der Standardwert null.");
            return null;
        }


        /// <summary>
        /// <c>null</c> oder ein JSON-Array mit mindestens einem Element aus nicht leeren Texten (je Element streng wie bei
        /// <see cref="TextList"/>); fehlt der Schlüssel oder ist er <c>null</c>, gilt <c>null</c> ohne Warnung. Alles andere
        /// (auch ein leeres Array) → <c>null</c> und Warnung.
        /// </summary>
        public IReadOnlyList<string>? OptionalTextList(string key)
        {
            if (!TryFind(key, out var v) || v.ValueKind == JsonValueKind.Null) return null;
            if (Texts(v) is { Count: > 0 } items) return items;
            Invalid(key, v, "null oder Liste mit mindestens einem nicht leeren Text", "null");
            return null;
        }

        /// <summary>Elemente eines JSON-Arrays, wenn jedes ein nicht leerer Text ist (streng über <c>TryGetString</c>,
        /// nicht nur Leerraum); sonst (kein Array, ein ungültiges Element) null.</summary>
        private static List<string>? Texts(JsonElement v)
        {
            if (v.ValueKind != JsonValueKind.Array) return null;
            var items = new List<string>(v.GetArrayLength());
            foreach (var item in v.EnumerateArray())
            {
                if (!item.TryGetString(out var s) || string.IsNullOrWhiteSpace(s)) return null;
                items.Add(s);
            }
            return items;
        }

        /// <summary>Wert eines Schlüssels (Abschnitt am ersten Punkt); auch für die Probe von SaveValues.</summary>
        public bool TryFind(string key, out JsonElement value)
        {
            var dot = key.IndexOf('.');
            if (dot < 0) return root.TryGet(key, out value);
            value = default;
            return Section(key[..dot]) is { } section && section.TryGet(key[(dot + 1)..], out value);
        }

        private JsonElement? Section(string name)
        {
            if (_sections.TryGetValue(name, out var known)) return known;
            JsonElement? result = null;
            if (root.TryGet(name, out var v))
            {
                if (v.ValueKind == JsonValueKind.Object) result = v;
                else Warnings.Add($"{fileName}: „{name}“ = {Raw(v)} ist ungültig (erlaubt: Objekt); es gelten die Standardwerte für „{name}.…“.");
            }
            _sections[name] = result;   // je Abschnitt höchstens eine Warnung
            return result;
        }

        private void Invalid(string key, JsonElement v, string allowed, string fallback) =>
            Warnings.Add($"{fileName}: „{key}“ = {Raw(v)} ist ungültig (erlaubt: {allowed}); es gilt der Standardwert {fallback}.");

        private static string Raw(JsonElement v) => TextUtil.Clip(v.GetRawText(), 40);

        private static string Quote(string s) => $"„{s}“";

        /// <summary>Liste als kompaktes JSON für den Hinweis (<c>["statusline-setup"]</c>; Standard-Encoder, der
        /// einzige Standardwert ist ASCII).</summary>
        private static string JsonList(IReadOnlyList<string> items) => JsonSerializer.Serialize(items);

        private static string Num(int n) => n.ToString(CultureInfo.InvariantCulture);

        private static string Choice(string[] allowed) => allowed.Length == 1
            ? Quote(allowed[0])
            : string.Join(", ", allowed[..^1].Select(Quote)) + " oder " + Quote(allowed[^1]);
    }
}
