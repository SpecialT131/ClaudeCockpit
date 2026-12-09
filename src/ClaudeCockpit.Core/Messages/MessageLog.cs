// MessageLog.cs – Speicher der Nachrichten eines Cockpit-Laufs
// Zweck: Hält jede Übergabe (▶ Auftrag, ↪ nachgereicht, ◀ Ergebnis, ✉ Nachricht eines Teammates, Steuernachricht,
//        Workflow-Lauf) als Eintrag mit Kennung „m‹n›“ und liefert daraus die Zeitleiste der Seitenleiste und die Runden eines Agenten für die Detailansicht. Der Tracker besitzt ihn wie den
//        WorkFileTracker und ruft ihn nur unter seiner Sperre `_gate`; die Runde je Eintrag und die Spannen der
//        Runden nennt der Tracker.
// Stand: 2026-10-29
using System.Globalization;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Messages;

/// <summary>Ein neuer Eintrag für <see cref="MessageLog.Add"/>.</summary>
/// <param name="Kind">„briefing“, „follow-up“, „result“, „team“, „control“ oder „workflow“ (Konstanten
/// <c>MessageLog.Kind…</c>).</param>
/// <param name="From">Absender.</param>
/// <param name="To">Empfänger; bei „follow-up“ ist <c>To.Key</c> die Kennung, die <see cref="MessageLog.MarkDelivered"/>
/// sucht.</param>
/// <param name="Summary">eigene Zusammenfassung (etwa <c>summary</c> von SendMessage) oder null; leer oder nur Leerraum
/// → aus dem Text.</param>
/// <param name="Text">ganzer Text (wird auf <c>maxTextChars</c> gekürzt); null gilt als leer.</param>
/// <param name="At">Zeitpunkt des Eintrags (Senden bzw. Beleg).</param>
/// <param name="Control">„shutdown-request“, „shutdown-approved“, „shutdown-rejected“ oder null.</param>
/// <param name="TracksDelivery">true = Zustellstand mit Frist; nur bei
/// „follow-up“, sonst wirft <see cref="MessageLog.Add"/>.</param>
/// <param name="InTimeline">false = nur in den Runden, nicht in der Zeitleiste.</param>
/// <param name="RoundAgentId">Kennung des Agenten, zu dessen Runden der Eintrag gehört, oder null.</param>
/// <param name="Round">Runde dieses Agenten (ab 1) oder null (Zuordnung nach der Zeit).</param>
/// <param name="RunKey">nur bei „workflow“: runKey des Laufs.</param>
/// <param name="SessionId">Sitzung, in der der Eintrag entstand, oder null.</param>
/// <param name="DedupKey">Schlüssel gegen Doppelte (etwa „send:‹tool_use_id›“ für Pre und Post) oder null/leer.</param>
public sealed record MessageInput(string Kind, MessagePartyDto From, MessagePartyDto To, string? Summary, string Text,
    DateTimeOffset At, string? Control, bool TracksDelivery, bool InTimeline, string? RoundAgentId, int? Round,
    string? RunKey, string? SessionId, string? DedupKey);

/// <summary>Spanne einer Runde eines Agenten, wie der Tracker sie kennt.</summary>
/// <param name="Number">Nummer der Runde, ab 1.</param>
/// <param name="Started">Beginn (Agent-Aufruf, <c>SubagentStart</c> bzw. das ↪, das ihn wieder anstößt).</param>
/// <param name="Ended">Ende (<c>SubagentStop</c>, <c>&lt;task-notification&gt;</c>, <c>TeammateIdle</c>) oder null = läuft.</param>
public sealed record RoundSpan(int Number, DateTimeOffset Started, DateTimeOffset? Ended);

/// <summary>Nachrichten eines Cockpit-Laufs mit Zustellstand, Grenzen und Zeitleiste. Nicht thread-sicher.</summary>
public sealed class MessageLog
{
    /// <summary>Höchstlänge der einzeiligen Zusammenfassung.</summary>
    public const int MaxSummaryChars = 200;

    /// <summary>Gesamtgrenze der gespeicherten Texte.</summary>
    public const int MaxStoredTextChars = 4_194_304;

    /// <summary>Frist „noch nicht aufgenommen“.</summary>
    public static readonly TimeSpan PendingAfter = TimeSpan.FromSeconds(60);

    public const string KindBriefing = "briefing";
    public const string KindFollowUp = "follow-up";
    public const string KindResult = "result";
    public const string KindTeam = "team";
    public const string KindControl = "control";
    public const string KindWorkflow = "workflow";

    public const string DeliverySent = "sent";
    public const string DeliveryDelivered = "delivered";
    public const string DeliveryPending = "pending";

    public const string RoundRunning = "running";
    public const string RoundDone = "done";

    /// <summary>So viele Zeichen einer eigenen Zusammenfassung werden höchstens geglättet (wie beim Text: die
    /// Einzeilen-Bildung läuft nie über ein ganzes Megabyte).</summary>
    private const int MaxSummaryInputChars = 16_384;

    private static readonly HashSet<string> Kinds =
        new(StringComparer.Ordinal) { KindBriefing, KindFollowUp, KindResult, KindTeam, KindControl, KindWorkflow };

    private static readonly HashSet<string> Controls = new(StringComparer.Ordinal)
        { SendMessageCall.ShutdownRequest, SendMessageCall.ShutdownApproved, SendMessageCall.ShutdownRejected };

    private readonly int _maxEntries;
    private readonly int _maxTextChars;
    private readonly List<Entry> _entries = [];                        // Einfügefolge (Seq aufsteigend)
    private readonly Dictionary<string, Entry> _byId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Entry> _byDedupKey = new(StringComparer.Ordinal);
    /// <summary>Kennung → Zahl der lebenden Einträge mit <see cref="IsMember"/> (für <see cref="CountFor"/>); Einträge mit
    /// Zahl 0 fallen weg.</summary>
    private readonly Dictionary<string, int> _memberCounts = new(StringComparer.Ordinal);
    private long _nextSeq = 1;
    private long _storedChars;                                         // Summe von Text.Length aller lebenden Einträge
    private int _dropped;

    /// <param name="maxEntries">höchstens so viele Einträge (Standard 2000); die ältesten fallen weg.</param>
    /// <param name="maxTextChars">höchstens so viele Zeichen Text je Eintrag (Standard 16 384).</param>
    public MessageLog(int maxEntries = 2000, int maxTextChars = 16_384)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEntries);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTextChars);
        _maxEntries = maxEntries;
        _maxTextChars = maxTextChars;
    }

    /// <summary>Steigt bei jeder Änderung (neuer Eintrag, Zustellstand, Rundenzustand, Text); beginnt bei 0.</summary>
    public long Version { get; private set; }

    /// <summary>Legt einen Eintrag an und liefert seine Kennung; mit bekanntem <c>DedupKey</c> die des vorhandenen
    /// Eintrags (nichts geändert).</summary>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> ist null.</exception>
    /// <exception cref="ArgumentException">Unbekannte Art oder Steuernachricht, Absender oder Empfänger fehlt,
    /// <c>TracksDelivery</c> bei einer anderen Art als „follow-up“.</exception>
    public string Add(MessageInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Kind is null || !Kinds.Contains(input.Kind))
            throw new ArgumentException($"Unbekannte Art eines Eintrags: „{input.Kind}“.", nameof(input));
        if (input.Control is not null && !Controls.Contains(input.Control))
            throw new ArgumentException($"Unbekannte Steuernachricht: „{input.Control}“.", nameof(input));
        if (input.From is null || input.To is null)
            throw new ArgumentException("Absender und Empfänger müssen gesetzt sein.", nameof(input));
        if (input.TracksDelivery && input.Kind != KindFollowUp)
            throw new ArgumentException($"Zustellstand nur bei „{KindFollowUp}“, nicht bei „{input.Kind}“.", nameof(input));

        var dedupKey = string.IsNullOrEmpty(input.DedupKey) ? null : input.DedupKey;
        if (dedupKey is not null && _byDedupKey.TryGetValue(dedupKey, out var existing))
            return existing.Id;

        var (text, truncated) = LimitText(input.Text);
        var (summary, summaryFromText) = SummaryOf(input.Summary, text);
        var seq = _nextSeq++;
        var entry = new Entry
        {
            Seq = seq,
            Id = "m" + seq.ToString(CultureInfo.InvariantCulture),
            Kind = input.Kind,
            At = input.At,
            AtText = IsoTime.Format(input.At),
            From = input.From,
            To = input.To,
            Summary = summary,
            SummaryFromText = summaryFromText,
            Text = text,
            Truncated = truncated,
            Control = input.Control,
            Delivery = input.Kind == KindFollowUp ? DeliverySent : null,   // TracksDelivery gibt es nur hier (oben geprüft)
            TracksDelivery = input.TracksDelivery,
            InTimeline = input.InTimeline,
            RoundAgentId = input.RoundAgentId,
            Round = input.Round,
            RunKey = input.RunKey,
            SessionId = input.SessionId,
            DedupKey = dedupKey,
        };
        _entries.Add(entry);
        _byId.Add(entry.Id, entry);
        if (dedupKey is not null) _byDedupKey.Add(dedupKey, entry);
        _storedChars += text.Length;
        CountMembers(entry, +1);

        while (_entries.Count > _maxEntries)
            DropOldest();
        EnforceStoredLimit();
        Version++;
        return entry.Id;
    }

    /// <summary>Markiert den ältesten offenen ↪ (<c>TracksDelivery</c>, „sent“ oder „pending“) an
    /// <paramref name="toAgentId"/> (ordinal) mit <c>At ≤ at</c> als „delivered“ mit <c>DeliveredAt = at</c>.</summary>
    /// <returns>true, wenn ein Eintrag markiert wurde; null als Kennung → false.</returns>
    public bool MarkDelivered(string toAgentId, DateTimeOffset at)
    {
        if (toAgentId is null) return false;
        Entry? oldest = null;
        foreach (var e in _entries)
        {
            if (!IsOpen(e) || e.At > at || !string.Equals(e.To.Key, toAgentId, StringComparison.Ordinal)) continue;
            if (oldest is null || e.At < oldest.At) oldest = e;          // bei gleicher Zeit gilt der zuerst eingefügte
        }
        if (oldest is null) return false;
        Deliver(oldest, at);
        return true;
    }

    /// <summary>Markiert genau diesen Eintrag als „delivered“, wenn er einen offenen Zustellstand hat.</summary>
    /// <returns>true, wenn er markiert wurde; unbekannte Kennung, ohne Zustellstand oder schon „delivered“ → false.</returns>
    public bool MarkDeliveredEntry(string entryId, DateTimeOffset at)
    {
        if (entryId is null || !_byId.TryGetValue(entryId, out var e) || !IsOpen(e)) return false;
        Deliver(e, at);
        return true;
    }

    /// <summary>Setzt den Zustand der Runde, die ein ↪ anstößt („running“ oder „done“); unbekannte Kennung oder ein
    /// Eintrag einer anderen Art als „follow-up“ → nichts (der Vertrag kennt <c>RoundState</c> nur dort).</summary>
    /// <exception cref="ArgumentException">Anderer Wert als „running“ oder „done“.</exception>
    public void SetRoundState(string entryId, string roundState)
    {
        if (roundState is not (RoundRunning or RoundDone))
            throw new ArgumentException($"Unbekannter Rundenzustand: „{roundState}“.", nameof(roundState));
        if (entryId is null || !_byId.TryGetValue(entryId, out var e) || e.Kind != KindFollowUp || e.RoundState == roundState)
            return;
        e.RoundState = roundState;
        Version++;
    }

    /// <summary>Ersetzt den Text eines Eintrags mit denselben Grenzen wie <see cref="Add"/>. Stammt die Zusammenfassung aus
    /// dem Text (keine eigene beim Anlegen), folgt sie dem neuen Text; eine eigene (Name eines Laufs, <c>summary</c> einer
    /// Nachricht) bleibt. Unbekannte Kennung → nichts.</summary>
    public void SetText(string entryId, string text)
    {
        if (entryId is null || !_byId.TryGetValue(entryId, out var e)) return;
        var (limited, truncated) = LimitText(text);
        var summary = e.SummaryFromText ? SummaryOf(null, limited).Summary : e.Summary;
        if (limited == e.Text && truncated == e.Truncated && summary == e.Summary) return;
        _storedChars += limited.Length - e.Text.Length;
        e.Text = limited;
        e.Truncated = truncated;
        e.Summary = summary;
        EnforceStoredLimit();
        Version++;
    }

    /// <summary>Setzt jeden ↪ mit <c>TracksDelivery</c>, der seit <see cref="PendingAfter"/> „sent“ ist, auf „pending“.</summary>
    /// <returns>Die Empfänger (<c>To.Key</c>) der Einträge, die dieser Aufruf auf „pending“ gesetzt hat, je einmal in der
    /// Folge der Einträge; leer = nichts geändert. Der Tracker berührt genau diese.</returns>
    public IReadOnlyList<string> Tick(DateTimeOffset now)
    {
        List<string>? recipients = null;
        HashSet<string>? seen = null;
        foreach (var e in _entries)
        {
            if (!e.TracksDelivery || e.Delivery != DeliverySent || now - e.At < PendingAfter) continue;
            e.Delivery = DeliveryPending;
            seen ??= new HashSet<string>(StringComparer.Ordinal);
            recipients ??= [];
            if (seen.Add(e.To.Key)) recipients.Add(e.To.Key);
        }
        if (recipients is null) return [];
        Version++;
        return recipients;
    }

    /// <summary>Zeitleiste der Seitenleiste: alle Einträge mit <c>InTimeline</c>, älteste zuerst (nach Zeit, bei
    /// gleicher Zeit nach Einfügen).</summary>
    /// <param name="currentSessionId">aktuelle Sitzung; Einträge einer anderen Sitzung tragen
    /// <c>CurrentSession = false</c> („Frühere Sitzung“). null → alle aktuell.</param>
    public MessageTimelineDto Timeline(string? currentSessionId)
    {
        var items = _entries.Where(e => e.InTimeline)
            .OrderBy(e => e.At).ThenBy(e => e.Seq)
            .Select(e => ToDto(e, currentSessionId))
            .ToList();
        return new MessageTimelineDto(items, _dropped, Version);
    }

    /// <summary>Runden eines Agenten für den Reiter „Nachrichten“ der Detailansicht, auch mit Einträgen ohne
    /// <c>InTimeline</c>.</summary>
    /// <remarks>Einträge mit <c>RoundAgentId == agentId</c> gehören zu ihrem <c>Round</c>; ohne Nummer (null oder ≤ 0)
    /// und Einträge, die nur über <c>To.Key</c> oder <c>From.Key == agentId</c> dazugehören, nach der Zeit: letzte Spanne mit <c>Started ≤ At</c>; liegt <c>At</c> nach
    /// ihrem Ende und gibt es eine nächste, die nächste; vor der ersten die erste; ohne Spannen Runde 1. Je Spanne eine
    /// Runde (auch leer); eine Nummer mit Einträgen ohne Spanne wird eine eigene, laufende Runde. <c>Started</c> ist der
    /// früheste Wert aus Spanne und Einträgen.</remarks>
    /// <param name="agentId">Tracker-Kennung des Agenten; null → keine Runden.</param>
    /// <param name="spans">Spannen der Runden, wie der Tracker sie kennt (Reihenfolge egal; bei doppelter Nummer gilt
    /// die erste).</param>
    /// <param name="currentSessionId">aktuelle Sitzung wie bei <see cref="Timeline"/>.</param>
    /// <returns>Runden nach Nummer aufsteigend, Einträge je Runde älteste zuerst.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="spans"/> ist null.</exception>
    public IReadOnlyList<RoundDto> RoundsFor(string agentId, IReadOnlyList<RoundSpan> spans, string? currentSessionId)
    {
        ArgumentNullException.ThrowIfNull(spans);
        if (agentId is null) return [];

        var bySpanNumber = new Dictionary<int, RoundSpan>();
        foreach (var span in spans)
            if (span is not null) bySpanNumber.TryAdd(span.Number, span);
        var ordered = bySpanNumber.Values.OrderBy(s => s.Started).ThenBy(s => s.Number).ToList();

        var members = new Dictionary<int, List<Entry>>();
        foreach (var e in _entries)
        {
            if (!IsMember(e, agentId)) continue;   // dieselbe Regel wie CountFor
            var number = Same(e.RoundAgentId, agentId) && e.Round is int own && own > 0 ? own : NumberByTime(ordered, e.At);
            if (!members.TryGetValue(number, out var list)) members[number] = list = [];
            list.Add(e);
        }

        var rounds = new List<RoundDto>(bySpanNumber.Count + members.Count);
        foreach (var number in bySpanNumber.Keys.Union(members.Keys).Order())
        {
            var span = bySpanNumber.GetValueOrDefault(number);
            var entries = members.TryGetValue(number, out var list)
                ? list.OrderBy(e => e.At).ThenBy(e => e.Seq).ToList()   // _entries ist in Einfügefolge: ThenBy hält sie
                : [];
            var started = span?.Started ?? entries[0].At;               // ohne Spanne hat die Runde Einträge
            if (entries.Count > 0 && entries[0].At < started) started = entries[0].At;
            rounds.Add(new RoundDto(number, IsoTime.Format(started),
                span?.Ended is { } ended ? IsoTime.Format(ended) : null,
                entries.Select(e => ToDto(e, currentSessionId)).ToList()));
        }
        return rounds;
    }

    /// <summary>Zahl der Einträge, die <see cref="RoundsFor"/> diesem Agenten zuordnet – gleich
    /// <c>RoundsFor(agentId, spans, currentSessionId).Sum(r =&gt; r.Items.Count)</c> für beliebige Spannen und Sitzung
    /// (jeder dazugehörige Eintrag landet in genau einer Runde), ohne die Runden zu bauen: O(1) aus einem Zähler je
    /// Kennung.</summary>
    /// <param name="agentId">Tracker-Kennung des Agenten; null → 0.</param>
    public int CountFor(string agentId) =>
        agentId is not null && _memberCounts.TryGetValue(agentId, out var count) ? count : 0;

    /// <summary>Zugehörigkeit eines Eintrags zu einem Agenten (für <see cref="RoundsFor"/> und <see cref="CountFor"/>):
    /// <c>RoundAgentId</c>, <c>To.Key</c> oder <c>From.Key</c> gleich der Kennung (ordinal).</summary>
    private static bool IsMember(Entry e, string agentId) =>
        Same(e.RoundAgentId, agentId) || Same(e.To.Key, agentId) || Same(e.From.Key, agentId);

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.Ordinal);

    /// <summary>Zähler für <see cref="CountFor"/>: der Eintrag zählt für jede Kennung k mit <see cref="IsMember"/>(e, k),
    /// also einmal je verschiedene Kennung aus <c>RoundAgentId</c>, <c>To.Key</c>, <c>From.Key</c>.
    /// <paramref name="delta"/> +1 beim Anlegen, −1 beim Wegfallen.</summary>
    private void CountMembers(Entry e, int delta)
    {
        var round = e.RoundAgentId;
        var to = e.To.Key;
        var from = e.From.Key;
        if (round is not null) CountMember(round, delta);
        if (to is not null && !Same(to, round)) CountMember(to, delta);
        if (from is not null && !Same(from, round) && !Same(from, to)) CountMember(from, delta);
    }

    private void CountMember(string key, int delta)
    {
        var count = _memberCounts.GetValueOrDefault(key) + delta;
        if (count > 0) _memberCounts[key] = count;
        else _memberCounts.Remove(key);
    }

    /// <summary>Runde nach der Zeit: letzte Spanne mit <c>Started ≤ at</c>; nach ihrem Ende die nächste, wenn es eine
    /// gibt; vor der ersten die erste; ohne Spannen 1.</summary>
    private static int NumberByTime(List<RoundSpan> ordered, DateTimeOffset at)
    {
        if (ordered.Count == 0) return 1;
        var i = ordered.FindLastIndex(s => s.Started <= at);
        if (i < 0) return ordered[0].Number;
        if (ordered[i].Ended is { } ended && at > ended && i + 1 < ordered.Count) return ordered[i + 1].Number;
        return ordered[i].Number;
    }

    private (string Text, bool Truncated) LimitText(string? text)
    {
        var raw = text ?? string.Empty;
        return (TextUtil.Truncate(raw, _maxTextChars, marker: ""), raw.Length > _maxTextChars);
    }

    /// <summary>Eigene Zusammenfassung, sonst die aus dem (schon gekürzten) Text; einzeilig, höchstens 200 Zeichen.
    /// <c>FromText</c> = sie stammt aus dem Text (dann folgt sie ihm in <see cref="SetText"/>).</summary>
    private static (string Summary, bool FromText) SummaryOf(string? summary, string limitedText)
    {
        if (!string.IsNullOrWhiteSpace(summary))
        {
            var own = TextUtil.Clip(TextUtil.Truncate(summary, MaxSummaryInputChars, marker: ""), MaxSummaryChars);
            if (own.Length > 0) return (own, false);
        }
        return (TextUtil.Clip(limitedText, MaxSummaryChars), true);
    }

    private static bool IsOpen(Entry e) =>
        e.TracksDelivery && e.Delivery is DeliverySent or DeliveryPending;

    private void Deliver(Entry e, DateTimeOffset at)
    {
        e.Delivery = DeliveryDelivered;
        e.DeliveredAt = at;
        Version++;
    }

    private void DropOldest()
    {
        var old = _entries[0];
        _entries.RemoveAt(0);
        _byId.Remove(old.Id);
        if (old.DedupKey is not null) _byDedupKey.Remove(old.DedupKey);
        _storedChars -= old.Text.Length;
        CountMembers(old, -1);   // der Tracker berührt dabei keinen Agenten
        if (old.InTimeline) _dropped++;   // Dropped gehört zur Zeitleiste; Einträge nur der Runden zählen nicht
    }

    /// <summary>Gesamtgrenze: vom ältesten Eintrag an den Text durch die Zusammenfassung ersetzen, nur wo der Text
    /// länger ist, bis die Summe passt. Die Einträge bleiben.</summary>
    private void EnforceStoredLimit()
    {
        for (var i = 0; i < _entries.Count && _storedChars > MaxStoredTextChars; i++)
        {
            var e = _entries[i];
            if (e.Text.Length <= e.Summary.Length) continue;
            _storedChars -= e.Text.Length - e.Summary.Length;
            e.Text = e.Summary;
            e.Truncated = true;
        }
    }

    private static MessageItemDto ToDto(Entry e, string? currentSessionId) => new(
        e.Id, e.Kind, e.AtText, e.From, e.To, e.Summary, e.Text, e.Truncated, e.Control, e.Delivery,
        e.DeliveredAt is { } delivered ? IsoTime.Format(delivered) : null,
        e.Round, e.RoundState, e.RunKey, e.SessionId,
        currentSessionId is null || e.SessionId is null
            || string.Equals(e.SessionId, currentSessionId, StringComparison.Ordinal));

    /// <summary>Veränderlicher Eintrag; nach außen nur als <see cref="MessageItemDto"/>.</summary>
    private sealed class Entry
    {
        public required long Seq { get; init; }
        public required string Id { get; init; }
        public required string Kind { get; init; }
        public required DateTimeOffset At { get; init; }
        public required string AtText { get; init; }
        public required MessagePartyDto From { get; init; }
        public required MessagePartyDto To { get; init; }
        public required string Summary { get; set; }
        /// <summary>Die Zusammenfassung stammt aus dem Text (keine eigene beim Anlegen); <see cref="SetText"/> bildet sie
        /// dann neu.</summary>
        public bool SummaryFromText { get; init; }
        public required string Text { get; set; }
        public bool Truncated { get; set; }
        public string? Control { get; init; }
        public string? Delivery { get; set; }
        public DateTimeOffset? DeliveredAt { get; set; }
        public bool TracksDelivery { get; init; }
        public bool InTimeline { get; init; }
        public string? RoundAgentId { get; init; }
        public int? Round { get; init; }
        public string? RoundState { get; set; }
        public string? RunKey { get; init; }
        public string? SessionId { get; init; }
        public string? DedupKey { get; init; }
    }
}
