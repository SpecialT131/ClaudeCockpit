// ArtifactTracker.cs
// Stand: 2026-12-03
using System.Text.Json.Serialization;

namespace ClaudeCockpit.Core.Artifacts;

/// <summary>Wer ein Artefakt veröffentlichte oder änderte.</summary>
[JsonConverter(typeof(LowerEnumConverter<ArtifactWhoKind>))]
public enum ArtifactWhoKind { Lead, Agent, Background }

/// <summary>Ein Eintrag der Artefakte (JSON camelCase; Enums als kleingeschriebene Zeichenketten). <paramref name="Change"/> ist der
/// jüngste Bezug, <paramref name="Deleted"/> der Zustand nach
/// dem jüngsten Bezug aus erstellt, geändert, gelöscht. <paramref name="TitleWeak"/> (JSON <c>titleWeak</c>) = der
/// Titel ist nur der Linktext einer Nennung Claudes – auch wenn der jüngste Bezug inzwischen ein anderer ist; ein Titel aus dem
/// Verzeichnis geht dann vor.</summary>
public sealed record ArtifactEntry(
    string Key, string Url, string? Title,
    ArtifactKind? Kind,
    string? TypeTitle, int? Version,
    ArtifactChange Change,
    DateTimeOffset At,
    ArtifactWhoKind WhoKind,
    string? WhoName, bool CurrentSession, bool Unseen, bool Backfilled, bool Deleted, bool TitleWeak = false);

/// <summary>Alle Einträge, neueste zuerst; <see cref="Version"/> steigt mit jeder Änderung.</summary>
public sealed record ArtifactSnapshot(IReadOnlyList<ArtifactEntry> Artifacts, int Version, DateTimeOffset At);

/// <summary>Herkunft eines Aufrufs: Zeit, Sitzung, Agent (Kennung) oder Hintergrund-Sitzung (<paramref name="BackgroundJob"/>
/// nicht null; leer = ohne gültige Kurzkennung), und ob er aus dem Nachlesen stammt.</summary>
public sealed record ArtifactSource(DateTimeOffset At, string? SessionId, string? AgentId, string? BackgroundJob, bool Backfilled);

/// <summary>Ein aus dem Protokoll nachgelesener Aufruf.</summary>
public sealed record BackfilledArtifactCall(ArtifactCall Call, DateTimeOffset At, string? SessionId, string? AgentId);

/// <summary>Ein aus einem Hook neu angelegtes Artefakt für die Hinweisleiste: Schlüssel und aktueller Titel.</summary>
public sealed record ArtifactCreatedNotice(string Key, string? Title);

/// <summary>Ergebnis von <see cref="ArtifactTracker.Lookup"/>: Schlüssel des Eintrags, sein Link, Titel und ob er gelöscht ist;
/// <paramref name="TitleWeak"/> = der Titel stammt nur aus dem Linktext einer Nennung Claudes.</summary>
public sealed record ArtifactLookup(string Key, string Url, string? Title, bool Deleted, bool TitleWeak = false)
{
    /// <summary>
    /// Nachschlagen für Anzeige und Browser: <paramref name="tracked"/> ist der Eintrag des Trackers
    /// zu <paramref name="key"/> (null = unbekannt), <paramref name="catalog"/> schlägt in der Speicher-Tabelle des Verzeichnisses
    /// über Schlüssel oder Alias nach (nie die Datei). Ohne Eintrag des Trackers gilt der des Verzeichnisses. Sonst bleiben
    /// Schlüssel, Link und Titel des Trackers (fehlen Link oder Titel, die des Verzeichnisses; ein schwacher Titel des Trackers –
    /// Linktext einer Nennung – weicht einem Titel des Verzeichnisses), und der Eintrag gilt als gelöscht,
    /// wenn Tracker oder Verzeichnis es sagen. Im Verzeichnis gefragt werden
    /// <paramref name="key"/>, dann Schlüssel und Link des Trackers, jede Kennung höchstens einmal.
    /// </summary>
    public static ArtifactLookup? Combine(string key, ArtifactLookup? tracked, Func<string, ArtifactLookup?> catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (tracked is null) return catalog(key);
        var listed = catalog(key);
        if (listed is null && !string.Equals(tracked.Key, key, StringComparison.Ordinal)) listed = catalog(tracked.Key);
        if (listed is null && !string.IsNullOrEmpty(tracked.Url) && !string.Equals(tracked.Url, key, StringComparison.Ordinal)
            && !string.Equals(tracked.Url, tracked.Key, StringComparison.Ordinal))
            listed = catalog(tracked.Url);
        if (listed is null) return tracked;
        // Ein Linktext (schwacher Titel des Trackers) weicht jedem Titel des Verzeichnisses.
        var listedTitle = string.IsNullOrEmpty(tracked.Title) || (tracked.TitleWeak && !string.IsNullOrEmpty(listed.Title));
        return tracked with
        {
            Url = string.IsNullOrEmpty(tracked.Url) ? listed.Url : tracked.Url,
            Title = listedTitle ? listed.Title : tracked.Title,
            TitleWeak = !listedTitle && tracked.TitleWeak,
            Deleted = tracked.Deleted || listed.Deleted,
        };
    }
}

/// <summary>Schreibt Enums klein (<c>created</c>, <c>page</c>, <c>lead</c>) und liest sie ohne Rücksicht auf die Schreibweise.</summary>
public sealed class LowerEnumConverter<T> : JsonConverter<T> where T : struct, Enum
{
    public override T Read(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options) =>
        Enum.TryParse<T>(reader.GetString(), ignoreCase: true, out var v) ? v : default;

    public override void Write(System.Text.Json.Utf8JsonWriter writer, T value, System.Text.Json.JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString().ToLowerInvariant());
}

public sealed class ArtifactTracker
{
    /// <summary>Höchstens so viele Werkzeugaufrufe werden gemerkt (wie <c>WorkFileTracker.MaxRememberedToolUseIds</c>).</summary>
    internal const int MaxRememberedToolUseIds = 20_000;

    /// <summary>Höchstens so viele neu angelegte Einträge warten auf <see cref="TakeCreated"/> (die ältesten fallen weg);
    /// das Hauptfenster holt sie in jedem Takt ab.</summary>
    internal const int MaxPendingCreated = 50;

    /// <summary>Ein Bezug, wie ihn der Schnappschuss zeigt: Änderung, Zeit, Reihenfolge (<paramref name="Seq"/>, bei gleicher Zeit
    /// gilt der zuletzt übernommene), Link und Herkunft.</summary>
    private sealed record Ref(ArtifactChange Change, DateTimeOffset At, long Seq, string Url, string? SessionId, string? AgentId,
                              string? BackgroundJob, bool Backfilled);

    private sealed class Item
    {
        public required string Key;
        public string? Title;
        public ArtifactKind? Kind;
        public string? TypeUrl;
        public int? Version;
        /// <summary>Jüngster Bezug außer genannt (null = bisher nur Nennungen).</summary>
        public Ref? Basis;
        /// <summary>Jüngste Nennung (null = keine).</summary>
        public Ref? Mention;
        public bool Unseen;
        /// <summary>Gelöscht nach dem jüngsten Bezug aus erstellt, geändert, gelöscht.</summary>
        public bool Deleted;
        /// <summary>Zeit dieses Bezugs; ein älterer erstellt, geändert oder gelöscht ändert <see cref="Deleted"/> nicht.</summary>
        public DateTimeOffset StateAt = DateTimeOffset.MinValue;
        /// <summary>Es gab einen Bezug aus erstellt, geändert, gelöscht (<see cref="StateAt"/> ist seine Zeit, auch MinValue).</summary>
        public bool HasToolRef;
        /// <summary>Zeit der Nennung, deren Linktext der Titel ist; null = der Titel stammt aus
        /// einem anderen Bezug oder fehlt. Im Schnappschuss als TitleWeak.</summary>
        public DateTimeOffset? WeakTitleAt;

        public bool TitleWeak => WeakTitleAt is not null;

        public Ref Shown
        {
            get
            {
                if (Mention is not { } m) return Basis!;
                if (Basis is not { } b) return m;
                if (HasToolRef && ArtifactMentions.CoveredByToolChange(StateAt, m.At)) return b;
                return m.At > b.At || (m.At == b.At && m.Seq > b.Seq) ? m : b;
            }
        }

        public (Ref Shown, string? Title, bool TitleWeak, ArtifactKind? Kind, string? TypeUrl, int? Version, bool Unseen, bool Deleted,
                DateTimeOffset StateAt) State =>
            (Shown with { Seq = 0 }, Title, TitleWeak, Kind, TypeUrl, Version, Unseen, Deleted, StateAt);   // Reihenfolge allein ist keine Änderung
    }

    private readonly Dictionary<string, Item> _items = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _aliases = new(StringComparer.Ordinal);   // jede bekannte Kennung/Link → Schlüssel
    private readonly Dictionary<string, string> _types = new(StringComparer.Ordinal);     // type_url → Titel
    private readonly HashSet<string> _seenIds = new(StringComparer.Ordinal);
    private readonly Queue<string> _seenOrder = new();
    private readonly Queue<string> _created = new();   // Schlüssel neu angelegter Einträge aus Hooks (TakeCreated)
    private long _seq;

    /// <summary>Stand; steigt nur bei einer echten Änderung.</summary>
    public int Version { get; private set; }

    /// <summary>Etwas außerhalb hat sich geändert, das den Schnappschuss ändert (etwa die aktuelle Sitzung).</summary>
    public void Bump() => Version++;

    /// <summary>Merkt Typen aus <c>quickstart</c>; Einträge, die ihre <c>type_url</c> tragen, bekommen den Titel nachträglich.</summary>
    public void ApplyTypes(IReadOnlyList<ArtifactTypeInfo> types)
    {
        var relevant = false;
        foreach (var t in types)
        {
            if (string.IsNullOrWhiteSpace(t.TypeUrl) || string.IsNullOrWhiteSpace(t.Title)) continue;
            if (_types.TryGetValue(t.TypeUrl, out var old) && old == t.Title) continue;
            _types[t.TypeUrl] = t.Title;
            if (!relevant) relevant = _items.Values.Any(i => i.TypeUrl == t.TypeUrl);
        }
        if (relevant) Version++;
    }

    /// <summary>Übernimmt einen Aufruf; true, wenn sich der Stand änderte (nicht bei einem schon gezählten Aufruf).</summary>
    public bool Apply(ArtifactCall call, ArtifactSource source)
    {
        if (!Remember(call.ToolUseId)) return false;
        var item = Find(call);
        if (item is null)
        {
            item = new Item { Key = call.Key };
            _items[item.Key] = item;
            Register(item, call);
            Take(item, call, source);
            Fill(item, call, newer: true, source.At);
            ApplyState(item, call, source);
            if (call.Change == ArtifactChange.Created && !source.Backfilled) RememberCreated(item.Key);
            Version++;
            return true;
        }
        var before = item.State;
        var aliasesBefore = _aliases.Count;
        Register(item, call);
        // Neuer als der bisher jüngste Bezug derselben Sorte?
        var last = call.Change == ArtifactChange.Mentioned ? item.Mention : item.Basis;
        var newer = last is null || source.At >= last.At;
        if (newer) Take(item, call, source);
        Fill(item, call, newer, source.At);
        ApplyState(item, call, source);
        if (item.State == before && _aliases.Count == aliasesBefore) return false;
        Version++;
        return true;
    }

    public bool MarkSeen(string key)
    {
        if (!_aliases.TryGetValue(key, out var k) || !_items.TryGetValue(k, out var item) || !item.Unseen) return false;
        item.Unseen = false;
        Version++;
        return true;
    }

    /// <summary>Die seit dem letzten Abholen aus Hooks neu angelegten Einträge, älteste zuerst; danach leer. Wieder gelöschte
    /// fallen weg, der Titel ist der aktuelle. Ändert die Version nicht.</summary>
    public IReadOnlyList<ArtifactCreatedNotice> TakeCreated()
    {
        if (_created.Count == 0) return [];
        var list = new List<ArtifactCreatedNotice>(_created.Count);
        while (_created.TryDequeue(out var key))
        {
            if (_items.TryGetValue(key, out var item) && !item.Deleted)
                list.Add(new ArtifactCreatedNotice(item.Key, item.Title));
        }
        return list;
    }

    /// <summary>Eintrag über Schlüssel, <c>artifact_id</c> oder eine der Linkformen; null, wenn unbekannt. Ändert nichts.</summary>
    public ArtifactLookup? Lookup(string keyOrAlias)
    {
        if (string.IsNullOrEmpty(keyOrAlias) || !_aliases.TryGetValue(keyOrAlias, out var key) || !_items.TryGetValue(key, out var item))
            return null;
        return new ArtifactLookup(item.Key, item.Shown.Url, item.Title, item.Deleted, item.TitleWeak);
    }

    public ArtifactSnapshot Snapshot(Func<string?, bool> isCurrentSession, Func<string?, string?> agentName,
                                     Func<string?, string?> backgroundName, DateTimeOffset now)
    {
        var list = _items.Values
            .Select(i => (Item: i, Shown: i.Shown))
            .OrderByDescending(x => x.Shown.At).ThenByDescending(x => x.Shown.Seq)
            .Select(x =>
            {
                var (i, r) = x;
                var background = r.BackgroundJob is not null;
                var who = background ? ArtifactWhoKind.Background : r.AgentId is not null ? ArtifactWhoKind.Agent : ArtifactWhoKind.Lead;
                var name = background ? backgroundName(r.BackgroundJob) : r.AgentId is not null ? agentName(r.AgentId) : null;
                var typeTitle = i.TypeUrl is not null && _types.TryGetValue(i.TypeUrl, out var tt) ? tt : null;
                return new ArtifactEntry(i.Key, r.Url, i.Title, i.Kind, typeTitle, i.Version, r.Change, r.At, who, name,
                                         background || isCurrentSession(r.SessionId), i.Unseen, r.Backfilled, i.Deleted, i.TitleWeak);
            })
            .ToList();
        return new ArtifactSnapshot(list, Version, now);
    }

    // ------------------------------------------------------------------ Intern

    private Item? Find(ArtifactCall call)
    {
        foreach (var k in new[] { call.Key, call.AliasKey, call.Url })
            if (k is not null && _aliases.TryGetValue(k, out var key) && _items.TryGetValue(key, out var item)) return item;
        return null;
    }

    private void Register(Item item, ArtifactCall call)
    {
        _aliases.TryAdd(item.Key, item.Key);
        _aliases.TryAdd(call.Key, item.Key);
        if (call.AliasKey is not null) _aliases.TryAdd(call.AliasKey, item.Key);
        _aliases.TryAdd(call.Url, item.Key);
    }

    /// <summary>Zeit, Änderung, Herkunft und Link des (neueren) Aufrufs als jüngste Nennung bzw. jüngster anderer Bezug (Basis);
    /// Version und Punkt nur aus der Basis (eine Nennung nennt keine Version und setzt keinen Punkt).</summary>
    private void Take(Item item, ArtifactCall call, ArtifactSource source)
    {
        var taken = new Ref(call.Change, source.At, ++_seq, call.Url, source.SessionId, source.AgentId, source.BackgroundJob,
                            source.Backfilled);
        if (call.Change == ArtifactChange.Mentioned)
        {
            item.Mention = taken;
            return;
        }
        item.Basis = taken;
        if (call.Version is not null) item.Version = call.Version;
        // Punkt nur für neu oder geändert aus einem Hook; gelesen, geöffnet, verlinkt und
        // genannt lassen ihn, wie er ist. Gelöscht nimmt ihn in ApplyState.
        if (call.Change is ArtifactChange.Created or ArtifactChange.Updated && !source.Backfilled) item.Unseen = true;
    }

    /// <summary>Gelöscht nach dem jüngsten Bezug aus erstellt, geändert, gelöscht: ein solcher Bezug, der nicht
    /// älter ist als der bisher jüngste, setzt das Merkmal (gelöscht) oder hebt es auf (erstellt, geändert); gelesen, geöffnet und
    /// verlinkt ändern es nie. Gelöscht lässt sich nicht öffnen, also nie „ungesehen“.</summary>
    private static void ApplyState(Item item, ArtifactCall call, ArtifactSource source)
    {
        if (call.Change is ArtifactChange.Created or ArtifactChange.Updated or ArtifactChange.Deleted && source.At >= item.StateAt)
        {
            item.StateAt = source.At;
            item.HasToolRef = true;
            item.Deleted = call.Change == ArtifactChange.Deleted;
        }
        if (item.Deleted) item.Unseen = false;
    }

    /// <summary>Titel, Art und Typ: ein neuerer Aufruf ersetzt, wenn er etwas hat; ein älterer ergänzt nur Fehlendes. Titel einer
    /// Nennung: füllt nur einen fehlenden oder ersetzt einen schwachen,
    /// der nicht jünger ist; jeder Titel eines anderen Bezugs ersetzt einen schwachen, auch ein älterer.</summary>
    private static void Fill(Item item, ArtifactCall call, bool newer, DateTimeOffset at)
    {
        if (call.Title is { Length: > 0 } t)
        {
            if (call.Change == ArtifactChange.Mentioned)
            {
                if (string.IsNullOrEmpty(item.Title) || (item.WeakTitleAt is { } weakAt && at >= weakAt))
                {
                    item.Title = t;
                    item.WeakTitleAt = at;
                }
            }
            else if (newer || string.IsNullOrEmpty(item.Title) || item.TitleWeak)
            {
                item.Title = t;
                item.WeakTitleAt = null;
            }
        }
        if (call.Kind is { } k && (newer || item.Kind is null)) item.Kind = k;
        if (call.TypeUrl is { Length: > 0 } u && (newer || item.TypeUrl is null)) item.TypeUrl = u;
    }

    private void RememberCreated(string key)
    {
        _created.Enqueue(key);
        if (_created.Count > MaxPendingCreated) _created.Dequeue();
    }

    private bool Remember(string? toolUseId)
    {
        if (string.IsNullOrEmpty(toolUseId)) return true;
        if (!_seenIds.Add(toolUseId)) return false;
        _seenOrder.Enqueue(toolUseId);
        if (_seenOrder.Count > MaxRememberedToolUseIds) _seenIds.Remove(_seenOrder.Dequeue());
        return true;
    }
}
