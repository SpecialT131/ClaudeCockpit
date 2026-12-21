// UsageState.cs – Werte der Balken „Woche“ und „Kontext“
// Zweck: Führt drei Quellen zusammen: die Statuszeilen-Eingabe (Ratenfenster aus jeder Herkunft, Kontext nur aus der
//        Hauptsitzung), die Antworten im Hauptprotokoll (Kontext ohne Weiterleitung) und die Ausgabe von /context.
// Stand: 2026-12-21
using TokenUsage = ClaudeCockpit.Core.Transcripts.Usage;

namespace ClaudeCockpit.Core.Usage;

public sealed class UsageState
{
    private sealed record Window(double Percent, DateTimeOffset? ResetsAt, DateTimeOffset At, double FirstPercent, DateTimeOffset FirstAt);

    private readonly Func<DateTimeOffset> _clock;
    private readonly object _gate = new();
    private readonly Dictionary<string, Window> _windows = [];
    private string? _mainSession;
    private long? _tokens, _windowSize;
    private DateTimeOffset? _contextAt;
    private DateTimeOffset? _statusLineAt;   // Received der zuletzt übernommenen Statuszeile mit Kontext
    private double? _mainUsedPercent;
    private DateTimeOffset? _percentAt;
    private string? _cliVersion;   // nur eigene Eingaben; kein _version++
    private bool _forwarding;
    private string? _note;
    private long _version;

    public UsageState(Func<DateTimeOffset> clock) => _clock = clock ?? throw new ArgumentNullException(nameof(clock));

    public long Version { get { lock (_gate) return _version; } }

    /// <summary>Kontext der Hauptsitzung in Prozent, wie Claude ihn der Statuszeile meldet (<c>ContextPercent</c>; nur eigene
    /// Eingaben der Hauptsitzung); null = unbekannt, auch nach einem Wechsel der Hauptsitzung.</summary>
    public double? MainUsedPercent { get { lock (_gate) return _mainUsedPercent; } }

    /// <summary>Version von Claude Code aus der jüngsten eigenen Statuszeilen-Eingabe mit <c>version</c>;
    /// null, solange keine kam. Ändert <see cref="Version"/> nicht und bleibt bei <see cref="SetMainSession"/> stehen
    /// (dasselbe <c>claude.exe</c>).</summary>
    /// <summary>Die Statuszeile wird weitergeleitet (gesetzt über <see cref="SetForwarding"/>); ohne Listen, für den Takt des
    /// Hosts.</summary>
    public bool Forwarding { get { lock (_gate) return _forwarding; } }

    public string? MainCliVersion { get { lock (_gate) return _cliVersion; } }

    /// <summary>Kennung der Hauptsitzung; ein Wechsel setzt den Kontext zurück, nicht die Fenster.</summary>
    public void SetMainSession(string? sessionId)
    {
        lock (_gate)
        {
            if (_mainSession == sessionId) return;
            _mainSession = sessionId;
            _tokens = null; _windowSize = null; _contextAt = null; _statusLineAt = null; _mainUsedPercent = null; _percentAt = null;
            _version++;
        }
    }

    public void SetForwarding(bool active, string? note)
    {
        lock (_gate)
        {
            if (_forwarding == active && _note == note) return;
            _forwarding = active; _note = note;
            _version++;
        }
    }

    public void ApplyStatusLine(StatusLineReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        lock (_gate)
        {
            var changed = ApplyWindows(report);
            if (!report.Origin.IsForeign && report.CliVersion is { } cli) _cliVersion = cli;   // nicht angezeigt: Version bleibt
            // Vor der ersten Hauptsitzung nennt die erste eigene Eingabe sie: Das SetMainSession
            // derselben Sitzung danach verwirft ihren Kontext dann nicht.
            if (!report.Origin.IsForeign && _mainSession is null && report.SessionId is { } first) _mainSession = first;
            if (!report.Origin.IsForeign && (report.SessionId is null || _mainSession is null || report.SessionId == _mainSession))
                changed |= ApplyContext(report) | ApplyPercent(report);
            if (changed) _version++;
        }
    }

    public void ApplyMainUsage(TokenUsage usage)
    {
        ArgumentNullException.ThrowIfNull(usage);
        lock (_gate)
        {
            var tokens = usage.ContextTokens > 0 ? usage.ContextTokens : (long?)null; // 0 = nach /compact
            var changed = tokens != _tokens;
            _tokens = tokens;
            _contextAt = _clock();
            if (changed) _version++;
        }
    }

    public void ApplyContextReport(ContextReport report, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(report);
        lock (_gate)
        {
            var changed = false;
            if (report.UsedTokens is { } used) { changed |= used != _tokens; _tokens = used; }
            if (report.WindowTokens is { } window) { changed |= window != _windowSize; _windowSize = window; }
            _contextAt = at;
            if (changed) _version++;
        }
    }

    public UsageBarsDto Snapshot()
    {
        lock (_gate)
        {
            var now = _clock();
            var windows = _windows
                .Where(p => p.Value.ResetsAt is not { } r || r >= now)
                .Select(p => new UsageWindowDto(p.Key, p.Value.Percent, p.Value.ResetsAt, p.Value.At, p.Value.FirstPercent, p.Value.FirstAt))
                .ToList();
            double? percent = _tokens is { } t && _windowSize is { } w and > 0 ? (double)t / w * 100 : null;
            return new UsageBarsDto(windows, new UsageContextDto(_tokens, _windowSize, percent, _contextAt), _forwarding, _note);
        }
    }

    private bool ApplyWindows(StatusLineReport report)
    {
        var changed = false;
        foreach (var rate in report.RateLimits ?? [])
        {
            if (!_windows.TryGetValue(rate.Name, out var old))
            {
                _windows[rate.Name] = new Window(rate.UsedPercent, rate.ResetsAt, report.Received, rate.UsedPercent, report.Received);
                changed = true;
                continue;
            }
            if (report.Received < old.At) continue; // ältere Eingabe: der neueste Wert gilt
            var newPeriod = old.ResetsAt is not null && rate.ResetsAt is not null && old.ResetsAt != rate.ResetsAt;
            var (first, firstAt) = newPeriod ? (rate.UsedPercent, report.Received) : (old.FirstPercent, old.FirstAt);
            changed |= rate.UsedPercent != old.Percent || rate.ResetsAt != old.ResetsAt;
            _windows[rate.Name] = new Window(rate.UsedPercent, rate.ResetsAt, report.Received, first, firstAt);
        }
        return changed;
    }

    private bool ApplyPercent(StatusLineReport report)
    {
        if (report.ContextPercent is not { } percent) return false;
        if (report.Received < _percentAt) return false;   // ältere Statuszeile nach einer neueren
        _percentAt = report.Received;
        var changed = percent != _mainUsedPercent;
        _mainUsedPercent = percent;
        return changed;
    }

    private bool ApplyContext(StatusLineReport report)
    {
        if (report.ContextTokens is null && report.ContextWindowSize is null) return false;
        if (report.Received < _statusLineAt) return false;   // ältere Statuszeile nach einer neueren (Kopf der Datei)
        _statusLineAt = report.Received;
        var changed = false;
        if (report.ContextWindowSize is { } window && window > 0) { changed |= window != _windowSize; _windowSize = window; }
        if (report.ContextTokens is { } raw)
        {
            long? tokens = raw > 0 ? raw : null; // 0 = nach /compact
            changed |= tokens != _tokens;
            _tokens = tokens;
        }
        _contextAt = report.Received;
        return changed;
    }
}
