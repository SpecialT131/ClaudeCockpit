// ArtifactTrackerTests.cs – der reine ArtifactTracker: ein Eintrag je Artefakt, Entdoppeln, Reihenfolge der Zeiten, Alias von
//                           Kennung und Linkformen, Titel und Typtitel, Ungesehen-Punkt, Version; seit Stufe B neu angelegte
//                           Artefakte für die Hinweisleiste (TakeCreated) und Nachschlagen über Kennung oder Link (Lookup); seit
//                           Stufe C gelesen, geöffnet, verlinkt ohne Punkt und gelöscht als Merkmal (Deleted)
// Stand: 2026-12-15
using System.Text.Json;
using ClaudeCockpit.Core.Artifacts;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArtifactTrackerTests
{
    private const string Link = "https://claude.ai/artifact/AbCdEfGhIjKlMnOpQrStUv";
    private const string Uuid = "26ab2924-1111-4222-8333-444455556666";
    private const string UuidLink = "https://claude.ai/code/artifact/" + Uuid;
    private static readonly DateTimeOffset T0 = new(2026, 11, 11, 10, 0, 0, TimeSpan.Zero);

    private readonly ArtifactTracker _t = new();

    private static ArtifactCall Publish(string id, string? title = "Seite", int? version = 1, ArtifactChange change = ArtifactChange.Created,
                                        string? typeUrl = null) =>
        new(id, Uuid, UuidLink, title, typeUrl is null ? ArtifactKind.Page : ArtifactKind.Typed, typeUrl, version, change, Link);

    private static ArtifactCall Plain(string id, string key, string? title = null, ArtifactChange change = ArtifactChange.Created) =>
        new(id, key, "https://claude.ai/artifact/" + key, title, null, null, null, change, null);

    private static ArtifactSource Live(double minutes, string? session = "s1", string? agent = null, string? job = null) =>
        new(T0.AddMinutes(minutes), session, agent, job, false);

    private static ArtifactSource Old(double minutes) => new(T0.AddMinutes(minutes), "s1", null, null, true);

    private ArtifactSnapshot Snap() => _t.Snapshot(_ => true, a => a, j => j, T0.AddHours(1));

    [Fact]
    public void Neu_dann_geaendert_ein_Eintrag_mit_neuer_Version_und_Zeit()
    {
        Assert.True(_t.Apply(Publish("t1"), Live(0)));
        var v1 = _t.Version;
        Assert.True(_t.Apply(Publish("t2", version: 2, change: ArtifactChange.Updated), Live(5)));
        var e = Assert.Single(Snap().Artifacts);
        Assert.Equal(2, e.Version);
        Assert.Equal(ArtifactChange.Updated, e.Change);
        Assert.Equal(T0.AddMinutes(5), e.At);
        Assert.True(_t.Version > v1);
    }

    [Fact]
    public void Gleicher_Aufruf_aus_Hook_und_Nachlesen_zaehlt_einmal()
    {
        Assert.True(_t.Apply(Publish("t1"), Live(0)));
        var v = _t.Version;
        Assert.False(_t.Apply(Publish("t1", title: "Anders"), Old(0)));
        Assert.Equal(v, _t.Version);
        Assert.Equal("Seite", Assert.Single(Snap().Artifacts).Title);
        // Gedächtnis begrenzt: nach 20 000 weiteren Kennungen ist die erste vergessen und zählt wieder
        for (var i = 0; i < ArtifactTracker.MaxRememberedToolUseIds; i++)
            _t.Apply(Plain("x" + i, "K" + i), Live(1));
        var before = _t.Version;
        Assert.True(_t.Apply(Publish("t1", title: "Anders", version: 7, change: ArtifactChange.Updated), Live(2)));
        Assert.True(_t.Version > before);
    }

    [Fact]
    public void Aelterer_Aufruf_ueberschreibt_den_neueren_nicht()
    {
        _t.Apply(Publish("t2", title: null, version: 2, change: ArtifactChange.Updated), Live(10));
        Assert.True(_t.Apply(Publish("t1", title: "Erster Titel", version: 1), Old(0)));
        var e = Assert.Single(Snap().Artifacts);
        Assert.Equal(2, e.Version);
        Assert.Equal(ArtifactChange.Updated, e.Change);
        Assert.Equal(T0.AddMinutes(10), e.At);
        Assert.Equal("Erster Titel", e.Title);
    }

    [Fact]
    public void Kurzer_Link_und_Uuid_Link_sind_ein_Eintrag()
    {
        _t.Apply(Publish("t1"), Live(0));
        _t.Apply(new ArtifactCall("t2", Link, Link, null, null, null, null, ArtifactChange.Updated, null), Live(1));
        _t.Apply(new ArtifactCall("t3", Uuid, UuidLink, null, null, null, null, ArtifactChange.Deleted, null), Live(2));
        var e = Assert.Single(Snap().Artifacts);
        Assert.Equal(Uuid, e.Key);
        Assert.Equal(ArtifactChange.Deleted, e.Change);
        Assert.Equal("Seite", e.Title);
        Assert.False(e.Unseen);
    }

    [Fact]
    public void Titel_bleibt_wenn_ein_spaeterer_Aufruf_keinen_hat()
    {
        _t.Apply(Publish("t1"), Live(0));
        _t.Apply(Publish("t2", title: null, version: 2, change: ArtifactChange.Updated), Live(1));
        Assert.Equal("Seite", Assert.Single(Snap().Artifacts).Title);
    }

    [Fact]
    public void Typ_Titel_aus_Quickstart_auch_nachtraeglich()
    {
        const string typeUrl = "https://claude.ai/artifact/TypIdTypIdTypIdTypIdTy";
        _t.Apply(Publish("t1", typeUrl: typeUrl), Live(0));
        Assert.Null(Assert.Single(Snap().Artifacts).TypeTitle);
        var v = _t.Version;
        _t.ApplyTypes([new ArtifactTypeInfo(typeUrl, "Whiteboard")]);
        Assert.Equal("Whiteboard", Assert.Single(Snap().Artifacts).TypeTitle);
        Assert.True(_t.Version > v);
    }

    [Fact]
    public void Live_Aufruf_ist_ungesehen_nachgelesener_nicht()
    {
        _t.Apply(Publish("t1"), Live(0));
        _t.Apply(Plain("n1", "Zwei", "Zwei"), Old(1));
        var list = Snap().Artifacts;
        Assert.True(list.Single(a => a.Key == Uuid).Unseen);
        var nachgelesen = list.Single(a => a.Key == "Zwei");
        Assert.False(nachgelesen.Unseen);
        Assert.True(nachgelesen.Backfilled);
    }

    [Fact]
    public void MarkSeen_loescht_nur_diesen_Punkt()
    {
        _t.Apply(Publish("t1"), Live(0));
        _t.Apply(Plain("t2", "Zwei", "Zwei"), Live(1));
        Assert.True(_t.MarkSeen(Link));   // auch über den Alias
        var list = Snap().Artifacts;
        Assert.False(list.Single(a => a.Key == Uuid).Unseen);
        Assert.True(list.Single(a => a.Key == "Zwei").Unseen);
        Assert.False(_t.MarkSeen(Uuid));
        Assert.False(_t.MarkSeen("unbekannt"));
    }

    [Fact]
    public void Geloescht_bleibt_mit_Titel()
    {
        _t.Apply(Publish("t1"), Live(0));
        _t.Apply(new ArtifactCall("t2", Uuid, UuidLink, null, null, null, null, ArtifactChange.Deleted, null), Live(1));
        var e = Assert.Single(Snap().Artifacts);
        Assert.Equal(ArtifactChange.Deleted, e.Change);
        Assert.Equal("Seite", e.Title);
        Assert.False(e.Unseen);
    }

    [Fact]
    public void Snapshot_neueste_zuerst()
    {
        _t.Apply(Plain("a", "A", "A"), Live(0));
        _t.Apply(Plain("b", "B", "B"), Live(2));
        _t.Apply(Plain("c", "C", "C"), Live(1));
        Assert.Equal(["B", "C", "A"], Snap().Artifacts.Select(a => a.Title));
    }

    [Fact]
    public void Version_steigt_nur_bei_Aenderung()
    {
        _t.Apply(Publish("t1"), Live(0));
        var v = _t.Version;
        Assert.False(_t.Apply(Publish("t1"), Live(0)));
        _t.ApplyTypes([]);
        Assert.False(_t.MarkSeen("unbekannt"));
        Assert.Equal(v, _t.Version);
        _t.MarkSeen(Uuid);
        Assert.Equal(v + 1, _t.Version);
        Assert.Equal(_t.Version, Snap().Version);
    }

    [Fact]
    public void Wer_und_Sitzung_aus_der_Herkunft()
    {
        _t.Apply(Publish("t1"), Live(0, session: "alt", agent: "a1"));
        var e = _t.Snapshot(s => s == "neu", a => "Name " + a, j => j, T0).Artifacts.Single();
        Assert.Equal(ArtifactWhoKind.Agent, e.WhoKind);
        Assert.Equal("Name a1", e.WhoName);
        Assert.False(e.CurrentSession);
    }

    [Fact]
    public void Json_camelCase_mit_kleinen_Enums()
    {
        _t.Apply(Publish("t1"), Live(0));
        var json = JsonSerializer.Serialize(Snap().Artifacts[0], ClaudeCockpit.Core.Text.Json.Web);
        Assert.Contains("\"change\":\"created\"", json);
        Assert.Contains("\"kind\":\"page\"", json);
        Assert.Contains("\"whoKind\":\"lead\"", json);
        Assert.Contains("\"currentSession\":true", json);
    }

    // ---- neu angelegte Artefakte und Nachschlagen

    [Fact]
    public void TakeCreated_nur_neue_aus_Hooks()
    {
        Assert.True(_t.Apply(Publish("t1"), Live(0)));                                // neu aus dem Hook
        var v = _t.Version;
        Assert.Equal([new ArtifactCreatedNotice(Uuid, "Seite")], _t.TakeCreated());
        Assert.Empty(_t.TakeCreated());                                               // zweites Abholen leer
        Assert.Equal(v, _t.Version);                                                  // Abholen ändert den Stand nicht

        _t.Apply(Publish("t2", version: 2, change: ArtifactChange.Updated), Live(1));  // geändert: schon bekannt
        _t.Apply(Plain("u1", "U", "U", ArtifactChange.Updated), Live(2));             // unbekannt, aber nur geändert
        _t.Apply(Plain("d1", "D", "D", ArtifactChange.Deleted), Live(3));             // gelöscht
        _t.Apply(Plain("n1", "N", "N"), Old(4));                                      // nachgelesen
        Assert.Empty(_t.TakeCreated());

        _t.Apply(Plain("a1", "A", null), Live(5, agent: "a1"));
        _t.Apply(Plain("a2", "A", "Später", ArtifactChange.Updated), Live(6));
        _t.Apply(Plain("b1", "B", "Hintergrund"), Live(7, session: null, job: "e111df78"));
        Assert.Equal([new ArtifactCreatedNotice("A", "Später"), new ArtifactCreatedNotice("B", "Hintergrund")], _t.TakeCreated());

        // Vor dem Abholen wieder gelöscht: kein Hinweis.
        _t.Apply(Plain("c1", "C", "C"), Live(8));
        _t.Apply(Plain("c2", "C", null, ArtifactChange.Deleted), Live(9));
        Assert.Empty(_t.TakeCreated());

        // Derselbe Aufruf aus dem Nachlesen zählt nicht noch einmal.
        _t.Apply(Plain("e1", "E", "E"), Live(10));
        _t.Apply(Plain("e1", "E", "E"), Old(10));
        Assert.Single(_t.TakeCreated());
    }

    [Fact]
    public void TakeCreated_merkt_hoechstens_die_neuesten()
    {
        for (var i = 0; i < ArtifactTracker.MaxPendingCreated + 5; i++) _t.Apply(Plain("x" + i, "K" + i, "T" + i), Live(i));
        var taken = _t.TakeCreated();
        Assert.Equal(ArtifactTracker.MaxPendingCreated, taken.Count);
        Assert.Equal("K5", taken[0].Key);                                             // die ältesten fielen weg
        Assert.Equal("K" + (ArtifactTracker.MaxPendingCreated + 4), taken[^1].Key);
    }

    [Fact]
    public void Lookup_ueber_Alias()
    {
        _t.Apply(Publish("t1"), Live(0));
        var v = _t.Version;
        var expected = new ArtifactLookup(Uuid, UuidLink, "Seite", false);
        Assert.Equal(expected, _t.Lookup(Uuid));                                     // artifact_id
        Assert.Equal(expected, _t.Lookup(Link));                                     // kurzer Link
        Assert.Equal(expected, _t.Lookup(UuidLink));                                 // Link mit UUID
        Assert.Null(_t.Lookup("unbekannt"));
        Assert.Null(_t.Lookup(""));
        Assert.Null(_t.Lookup(null!));
        Assert.Equal(v, _t.Version);                                                 // Nachschlagen ändert nichts

        _t.Apply(new ArtifactCall("t2", Uuid, UuidLink, null, null, null, null, ArtifactChange.Deleted, null), Live(1));
        Assert.Equal(expected with { Deleted = true }, _t.Lookup(Link));
    }

    // ---- gelesen, geöffnet, verlinkt; gelöscht als Merkmal

    /// <summary>Bezug über den kurzen Link (Alias des Eintrags aus <see cref="Publish"/>), ohne Titel, Art und Version.</summary>
    private static ArtifactCall Access(string id, ArtifactChange change, string? title = null) =>
        new(id, Link, Link, title, null, null, null, change, null);

    private static ArtifactCall Delete(string id) =>
        new(id, Uuid, UuidLink, null, null, null, null, ArtifactChange.Deleted, null);

    [Theory]
    [InlineData(ArtifactChange.Read)]
    [InlineData(ArtifactChange.Opened)]
    [InlineData(ArtifactChange.Linked)]
    public void Gelesen_setzt_keinen_Punkt(ArtifactChange change)
    {
        Assert.True(_t.Apply(Plain("r1", "Neu", null, change), Live(0)));            // neues Artefakt nur über den Bezug
        var e = Assert.Single(Snap().Artifacts);
        Assert.False(e.Unseen);
        Assert.Equal(change, e.Change);
        Assert.False(e.Deleted);
        Assert.Empty(_t.TakeCreated());                                              // kein Hinweis „Neues Artefakt“

        _t.Apply(Publish("t1"), Live(1));
        Assert.True(_t.MarkSeen(Uuid));
        Assert.True(_t.Apply(Access("r2", change), Live(2)));                        // bekannt und gesehen: bleibt ohne Punkt
        var seen = Snap().Artifacts.Single(a => a.Key == Uuid);
        Assert.False(seen.Unseen);
        Assert.Equal(change, seen.Change);
    }

    [Fact]
    public void Gelesen_nach_neu_aendert_nur_letzten_Bezug()
    {
        const string typeUrl = "https://claude.ai/artifact/TypIdTypIdTypIdTypIdTy";
        _t.Apply(Publish("t1", version: 3, typeUrl: typeUrl), Live(0));
        _t.ApplyTypes([new ArtifactTypeInfo(typeUrl, "Whiteboard")]);
        Assert.True(_t.Apply(Access("r1", ArtifactChange.Read), Live(5)));
        var e = Assert.Single(Snap().Artifacts);
        Assert.Equal(ArtifactChange.Read, e.Change);
        Assert.Equal(T0.AddMinutes(5), e.At);
        Assert.Equal(3, e.Version);                                                  // ein fehlender Wert löscht keinen bekannten
        Assert.Equal(ArtifactKind.Typed, e.Kind);
        Assert.Equal("Whiteboard", e.TypeTitle);
        Assert.Equal("Seite", e.Title);
        Assert.True(e.Unseen);
        Assert.False(e.Deleted);

        // Ein älterer Bezug ändert den letzten nicht; ein geöffnet mit Titel ersetzt den Titel.
        _t.Apply(Access("o1", ArtifactChange.Opened, "Älter"), Live(1));
        Assert.Equal(ArtifactChange.Read, Assert.Single(Snap().Artifacts).Change);
        _t.Apply(Access("o2", ArtifactChange.Opened, "Neuer Titel"), Live(6));
        e = Assert.Single(Snap().Artifacts);
        Assert.Equal(ArtifactChange.Opened, e.Change);
        Assert.Equal("Neuer Titel", e.Title);
        Assert.Equal(3, e.Version);
        Assert.Equal(ArtifactKind.Typed, e.Kind);
    }

    [Fact]
    public void Geloescht_bleibt_nach_Link()
    {
        _t.Apply(Publish("t1"), Live(0));
        _t.Apply(Delete("t2"), Live(1));
        Assert.True(_t.Apply(Access("l1", ArtifactChange.Linked), Live(2)));
        var e = Assert.Single(Snap().Artifacts);
        Assert.True(e.Deleted);
        Assert.Equal(ArtifactChange.Linked, e.Change);
        Assert.Equal(T0.AddMinutes(2), e.At);
        Assert.False(e.Unseen);
        Assert.Equal("Seite", e.Title);
        Assert.True(_t.Lookup(Link)!.Deleted);
        var json = JsonSerializer.Serialize(e, ClaudeCockpit.Core.Text.Json.Web);
        Assert.Contains("\"change\":\"linked\"", json);
        Assert.Contains("\"deleted\":true", json);

        // gelesen und geöffnet ebenso; ein älteres „geändert“ (nachgelesen) hebt die Löschung nicht auf
        _t.Apply(Access("r1", ArtifactChange.Read), Live(3));
        _t.Apply(Access("o1", ArtifactChange.Opened), Live(4));
        _t.Apply(Publish("t0", version: 2, change: ArtifactChange.Updated), Old(0.5));
        e = Assert.Single(Snap().Artifacts);
        Assert.True(e.Deleted);
        Assert.Equal(ArtifactChange.Opened, e.Change);
        Assert.False(e.Unseen);
    }

    [Fact]
    public void Neu_nach_geloescht_hebt_auf()
    {
        _t.Apply(Publish("t1"), Live(0));
        _t.Apply(Delete("t2"), Live(1));
        Assert.True(Assert.Single(Snap().Artifacts).Deleted);
        Assert.True(_t.Apply(Publish("t3", version: 2), Live(2)));
        var e = Assert.Single(Snap().Artifacts);
        Assert.False(e.Deleted);
        Assert.Equal(ArtifactChange.Created, e.Change);
        Assert.True(e.Unseen);
        Assert.False(_t.Lookup(Uuid)!.Deleted);

        // geändert hebt ebenso auf; ein älteres „gelöscht“ (nachgelesen) setzt das Merkmal nicht
        _t.Apply(Delete("t4"), Live(3));
        Assert.True(Assert.Single(Snap().Artifacts).Deleted);
        _t.Apply(Publish("t5", version: 3, change: ArtifactChange.Updated), Live(4));
        Assert.False(Assert.Single(Snap().Artifacts).Deleted);
        _t.Apply(Delete("t6"), Old(3.5));
        e = Assert.Single(Snap().Artifacts);
        Assert.False(e.Deleted);
        Assert.Equal(ArtifactChange.Updated, e.Change);

        // Ein später nachgelesenes „gelöscht“, das jünger ist als der letzte Stand aus Claudes Werkzeugen, gilt auch hinter
        // einem jüngeren gelesen.
        _t.Apply(Access("r1", ArtifactChange.Read), Live(10));
        _t.Apply(Delete("t7"), Old(5));
        e = Assert.Single(Snap().Artifacts);
        Assert.True(e.Deleted);
        Assert.Equal(ArtifactChange.Read, e.Change);
        Assert.False(e.Unseen);
    }

    // ---- Nachschlagen für Anzeige und Browser – gelöscht, wenn Tracker oder Verzeichnis es sagt

    [Fact]
    public void Nachschlagen_geloescht_aus_Tracker_oder_Verzeichnis()
    {
        const string link = "https://claude.ai/artifact/X1";
        var asked = new List<string>();
        Func<string, ArtifactLookup?> Catalog(params ArtifactLookup[] rows) => k =>
        {
            asked.Add(k);
            return rows.FirstOrDefault(r => r.Key == k || r.Url == k);
        };
        var tracked = new ArtifactLookup(link, link, null, false);
        var listed = new ArtifactLookup("uuid-1", "https://claude.ai/artifact/X1", "Aus dem Verzeichnis", true);

        // Tracker kennt nur „verlinkt“, das Verzeichnis kennt es als gelöscht: gelöscht, Link aus dem Tracker, Titel ergänzt.
        Assert.Equal(new ArtifactLookup(link, link, "Aus dem Verzeichnis", true), ArtifactLookup.Combine(link, tracked, Catalog(listed)));
        // Der Schlüssel des Trackers trifft im Verzeichnis nicht, der Link schon (Alias).
        asked.Clear();
        Assert.True(ArtifactLookup.Combine("key-1", tracked with { Key = "key-1" }, Catalog(listed))!.Deleted);
        Assert.Equal(["key-1", link], asked);                                               // jede Kennung nur einmal gefragt
        // Werte des Trackers gehen vor; gelöscht im Tracker bleibt gelöscht.
        var own = new ArtifactLookup(link, link, "Eigener Titel", true);
        Assert.Equal(own, ArtifactLookup.Combine(link, own, Catalog(listed with { Deleted = false })));
        // Nur der Tracker bzw. nur das Verzeichnis.
        Assert.Equal(tracked, ArtifactLookup.Combine(link, tracked, Catalog()));
        Assert.Equal(listed, ArtifactLookup.Combine("uuid-1", null, Catalog(listed)));
        Assert.Null(ArtifactLookup.Combine("unbekannt", null, Catalog(listed)));
        // Tracker ohne Link: der des Verzeichnisses.
        Assert.Equal(link, ArtifactLookup.Combine("uuid-1", new ArtifactLookup("uuid-1", "", null, false), Catalog(listed))!.Url);
        Assert.Throws<ArgumentNullException>(() => ArtifactLookup.Combine(link, tracked, null!));
    }


    private static ArtifactCall Mention(string id, string? title = null) => Access(id, ArtifactChange.Mentioned, title);

    [Fact]
    public void Genannt_setzt_keinen_Punkt_und_meldet_kein_neues_Artefakt()
    {
        Assert.True(_t.Apply(Mention("m1", "Dashboard"), Live(0)));
        var e = Assert.Single(Snap().Artifacts);
        Assert.Equal(ArtifactChange.Mentioned, e.Change);
        Assert.Equal("Dashboard", e.Title);
        Assert.False(e.Unseen);
        Assert.False(e.Deleted);
        Assert.False(e.Backfilled);
        Assert.Empty(_t.TakeCreated());
        Assert.Contains("\"change\":\"mentioned\"", JsonSerializer.Serialize(e, ClaudeCockpit.Core.Text.Json.Web));
    }

    [Fact]
    public void Genannt_fuellt_nur_fehlenden_Titel()
    {
        _t.Apply(Publish("t1", title: "Echt"), Live(1));
        Assert.True(_t.Apply(Mention("m1", "Linktext"), Live(12)));                   // mehr als 10 Minuten später
        var e = Assert.Single(Snap().Artifacts);
        Assert.Equal("Echt", e.Title);
        Assert.Equal(ArtifactChange.Mentioned, e.Change);
        Assert.Equal(T0.AddMinutes(12), e.At);                                         // rückt nach oben
        Assert.True(e.Unseen);                                                         // der Punkt von „neu“ bleibt
    }

    [Fact]
    public void Werkzeugtitel_ersetzt_Nennungstitel_auch_aelter()
    {
        _t.Apply(Mention("m1", "Linktext"), Live(2));
        Assert.True(_t.Apply(Access("r1", ArtifactChange.Read, "Echt"), Old(1)));       // nachgelesen und älter
        var e = Assert.Single(Snap().Artifacts);
        Assert.Equal("Echt", e.Title);
        Assert.Equal(ArtifactChange.Mentioned, e.Change);                              // der jüngste Bezug bleibt
        Assert.Equal(T0.AddMinutes(2), e.At);

        // danach ist der Titel echt: eine jüngere Nennung ersetzt ihn nicht
        _t.Apply(Mention("m2", "Anderer Linktext"), Live(3));
        Assert.Equal("Echt", Assert.Single(Snap().Artifacts).Title);
        // ein älterer Titel aus einem Werkzeug ersetzt einen echten Titel nicht (unverändert)
        _t.Apply(Access("r0", ArtifactChange.Read, "Noch älter"), Old(0));
        Assert.Equal("Echt", Assert.Single(Snap().Artifacts).Title);
    }

    [Fact]
    public void Juengerer_Linktext_ersetzt_frueheren_schwachen_Titel()
    {
        _t.Apply(Mention("m1", "Alt"), Live(1));
        Assert.True(_t.Apply(Mention("m2", "Neu"), Live(2)));
        Assert.Equal("Neu", Assert.Single(Snap().Artifacts).Title);
        _t.Apply(Mention("m0", "Älter"), Old(0));                                     // älter: ersetzt den schwachen nicht
        Assert.Equal("Neu", Assert.Single(Snap().Artifacts).Title);
        // jünger als der schwache Titel, aber älter als der letzte Bezug: ersetzt ihn (Zeit des Titels zählt)
        _t.Apply(Access("r1", ArtifactChange.Read), Live(5));
        _t.Apply(Mention("m3", "Zwischen"), Old(3));
        Assert.Equal("Zwischen", Assert.Single(Snap().Artifacts).Title);
    }

    [Fact]   // eine Nennung ohne Zeitstempel (Zeit = MinValue) füllt, ersetzt aber nichts Jüngeres
    public void Genannt_ohne_Zeitstempel_fuellt_nur_und_ersetzt_keinen_juengeren_schwachen_Titel()
    {
        var none = new ArtifactSource(DateTimeOffset.MinValue, "s1", null, null, true);
        Assert.True(_t.Apply(Mention("m0", "Ohne Zeit"), none));
        var e = Assert.Single(Snap().Artifacts);
        Assert.Equal("Ohne Zeit", e.Title);                                            // füllt den fehlenden Titel
        Assert.Equal(ArtifactChange.Mentioned, e.Change);
        Assert.False(e.Unseen);
        Assert.True(_t.Lookup(Link)!.TitleWeak);

        _t.Apply(Mention("m1", "Mit Zeit"), Live(2));                                  // eine datierte Nennung ersetzt ihn
        Assert.Equal("Mit Zeit", Assert.Single(Snap().Artifacts).Title);

        _t.Apply(Mention("m2", "Wieder ohne Zeit"), none);                             // älter: ersetzt den schwachen nicht
        var after = Assert.Single(Snap().Artifacts);
        Assert.Equal("Mit Zeit", after.Title);
        Assert.Equal(T0.AddMinutes(2), after.At);                                      // und rückt nicht nach oben
    }

    [Fact]
    public void Genannt_ohne_Titel_loescht_keinen()
    {
        _t.Apply(Publish("t1", title: "Echt"), Live(0));
        _t.Apply(Mention("m1"), Live(1));
        Assert.Equal("Echt", Assert.Single(Snap().Artifacts).Title);

        _t.Apply(Plain("m2", "Nur", "Schwach", ArtifactChange.Mentioned), Live(2));
        _t.Apply(Plain("m3", "Nur", null, ArtifactChange.Mentioned), Live(3));
        Assert.Equal("Schwach", Snap().Artifacts.Single(a => a.Key == "Nur").Title);
    }

    [Fact]
    public void Genannt_aendert_Art_Version_Typ_nicht()
    {
        const string typeUrl = "https://claude.ai/artifact/TypIdTypIdTypIdTypIdTy";
        _t.Apply(Publish("t1", version: 3, typeUrl: typeUrl), Live(0));
        _t.ApplyTypes([new ArtifactTypeInfo(typeUrl, "Whiteboard")]);
        Assert.True(_t.Apply(Mention("m1"), Live(15)));                               // mehr als 10 Minuten später
        var e = Assert.Single(Snap().Artifacts);
        Assert.Equal(ArtifactChange.Mentioned, e.Change);
        Assert.Equal(3, e.Version);
        Assert.Equal(ArtifactKind.Typed, e.Kind);
        Assert.Equal("Whiteboard", e.TypeTitle);
        Assert.Equal("Seite", e.Title);
        Assert.Equal(T0.AddMinutes(15), e.At);
    }

    [Fact]
    public void Genannt_laesst_geloescht_stehen()
    {
        _t.Apply(Publish("t1"), Live(0));
        _t.Apply(Delete("t2"), Live(1));
        Assert.True(_t.Apply(Mention("m1", "Linktext"), Live(12)));                   // mehr als 10 Minuten später
        var e = Assert.Single(Snap().Artifacts);
        Assert.True(e.Deleted);
        Assert.False(e.Unseen);
        Assert.Equal(ArtifactChange.Mentioned, e.Change);
        Assert.Equal("Seite", e.Title);
        Assert.True(_t.Lookup(Link)!.Deleted);
    }

    [Fact]
    public void Nachschlagen_Linktext_weicht_dem_Titel_des_Verzeichnisses()
    {
        // ein Linktext überschreibt nie einen Titel aus dem Verzeichnis
        const string link = "https://claude.ai/artifact/X2";
        _t.Apply(new ArtifactCall("m1", link, link, "hier", null, null, null, ArtifactChange.Mentioned, null), Live(0));
        var tracked = _t.Lookup(link)!;
        Assert.Equal("hier", tracked.Title);
        Assert.True(tracked.TitleWeak);
        var listed = new ArtifactLookup("uuid-2", link, "Echter Name", false);
        var combined = ArtifactLookup.Combine(link, tracked, k => k == link ? listed : null)!;
        Assert.Equal("Echter Name", combined.Title);
        Assert.Equal(link, combined.Key);
        // ohne Titel im Verzeichnis bleibt der Linktext
        Assert.Equal("hier", ArtifactLookup.Combine(link, tracked, k => k == link ? listed with { Title = null } : null)!.Title);

        // ein echter Titel im Tracker geht weiter vor
        _t.Apply(new ArtifactCall("r1", link, link, "Aus Werkzeug", null, null, null, ArtifactChange.Read, null), Live(1));
        var strong = _t.Lookup(link)!;
        Assert.False(strong.TitleWeak);
        Assert.Equal("Aus Werkzeug", ArtifactLookup.Combine(link, strong, k => k == link ? listed : null)!.Title);
    }

    // ---- der schwache Titel steht als titleWeak im Schnappschuss, auch wenn der jüngste
    //      Bezug danach einer ohne Titel ist (verlinkt, geöffnet)

    [Fact]
    public void Schwacher_Titel_bleibt_im_Schnappschuss_nach_Bezug_ohne_Titel()
    {
        _t.Apply(Mention("m1", "das Dashboard"), Live(0));
        var e = Assert.Single(Snap().Artifacts);
        Assert.True(e.TitleWeak);
        Assert.Contains("\"titleWeak\":true", JsonSerializer.Serialize(e, ClaudeCockpit.Core.Text.Json.Web));

        Assert.True(_t.Apply(Access("l1", ArtifactChange.Linked), Live(1)));          // verlinkt, ohne Titel
        e = Assert.Single(Snap().Artifacts);
        Assert.Equal((ArtifactChange.Linked, "das Dashboard", true), (e.Change, e.Title, e.TitleWeak));
        _t.Apply(Access("o1", ArtifactChange.Opened), Live(2));                        // geöffnet, ohne Titel
        Assert.True(Assert.Single(Snap().Artifacts).TitleWeak);

        // derselbe Text als Titel eines älteren Werkzeugaufrufs: nur das Merkmal ändert sich – das ist eine Änderung
        var v = _t.Version;
        Assert.True(_t.Apply(Access("r1", ArtifactChange.Read, "das Dashboard"), Old(0.5)));
        Assert.True(_t.Version > v);
        e = Assert.Single(Snap().Artifacts);
        Assert.Equal((ArtifactChange.Opened, "das Dashboard", false), (e.Change, e.Title, e.TitleWeak));
        Assert.Contains("\"titleWeak\":false", JsonSerializer.Serialize(e, ClaudeCockpit.Core.Text.Json.Web));
    }

    // ---- Eine Nennung überschreibt Änderung und Zeit eines Bezugs aus einem
    //      Werkzeugaufruf (neu, geändert, gelöscht) desselben Artefakts nicht, wenn dieser höchstens 10 Minuten älter ist;
    //      einen fehlenden Titel ergänzt sie weiter (schwach). Live und Nachlesen gleich, auch in anderer Reihenfolge.

    [Fact]
    public void Nennung_kurz_nach_neu_bleibt_neu()
    {
        Assert.Equal(TimeSpan.FromMinutes(10), ArtifactMentions.ToolChangeWindow);
        _t.Apply(Publish("t1", title: null), Live(0, agent: "a1"));
        _t.Apply(Mention("m1", "Linktext"), Live(1));
        var e = Assert.Single(Snap().Artifacts);
        Assert.Equal((ArtifactChange.Created, T0, ArtifactWhoKind.Agent, "a1"), (e.Change, e.At, e.WhoKind, e.WhoName));
        Assert.Equal(UuidLink, e.Url);                                                 // Link des Werkzeugs
        Assert.True(e.Unseen);                                                         // Punkt von „neu“
        Assert.Equal(("Linktext", true), (e.Title, e.TitleWeak));                      // fehlender Titel aus der Nennung, schwach

        _t.Apply(Mention("m2"), Live(10));                                             // genau 10 Minuten: ebenso
        Assert.Equal((ArtifactChange.Created, T0), (Snap().Artifacts[0].Change, Snap().Artifacts[0].At));

        Assert.True(_t.Apply(Mention("m3"), Live(11)));                                // nach 11 Minuten: von Claude genannt
        e = Assert.Single(Snap().Artifacts);
        Assert.Equal((ArtifactChange.Mentioned, T0.AddMinutes(11), ArtifactWhoKind.Lead), (e.Change, e.At, e.WhoKind));
        Assert.True(e.Unseen);                                                         // der Punkt bleibt
    }

    [Fact]
    public void Nennung_kurz_nach_geloescht_bleibt_geloescht()
    {
        _t.Apply(Publish("t1"), Live(0));
        _t.Apply(Delete("t2"), Live(20));
        _t.Apply(Mention("m1", "Linktext"), Live(21));
        var e = Assert.Single(Snap().Artifacts);
        Assert.Equal((ArtifactChange.Deleted, T0.AddMinutes(20), true, "Seite"), (e.Change, e.At, e.Deleted, e.Title));

        Assert.True(_t.Apply(Mention("m2"), Live(31)));                                // 11 Minuten nach dem Löschen
        e = Assert.Single(Snap().Artifacts);
        Assert.Equal((ArtifactChange.Mentioned, T0.AddMinutes(31), true), (e.Change, e.At, e.Deleted));
    }

    [Fact]
    public void Nennung_kurz_nach_geaendert_bleibt_geaendert_nur_Werkzeugbezuege_zaehlen()
    {
        _t.Apply(Publish("t1"), Live(0));
        _t.Apply(Publish("t2", version: 2, change: ArtifactChange.Updated), Live(30));
        _t.Apply(Mention("m1"), Live(35));
        var e = Assert.Single(Snap().Artifacts);
        Assert.Equal((ArtifactChange.Updated, T0.AddMinutes(30), 2), (e.Change, e.At, e.Version));

        _t.Apply(Access("l1", ArtifactChange.Linked), Live(50));
        Assert.True(_t.Apply(Mention("m2"), Live(51)));
        Assert.Equal(ArtifactChange.Mentioned, Assert.Single(Snap().Artifacts).Change);

        // liegt ein Lesen zwischen „neu“ und der Nennung, bleibt das Lesen der jüngste Bezug (die Nennung zählt nicht)
        var other = new ArtifactTracker();
        other.Apply(Publish("t1"), Live(0));
        other.Apply(Access("r1", ArtifactChange.Read), Live(1));
        other.Apply(Mention("m1"), Live(2));
        var o = Assert.Single(other.Snapshot(_ => true, a => a, j => j, T0.AddHours(1)).Artifacts);
        Assert.Equal((ArtifactChange.Read, T0.AddMinutes(1)), (o.Change, o.At));
    }

    [Fact]
    public void Nachlesen_in_anderer_Reihenfolge_gibt_dasselbe()
    {
        // Das Nachlesen liest erst das Hauptprotokoll (Schlussantwort mit der Nennung), dann die Agentenprotokolle (erstellt).
        _t.Apply(Mention("m1", "Linktext"), Old(1));
        Assert.Equal(ArtifactChange.Mentioned, Assert.Single(Snap().Artifacts).Change);
        Assert.True(_t.Apply(Publish("t1", title: null), Old(0)));
        var e = Assert.Single(Snap().Artifacts);
        Assert.Equal((ArtifactChange.Created, T0, "Linktext", true), (e.Change, e.At, e.Title, e.TitleWeak));
        Assert.False(e.Unseen);                                                        // nachgelesen: kein Punkt

        // mit einem Lesen dazwischen, in umgekehrter Reihenfolge gelesen: wie in der Reihenfolge der Zeit das Lesen
        var other = new ArtifactTracker();
        other.Apply(Access("r1", ArtifactChange.Read), Old(0.5));
        other.Apply(Mention("m1"), Old(1));
        other.Apply(Publish("t1"), Old(0));
        var o = Assert.Single(other.Snapshot(_ => true, a => a, j => j, T0.AddHours(1)).Artifacts);
        Assert.Equal((ArtifactChange.Read, T0.AddMinutes(0.5)), (o.Change, o.At));

        // eine spätere Nennung außerhalb des Fensters gilt wieder
        Assert.True(_t.Apply(Mention("m2"), Old(12)));
        Assert.Equal(ArtifactChange.Mentioned, Assert.Single(Snap().Artifacts).Change);
    }

    // ---- Fix „Artefakte nur mit kryptischem Namen“: Nennung zuerst (Schlüssel = Link, ohne Titel), danach der Aufruf des Servers claude-artifacts
    [Fact]
    public void Nennung_zuerst_dann_Werkzeugaufruf_mit_slug_fuehrt_zu_einem_Eintrag_mit_Titel()
    {
        const string shortLink = "https://claude.ai/artifact/KurzLinkKurzLinkKurz01";
        const string slug = "5e7a1c00-1111-4222-8333-999988887777";
        Assert.True(_t.Apply(new ArtifactCall("m1", shortLink, shortLink, null, null, null, null, ArtifactChange.Mentioned, null), Live(0)));
        var call = ArtifactCalls.Interpret("mcp__claude-artifacts__publish_files", "t1",
            System.Text.Json.JsonDocument.Parse("""{"title":"Beispielbericht","files":[{"as":"index.html","path":"p"}]}""").RootElement,
            System.Text.Json.JsonDocument.Parse($$"""[{"type":"text","text":"{\"seq\":1,\"slug\":\"{{slug}}\",\"title\":\"Beispielbericht\",\"url\":\"{{shortLink}}\"}"}]""").RootElement,
            null, false);
        Assert.NotNull(call);
        _t.Apply(call!, Live(1));
        var e = Assert.Single(Snap().Artifacts);
        Assert.Equal("Beispielbericht", e.Title);
    }
}
