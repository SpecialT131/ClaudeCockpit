// StatsHintFeed.cs – Stand der Hinweise im Ausgang des Dienstes „Statistik“
// Zweck: Der Rückruf des Relays im Dienst (StatsService.Hints.cs) hält hier den zuletzt gesendeten Bericht, die Liste der gesehenen
//        Hinweise (StatsHintSeen) und die letzte verarbeitete Handlung und baut daraus die Zeile central-stats-hints.
//   - Entered: Eintritt in den Bereich – checkedAt null („wird geprüft …“), Meldungen und Projekte gehen leer hinaus, gesehene bleiben.
//     Jeder Eintritt hat eine Nummer: ein Bericht oder Fehler mit einer anderen (er begann vor dem Eintritt) fällt weg.
//   - Checked: der Bericht einer Gegenprobe. firstPass = in diesem Prozess war noch kein Durchgang fertig oder die Übersicht meldet
//     es: dann fehlen die Meldungen mit scope = state (ein überholter Stand könnte als jüngster gelten), und gone ist immer false.
//     Meldungen mit einem Schlüssel über 4096 Zeichen fallen weg (die Seite könnte sie nie als gesehen melden, der Parser verwürfe alles).
//     War die Liste der gesehenen bisher nur gesperrt, liest Checked sie nach; bis dahin meldet die Zeile ok (nichts liegt beiseite).
//   - Failed: failed = true mit dem letzten Stand; der nächste Bericht und der nächste Eintritt nehmen es zurück.
//   - gone: das Projekt steht nicht in stats.db und sein Ordner fehlt unter ‹claudeRoot›\projects (folders = alle Ordner dort;
//     null = nicht lesbar, dann nie), nie ohne Gegenprobe seit dem Eintritt und nie für „Alle Projekte“. p = Stelle in projects ohne
//     Groß/Klein, sonst −1 („Alle Projekte“, nicht mehr vorhanden, nicht gezählt, wird geprüft); dir und cwd nennt jeder Eintrag selbst.
//   - Act: „gesehen“ nur zu Schlüsseln des letzten Berichts, mit der gezeigten Stufe und dem Ordner des Projekts daraus;
//     „wieder zeigen“ nur zu vorhandenen Einträgen. ack = Nummer der letzten verarbeiteten Handlung, auch wenn sie nichts änderte.
//   - Line: die Zeile, wenn sie sich geändert hat oder always (nach einem Eintritt und nach jeder Handlung).
// Stand: 2026-12-01
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Stats;

/// <summary>Ein gesehener Eintrag, wie er hinausgeht: <paramref name="P"/> Stelle in <see cref="HintsOut.Projects"/> oder −1,
/// <paramref name="Gone"/> = Projekt nicht mehr vorhanden.</summary>
public sealed record HintSeenOut(HintSeenEntry Entry, int P, bool Gone);

/// <summary>Inhalt von <c>central-stats-hints</c>. <paramref name="CheckedAt"/> null = wird geprüft; <paramref name="List"/> ok | newer |
/// unreadable | saveFailed; <paramref name="Ack"/> = letzte verarbeitete Handlung (0 = keine).</summary>
public sealed record HintsOut(DateTimeOffset? CheckedAt, bool Failed, string List, long Ack, DateOnly RecentFrom,
    IReadOnlyList<HintProject> Projects, IReadOnlyList<HintItem> Items, IReadOnlyList<HintSeenOut> Seen, bool FirstPass);

/// <summary>Ergebnis einer Handlung: nichts zu tun, gespeichert, nicht gespeichert.</summary>
public enum HintActed { Nothing, Saved, Failed }

public sealed class StatsHintFeed
{
    private const string StateScope = "state";

    private readonly StatsHintSeen _seen;
    private long _entry;
    private DateOnly _recentFrom;
    private HintReport? _report;            // zuletzt gesendeter Bericht (im ersten Durchgang ohne Stände)
    private HashSet<string>? _folders;      // Ordner unter ‹claudeRoot›\projects bei seiner Gegenprobe; null = nicht lesbar
    private DateTimeOffset? _checkedAt;
    private bool _failed;
    private bool _firstPass = true;
    private long _ack;
    private string? _line;                  // zuletzt gesendete Zeile

    public StatsHintFeed(StatsHintSeen seen) => _seen = seen ?? throw new ArgumentNullException(nameof(seen));

    /// <summary>Warnungen des letzten Berichts (was hinausgeht).</summary>
    public int Warnings => _report?.Items.Count(i => i.Level == "warn") ?? 0;

    /// <summary>Hinweise des letzten Berichts (was hinausgeht).</summary>
    public int Infos => _report?.Items.Count(i => i.Level != "warn") ?? 0;

    /// <summary>Zahl der gesehenen Einträge.</summary>
    public int Entries => _seen.Entries.Count;

    /// <summary>Zustand der Liste der gesehenen Hinweise.</summary>
    public HintSeenState ListState => _seen.State;

    /// <summary>Die Liste ist wirklich unlesbar (beiseitegelegt, beginnt leer), nicht nur gerade gesperrt.</summary>
    public bool ListUnreadable => _seen.State == HintSeenState.Unreadable && _seen.Known;

    /// <summary>Eintritt in den Bereich „Statistik“.</summary>
    public void Entered(long entry, DateOnly recentFrom)
    {
        _entry = entry;
        _recentFrom = recentFrom;
        _checkedAt = null;
        _failed = false;
    }

    /// <summary>Der Bericht einer Gegenprobe; false = sie begann vor dem letzten Eintritt (nichts geändert).</summary>
    public bool Checked(long entry, HintReport report, IReadOnlyCollection<string>? folders, bool firstPass, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (entry != _entry) return false;
        _seen.Refresh();
        _report = report with { Items = [.. report.Items.Where(i => i.Key.Length <= StatsHintSeen.MaxText && !(firstPass && IsState(i.Rule)))] };
        _recentFrom = report.RecentFrom;
        _folders = folders is null ? null : new HashSet<string>(folders, StringComparer.OrdinalIgnoreCase);
        _firstPass = firstPass;
        _checkedAt = at;
        _failed = false;
        return true;
    }

    /// <summary>Die Gegenprobe scheiterte; false = sie begann vor dem letzten Eintritt (nichts geändert).</summary>
    public bool Failed(long entry)
    {
        if (entry != _entry) return false;
        _failed = true;
        return true;
    }

    public HintActed Act(CentralStatsHintMessage message, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(message);
        _ack = message.N;
        var before = _seen.Entries;
        bool saved;
        if (message.Action == CentralStatsHintActions.Seen)
        {
            var known = new Dictionary<string, HintItem>(StringComparer.Ordinal);
            foreach (var i in _report?.Items ?? []) known.TryAdd(i.Key, i);
            var marks = new List<(HintItem, string)>();
            foreach (var (key, level) in message.Items)
                if (known.TryGetValue(key, out var item)) marks.Add((item, level));
            if (marks.Count == 0) return HintActed.Nothing;
            saved = _seen.Mark(marks, CwdOf, today);
        }
        else
        {
            var present = before.Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
            var keys = message.Items.Select(i => i.Key).Where(present.Contains).ToHashSet(StringComparer.Ordinal);
            if (keys.Count == 0) return HintActed.Nothing;
            saved = _seen.Restore(keys);
        }
        return !saved ? HintActed.Failed : before.SequenceEqual(_seen.Entries) ? HintActed.Nothing : HintActed.Saved;
    }

    /// <summary>Was jetzt hinausginge.</summary>
    public HintsOut State()
    {
        var shown = _checkedAt is null ? null : _report;
        var projects = shown?.Projects ?? [];
        var places = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < projects.Count; i++) places.TryAdd(projects[i].Dir, i);
        var goneKnown = shown is not null && !_firstPass && _folders is not null;
        var seen = _seen.Entries.Select(e =>
        {
            if (e.Dir.Length == 0) return new HintSeenOut(e, -1, false);   // „Alle Projekte“
            return places.TryGetValue(e.Dir, out var p)
                ? new HintSeenOut(e, p, false)
                : new HintSeenOut(e, -1, goneKnown && !_folders!.Contains(e.Dir));
        }).ToList();
        return new HintsOut(_checkedAt, _failed, ListOf(), _ack, _recentFrom, projects, shown?.Items ?? [], seen, _firstPass);
    }

    /// <summary>Die Zeile <c>central-stats-hints</c>, wenn sie sich geändert hat oder <paramref name="always"/>; sonst null.</summary>
    public string? Line(bool always)
    {
        var line = HostMessages.CentralStatsHints(State());
        if (!always && string.Equals(line, _line, StringComparison.Ordinal)) return null;
        _line = line;
        return line;
    }

    private string? CwdOf(HintItem item) =>
        item.Dir.Length == 0 ? null : _report?.Projects.FirstOrDefault(p => string.Equals(p.Dir, item.Dir, StringComparison.Ordinal))?.Cwd;

    private static bool IsState(string rule) =>
        StatsHintRules.All.Any(r => string.Equals(r.Id, rule, StringComparison.Ordinal) && string.Equals(r.Scope, StateScope, StringComparison.Ordinal));

    private string ListOf() => _seen.State switch
    {
        HintSeenState.Ok => "ok",
        HintSeenState.Newer => "newer",
        HintSeenState.Unreadable => ListUnreadable ? "unreadable" : "ok",
        _ => "saveFailed",
    };
}
