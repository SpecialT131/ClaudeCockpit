// ArchiveFolderQuestionTests.cs – Frage beim Ordnerwechsel des Archivs
// Zweck: Regeln der Frage (ArchiveMoveRules: wann gefragt wird, wann „Ja“ geht), Kennung der offenen Frage
//        (ArchiveFolderPending: steigend, eine neue ersetzt die alte, genau einmal einzulösen), die Nachrichten
//        archive-folder-ask und archive-alert und der strenge Parser von archive-folder-answer. Rein, ohne Fenster und Dateien.
// Stand: 2026-12-03
using System.Text.Json;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArchiveFolderQuestionTests
{
    private const long Gib = 1L << 30;

    private static JsonElement Json(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static ArchiveFolderQuestion Q(int id, string to = @"D:\B") => new(id, "default", null, @"C:\A", to, Gib, 10 * Gib, "D:");

    // ── ArchiveMoveRules ────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void CanMove_Grenze()
    {
        Assert.True(ArchiveMoveRules.CanMove(3 * Gib, 5 * Gib));        // frei − Größe = 2 GiB
        Assert.False(ArchiveMoveRules.CanMove(3 * Gib, 5 * Gib - 1));   // ein Byte zu wenig
        Assert.True(ArchiveMoveRules.CanMove(0, ArchiveSpace.PauseBytes));
        Assert.False(ArchiveMoveRules.CanMove(10 * Gib, Gib));
        Assert.False(new ArchiveFolderQuestion(1, "default", null, @"C:\A", @"D:\B", 3 * Gib, 4 * Gib, "D:").CanMove);
        Assert.True(new ArchiveFolderQuestion(1, "default", null, @"C:\A", @"D:\B", 3 * Gib, 5 * Gib, "D:").CanMove);
    }

    [Fact]
    public void CanMove_unbekannt_true()
    {
        Assert.True(ArchiveMoveRules.CanMove(null, 1));
        Assert.True(ArchiveMoveRules.CanMove(10 * Gib, null));
        Assert.True(ArchiveMoveRules.CanMove(null, null));
        Assert.True(new ArchiveFolderQuestion(1, "default", null, @"C:\A", @"D:\B", null, 0, "D:").CanMove);
    }

    [Fact]
    public void Ask_nicht_bei_gleichem_Ort()
    {
        Assert.False(ArchiveMoveRules.Ask(@"C:\A", @"c:\a\", _ => true));
        Assert.False(ArchiveMoveRules.Ask(@"C:\A\", @"C:\A", _ => true));
        Assert.False(ArchiveMoveRules.Ask(@"D:\", @"d:\", _ => true));
    }

    [Fact]
    public void Ask_ohne_Archiv_am_alten_Ort_false()
    {
        var asked = new List<string>();
        Assert.False(ArchiveMoveRules.Ask(@"C:\A\", @"D:\B", f =>
        {
            asked.Add(f);
            return false;
        }));
        Assert.Equal([@"C:\A"], asked);   // gefragt wird nur nach dem alten Ort, in der Form von CleanFolder
    }

    [Fact]
    public void Ask_ohne_alten_Ort_false()
    {
        Assert.False(ArchiveMoveRules.Ask(null, @"D:\B", _ => true));
        Assert.False(ArchiveMoveRules.Ask("", @"D:\B", _ => true));
        Assert.False(ArchiveMoveRules.Ask(@"\\server\share\a", @"D:\B", _ => true));   // ungültiger alter Ort (UNC)
    }

    [Fact]
    public void Ask_mit_Archiv_true()
    {
        Assert.True(ArchiveMoveRules.Ask(@"C:\A", @"D:\B", f => f == @"C:\A"));
        // Ineinander liegende Orte sind verschiedene Orte: gefragt wird, „Ja“ scheitert am Mover (NestedError) ohne zu löschen.
        Assert.True(ArchiveMoveRules.Ask(@"C:\A", @"C:\A\Neu", f => f == @"C:\A"));
        Assert.True(ArchiveMoveRules.Ask(@"C:\A\Alt", @"C:\A", f => f == @"C:\A\Alt"));
    }

    // ── ArchiveFolderPending ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Pending_vergibt_steigende_Kennungen()
    {
        var pending = new ArchiveFolderPending();
        var first = pending.Open(id => Q(id));
        var second = pending.Open(id => Q(id));
        Assert.Equal(1, first.Id);
        Assert.Equal(2, second.Id);
        Assert.Same(second, pending.Take(2));
        Assert.Equal(3, pending.Open(id => Q(id)).Id);   // nach dem Einlösen weiter steigend, nie wieder eine alte Kennung
        Assert.Throws<InvalidOperationException>(() => pending.Open(_ => Q(99)));   // die Frage muss die vergebene Kennung tragen
    }

    [Fact]
    public void Pending_neue_Frage_ersetzt_alte()
    {
        var pending = new ArchiveFolderPending();
        var old = pending.Open(id => Q(id, @"D:\Alt"));
        var fresh = pending.Open(id => Q(id, @"D:\Neu"));
        Assert.Null(pending.Take(old.Id));   // veraltete Antwort (zweite Ordnerwahl, Seite neu geladen)
        Assert.Same(fresh, pending.Take(fresh.Id));
    }

    [Fact]
    public void Pending_Take_nur_einmal()
    {
        var pending = new ArchiveFolderPending();
        var q = pending.Open(id => Q(id));
        Assert.Null(pending.Take(q.Id + 1));   // fremde Kennung: nichts, die Frage bleibt offen
        Assert.Null(pending.Take(0));
        Assert.Same(q, pending.Take(q.Id));
        Assert.Null(pending.Take(q.Id));       // zweite Antwort derselben Frage: verworfen
    }

    [Fact]
    public void Pending_Clear()
    {
        var pending = new ArchiveFolderPending();
        var q = pending.Open(id => Q(id));
        pending.Clear();
        Assert.Null(pending.Take(q.Id));
        pending.Clear();   // ohne offene Frage: nichts
        Assert.Equal(q.Id + 1, pending.Open(id => Q(id)).Id);
    }

    // ── Nachrichten ─────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void ArchiveFolderAsk_Felder()
    {
        var q = new ArchiveFolderQuestion(7, "project", @"C:\Projekte\Demo", @"E:\Alt", @"F:\Neu", 3 * Gib, 4 * Gib, "F:");
        var json = Json(HostMessages.ArchiveFolderAsk(q));
        Assert.Equal(["type", "id", "target", "project", "from", "to", "bytes", "freeBytes", "drive", "canMove"],
            json.EnumerateObject().Select(p => p.Name));
        Assert.Equal("archive-folder-ask", json.GetProperty("type").GetString());
        Assert.Equal(7, json.GetProperty("id").GetInt32());
        Assert.Equal("project", json.GetProperty("target").GetString());
        Assert.Equal(@"C:\Projekte\Demo", json.GetProperty("project").GetString());
        Assert.Equal(@"E:\Alt", json.GetProperty("from").GetString());
        Assert.Equal(@"F:\Neu", json.GetProperty("to").GetString());
        Assert.Equal(3 * Gib, json.GetProperty("bytes").GetInt64());
        Assert.Equal(4 * Gib, json.GetProperty("freeBytes").GetInt64());
        Assert.Equal("F:", json.GetProperty("drive").GetString());
        Assert.False(json.GetProperty("canMove").GetBoolean());   // 4 − 3 GiB < 2 GiB Reserve

        var unknown = Json(HostMessages.ArchiveFolderAsk(new ArchiveFolderQuestion(1, "default", null, @"C:\A", @"D:\B", null, null, null)));
        foreach (var name in new[] { "project", "bytes", "freeBytes", "drive" })
            Assert.Equal(JsonValueKind.Null, unknown.GetProperty(name).ValueKind);
        Assert.True(unknown.GetProperty("canMove").GetBoolean());   // unbekannt sperrt „Ja“ nicht
        Assert.Throws<ArgumentNullException>(() => HostMessages.ArchiveFolderAsk(null!));
    }

    [Fact]
    public void ArchiveAlert_room_space_null()
    {
        Assert.Equal("""{"type":"archive-alert","reason":"room"}""", HostMessages.ArchiveAlert(ArchiveSchedule.RoomBannerKey));
        Assert.Equal("""{"type":"archive-alert","reason":"space"}""", HostMessages.ArchiveAlert(ArchiveSchedule.SpaceBannerKey));
        Assert.Equal("""{"type":"archive-alert","reason":null}""", HostMessages.ArchiveAlert(null));
        Assert.Throws<ArgumentOutOfRangeException>(() => HostMessages.ArchiveAlert("folder"));   // nur die Gründe von ArchiveSchedule.Alert
        Assert.Throws<ArgumentOutOfRangeException>(() => HostMessages.ArchiveAlert("Room"));
    }

    [Theory]
    [InlineData("move")]
    [InlineData("keep")]
    [InlineData("cancel")]
    public void ArchiveFolderAnswer_gueltig(string choice)
    {
        var parsed = WebMessageParser.Parse("{\"type\":\"archive-folder-answer\",\"id\":3,\"choice\":\"" + choice + "\"}");
        Assert.Equal(new ArchiveFolderAnswerMessage(3, choice), parsed);
        Assert.Equal("archive-folder-answer", WebMessageParser.TypeName(parsed!));
        Assert.False(WebMessageParser.IsTerminalMessage(parsed!));
        Assert.Equal(new ArchiveFolderAnswerMessage(int.MaxValue, "keep"),
            WebMessageParser.Parse("""{"type":"archive-folder-answer","id":2147483647,"choice":"keep","x":1}"""));
        Assert.Equal(new[] { "move", "keep", "cancel" },
            new[] { ArchiveFolderAnswerMessage.Move, ArchiveFolderAnswerMessage.Keep, ArchiveFolderAnswerMessage.Cancel });
    }

    [Theory]
    [InlineData("""{"type":"archive-folder-answer","id":0,"choice":"move"}""")]
    [InlineData("""{"type":"archive-folder-answer","id":-1,"choice":"move"}""")]
    [InlineData("""{"type":"archive-folder-answer","id":1.5,"choice":"move"}""")]
    [InlineData("""{"type":"archive-folder-answer","id":"1","choice":"move"}""")]
    [InlineData("""{"type":"archive-folder-answer","id":2147483648,"choice":"move"}""")]
    [InlineData("""{"type":"archive-folder-answer","id":null,"choice":"move"}""")]
    [InlineData("""{"type":"archive-folder-answer","choice":"move"}""")]
    [InlineData("""{"type":"archive-folder-answer","id":1,"choice":"yes"}""")]
    [InlineData("""{"type":"archive-folder-answer","id":1,"choice":""}""")]
    [InlineData("""{"type":"archive-folder-answer","id":1,"choice":"Move"}""")]
    [InlineData("""{"type":"archive-folder-answer","id":1,"choice":"move "}""")]
    [InlineData("""{"type":"archive-folder-answer","id":1,"choice":null}""")]
    [InlineData("""{"type":"archive-folder-answer","id":1,"choice":1}""")]
    [InlineData("""{"type":"archive-folder-answer","id":1}""")]
    public void ArchiveFolderAnswer_ungueltig(string json)
    {
        Assert.Null(WebMessageParser.Parse(json));
    }
}
