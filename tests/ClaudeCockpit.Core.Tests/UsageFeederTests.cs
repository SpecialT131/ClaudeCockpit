// UsageFeederTests.cs – Nachlesen und Weiterlesen der Protokolle für den UsageLedger
// Zweck: Dateien ab Byte 0 und danach weiter, Portionen und Abbruch, frühere Agenten der Sitzung aus
//        <sitzung>\subagents über den Katalog des Archivs, ein Agent zählt einmal – auch erst nachgelesen und dann vom
//        Tracker gemeldet (Schlüssel aus dem Dateinamen) –, neue Sitzung setzt zurück, „aufgeholt“ erst nach dem
//        Nachlesen, Hook InstructionsLoaded der eigenen Sitzung als Rückfall des Ledgers. Dazu die Liste der
//        Agentenprotokolle des Trackers (AgentTracker.AgentTranscripts).
//        Hauptprotokoll zuerst, dann entdecken, der Katalog ohne Hauptprotokoll, Entdecken einmal
//        je Sitzung; Zeile über ChunkBytes; spätere, genauere Art des Trackers gilt, ein Platzhalter nie;
//        unveränderter Stand des Trackers ohne neue Pfadprüfung. OfferHook reicht
//        trigger_file_path und memory_type an den Ledger (Auslöser und Art der geladenen Datei).
// Stand: 2026-11-10
using System.Text.Json;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.Core.Tests;

public sealed class UsageFeederTests : IDisposable
{
    private readonly TempDir _tmp = new();
    private static readonly CancellationToken None = CancellationToken.None;

    public void Dispose() => _tmp.Dispose();

    private string MainPath => _tmp.Combine("projects", "demo", "s1.jsonl");
    private string AgentPath(string id) => _tmp.Combine("projects", "demo", "s1", "subagents", $"agent-{id}.jsonl");

    /// <summary>Antwort mit eigener message.id; „neu“ = <paramref name="output"/> (T.AssistantText schreibt den Kontext
    /// nur in cache_read_input_tokens).</summary>
    private static string Answer(string id, int output = 10) => T.AssistantText(id, "ok", ctx: 1000, output: output);

    private static UsageFeeder NewFeeder() => new(new UsageLedger());

    private static string J(object o) => JsonSerializer.Serialize(o);

    private static long New(UsageFeeder f, ActorKind kind) => f.Ledger.Report().Agents.Where(r => r.Kind == kind).Sum(r => r.New);

    [Fact]
    public void Liest_von_vorn_und_dann_weiter()
    {
        T.Append(MainPath, Answer("m1"), Answer("m2"), Answer("m3"));
        using var feeder = NewFeeder();
        feeder.SetSession(MainPath, "s1");
        Assert.Equal(3, feeder.Pump(None));
        T.Append(MainPath, Answer("m4"), Answer("m5"));
        Assert.Equal(2, feeder.Pump(None));
        Assert.Equal(0, feeder.Pump(None));
        var main = feeder.Ledger.Report().Agents.Single();
        Assert.Equal("Hauptsitzung", main.Group);
        Assert.Equal(50, main.New);   // genau 5 Antworten angewandt
    }

    [Fact]
    public void Pump_liest_in_Portionen_und_bricht_ab()
    {
        T.Append(MainPath, Enumerable.Range(1, 1000).Select(i => Answer("m" + i, 1)).ToArray());
        using var feeder = NewFeeder();
        feeder.SetSession(MainPath, "s1");
        Assert.Equal(100, feeder.Pump(None, maxLines: 100));
        Assert.Equal(100, New(feeder, ActorKind.Main));

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Equal(0, feeder.Pump(cts.Token));   // ohne Ausnahme
        Assert.Equal(100, New(feeder, ActorKind.Main));

        Assert.Equal(900, feeder.Pump(None));
        Assert.Equal(1000, New(feeder, ActorKind.Main));
    }

    [Fact]
    public void Frueheres_Agentenprotokoll_aus_subagents_wird_gefunden()
    {
        T.Append(MainPath, Answer("m-main", 7));
        T.Append(AgentPath("a1"), Answer("m-a1", 100));
        File.WriteAllText(Path.ChangeExtension(AgentPath("a1"), ".meta.json"), """{"agentType":"Explore"}""");
        using var feeder = NewFeeder();
        feeder.SetSession(MainPath, "s1");
        feeder.DiscoverEarlierAgents(None);
        Assert.True(feeder.Discovered);
        Assert.Equal(2, feeder.Pump(None));
        var row = feeder.Ledger.Report().Agents.Single(r => r.Kind == ActorKind.Subagent);
        Assert.Equal("Explore", row.Group);
        Assert.Equal(100, row.New);
        Assert.Equal(1, row.Runs);
    }

    [Fact]
    public void Fruehere_Teammates_und_Workflow_Agenten_mit_ihrer_Gruppe()
    {
        T.Append(MainPath, Answer("m-main"));
        T.Append(AgentPath("t1"), Answer("m-t1", 20));
        File.WriteAllText(Path.ChangeExtension(AgentPath("t1"), ".meta.json"),
            """{"agentType":"general-purpose","name":"kai","taskKind":"in_process_teammate"}""");
        var run = _tmp.Combine("projects", "demo", "s1", "subagents", "workflows", "wf_r1");
        T.Append(Path.Combine(run, "journal.jsonl"), """{"type":"started","key":"v2:1","agentId":"w1","label":"prüfen","phase":"Eins"}""");
        T.Append(Path.Combine(run, "agent-w1.jsonl"), Answer("m-w1", 30));
        T.Append(_tmp.Combine("projects", "demo", "s1", "workflows", "wf_r1.json"), """{"runId":"wf_r1","workflowName":"review-branch"}""");
        using var feeder = NewFeeder();
        feeder.SetSession(MainPath, "s1");
        feeder.DiscoverEarlierAgents(None);
        feeder.Pump(None);
        var rows = feeder.Ledger.Report().Agents;
        Assert.Contains(rows, r => r is { Kind: ActorKind.Teammate, Group: "kai", New: 20 });
        Assert.Contains(rows, r => r is { Kind: ActorKind.WorkflowAgent, Group: "review-branch", New: 30 });
    }

    [Fact]
    public void Gleiche_Datei_zweimal_hinzugefuegt_zaehlt_einmal()
    {
        T.Append(MainPath, Answer("m-main"));
        T.Append(AgentPath("a1"), Answer("m-a1", 100), Answer("m-a2", 5));
        using var feeder = NewFeeder();
        feeder.SetSession(MainPath, "s1");
        var path = AgentPath("a1");
        feeder.AddAgent(UsageFeeder.ActorFor(path, ActorKind.Subagent, "Explore", null, null), path);
        // dieselbe Datei in anderer Schreibweise (Großbuchstaben, „/“): keine zweite Lesung
        var other = path.ToUpperInvariant().Replace('\\', '/');
        feeder.AddAgent(UsageFeeder.ActorFor(other, ActorKind.Subagent, "Explore", null, null), other);
        // das Hauptprotokoll als Agent: kein zweites Lesen
        feeder.AddAgent(UsageFeeder.ActorFor(MainPath, ActorKind.Subagent, "Explore", null, null), MainPath);
        Assert.Equal(3, feeder.Pump(None));
        Assert.Equal(105, New(feeder, ActorKind.Subagent));
        Assert.Equal(10, New(feeder, ActorKind.Main));
    }

    [Fact]
    public void Gesperrter_Pfad_wird_nie_gelesen()
    {
        // Pfadregel wie im Tracker (UrlPolicy.CheckLocalPath): UNC-, Geräte- und relative Pfade bleiben ungelesen.
        T.Append(MainPath, Answer("m1"));
        using var feeder = NewFeeder();
        feeder.SetSession(@"\\server\freigabe\s1.jsonl", "s1");
        Assert.Null(feeder.SessionId);
        feeder.SetSession(MainPath, "s1");
        var actor = UsageFeeder.ActorFor("agent-x.jsonl", ActorKind.Subagent, "Explore", null, null);
        feeder.AddAgent(actor, @"\\server\freigabe\agent-x.jsonl");
        feeder.AddAgent(actor, @"\\?\C:\x\agent-x.jsonl");
        feeder.AddAgent(actor, @"relativ\agent-x.jsonl");
        Assert.Equal(1, feeder.Pump(None));
        Assert.DoesNotContain(feeder.Ledger.Report().Agents, r => r.Kind == ActorKind.Subagent);
    }

    [Fact]
    public void Gleicher_Agent_unter_anderem_Pfad_zaehlt_einmal()
    {
        // Schlüssel aus dem Dateinamen: eine Kopie (etwa ein anderer Pfad desselben Agenten) zählt seine Antworten nicht doppelt.
        T.Append(MainPath, Answer("m-main"));
        T.Append(AgentPath("a1"), Answer("m-a1", 100));
        var copy = _tmp.Combine("anderswo", "agent-a1.jsonl");
        T.Append(copy, Answer("m-a1", 100));
        using var feeder = NewFeeder();
        feeder.SetSession(MainPath, "s1");
        feeder.AddAgent(UsageFeeder.ActorFor(AgentPath("a1"), ActorKind.Subagent, "Explore", null, null), AgentPath("a1"));
        feeder.AddAgent(UsageFeeder.ActorFor(copy, ActorKind.Subagent, "Explore", null, null), copy);
        Assert.Equal(3, feeder.Pump(None));
        var row = feeder.Ledger.Report().Agents.Single(r => r.Kind == ActorKind.Subagent);
        Assert.Equal(100, row.New);
        Assert.Equal(1, row.Runs);
    }

    [Fact]
    public void Nachgelesen_dann_vom_Tracker_gemeldet_zaehlt_einmal()
    {
        T.Append(MainPath, Answer("m-main", 7));
        T.Append(AgentPath("a1"), Answer("m-a1", 100));
        File.WriteAllText(Path.ChangeExtension(AgentPath("a1"), ".meta.json"), """{"agentType":"Explore"}""");
        using var feeder = NewFeeder();
        feeder.SetSession(MainPath, "s1");
        feeder.DiscoverEarlierAgents(None);
        feeder.Pump(None);

        // Derselbe Agent läuft weiter und meldet sich beim Tracker (Pfad mit „/“ in Claudes Hook).
        using var tracker = new AgentTracker(teamFiles: new FakeTeamFiles());
        tracker.Apply(T.Hook("SessionStart", new { session_id = "s1", source = "resume", transcript_path = MainPath }));
        tracker.Apply(T.Hook("SubagentStart", new
        {
            session_id = "s1", transcript_path = MainPath, agent_id = "a1", agent_type = "Explore",
            agent_transcript_path = AgentPath("a1").Replace('\\', '/'),
        }));
        var reported = tracker.AgentTranscripts().Single();
        Assert.Equal("a1", UsageFeeder.ActorFor(reported).Key);
        feeder.AddAgent(UsageFeeder.ActorFor(reported), reported.TranscriptPath);
        T.Append(AgentPath("a1"), Answer("m-a2", 5));
        Assert.Equal(1, feeder.Pump(None));   // nur die neue Zeile

        var row = feeder.Ledger.Report().Agents.Single(r => r.Kind == ActorKind.Subagent);
        Assert.Equal("Explore", row.Group);
        Assert.Equal(1, row.Runs);
        Assert.Equal(105, row.New);
    }

    [Fact]
    public void Akteur_nach_Art_Typ_Name_und_Workflow()
    {
        var path = @"C:\p\s1\subagents\agent-a9.jsonl";
        Assert.Equal(new UsageActor("a9", ActorKind.Subagent, "Explore"), UsageFeeder.ActorFor(path, ActorKind.Subagent, "Explore", "x (Explore)", null));
        Assert.Equal(new UsageActor("a9", ActorKind.Subagent, "Agent"), UsageFeeder.ActorFor(path, ActorKind.Subagent, "", null, null));
        Assert.Equal(new UsageActor("a9", ActorKind.Teammate, "kai"), UsageFeeder.ActorFor(path, ActorKind.Teammate, "general-purpose", "kai", null));
        Assert.Equal(new UsageActor("a9", ActorKind.Teammate, "general-purpose"), UsageFeeder.ActorFor(path, ActorKind.Teammate, "general-purpose", null, null));
        Assert.Equal(new UsageActor("a9", ActorKind.WorkflowAgent, "review-branch"), UsageFeeder.ActorFor(path, ActorKind.WorkflowAgent, "workflow", "prüfen", "review-branch"));
        Assert.Equal(new UsageActor("a9", ActorKind.WorkflowAgent, "Workflow"), UsageFeeder.ActorFor(path, ActorKind.WorkflowAgent, "workflow", null, null));
        Assert.Same(UsageFeeder.MainActor, UsageFeeder.ActorFor(path, ActorKind.Main, null, null, null));
        Assert.Equal("a9", UsageFeeder.ActorFor("C:/p/agent-a9.jsonl", ActorKind.Subagent, "x", null, null).Key);
        Assert.Equal("fremd", UsageFeeder.ActorFor(@"C:\p\fremd.jsonl", ActorKind.Subagent, "x", null, null).Key);
    }

    [Fact]
    public void Neue_Sitzung_setzt_zurueck()
    {
        var second = _tmp.Combine("projects", "demo", "s2.jsonl");
        T.Append(MainPath, Answer("m1", 10));
        T.Append(second, Answer("m2", 3));
        using var feeder = NewFeeder();
        feeder.SetSession(MainPath, "s1");
        feeder.Pump(None);
        Assert.Equal(10, New(feeder, ActorKind.Main));
        var version = feeder.Ledger.Version;
        feeder.SetSession(MainPath, "s1");   // dieselbe Sitzung: nichts
        Assert.Equal(version, feeder.Ledger.Version);

        feeder.SetSession(second, "s2");
        Assert.Equal("s2", feeder.SessionId);
        Assert.Empty(feeder.Ledger.Report().Agents);
        Assert.False(feeder.Discovered);
        Assert.Equal(1, feeder.Pump(None));   // nur das neue Hauptprotokoll
        Assert.Equal(3, New(feeder, ActorKind.Main));
    }

    [Fact]
    public void Aufgeholt_erst_nach_dem_Nachlesen_und_am_Ende()
    {
        using var feeder = NewFeeder();
        Assert.True(feeder.CaughtUp);   // ohne Sitzung gibt es nichts nachzulesen
        T.Append(MainPath, Answer("m1"), Answer("m2"), Answer("m3"));
        T.Append(AgentPath("a1"), Answer("m-a1"));
        feeder.SetSession(MainPath, "s1");
        Assert.False(feeder.CaughtUp);
        Assert.Equal(1, feeder.Pump(None, maxLines: 1));
        Assert.False(feeder.CaughtUp);
        Assert.Equal(2, feeder.Pump(None));   // Hauptprotokoll am Ende, dann die früheren Agenten gesucht
        Assert.True(feeder.Discovered);
        Assert.False(feeder.CaughtUp);        // der gefundene Agent ist noch nicht gelesen
        Assert.Equal(1, feeder.Pump(None));
        Assert.True(feeder.CaughtUp);
    }

    [Fact]
    public void Hauptprotokoll_zuerst_dann_entdecken()
    {
        // Das Hauptprotokoll füllt den Ledger, bevor die früheren Agenten gesucht werden.
        T.Append(MainPath, Enumerable.Range(1, 300).Select(i => Answer("m" + i, 1)).ToArray());
        T.Append(AgentPath("a1"), Answer("m-a1", 100));
        File.WriteAllText(Path.ChangeExtension(AgentPath("a1"), ".meta.json"), """{"agentType":"Explore"}""");
        using var feeder = NewFeeder();
        feeder.SetSession(MainPath, "s1");
        Assert.Equal(100, feeder.Pump(None, maxLines: 100));
        Assert.False(feeder.Discovered);
        Assert.Equal(100, New(feeder, ActorKind.Main));   // schon Zahlen, ohne auf den Katalog zu warten
        Assert.Equal(200, feeder.Pump(None));
        Assert.True(feeder.Discovered);
        Assert.Equal(0, New(feeder, ActorKind.Subagent));
        Assert.Equal(1, feeder.Pump(None));
        Assert.Equal(100, New(feeder, ActorKind.Subagent));
    }

    [Fact]
    public void Entdecken_liest_das_Hauptprotokoll_nicht()
    {
        // Der Katalog sieht nur die Agentendateien. Beleg: Mit dem Hauptprotokoll nähme er den Typ aus dem
        // Agent-Aufruf („Fremd“), ohne es aus der .meta.json („Explore“).
        T.Append(MainPath, J(new
        {
            type = "assistant",
            message = new
            {
                id = "m-call", model = "m", role = "assistant",
                content = new object[] { new { type = "tool_use", id = "toolu_1", name = "Agent", input = new { description = "Suche", prompt = "x", subagent_type = "Fremd" } } },
            },
        }));
        T.Append(AgentPath("a1"), Answer("m-a1", 100));
        File.WriteAllText(Path.ChangeExtension(AgentPath("a1"), ".meta.json"), """{"agentType":"Explore","toolUseId":"toolu_1"}""");
        using var feeder = NewFeeder();
        feeder.SetSession(MainPath, "s1");
        feeder.Pump(None);
        feeder.Pump(None);
        Assert.Equal("Explore", feeder.Ledger.Report().Agents.Single(r => r.Kind == ActorKind.Subagent).Group);
    }

    [Fact]
    public void Abgeschlossenes_Entdecken_gilt_fuer_die_Sitzung()
    {
        T.Append(MainPath, Answer("m1"));
        using var feeder = NewFeeder();
        feeder.SetSession(MainPath, "s1");
        feeder.Pump(None);
        Assert.True(feeder.Discovered);
        // Reiter zu und wieder auf: kein neuer Katalog; einen später gestarteten Agenten meldet der Tracker.
        feeder.CloseFiles();
        T.Append(AgentPath("a2"), Answer("m-a2", 50));
        feeder.Pump(None);
        Assert.Equal(0, New(feeder, ActorKind.Subagent));
        feeder.AddAgent(new AgentTranscriptInfo("a2", AgentKind.Subagent, "Plan", "Plan", null, AgentPath("a2")));
        feeder.Pump(None);
        Assert.Equal(50, New(feeder, ActorKind.Subagent));
    }

    [Fact]
    public void Spaetere_genauere_Art_des_Trackers_gilt()
    {
        // erst der Platzhalter „agent“, dann der echte Typ, dann Teammate – eine Zeile, alles gezählt.
        T.Append(MainPath, Answer("m-main"));
        T.Append(AgentPath("a1"), Answer("m-a1", 100));
        using var feeder = NewFeeder();
        feeder.SetSession(MainPath, "s1");
        feeder.AddAgent(new AgentTranscriptInfo("a1", AgentKind.Subagent, "agent", "agent", null, AgentPath("a1")));
        feeder.Pump(None);
        Assert.Equal("Agent", feeder.Ledger.Report().Agents.Single(r => r.Kind == ActorKind.Subagent).Group);

        feeder.AddAgent(new AgentTranscriptInfo("a1", AgentKind.Subagent, "Explore", "Suche", null, AgentPath("a1")));
        var row = feeder.Ledger.Report().Agents.Single(r => r.Kind != ActorKind.Main);
        Assert.Equal(("Explore", ActorKind.Subagent, 100L, 1), (row.Group, row.Kind, row.New, row.Runs));

        T.Append(AgentPath("a1"), Answer("m-a2", 5));
        feeder.AddAgent(new AgentTranscriptInfo("a1", AgentKind.Teammate, "general-purpose", "kai", null, AgentPath("a1")));
        feeder.Pump(None);
        row = feeder.Ledger.Report().Agents.Single(r => r.Kind != ActorKind.Main);
        Assert.Equal(("kai", ActorKind.Teammate, 105L, 1), (row.Group, row.Kind, row.New, row.Runs));

        // Ein ungenauer Stand (Platzhalter) ersetzt einen genauen nie.
        feeder.AddAgent(new AgentTranscriptInfo("a1", AgentKind.Subagent, "agent", "agent", null, AgentPath("a1")));
        Assert.Equal("kai", feeder.Ledger.Report().Agents.Single(r => r.Kind != ActorKind.Main).Group);
    }

    [Fact]
    public void Nachgelesene_genaue_Art_bleibt_gegen_den_Platzhalter_des_Trackers()
    {
        T.Append(MainPath, Answer("m-main"));
        T.Append(AgentPath("a1"), Answer("m-a1", 100));
        File.WriteAllText(Path.ChangeExtension(AgentPath("a1"), ".meta.json"), """{"agentType":"general-purpose"}""");
        using var feeder = NewFeeder();
        feeder.SetSession(MainPath, "s1");
        feeder.AddAgent(new AgentTranscriptInfo("a1", AgentKind.Subagent, "agent", "agent", null, AgentPath("a1")));
        feeder.Pump(None);   // Hauptprotokoll und a1 am Ende, dann der Katalog: genauer als der Platzhalter
        Assert.Equal("general-purpose", feeder.Ledger.Report().Agents.Single(r => r.Kind == ActorKind.Subagent).Group);
        feeder.AddAgent(new AgentTranscriptInfo("a1", AgentKind.Subagent, "agent", "agent", null, AgentPath("a1")));
        Assert.Equal("general-purpose", feeder.Ledger.Report().Agents.Single(r => r.Kind == ActorKind.Subagent).Group);
    }

    [Fact]
    public void Bekannter_Agent_des_Trackers_kostet_keine_Pruefung()
    {
        // Ein unveränderter Stand des Trackers wird nicht neu normalisiert (je Takt und Agent).
        T.Append(MainPath, Answer("m-main"));
        using var feeder = NewFeeder();
        feeder.SetSession(MainPath, "s1");
        var agents = Enumerable.Range(1, 50)
            .Select(i => new AgentTranscriptInfo("a" + i, AgentKind.Subagent, "Explore", "Explore", null, AgentPath("a" + i))).ToList();
        foreach (var a in agents) feeder.AddAgent(a);
        var checks = feeder.PathChecks;
        var version = feeder.Ledger.Version;
        for (var tick = 0; tick < 10; tick++)
            foreach (var a in agents) feeder.AddAgent(a with { });   // neuer, gleicher Datensatz wie aus jedem Takt
        Assert.Equal(checks, feeder.PathChecks);
        Assert.Equal(version, feeder.Ledger.Version);
    }

    [Fact]
    public void Zeile_laenger_als_ein_Stueck_kommt_ganz_an()
    {
        // eine Zeile über ChunkBytes (eingefügte Bilder als base64) auf dem Weg des Feeders.
        var big = new string('x', UsageFeeder.ChunkBytes * 2 + 123);
        T.Append(MainPath,
            J(new { type = "assistant", uuid = "u1", message = new { id = "m-r", model = "m", role = "assistant", content = new object[] { new { type = "tool_use", id = "t1", name = "Read", input = new { file_path = @"C:\p\bild.txt" } } } } }),
            J(new { type = "user", uuid = "u2", message = new { role = "user", content = new object[] { new { type = "tool_result", tool_use_id = "t1", content = big } } } }),
            Answer("m-end"));
        using var feeder = new UsageFeeder(new UsageLedger(1.0));
        feeder.SetSession(MainPath, "s1");
        Assert.Equal(3, feeder.Pump(None));
        Assert.Equal(big.Length, feeder.Ledger.Report().Reads.Single().TokensPerLoad);
    }

    [Fact]
    public void Abgebrochenes_Nachlesen_wirft_nicht()
    {
        T.Append(MainPath, Answer("m1"));
        T.Append(AgentPath("a1"), Answer("m-a1"));
        using var feeder = NewFeeder();
        feeder.SetSession(MainPath, "s1");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        feeder.DiscoverEarlierAgents(cts.Token);
        Assert.False(feeder.Discovered);
        Assert.Equal(0, feeder.Pump(cts.Token));
        feeder.DiscoverEarlierAgents(None);   // beim nächsten Öffnen
        Assert.True(feeder.Discovered);
        Assert.Equal(2, feeder.Pump(None));
    }

    [Fact]
    public void Dateien_schliessen_behaelt_die_Stelle()
    {
        T.Append(MainPath, Answer("m1"), Answer("m2"));
        using var feeder = NewFeeder();
        feeder.SetSession(MainPath, "s1");
        Assert.Equal(2, feeder.Pump(None));
        feeder.CloseFiles();
        using (new FileStream(MainPath, FileMode.Open, FileAccess.Read, FileShare.None)) { }   // kein offener Griff mehr
        T.Append(MainPath, Answer("m3"));
        Assert.Equal(1, feeder.Pump(None));
        Assert.Equal(30, New(feeder, ActorKind.Main));
    }

    [Fact]
    public void InstructionsLoaded_der_eigenen_Sitzung_im_Rueckfall()
    {
        T.Append(MainPath, Answer("m1"));   // ohne attachment instructions: der Ledger nimmt die Hooks
        T.Append(AgentPath("a1"), Answer("m-a1"));
        using var feeder = NewFeeder();
        feeder.SetSession(MainPath, "s1");
        feeder.AddAgent(UsageFeeder.ActorFor(AgentPath("a1"), ActorKind.Subagent, "Explore", null, null), AgentPath("a1"));

        Assert.True(feeder.OfferHook(T.Hook("InstructionsLoaded",
            new { session_id = "s1", file_path = @"C:\p\CLAUDE.md", memory_type = "Project", load_reason = "session_start" })));
        Assert.True(feeder.OfferHook(T.Hook("InstructionsLoaded",
            new { session_id = "s1", agent_id = "a1", file_path = @"C:\p\unter\CLAUDE.md", memory_type = "Project", load_reason = "nested_traversal",
                  trigger_file_path = "C:/p/unter/notiz.txt" })));
        Assert.False(feeder.OfferHook(T.Bg("InstructionsLoaded",
            new { session_id = "s1", file_path = @"C:\p\hintergrund.md", load_reason = "session_start" })));   // Hintergrund-Sitzung
        Assert.False(feeder.OfferHook(T.Hook("InstructionsLoaded", new { session_id = "s1", load_reason = "session_start" })));   // ohne file_path
        Assert.False(feeder.OfferHook(T.Hook("SessionStart", new { session_id = "s1", source = "startup" })));
        Assert.True(feeder.OfferHook(T.Hook("InstructionsLoaded",
            new { session_id = "s0", file_path = @"C:\p\alt.md", load_reason = "session_start" })));   // andere Sitzung: wartet
        Assert.True(feeder.OfferHook(T.Hook("InstructionsLoaded",
            new { session_id = "s1", agent_id = "zz", file_path = @"C:\p\spaeter.md", load_reason = "path_glob_match" })));   // Agent noch unbekannt

        feeder.Pump(None);
        var report = feeder.Ledger.Report();
        Assert.True(report.HookFallback);
        var main = report.Instructions.Single(f => f.Path == @"C:\p\CLAUDE.md");
        Assert.Equal(["Start"], main.Reasons);
        Assert.Equal("Hauptsitzung", main.By.Single().Group);
        var nested = report.Instructions.Single(f => f.Path == @"C:\p\unter\CLAUDE.md");
        Assert.Equal(["Unterordner"], nested.Reasons);
        Assert.Equal(["Project"], nested.Kinds);                    // memory_type
        Assert.Equal([@"C:\p\unter\notiz.txt"], nested.Triggers);   // trigger_file_path, normalisiert
        Assert.Equal("Explore", nested.By.Single().Group);
        Assert.Equal(2, report.Instructions.Count);

        // Später bekannt: der Agent zz; die Ladung kommt dann, jede nur einmal.
        var zz = _tmp.Combine("projects", "demo", "s1", "subagents", "agent-zz.jsonl");
        feeder.AddAgent(UsageFeeder.ActorFor(zz, ActorKind.Subagent, "Plan", null, null), zz);
        feeder.Pump(None);
        feeder.Pump(None);
        report = feeder.Ledger.Report();
        Assert.Equal("Plan", report.Instructions.Single(f => f.Path == @"C:\p\spaeter.md").By.Single().Group);
        Assert.Equal(1, report.Instructions.Single(f => f.Path == @"C:\p\CLAUDE.md").Count);
        Assert.DoesNotContain(report.Instructions, f => f.Path.EndsWith("alt.md", StringComparison.Ordinal) || f.Path.EndsWith("hintergrund.md", StringComparison.Ordinal));
    }
}

/// <summary>Die Agentenprotokolle des Trackers für die Nutzung (AgentTracker.AgentTranscripts).</summary>
public sealed class UsageTrackerTranscriptsTests : TrackerTestBase
{
    [Fact]
    public void Tracker_meldet_Agentenprotokolle_mit_Art_Typ_und_Name()
    {
        Start(Session);
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = "a1", agent_type = "Explore" }));
        Teammate("t1", "kai", "blue");
        var list = _tracker.AgentTranscripts();
        Assert.Equal(2, list.Count);
        var sub = list.Single(a => a.Id == "a1");
        Assert.Equal(AgentKind.Subagent, sub.Kind);
        Assert.Equal("Explore", sub.AgentType);
        Assert.Null(sub.WorkflowName);
        Assert.Equal(SubagentPath("a1"), sub.TranscriptPath, ignoreCase: true);
        var mate = list.Single(a => a.Id == "t1");
        Assert.Equal(AgentKind.Teammate, mate.Kind);
        Assert.Equal("kai", mate.Name);
        Assert.Equal(new UsageActor("t1", ActorKind.Teammate, "kai"), UsageFeeder.ActorFor(mate));
        Assert.Equal(new UsageActor("a1", ActorKind.Subagent, "Explore"), UsageFeeder.ActorFor(sub));
    }
}
