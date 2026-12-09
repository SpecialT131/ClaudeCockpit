// BackgroundCloseTests.cs – Dialog beim Schließen mit Hintergrund-Sitzungen: Bedingung (ShouldAsk), Abgleich mit
//                           claude agents --json (Filter), Lesen der Liste (ClaudeAgentsList) und die festen Argumente
//                           (ClaudeCliArgs)
// Stand: 2026-11-20
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Session;

namespace ClaudeCockpit.Core.Tests;

public sealed class BackgroundCloseTests
{
    // ---- ShouldAsk

    public static TheoryData<string, BackgroundCloseContext, bool> AskCases() => new()
    {
        { "alles erfüllt", new(2, true, false, false, true), true },
        { "eine Sitzung genügt", new(1, true, false, false, true), true },
        { "keine Kandidaten", new(0, true, false, false, true), false },
        { "Fenster nicht sichtbar", new(1, false, false, false, true), false },
        { "Windows meldet sich ab", new(1, true, true, false, true), false },
        { "Shutdown aus dem Code", new(1, true, false, true, true), false },
        { "Seite nicht geladen", new(1, true, false, false, false), false },
    };

    [Theory]
    [MemberData(nameof(AskCases))]
    public void ShouldAsk_nur_mit_Kandidaten_sichtbar_und_geladen(string fall, BackgroundCloseContext context, bool expected)
    {
        Assert.True(expected == BackgroundClose.ShouldAsk(context), fall);
    }

    [Fact]
    public void Weiteres_Schliessen_waehrend_der_Frage_erst_nach_5_s()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), BackgroundClose.RepeatCloseKeepsAfter);
        Assert.False(BackgroundClose.RepeatedCloseKeeps(null));   // Frage noch nicht gesendet (claude agents läuft)
        Assert.False(BackgroundClose.RepeatedCloseKeeps(TimeSpan.Zero));
        Assert.False(BackgroundClose.RepeatedCloseKeeps(TimeSpan.FromMilliseconds(4999)));
        Assert.True(BackgroundClose.RepeatedCloseKeeps(TimeSpan.FromSeconds(5)));
        Assert.True(BackgroundClose.RepeatedCloseKeeps(TimeSpan.FromMinutes(10)));
    }

    // ---- Filter

    private static BackgroundCandidate Seen(string key, string? jobId, string? sessionId, int? pid, string state = "running") =>
        new(key, jobId, sessionId, pid, state);

    private static ClaudeAgentEntry Bg(string? id, string? sessionId = null, int? pid = null, string? state = "working") =>
        new(id, sessionId, "background", state, pid);

    [Fact]
    public void Filter_ohne_Liste_gilt_die_eigene()
    {
        IReadOnlyList<BackgroundCandidate> seen =
        [
            Seen("e111df78", "e111df78", "s-1", 44396, "waiting"),
            Seen("s:s-2", null, "s-2", null, "ready"),
        ];
        Assert.Equal([new CloseItem("e111df78", "waiting"), new CloseItem(null, "ready")], BackgroundClose.Filter(seen, null));
        Assert.Empty(BackgroundClose.Filter([], null));
    }

    [Fact]
    public void Filter_nach_Kurzkennung_Sitzung_und_Prozess()
    {
        IReadOnlyList<BackgroundCandidate> seen =
        [
            Seen("e111df78", "e111df78", "s-1", 100),        // Treffer über id (andere Schreibweise in der Liste)
            Seen("s:s-2", null, "s-2", 200),                  // Treffer über sessionId, Kennung aus id
            Seen("s:s-3", null, "s-3", 300, "waiting"),       // Treffer über pid
            Seen("abcd0004", "abcd0004", "s-4", 400),         // nicht gelistet → fehlt
            Seen("abcd0005", "abcd0005", "s-5", 500),         // nur als interactive gelistet → fehlt
        ];
        IReadOnlyList<ClaudeAgentEntry> listed =
        [
            new("abcd0005", "s-5", "interactive", "working", 500),   // interactive zählt nie, auch mit passenden Feldern
            Bg("E111DF78", pid: 999, state: "blocked"),
            Bg("2fb91d99", sessionId: "S-2", state: "done"),
            Bg(null, pid: 300, state: null),                           // ohne id, ohne state: Zustand der eigene
            Bg("ffff0009", sessionId: "fremd", pid: 9),
        ];
        Assert.Equal(
            [new CloseItem("E111DF78", "blocked"), new CloseItem("2fb91d99", "done"), new CloseItem(null, "waiting")],
            BackgroundClose.Filter(seen, listed));
    }

    [Fact]
    public void Filter_jeder_Eintrag_passt_nur_einmal()
    {
        // Dieselbe Sitzung erst ohne, dann mit Kopfzeile gesehen (zwei Schlüssel): nur eine Zeile, nur ein claude stop.
        IReadOnlyList<BackgroundCandidate> seen = [Seen("e111df78", "e111df78", "s-1", 100), Seen("s:s-1", null, "s-1", 100)];
        var items = BackgroundClose.Filter(seen, [Bg("e111df78", "s-1", 100)]);
        Assert.Equal([new CloseItem("e111df78", "working")], items);
        Assert.Empty(BackgroundClose.Filter(seen, []));                     // leere Liste: keine läuft mehr
        Assert.Empty(BackgroundClose.Filter(seen, [new("e111df78", "s-1", null, "working", 100)]));   // ohne kind
    }

    [Fact]
    public void Filter_nimmt_nur_gueltige_Kennungen()
    {
        IReadOnlyList<BackgroundCandidate> seen = [Seen("s:s-1", null, "s-1", null), Seen("s:s-2", "-rf", "s-2", null)];
        var items = BackgroundClose.Filter(seen, [Bg("-x", "s-1"), Bg("a b", "s-2")]);
        Assert.Equal([new CloseItem(null, "working"), new CloseItem(null, "working")], items);
        Assert.Equal([new CloseItem(null, "running"), new CloseItem(null, "running")], BackgroundClose.Filter(seen, null));
        Assert.False(BackgroundClose.HasStoppable(items));
    }

    // failed bzw. stopped ohne pid laufen nicht weiter und fallen weg; alles mit pid und done, working, blocked ohne pid bleiben.
    public static TheoryData<string, string?, int?, bool> EndedCases() => new()
    {
        { "failed ohne pid fällt weg", "failed", null, false },
        { "stopped ohne pid fällt weg", "stopped", null, false },
        { "failed mit pid bleibt", "failed", 4711, true },
        { "stopped mit pid bleibt", "stopped", 4711, true },
        { "done ohne pid bleibt", "done", null, true },
        { "working ohne pid bleibt", "working", null, true },
        { "blocked ohne pid bleibt", "blocked", null, true },
        { "ohne state und ohne pid bleibt", null, null, true },
        { "Schreibweise zählt (ordinal wie kind)", "Failed", null, true },
    };

    [Theory]
    [MemberData(nameof(EndedCases))]
    public void Filter_beendete_ohne_Prozess_fallen_weg(string fall, string? state, int? pid, bool kept)
    {
        IReadOnlyList<BackgroundCandidate> seen = [Seen("e111df78", "e111df78", "s-1", 4711, "waiting")];
        var items = BackgroundClose.Filter(seen, [Bg("e111df78", "s-1", pid, state)]);
        IReadOnlyList<CloseItem> expected = kept ? [new CloseItem("e111df78", state ?? "waiting")] : [];
        Assert.True(expected.SequenceEqual(items), $"{fall}: {string.Join(", ", items)}");
    }

    [Fact]
    public void Filter_weggelassene_passen_ueber_keine_andere_Regel()
    {
        IReadOnlyList<BackgroundCandidate> seen =
        [
            Seen("e111df78", "e111df78", "s-1", 100),   // nur über id gelistet, failed ohne pid → fällt weg
            Seen("s:s-2", null, "s-2", 200),             // nur über sessionId gelistet, stopped ohne pid → fällt weg
            Seen("abcd0003", "abcd0003", "s-3", 300),   // läuft
        ];
        IReadOnlyList<ClaudeAgentEntry> listed =
        [
            Bg("e111df78", "s-1", state: "failed"),
            Bg("2fb91d99", "s-2", state: "stopped"),
            Bg("abcd0003", "s-3", 300, "working"),
        ];
        Assert.Equal([new CloseItem("abcd0003", "working")], BackgroundClose.Filter(seen, listed));

        // Alle beendet → leere Liste: der Dialog fragt nicht (AskBackgroundAsync schließt mit „keine im Dialog“).
        Assert.Empty(BackgroundClose.Filter(seen, [Bg("e111df78", "s-1", state: "failed"), Bg("2fb91d99", "s-2", state: "stopped")]));
        // Der Rückfall ohne Liste bleibt unberührt (eigener Zustand, nichts weggelassen).
        Assert.Equal(3, BackgroundClose.Filter(seen, null).Count);
    }

    [Fact]
    public void Stoppen_nur_mit_Kennung_und_jede_einmal()
    {
        IReadOnlyList<CloseItem> items =
            [new("e111df78", "working"), new(null, "blocked"), new("E111DF78", "working"), new("2fb91d99", "done")];
        Assert.True(BackgroundClose.HasStoppable(items));
        Assert.Equal(["e111df78", "2fb91d99"], BackgroundClose.StopIds(items));
        Assert.False(BackgroundClose.HasStoppable([new CloseItem(null, "working")]));
        Assert.Empty(BackgroundClose.StopIds([new CloseItem(null, "working")]));
    }

    // ---- ClaudeAgentsList

    [Fact]
    public void ClaudeAgentsList_liest_die_gemessene_Form()
    {
        const string stdout = """
            [{"pid":44396,"id":"e111df78","cwd":"C:\\Users\\x\\arbeit","kind":"background","startedAt":"2026-11-07T11:34:08.000Z",
              "sessionId":"e111df78-0000-4000-8000-000000000001","name":"Antworte","status":"waiting","state":"blocked",
              "waitingFor":"permission","neuesFeld":{"a":[1,2]}},
             {"pid":51052,"cwd":"C:\\Users\\x\\arbeit","kind":"interactive","startedAt":"2026-11-07T11:30:00.000Z","status":"idle"},
             {"id":"4e1fc278","cwd":"C:\\x","kind":"background","startedAt":"2026-11-07T11:00:00.000Z","state":"done"},
             {"id":7,"pid":"12","kind":"background","state":"working","sessionId":""}]
            """;
        var entries = ClaudeAgentsList.Parse(stdout);
        Assert.NotNull(entries);
        Assert.Equal(
        [
            new ClaudeAgentEntry("e111df78", "e111df78-0000-4000-8000-000000000001", "background", "blocked", 44396,
                Cwd: @"C:\Users\x\arbeit", Status: "waiting", WaitingFor: "permission",
                StartedAt: new DateTimeOffset(2026, 11, 7, 11, 34, 8, TimeSpan.Zero), Name: "Antworte"),
            new ClaudeAgentEntry(null, null, "interactive", null, 51052,     // Eintrag ohne id
                Cwd: @"C:\Users\x\arbeit", Status: "idle", StartedAt: new DateTimeOffset(2026, 11, 7, 11, 30, 0, TimeSpan.Zero)),
            new ClaudeAgentEntry("4e1fc278", null, "background", "done", null,   // Prozess beendet: ohne pid
                Cwd: @"C:\x", StartedAt: new DateTimeOffset(2026, 11, 7, 11, 0, 0, TimeSpan.Zero)),
            new ClaudeAgentEntry(null, null, "background", "working", null),  // Felder mit falschem Typ bzw. leer
        ], entries);
        Assert.Equal([new ClaudeAgentEntry("a", null, "background", null, null)],
            ClaudeAgentsList.Parse("\uFEFF[{\"id\":\"a\",\"kind\":\"background\",\"pid\":0}]\r\n"));
    }

    // cwd, status, waitingFor, startedAt und name; startedAt laut Doku agent-view eine Zahl in
    // Unix-Millisekunden, als ISO-Text ebenso gelesen.
    [Fact]
    public void ClaudeAgentsList_Parse_neue_Felder()
    {
        const string stdout = """
            [{"cwd":"C:\\Projekte\\a","kind":"interactive","name":"a-3f","pid":51052,"sessionId":"s-1","startedAt":1795131913123,"status":"busy"},
             {"cwd":"C:\\b","id":"e111df78","kind":"background","name":"Antworte","pid":44396,"sessionId":"s-2","startedAt":1795131900000,
              "state":"blocked","status":"waiting","waitingFor":"permission prompt"},
             {"kind":"background","id":"x","startedAt":"2026-11-20T10:00:00.5+01:00"},
             {"kind":"interactive","cwd":"","name":7,"status":["busy"],"waitingFor":null,"startedAt":true},
             {"kind":"interactive","startedAt":1.5},
             {"kind":"interactive","startedAt":99999999999999999},
             {"kind":"interactive","startedAt":-5},
             {"kind":"interactive","startedAt":"gestern"}]
            """;
        var entries = ClaudeAgentsList.Parse(stdout);
        Assert.NotNull(entries);
        Assert.Equal(
        [
            new ClaudeAgentEntry(null, "s-1", "interactive", null, 51052, Cwd: @"C:\Projekte\a", Status: "busy",
                StartedAt: DateTimeOffset.FromUnixTimeMilliseconds(1795131913123), Name: "a-3f"),
            new ClaudeAgentEntry("e111df78", "s-2", "background", "blocked", 44396, Cwd: @"C:\b", Status: "waiting",
                WaitingFor: "permission prompt", StartedAt: DateTimeOffset.FromUnixTimeMilliseconds(1795131900000), Name: "Antworte"),
            new ClaudeAgentEntry("x", null, "background", null, null,
                StartedAt: new DateTimeOffset(2026, 11, 20, 9, 0, 0, 500, TimeSpan.Zero)),   // ISO mit Versatz
            new ClaudeAgentEntry(null, null, "interactive", null, null),   // leer, falscher Typ: null
            new ClaudeAgentEntry(null, null, "interactive", null, null),   // keine ganze Zahl
            new ClaudeAgentEntry(null, null, "interactive", null, null),   // au\u00DFerhalb von DateTimeOffset
            new ClaudeAgentEntry(null, null, "interactive", null, null),   // vor 1970
            new ClaudeAgentEntry(null, null, "interactive", null, null),   // kein Datum
        ], entries);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1795131913123), entries[0].StartedAt);
    }

    [Fact]
    public void ClaudeAgentsList_Parse_unbekannt_bleibt()   // Merkregel \u201EWerte der CLI \u00E4ndern sich\u201C; Schwerpunkt 5
    {
        const string stdout = """
            [{"kind":"remote","state":"paused","status":"thinking","waitingFor":"worker request","sessionId":"s-9","pid":12,
              "neu":{"tief":[1,{"x":null}]},"name":"Name mit \u00FC und \uD83D\uDE00"}]
            """;
        var entry = Assert.Single(ClaudeAgentsList.Parse(stdout)!);
        Assert.Equal(new ClaudeAgentEntry(null, "s-9", "remote", "paused", 12, Status: "thinking", WaitingFor: "worker request",
            Name: "Name mit \u00FC und \uD83D\uDE00"), entry);
        // Ein einsames Ersatzzeichen: der Name ist Anzeigetext (ersetzend, U+FFFD), der Ordner wird ung\u00FCltig (streng, wie id);
        // der Eintrag bleibt. Ein Name nur aus Leerraum z\u00E4hlt nicht.
        entry = Assert.Single(ClaudeAgentsList.Parse("""[{"kind":"interactive","name":"\uD83D","cwd":"C:\\a\uD83D"}]""")!);
        Assert.Equal(new ClaudeAgentEntry(null, null, "interactive", null, null, Name: "\uFFFD"), entry);
        Assert.Null(Assert.Single(ClaudeAgentsList.Parse("""[{"kind":"interactive","name":"  "}]""")!).Name);
    }

    [Fact]
    public void ClaudeAgentsList_lehnt_ab()
    {
        foreach (var bad in new[] { null, "", "  ", "{}", "[1", "Text", "[1]", "[{\"id\":\"a\"},\"b\"]", "null", "\"[]\"" })
            Assert.Null(ClaudeAgentsList.Parse(bad));
        var large = "[" + new string(' ', ClaudeCliArgs.MaxOutputBytes) + "]";   // mehr als 1 MiB
        Assert.Null(ClaudeAgentsList.Parse(large));
        var multiByte = "[{\"name\":\"" + new string('ä', ClaudeCliArgs.MaxOutputBytes / 2) + "\"}]";   // > 1 MiB als UTF-8
        Assert.Null(ClaudeAgentsList.Parse(multiByte));
        Assert.Equal([], ClaudeAgentsList.Parse("[]"));
        Assert.Equal([], ClaudeAgentsList.Parse(" [ ]\n"));
    }

    // ---- ClaudeCliArgs

    [Fact]
    public void ClaudeCliArgs_fest()
    {
        Assert.Equal(["agents", "--json"], ClaudeCliArgs.AgentsJson);
        Assert.Equal(["stop", "e111df78"], ClaudeCliArgs.Stop("e111df78"));
        Assert.Equal(["stop", "A_b-9"], ClaudeCliArgs.Stop("A_b-9"));
        Assert.Equal(TimeSpan.FromSeconds(2), ClaudeCliArgs.AgentsTimeout);          // Rückfrage beim Schließen
        Assert.Equal(TimeSpan.FromSeconds(5), ClaudeCliArgs.CentralAgentsTimeout);   // Zentrale
        Assert.Equal(TimeSpan.FromSeconds(5), ClaudeCliArgs.StopTimeout);
        Assert.Equal(1024 * 1024, ClaudeCliArgs.MaxOutputBytes);
        foreach (var bad in new[] { "-rf", "", "a b", "--all", "a/b", "a\\b", new string('a', 65), "e111df78\n" })
            Assert.Throws<ArgumentException>(() => ClaudeCliArgs.Stop(bad));
        Assert.Throws<ArgumentException>(() => ClaudeCliArgs.Stop(null!));
        // Die Listen sind nicht veränderbar.
        Assert.Throws<NotSupportedException>(() => ((IList<string>)ClaudeCliArgs.AgentsJson).Add("--all"));
    }
}
