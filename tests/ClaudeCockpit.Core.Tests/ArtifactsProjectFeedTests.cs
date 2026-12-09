// ArtifactsProjectFeedTests.cs – Reihenfolge der Nachrichten artifacts-project an die Seite und was eine neu geladene Seite
//                                bekommt
// Zweck: Eine reine Fortschrittsmeldung (entries null) lässt nie eine neuere Liste fallen; eine ältere Meldung fällt weg,
//        außer eine Liste, die neuer ist als die zuletzt gezeigte – dann folgt ihr der neuere Lesestand; der Handschlag
//        bringt die letzte Liste und danach den neueren Lesestand. Dazu die Form der Fortschrittsmeldung.
// Stand: 2026-11-19
using System.Text.Json;
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArtifactsProjectFeedTests
{
    private static string List(int n) => $"liste-{n}";
    private static string State(int n) => $"stand-{n}";

    [Fact]
    public void In_Reihenfolge_geht_alles_durch()
    {
        var feed = new ArtifactsProjectFeed();
        Assert.Empty(feed.Handshake());                          // noch nichts
        Assert.Equal([List(1)], feed.Offer(1, hasEntries: true, List(1)));
        Assert.Equal([State(2)], feed.Offer(2, hasEntries: false, State(2)));
        Assert.Equal([State(3)], feed.Offer(3, hasEntries: false, State(3)));
        Assert.Equal([List(1), State(3)], feed.Handshake());     // letzte Liste, dann der neuere Lesestand
        Assert.Equal([List(4)], feed.Offer(4, hasEntries: true, List(4)));
        Assert.Equal([List(4)], feed.Handshake());               // die Liste trägt den neuesten Stand selbst
    }

    [Fact]
    public void Fortschritt_laesst_keine_neuere_Liste_fallen()
    {
        // die kleine Meldung 6 kommt vor der großen Liste 5 an.
        var feed = new ArtifactsProjectFeed();
        feed.Offer(1, true, List(1));
        Assert.Equal([State(6)], feed.Offer(6, false, State(6)));
        Assert.Equal([List(5), State(6)], feed.Offer(5, true, List(5)));   // die Liste geht durch, der neuere Stand folgt
        Assert.Equal([List(5), State(6)], feed.Handshake());
        // Ältere Meldungen danach fallen weg: eine ältere Liste und jeder Stand, der nicht neuer ist.
        Assert.Empty(feed.Offer(3, true, List(3)));
        Assert.Empty(feed.Offer(4, false, State(4)));
        Assert.Empty(feed.Offer(6, false, State(6)));
        Assert.Empty(feed.Offer(5, true, List(5)));
    }

    [Fact]
    public void Aelterer_Stand_nach_neuerer_Liste_faellt_weg()
    {
        var feed = new ArtifactsProjectFeed();
        feed.Offer(4, true, List(4));
        Assert.Empty(feed.Offer(3, false, State(3)));   // älter als die Liste: deren Stand ist neuer
        Assert.Equal([List(4)], feed.Handshake());
    }

    [Fact]
    public void Handschlag_ohne_Liste_bringt_nichts()
    {
        // Eine neu geladene Seite bekommt nie nur einen Stand ohne Liste.
        var feed = new ArtifactsProjectFeed();
        Assert.Equal([State(1)], feed.Offer(1, false, State(1)));
        Assert.Empty(feed.Handshake());
        Assert.Throws<ArgumentOutOfRangeException>(() => feed.Offer(0, true, List(0)));
        Assert.Throws<ArgumentNullException>(() => feed.Offer(2, true, null!));
    }

    [Fact]
    public void Fortschrittsmeldung_traegt_entries_null()
    {
        using var doc = JsonDocument.Parse(HostMessages.ArtifactsProject(null, reading: true, progress: 42));
        var root = doc.RootElement;
        Assert.Equal("artifacts-project", root.GetProperty("type").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("entries").ValueKind);   // unverändert
        Assert.True(root.GetProperty("reading").GetBoolean());
        Assert.Equal(42, root.GetProperty("progress").GetInt32());
        using var end = JsonDocument.Parse(HostMessages.ArtifactsProject(null, reading: false, progress: 42));
        Assert.Equal(JsonValueKind.Null, end.RootElement.GetProperty("entries").ValueKind);
        Assert.Equal(JsonValueKind.Null, end.RootElement.GetProperty("progress").ValueKind);
    }
}
