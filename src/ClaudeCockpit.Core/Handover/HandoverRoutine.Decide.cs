// Stand: 2026-12-21
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.SessionSwitch;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Handover;

public static partial class HandoverRoutine
{
    private const string SessionStartEvent = "SessionStart";
    private const string UserPromptSubmitEvent = "UserPromptSubmit";
    private const string PostToolUseEvent = "PostToolUse";
    private const string SourceStartup = "startup";
    private const string SourceClear = "clear";
    private const string SourceCompact = "compact";
    private const string AskedReport = "report";
    private const string AskedRemind = "remind";
    private const string AskedSwitchPrefix = "switch:";
    private const string ReportExtension = ".md";
    private const string SnapshotSuffix = "-snapshot.md";
    private const string FileNameTime = "yyyy-MM-dd_HHmm";
    private const string WrittenAtFormat = "yyyy-MM-dd HH:mm";
    private const int SessionKeyLength = 8;

    /// <summary>
    /// Entscheidet über einen Hook-Aufruf: Text für Claude (<c>null</c> = stumm), neuer Zustand und Code fürs Protokoll. Rein; <paramref name="listFiles"/> höchstens einmal und nur, wenn ein Hinweis es braucht.
    /// </summary>
    public static HandoverDecision Decide(HandoverInput input, RoutineFile routine, HandoverState state, DateTimeOffset now,
        Func<IReadOnlyList<HandoverFileInfo>> listFiles)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(routine);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(listFiles);

        if (!routine.Routine) return Silent(state, HandoverCodes.Off);
        if (input.AgentId is not null) return Silent(state, HandoverCodes.Agent);
        if (!IsValidSessionId(input.SessionId)) return Silent(state, HandoverCodes.NoSession);
        if (routine.Folder is null) return Silent(state, HandoverCodes.NoFolder);

        var run = new Run(routine, UrlPolicy.CheckLocalPath(routine.ProjectRoot), input.SessionId, routine.Folder, now, listFiles);
        return input.EventName switch
        {
            SessionStartEvent => run.SessionStart(input.Source, state),
            UserPromptSubmitEvent => run.Levels(state, prompt: true),
            PostToolUseEvent => run.Levels(state, prompt: false),
            _ => Silent(state, HandoverCodes.Ignored),
        };
    }

    /// <summary>Längste gültige Sitzungskennung.</summary>
    public const int MaxSessionIdLength = 64;

    public static bool IsValidSessionId([NotNullWhen(true)] string? sessionId)
    {
        if (string.IsNullOrEmpty(sessionId) || sessionId.Length > MaxSessionIdLength) return false;
        foreach (var c in sessionId)
            if (!char.IsAsciiLetterOrDigit(c) && c != '-') return false;
        return true;
    }

    private static HandoverDecision Silent(HandoverState state, string code) => new(null, state, code);

    private static string SwitchKey(int level) => AskedSwitchPrefix + level.ToString(CultureInfo.InvariantCulture);

    /// <summary>Feste Reihenfolge: report, remind, switch:NN nach Zahl aufsteigend, Unbekanntes zuletzt.</summary>
    private static IReadOnlyList<string> Ordered(IEnumerable<string> asked) =>
        asked.Distinct(StringComparer.Ordinal).OrderBy(Rank).ThenBy(SwitchNumber).ToList();

    private static int Rank(string asked) => asked switch
    {
        AskedReport => 0,
        AskedRemind => 1,
        _ => SwitchNumber(asked) >= 0 ? 2 : 3,
    };

    private static int SwitchNumber(string asked) =>
        asked.StartsWith(AskedSwitchPrefix, StringComparison.Ordinal)
        && int.TryParse(asked.AsSpan(AskedSwitchPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1;

    /// <summary>
    /// Ein Aufruf von <see cref="Decide"/> nach den stummen Gründen: Sitzung, Ordner, geprüfte Projektwurzel
    /// (<c>null</c> = Pfade absolut), Uhr und die einmal gelesene Dateiliste.
    /// </summary>
    private sealed class Run(RoutineFile routine, string? root, string sessionId, string folder, DateTimeOffset now,
        Func<IReadOnlyList<HandoverFileInfo>> listFiles)
    {
        private IReadOnlyList<HandoverFileInfo>? _files;

        private long NowMs => now.ToUnixTimeMilliseconds();

        private string SessionKey => sessionId.Length > SessionKeyLength ? sessionId[..SessionKeyLength] : sessionId;

        private IReadOnlyList<HandoverFileInfo> Files => _files ??= listFiles() ?? [];

        public HandoverDecision SessionStart(string? source, HandoverState state)
        {
            var texts = HandoverTexts.Current;
            switch (source)
            {
                case SourceCompact:
                {
                    // Neuer Zyklus: frühere Berichte und Marken zählen nicht; die Sperre hält veraltete Prozente zurück.
                    var path = RequestedPath();
                    var fresh = new HandoverSessionState(sessionId, NowMs, [AskedReport], path, null, WaitLow: true);
                    return new HandoverDecision(texts.Compact(path, TemplatePath()), state.With(fresh), HandoverCodes.Compact);
                }
                case SourceStartup:
                case SourceClear:
                {
                    var next = state.With(new HandoverSessionState(sessionId, NowMs, [], null, null, WaitLow: false));
                    if (LatestOpenReport() is not { } file) return new HandoverDecision(null, next, HandoverCodes.NoReport);
                    // Schreibzeit in der Ortszeit des Programms, invariant.
                    var writtenAt = file.Modified.ToLocalTime().ToString(WrittenAtFormat, CultureInfo.InvariantCulture);
                    return new HandoverDecision(texts.Pointer(DisplayPath(file.Name), writtenAt), next, HandoverCodes.Pointer);
                }
                default:
                    return Silent(state, HandoverCodes.Ignored);
            }
        }

        public HandoverDecision Levels(HandoverState state, bool prompt)
        {
            if (routine.Context is not { } context || context.Session != sessionId) return Silent(state, HandoverCodes.NoContext);
            var levels = routine.Levels;
            var p = context.Percent;
            int? firstSwitch = levels.Switch.Count > 0 ? levels.Switch.Min() : null;

            // Fehlt die Sitzung im Zustand: normaler Ablauf ohne Sperre, jeder Bericht der Sitzung zählt.
            var s = state.For(sessionId) ?? new HandoverSessionState(sessionId, 0, [], null, null, false);
            var changed = false;
            if (s.WaitLow)
            {
                var lowest = Math.Min(levels.Report, levels.Remind);
                if (firstSwitch is { } f) lowest = Math.Min(lowest, f);
                if (p >= lowest) return Silent(state, HandoverCodes.None);
                s = s with { WaitLow = false };
                changed = true;
            }

            var reached = new List<string>();
            if (p >= levels.Report) reached.Add(AskedReport);
            if (p >= levels.Remind) reached.Add(AskedRemind);
            var newSwitch = -1;
            foreach (var level in levels.Switch)
            {
                if (level > p) continue;
                var key = SwitchKey(level);
                reached.Add(key);
                if (!s.Asked.Contains(key) && level > newSwitch) newSwitch = level;
            }
            var fresh = reached.Where(r => !s.Asked.Contains(r)).ToList();
            var texts = HandoverTexts.Current;

            if (fresh.Count == 0)
            {
                if (prompt && firstSwitch is { } first && p >= first
                    && (s.LastLineMs is not { } last || NowMs - last >= (long)LineInterval.TotalMilliseconds))
                {
                    var linePath = SessionPath(ref s);
                    s = s with { LastLineMs = NowMs };
                    return new HandoverDecision(texts.Line(p, linePath, HandoverMark.Line(sessionId)), state.With(s), HandoverCodes.Line);
                }
                return changed ? new HandoverDecision(null, state.With(s), HandoverCodes.None) : Silent(state, HandoverCodes.None);
            }

            s = s with { Asked = Ordered(s.Asked.Concat(reached)) };
            if (newSwitch >= 0)
            {
                var switchPath = SessionPath(ref s);
                s = s with { LastLineMs = NowMs };
                var text = texts.Switch(p, newSwitch, switchPath, HandoverMark.Line(sessionId), routine.Auto);
                return new HandoverDecision(text, state.With(s), HandoverCodes.Switch);
            }

            // report oder remind: liegt im Zyklus schon ein Bericht der Sitzung, entfällt der Hinweis; Asked führt die Stufen trotzdem.
            if (SessionReport(s.CycleStartMs) is not null) return new HandoverDecision(null, state.With(s), HandoverCodes.None);
            var path = s.ReportPath ?? RequestedPath();
            s = s with { ReportPath = path };
            return fresh.Contains(AskedReport)
                ? new HandoverDecision(texts.Report(p, levels.Report, path, TemplatePath()), state.With(s), HandoverCodes.Report)
                : new HandoverDecision(texts.Remind(p, levels.Remind, path), state.With(s), HandoverCodes.Remind);
        }

        /// <summary>Pfad für Wechselbitte und Zeile: vorhandener Bericht der Sitzung im Zyklus, sonst ReportPath.</summary>
        private string SessionPath(ref HandoverSessionState s)
        {
            if (SessionReport(s.CycleStartMs) is { } file) return DisplayPath(file.Name);
            var path = s.ReportPath ?? RequestedPath();
            s = s with { ReportPath = path };
            return path;
        }

        /// <summary>Jüngste Datei „…-‹sid8›.md“ mit Änderungszeit ab <paramref name="cycleStartMs"/> (Regel 4).</summary>
        private HandoverFileInfo? SessionReport(long cycleStartMs)
        {
            var suffix = "-" + SessionKey + ReportExtension;
            HandoverFileInfo? best = null;
            foreach (var f in Files)
            {
                if (!f.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) || f.Modified.ToUnixTimeMilliseconds() < cycleStartMs) continue;
                if (best is null || f.Modified > best.Modified) best = f;
            }
            return best;
        }

        /// <summary>Neuester offener Bericht: *.md außer der Vorlage und *-snapshot.md, höchstens openReportDays alt.</summary>
        private HandoverFileInfo? LatestOpenReport()
        {
            HandoverFileInfo? best = null;
            foreach (var f in Files)
            {
                if (!f.Name.EndsWith(ReportExtension, StringComparison.OrdinalIgnoreCase)
                    || f.Name.Equals(HandoverDefaults.TemplateName, StringComparison.OrdinalIgnoreCase)
                    || f.Name.EndsWith(SnapshotSuffix, StringComparison.OrdinalIgnoreCase)
                    || (now - f.Modified).TotalDays > routine.OpenReportDays) continue;
                if (best is null || f.Modified > best.Modified) best = f;
            }
            return best;
        }

        /// <summary>Angeforderter Pfad aus der Uhr ohne Umrechnung in die Ortszeit des Rechners.</summary>
        private string RequestedPath() =>
            DisplayPath(now.ToString(FileNameTime, CultureInfo.InvariantCulture) + "-" + SessionKey + ReportExtension);

        private string? TemplatePath() => routine.Template is { } t ? Display(t) : null;

        private string DisplayPath(string fileName) => Display(Path.Combine(folder, fileName));

        /// <summary>Relativ zum Projekt mit „/“; liegt der Pfad nicht darunter (oder ist ein Pfad ungültig), absolut wie übergeben.</summary>
        private string Display(string fullPath) =>
            root is not null && UrlPolicy.CheckLocalPath(fullPath) is { } checkedPath && SessionPaths.Relative(checkedPath, root) is { } rel
                ? rel.Replace('\\', '/')
                : fullPath;
    }
}
