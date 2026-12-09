// ArchiveCatalogTests.cs – Katalog einer Sitzung aus Rohkopien: Agenten, Familie, Titel, Zustand, frühere Fassungen
// Stand: 2026-11-06
using System.Text.Encodings.Web;
using System.Text.Json;
using ClaudeCockpit.Core.Archive;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArchiveCatalogTests
{
    private const string S = ArchiveTree.Session;

    [Fact]
    public void Subagent_findet_Aufrufer_ueber_toolUseId()
    {
        using var t = ArchiveTree.Family();
        var s = ArchiveCatalog.ReadSession(t.Source, t.MainRel);

        var a1 = Agent(s, "a1");
        Assert.Equal(AgentRole.Subagent, a1.Role);
        Assert.Equal($"{S}/main", a1.CallerKey);           // Aufruf in der Hauptsitzung
        Assert.Null(a1.CallerHint);
        Assert.Equal("toolu_c1", a1.ToolUseId);
        Assert.Equal("Lader prüfen", a1.Name);             // description des Aufrufs (Regel des Trackers)
        Assert.Equal("pruefer", a1.AgentType);
        Assert.Equal("Lader prüfen", a1.Description);
        Assert.Equal("claude-test-model", a1.Model);
        Assert.Equal(@"C--Projekte-Demo\" + S + @"\subagents\agent-a1.jsonl", a1.FileRel);
        Assert.False(a1.OlderVersion);

        var a2 = Agent(s, "a2");
        Assert.Equal($"{S}/a1", a2.CallerKey);             // Aufruf in einem anderen Agentenprotokoll
        Assert.Equal("helfer", a2.Name);                   // ohne description: subagent_type

        var main = Assert.Single(s.Agents, a => a.Role == AgentRole.Main);
        Assert.Equal($"{S}/main", main.Key);
        Assert.Equal("Hauptsitzung", main.Name);
        Assert.Same(main, s.Agents[0]);
        Assert.Equal(S, s.SessionId);
        Assert.Equal("C--Projekte-Demo", s.ProjectDir);
        Assert.Equal(@"C:\Projekte\Demo", s.Cwd);
        Assert.Equal("feature/lader", s.GitBranch);
        Assert.Equal(DateTimeOffset.Parse("2026-11-01T09:00:00Z"), s.Started);
        Assert.Equal(DateTimeOffset.Parse("2026-11-01T09:20:00Z"), s.LastLine);   // jüngste Zeile aller Dateien

        var links = ArchiveCatalog.ToolUseToChild(s);
        Assert.Equal($"{S}/a1", links["toolu_c1"]);
        Assert.Equal($"{S}/a2", links["toolu_c4"]);
    }

    [Fact]
    public void Kopie_des_eigenen_Aufrufs_im_Kind_zaehlt_nicht()
    {
        // Gegenprobe an echten Daten: Das Protokoll eines Kindes enthielt seinen Aufruf als Kopie des Verlaufs.
        // agent-a0kopie.jsonl liegt in der Reihenfolge vor agent-a3.jsonl, dem wirklichen Aufrufer.
        using var t = ArchiveTree.Family();
        t.Agent("a3", """{"agentType":"helfer","toolUseId":"toolu_c5"}""",
            ArchiveTree.User("Auftrag toolu_c5", "2026-11-01T09:00:06Z"),
            ArchiveTree.AgentCall("toolu_k", "Kopie", "helfer", null, "2026-11-01T09:00:07Z"));
        t.Agent("a0kopie", """{"agentType":"helfer","toolUseId":"toolu_k"}""",
            ArchiveTree.AgentCall("toolu_k", "Kopie", "helfer", null, "2026-11-01T09:00:07Z"),
            ArchiveTree.User("Auftrag toolu_k", "2026-11-01T09:00:08Z"));

        var s = ArchiveCatalog.ReadSession(t.Source, t.MainRel);

        Assert.Equal($"{S}/a3", Agent(s, "a0kopie").CallerKey);
        Assert.Equal(5, ArchiveCatalog.PathTo(s, $"{S}/a0kopie").Count);
    }

    [Fact]
    public void Teammate_haengt_am_Lead()
    {
        using var t = ArchiveTree.Family();
        var s = ArchiveCatalog.ReadSession(t.Source, t.MainRel);

        var alpha = Agent(s, "aalpha-0123456789abcdef");
        Assert.Equal(AgentRole.Teammate, alpha.Role);
        Assert.Equal("alpha", alpha.Name);
        Assert.Equal("session-5e1d0c2b", alpha.TeamName);
        Assert.Equal($"{S}/main", alpha.CallerKey);        // Agent-Aufruf mit name in der Hauptsitzung
        Assert.Equal("toolu_c2", alpha.ToolUseId);         // dieser Aufruf
        Assert.Equal("general-purpose", alpha.AgentType);

        var beta = Agent(s, "abeta-0123456789abcdef");     // kein Aufruf mit name „beta“ gefunden
        Assert.Equal(AgentRole.Teammate, beta.Role);
        Assert.Equal($"{S}/main", beta.CallerKey);         // sonst die Hauptsitzung
        Assert.Null(beta.ToolUseId);

        Assert.Equal($"{S}/aalpha-0123456789abcdef", ArchiveCatalog.ToolUseToChild(s)["toolu_c2"]);
    }

    [Fact]
    public void Workflow_Agent_bekommt_Lauf_Label_Phase()
    {
        using var t = ArchiveTree.Family();
        var s = ArchiveCatalog.ReadSession(t.Source, t.MainRel);

        var w1 = Agent(s, "w1");
        Assert.Equal(AgentRole.WorkflowAgent, w1.Role);
        Assert.Equal("warten", w1.Name);                   // label aus dem Journal
        Assert.Equal("wf_r1", w1.RunId);
        Assert.Equal("review-branch", w1.WorkflowName);    // workflowName aus wf_r1.json
        Assert.Equal("Eins", w1.Phase);
        Assert.Equal($"{S}/main", w1.CallerKey);           // die Datei mit dem Workflow-Aufruf, der runId wf_r1 meldet
        Assert.Equal(ArchiveAgentState.Done, w1.State);    // result im Journal

        var w2 = Agent(s, "w2");                           // ohne Eintrag im Journal: Phase aus .meta.json
        Assert.Equal("Zwei", w2.Phase);
        Assert.Equal(ArchiveAgentState.Stopped, w2.State); // Lauf killed, kein result

        // Ergebnis aus dem Journal: ein Ereignis der Art Result aus der Zeile von journal.jsonl, am Ende des Strangs
        var events = ArchiveStrand.ReadEvents(t.Source, s, w1);
        var result = events[^1];
        Assert.Equal(ArchiveEventKind.Result, result.Event.Kind);
        Assert.Equal("ZWEI", result.Event.Text);
        Assert.Equal(@"C--Projekte-Demo\" + S + @"\subagents\workflows\wf_r1\journal.jsonl", result.FileRel);
        Assert.Equal(3, result.Event.LineNo);
        var items = ArchiveStrand.Build(events.Select(e => e.Event).ToList(), ArchiveCatalog.ToolUseToChild(s), true);
        Assert.Equal(ArchiveEventKind.Result, items[^1].Kind);
        Assert.Equal("ZWEI", items[^1].Text);
        Assert.Contains(items, i => i is { Kind: ArchiveEventKind.Text, Text: "Ich warte." });   // letzter Text bleibt Text
    }

    [Fact]
    public void Dritte_Ebene_hat_vollstaendigen_Pfad()
    {
        using var t = ArchiveTree.Family();
        var s = ArchiveCatalog.ReadSession(t.Source, t.MainRel);

        var path = ArchiveCatalog.PathTo(s, $"{S}/a3");
        Assert.Equal([$"{S}/main", $"{S}/a1", $"{S}/a2", $"{S}/a3"], path.Select(a => a.Key));
        Assert.Equal([$"{S}/a2"], ArchiveCatalog.Children(s, $"{S}/a1").Select(a => a.Key));
        var mainChildren = ArchiveCatalog.Children(s, $"{S}/main").Select(a => a.Key).ToList();
        Assert.Contains($"{S}/a1", mainChildren);
        Assert.Contains($"{S}/w1", mainChildren);
        Assert.DoesNotContain($"{S}/a2", mainChildren);
        Assert.Empty(ArchiveCatalog.PathTo(s, $"{S}/gibt-es-nicht"));
    }

    [Fact]
    public void Unbekannter_Aufrufer_und_Zyklus_werfen_nicht()
    {
        using var t = new ArchiveTree();
        t.Main(ArchiveTree.User("Los.", "2026-11-01T09:00:00Z"));
        t.Agent("x", """{"agentType":"pruefer","toolUseId":"toolu_fehlt"}""",
            ArchiveTree.User("Auftrag x", "2026-11-01T09:01:00Z"));
        // y ruft z auf, z ruft y auf – ein Zyklus, den es so nicht geben dürfte
        t.Agent("y", """{"agentType":"helfer","toolUseId":"toolu_y"}""",
            ArchiveTree.AgentCall("toolu_z", "z starten", "helfer", null, "2026-11-01T09:02:00Z"));
        t.Agent("z", """{"agentType":"helfer","toolUseId":"toolu_z"}""",
            ArchiveTree.AgentCall("toolu_y", "y starten", "helfer", null, "2026-11-01T09:03:00Z"));
        t.Agent("kaputt", "{ halb", "{\"type\":\"user\",", "nicht einmal JSON");   // kaputte meta und Zeilen
        t.Write(@"subagents\agent-leer.jsonl", "");
        t.Write(@"subagents\workflows\wf_k\journal.jsonl", "{kaputt\n{\"type\":\"started\",\"agentId\":");
        t.Write(@"subagents\workflows\wf_k\agent-wk.jsonl", ArchiveTree.Text("Hallo.", "2026-11-01T09:04:00Z"));
        t.Write(@"workflows\wf_k.json", "{ nicht fertig");

        var s = ArchiveCatalog.ReadSession(t.Source, t.MainRel);

        var x = Agent(s, "x");
        Assert.Null(x.CallerKey);
        Assert.Equal("toolu_fehlt", x.CallerHint);
        Assert.Contains(s.Agents, a => a.Key == $"{S}/kaputt");
        Assert.Contains(s.Agents, a => a.Key == $"{S}/leer");
        Assert.Equal(AgentRole.WorkflowAgent, Agent(s, "wk").Role);

        var path = ArchiveCatalog.PathTo(s, $"{S}/y");     // bricht am Zyklus ab
        Assert.Equal(path.Count, path.Select(a => a.Key).Distinct().Count());
        Assert.Contains(path, a => a.Key == $"{S}/z");
        Assert.Equal($"{S}/y", path[^1].Key);

        // Fehlende Hauptdatei: kein Wurf, Agenten bleiben
        using var ohne = new ArchiveTree();
        ohne.Agent("x", """{"toolUseId":"toolu_1"}""", ArchiveTree.User("Auftrag", "2026-11-01T09:00:00Z"));
        var s2 = ArchiveCatalog.ReadSession(ohne.Source, ohne.MainRel);
        Assert.DoesNotContain(s2.Agents, a => a.Role == AgentRole.Main);
        Assert.Null(Agent(s2, "x").CallerKey);
    }

    [Fact]
    public void Titel_kommt_aus_ai_title_sonst_aus_der_ersten_Eingabe()
    {
        using var mitTitel = ArchiveTree.Family();
        Assert.Equal("Lader prüfen und erklären", ArchiveCatalog.ReadSession(mitTitel.Source, mitTitel.MainRel).Title);

        using var ohneTitel = new ArchiveTree();
        ohneTitel.Main(
            ArchiveTree.Line(new { type = "user", isMeta = true, message = new { role = "user", content = "<system-reminder>Hinweis</system-reminder>" }, timestamp = "2026-11-01T09:00:00Z" }),
            ArchiveTree.User("<command-name>/effort</command-name>", "2026-11-01T09:00:01Z"),
            ArchiveTree.User("\n  Bitte den Zähler ändern.\nZweite Zeile", "2026-11-01T09:00:02Z"),
            ArchiveTree.User("Später noch etwas.", "2026-11-01T09:00:03Z"));
        Assert.Equal("Bitte den Zähler ändern.", ArchiveCatalog.ReadSession(ohneTitel.Source, ohneTitel.MainRel).Title);

        using var eigener = new ArchiveTree();
        eigener.Main(
            ArchiveTree.User("Erste Eingabe", "2026-11-01T09:00:00Z"),
            ArchiveTree.Line(new { type = "custom-title", customTitle = "Mein Titel", sessionId = S }),
            ArchiveTree.Line(new { type = "ai-title", aiTitle = "Claudes Titel", sessionId = S }));
        Assert.Equal("Mein Titel", ArchiveCatalog.ReadSession(eigener.Source, eigener.MainRel).Title);
    }

    [Fact]
    public void Zustand_am_Ende_fertig_Fehler_abgebrochen()
    {
        using var t = new ArchiveTree();
        t.Main(
            ArchiveTree.User("Los.", "2026-11-01T09:00:00Z"),
            ArchiveTree.AgentCall("toolu_ok", "ok", "helfer", null, "2026-11-01T09:00:01Z"),
            ArchiveTree.AgentCall("toolu_fail", "fail", "helfer", null, "2026-11-01T09:00:02Z"),
            ArchiveTree.AgentCall("toolu_kill", "kill", "helfer", null, "2026-11-01T09:00:03Z"),
            ArchiveTree.AgentCall("toolu_err", "err", "helfer", null, "2026-11-01T09:00:04Z"),
            ArchiveTree.AgentCompleted("toolu_ok", "aok", "2026-11-01T09:01:00Z"),
            ArchiveTree.Notification("toolu_fail", "failed", "2026-11-01T09:02:00Z"),
            ArchiveTree.Notification("toolu_kill", "killed", "2026-11-01T09:03:00Z"),
            ArchiveTree.ToolError("toolu_err", "Agent abgestürzt", "2026-11-01T09:04:00Z"),
            ArchiveTree.User("[Request interrupted by user]", "2026-11-01T09:05:00Z"));
        t.Agent("aok", """{"toolUseId":"toolu_ok"}""", ArchiveTree.User("Auftrag", "2026-11-01T09:00:05Z"));
        t.Agent("afail", """{"toolUseId":"toolu_fail"}""", ArchiveTree.Text("Fast fertig.", "2026-11-01T09:00:06Z"));
        t.Agent("akill", """{"toolUseId":"toolu_kill"}""", ArchiveTree.Text("Fast fertig.", "2026-11-01T09:00:07Z"));
        t.Agent("aerr", """{"toolUseId":"toolu_err"}""", ArchiveTree.Text("Fast fertig.", "2026-11-01T09:00:08Z"));
        // ohne Meldung des Aufrufers: das Ende des eigenen Protokolls
        t.Agent("text", """{"toolUseId":"toolu_t"}""", ArchiveTree.Text("Erledigt.", "2026-11-01T09:00:09Z"),
            ArchiveTree.Line(new { type = "attachment", attachment = new { type = "hook_success", content = "Hook lief durch und meldet das." }, timestamp = "2026-11-01T09:00:10Z" }));
        t.Agent("unterbrochen", """{"toolUseId":"toolu_u"}""", ArchiveTree.Text("Ich fange an.", "2026-11-01T09:00:11Z"),
            ArchiveTree.User("[Request interrupted by user]", "2026-11-01T09:00:12Z"));
        t.Agent("apifehler", """{"toolUseId":"toolu_a"}""",
            ArchiveTree.Line(new { type = "assistant", isApiErrorMessage = true, message = new { model = "<synthetic>", role = "assistant", content = new object[] { new { type = "text", text = "API Error: überlastet" } } }, timestamp = "2026-11-01T09:00:13Z" }));
        t.Agent("offen", """{"toolUseId":"toolu_o"}""", ArchiveTree.Text("Ich lese.", "2026-11-01T09:00:14Z"),
            ArchiveTree.ToolUse("toolu_r", "Read", new { file_path = @"C:\a.txt" }, "2026-11-01T09:00:15Z"));

        var s = ArchiveCatalog.ReadSession(t.Source, t.MainRel);

        Assert.Equal(ArchiveAgentState.Done, Agent(s, "aok").State);          // Ergebnis completed beim Aufrufer
        Assert.Equal(ArchiveAgentState.Error, Agent(s, "afail").State);       // <task-notification> failed
        Assert.Equal(ArchiveAgentState.Stopped, Agent(s, "akill").State);     // <task-notification> killed
        Assert.Equal(ArchiveAgentState.Error, Agent(s, "aerr").State);        // tool_result is_error
        Assert.Equal(ArchiveAgentState.Done, Agent(s, "text").State);         // letzter Text, Anhang danach zählt nicht
        Assert.Equal(ArchiveAgentState.Stopped, Agent(s, "unterbrochen").State);
        Assert.Equal(ArchiveAgentState.Error, Agent(s, "apifehler").State);
        Assert.Null(Agent(s, "apifehler").Model);                             // <synthetic> ist kein Modell
        Assert.Equal(ArchiveAgentState.Unknown, Agent(s, "offen").State);     // endet mitten in der Arbeit
        Assert.Equal(ArchiveAgentState.Stopped, s.Agents[0].State);           // Hauptsitzung: letzte Zeile unterbrochen
    }

    [Fact]
    public void Fruehere_Fassung_wird_als_eigener_Agent_markiert()
    {
        using var t = ArchiveTree.Family();
        t.Write(@"subagents\agent-a1.fassung-20261101-090000.jsonl", ArchiveTree.User("Alte Fassung", "2026-11-01T08:00:00Z"));
        t.WriteBeside(S + ".fassung-20261101-080000-2.jsonl", ArchiveTree.User("Alte Hauptsitzung", "2026-11-01T07:00:00Z"));
        t.Write(@"subagents\agent-halb.jsonl" + ArchiveSync.PartSuffix, ArchiveTree.User("halb", "2026-11-01T09:00:00Z"));
        t.WriteBeside(S + ".jsonl" + ArchiveSync.PartSuffix, ArchiveTree.User("halb", "2026-11-01T09:00:00Z"));

        var s = ArchiveCatalog.ReadSession(t.Source, t.MainRel);

        var current = Agent(s, "a1");
        Assert.False(current.OlderVersion);
        var old = Assert.Single(s.Agents, a => a.Key == $"{S}/a1#20261101-090000");
        Assert.True(old.OlderVersion);
        Assert.Equal(AgentRole.Subagent, old.Role);
        Assert.Equal($"{S}/main", old.CallerKey);
        Assert.Equal(@"C--Projekte-Demo\" + S + @"\subagents\agent-a1.fassung-20261101-090000.jsonl", old.FileRel);
        var oldMain = Assert.Single(s.Agents, a => a.Key == $"{S}/main#20261101-080000-2");
        Assert.True(oldMain.OlderVersion);
        Assert.Equal(AgentRole.Main, oldMain.Role);
        Assert.Equal("Lader prüfen und erklären", s.Title);                    // Kopf aus der jetzigen Hauptdatei
        Assert.DoesNotContain(s.Agents, a => a.FileRel.EndsWith(ArchiveSync.PartSuffix, StringComparison.Ordinal));
        Assert.DoesNotContain(s.Agents, a => a.Key.Contains("halb", StringComparison.Ordinal));
        Assert.Equal($"{S}/a1", ArchiveCatalog.ToolUseToChild(s)["toolu_c1"]);  // jetzige Fassung geht vor
    }

    [Fact]
    public void DirectorySource_liest_neben_einem_Schreiber_und_bleibt_im_Ordner()
    {
        using var t = ArchiveTree.Family();
        t.Write(@"subagents\agent-halb.jsonl" + ArchiveSync.PartSuffix, "x");
        var rel = t.MainRel;
        using (var writer = new FileStream(Path.Combine(t.Root, rel), FileMode.Open, FileAccess.Write, FileShare.Read))
        using (var reader = t.Source.Open(rel))
            Assert.True(reader.CanSeek && reader.Length > 0);

        var files = t.Source.Files(@"C--Projekte-Demo\" + S).ToList();
        Assert.Contains(rel, files);
        Assert.Contains(@"C--Projekte-Demo\" + S + @"\subagents\agent-a1.meta.json", files);
        Assert.DoesNotContain(files, f => f.EndsWith(ArchiveSync.PartSuffix, StringComparison.Ordinal));
        Assert.All(files, f => Assert.DoesNotContain('/', f));
        Assert.True(t.Source.Exists(rel));
        Assert.True(t.Source.Exists(rel.Replace('\\', '/')));
        Assert.False(t.Source.Exists(@"..\anderswo.jsonl"));
        Assert.False(t.Source.Exists(@"C:\Windows\win.ini"));
        Assert.Throws<ArgumentException>(() => t.Source.Open(@"C--Projekte-Demo\..\..\x.jsonl"));
        Assert.Empty(t.Source.Files(@"gibt-es-nicht\x"));
    }

    [Fact]
    public void Teammate_bekommt_den_letzten_Aufruf_vor_seinem_Start()
    {
        using var t = new ArchiveTree();
        t.Main(
            ArchiveTree.User("Los", "2026-11-01T09:00:00Z"),
            ArchiveTree.AgentCall("toolu_t1", "Erster", "general-purpose", "alpha", "2026-11-01T09:00:01Z"),
            ArchiveTree.AgentCall("toolu_t2", "Zweiter", "general-purpose", "alpha", "2026-11-01T11:00:00Z"));
        const string meta = """{"agentType":"alpha","name":"alpha","teamName":"session-5e1d0c2b","taskKind":"in_process_teammate"}""";
        t.Agent("aalpha-1111111111111111", meta,
            ArchiveTree.User("<teammate-message teammate_id=\"team-lead\" summary=\"Start\">Eins.</teammate-message>", "2026-11-01T09:00:02Z"));
        t.Agent("aalpha-2222222222222222", meta,
            ArchiveTree.User("<teammate-message teammate_id=\"team-lead\" summary=\"Start\">Zwei.</teammate-message>", "2026-11-01T11:00:01Z"));

        var s = ArchiveCatalog.ReadSession(t.Source, t.MainRel);

        Assert.Equal("toolu_t1", Agent(s, "aalpha-1111111111111111").ToolUseId);
        Assert.Equal("toolu_t2", Agent(s, "aalpha-2222222222222222").ToolUseId);
        Assert.Equal($"{S}/aalpha-2222222222222222", ArchiveCatalog.ToolUseToChild(s)["toolu_t2"]);
    }

    [Fact]
    public void Aufrufer_aus_parentAgentId_auch_gegen_die_Kopie_im_Fork()
    {
        using var t = new ArchiveTree();
        t.Main(ArchiveTree.User("Los", "2026-11-01T09:00:00Z"),
            ArchiveTree.AgentCall("toolu_p1", "Oben", "helfer", null, "2026-11-01T09:00:01Z"));
        // b1 ruft c2 (toolu_p2); der Fork a0fork von b1 enthält eine Kopie dieses Aufrufs und steht nach dem Pfad vor b1.
        t.Agent("b1", """{"agentType":"helfer","toolUseId":"toolu_p1"}""",
            ArchiveTree.User("Auftrag oben", "2026-11-01T09:00:02Z"),
            ArchiveTree.AgentCall("toolu_p2", "Unten", "helfer", null, "2026-11-01T09:00:03Z"));
        t.Agent("a0fork", """{"agentType":"fork","isFork":true,"toolUseId":"toolu_p9","parentAgentId":"b1"}""",
            ArchiveTree.AgentCall("toolu_p2", "Unten", "helfer", null, "2026-11-01T09:00:03Z"),
            ArchiveTree.Text("Fork.", "2026-11-01T09:00:05Z"));
        t.Agent("c2", """{"agentType":"helfer","toolUseId":"toolu_p2"}""", ArchiveTree.User("Auftrag unten", "2026-11-01T09:00:04Z"));
        t.Agent("d3", """{"agentType":"helfer","toolUseId":"toolu_fehlt","parentAgentId":"c2"}""", ArchiveTree.User("Tief", "2026-11-01T09:00:06Z"));

        var s = ArchiveCatalog.ReadSession(t.Source, t.MainRel);

        Assert.Equal($"{S}/b1", Agent(s, "c2").CallerKey);               // nicht der Fork mit der Kopie
        Assert.Equal($"{S}/b1", Agent(s, "a0fork").CallerKey);           // parentAgentId
        Assert.Equal($"{S}/c2", Agent(s, "d3").CallerKey);               // ohne Aufruf in einer Datei, über parentAgentId
        Assert.Null(Agent(s, "d3").CallerHint);
    }

    private static CatalogAgent Agent(CatalogSession s, string id) => Assert.Single(s.Agents, a => a.Key == $"{S}/{id}");
}

/// <summary>Kleiner Baum wie Claudes <c>projects/</c> in einem TempDir; Zeilen im Format von Claude (kompaktes JSON,
/// <c>&lt;</c> unmaskiert wie JSON.stringify).</summary>
internal sealed class ArchiveTree : IDisposable
{
    public const string Session = "5e1d0c2b-aaaa-4bbb-8ccc-000000000001";
    public const string Project = "C--Projekte-Demo";

    private static readonly JsonSerializerOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private readonly TempDir _dir = new();

    public ArchiveTree() => Source = new DirectorySource(_dir.Root);

    public DirectorySource Source { get; }
    public string Root => _dir.Root;
    public string MainRel => $@"{Project}\{Session}.jsonl";

    /// <summary>Datei relativ zum Sitzungsordner <c>&lt;projekt&gt;\&lt;sitzung&gt;\</c>.</summary>
    public void Write(string relInSession, string content) => WriteRel($@"{Project}\{Session}\{relInSession}", content);

    /// <summary>Datei im Projektordner neben dem Hauptprotokoll.</summary>
    public void WriteBeside(string name, string content) => WriteRel($@"{Project}\{name}", content);

    public void Main(params string[] lines) => WriteBeside(Session + ".jsonl", Join(lines));

    /// <summary>Subagent bzw. Teammate unter <c>subagents\</c>: Protokoll und (nicht leer) <c>.meta.json</c>.</summary>
    public void Agent(string id, string? meta, params string[] lines)
    {
        Write($@"subagents\agent-{id}.jsonl", Join(lines));
        if (meta is not null) Write($@"subagents\agent-{id}.meta.json", meta);
    }

    public void Dispose() => _dir.Dispose();

    private void WriteRel(string rel, string content)
    {
        var path = Path.Combine(_dir.Root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static string Join(string[] lines) => lines.Length == 0 ? string.Empty : string.Join("\n", lines) + "\n";

    // --- Zeilen ---

    public static string Line(object o) => JsonSerializer.Serialize(o, Options);

    public static string User(string text, string ts) =>
        Line(new { type = "user", message = new { role = "user", content = text }, timestamp = ts, cwd = @"C:\Projekte\Demo", gitBranch = "main" });

    public static string Text(string text, string ts) =>
        Line(new { type = "assistant", message = new { model = "claude-test-model", role = "assistant", content = new object[] { new { type = "text", text } } }, timestamp = ts });

    public static string ToolUse(string id, string name, object input, string ts) =>
        Line(new { type = "assistant", message = new { model = "claude-test-model", role = "assistant", content = new object[] { new { type = "tool_use", id, name, input } } }, timestamp = ts });

    public static string AgentCall(string id, string? description, string type, string? name, string ts) =>
        name is null
            ? ToolUse(id, "Agent", new { description, subagent_type = type, prompt = $"Auftrag {id}" }, ts)
            : ToolUse(id, "Agent", new { description, subagent_type = type, name, prompt = $"Auftrag {id}" }, ts);

    public static string ToolResult(string id, string text, object? toolUseResult, string ts) =>
        toolUseResult is null
            ? Line(new { type = "user", message = new { role = "user", content = new object[] { new { type = "tool_result", tool_use_id = id, content = text, is_error = false } } }, timestamp = ts })
            : Line(new { type = "user", message = new { role = "user", content = new object[] { new { type = "tool_result", tool_use_id = id, content = text, is_error = false } } }, toolUseResult, timestamp = ts });

    public static string ToolError(string id, string text, string ts) =>
        Line(new { type = "user", message = new { role = "user", content = new object[] { new { type = "tool_result", tool_use_id = id, content = text, is_error = true } } }, timestamp = ts });

    public static string AgentCompleted(string id, string agentId, string ts) =>
        ToolResult(id, "Fertig.", new { status = "completed", agentId, agentType = "helfer", content = new object[] { new { type = "text", text = "Fertig." } } }, ts);

    public static string Notification(string toolUseId, string status, string ts) =>
        User($"<task-notification>\n<task-id>b1</task-id>\n<tool-use-id>{toolUseId}</tool-use-id>\n<status>{status}</status>\n<summary>Agent fertig</summary>\n<result>Bericht</result>\n</task-notification>", ts);

    /// <summary>Sitzung mit Hauptsitzung, drei Ebenen Subagenten (a1 → a2 → a3), zwei Teammates (alpha mit Aufruf,
    /// beta ohne) und einem Workflow-Lauf wf_r1 (w1 im Journal, w2 nur mit .meta.json, Lauf gestoppt).</summary>
    public static ArchiveTree Family()
    {
        var t = new ArchiveTree();
        t.Main(
            Line(new { type = "user", message = new { role = "user", content = "Bitte prüfe den Lader." }, timestamp = "2026-11-01T09:00:00Z", cwd = @"C:\Projekte\Demo", gitBranch = "main" }),
            Line(new { type = "ai-title", aiTitle = "Lader prüfen und erklären", sessionId = Session }),
            AgentCall("toolu_c1", "Lader prüfen", "pruefer", null, "2026-11-01T09:00:01Z"),
            AgentCall("toolu_c2", "Teammate alpha", "general-purpose", "alpha", "2026-11-01T09:00:02Z"),
            AgentCompleted("toolu_c1", "a1", "2026-11-01T09:05:00Z"),
            ToolUse("toolu_c3", "Workflow", new { name = "review-branch", script = "export const meta = {};" }, "2026-11-01T09:06:00Z"),
            ToolResult("toolu_c3", "Workflow gestartet.", new { runId = "wf_r1", taskId = "t1", status = "async_launched", workflowName = "review-branch" }, "2026-11-01T09:06:01Z"),
            Line(new { type = "assistant", message = new { model = "claude-test-model", role = "assistant", content = new object[] { new { type = "text", text = "Fertig." } } }, timestamp = "2026-11-01T09:10:00Z", cwd = @"C:\Projekte\Demo", gitBranch = "feature/lader" }));
        t.Agent("a1", """{"agentType":"pruefer","description":"Lader prüfen","toolUseId":"toolu_c1","spawnDepth":1}""",
            User("Auftrag toolu_c1", "2026-11-01T09:00:02Z"),
            AgentCall("toolu_c4", null, "helfer", null, "2026-11-01T09:00:03Z"),
            Text("Alles gut.", "2026-11-01T09:04:00Z"));
        t.Agent("a2", """{"agentType":"helfer","toolUseId":"toolu_c4","spawnDepth":2}""",
            User("Auftrag toolu_c4", "2026-11-01T09:00:04Z"),
            AgentCall("toolu_c5", "Ganz tief", "helfer", null, "2026-11-01T09:00:05Z"));
        t.Agent("a3", """{"agentType":"helfer","toolUseId":"toolu_c5","spawnDepth":3}""",
            User("Auftrag toolu_c5", "2026-11-01T09:00:06Z"), Text("Unten.", "2026-11-01T09:00:07Z"));
        t.Agent("aalpha-0123456789abcdef",
            """{"agentType":"alpha","name":"alpha","teamName":"session-5e1d0c2b","taskKind":"in_process_teammate","color":"blue"}""",
            User("<teammate-message teammate_id=\"team-lead\" summary=\"Start\">Leg los.</teammate-message>", "2026-11-01T09:00:03Z"),
            Text("Erledigt.", "2026-11-01T09:20:00Z"));
        t.Agent("abeta-0123456789abcdef",
            """{"agentType":"beta","name":"beta","teamName":"session-5e1d0c2b","taskKind":"in_process_teammate"}""",
            User("Hallo beta", "2026-11-01T09:00:04Z"));
        t.Write(@"subagents\workflows\wf_r1\journal.jsonl",
            "{\"type\":\"launched\"}\n" +
            "{\"type\":\"started\",\"key\":\"v2:1\",\"agentId\":\"w1\",\"label\":\"warten\",\"phase\":\"Eins\"}\n" +
            "{\"type\":\"result\",\"key\":\"v2:1\",\"agentId\":\"w1\",\"result\":\"ZWEI\"}\n");
        t.Write(@"subagents\workflows\wf_r1\agent-w1.jsonl",
            Join([User("Warte kurz.", "2026-11-01T09:06:02Z"), Text("Ich warte.", "2026-11-01T09:06:03Z")]));
        t.Write(@"subagents\workflows\wf_r1\agent-w1.meta.json", """{"agentType":"workflow","workflowPhase":"Eins"}""");
        t.Write(@"subagents\workflows\wf_r1\agent-w2.jsonl", Join([User("Prüfe.", "2026-11-01T09:06:04Z")]));
        t.Write(@"subagents\workflows\wf_r1\agent-w2.meta.json", """{"agentType":"workflow","description":"prüfen","workflowPhase":"Zwei"}""");
        t.Write(@"workflows\wf_r1.json", """{"runId":"wf_r1","workflowName":"review-branch","status":"killed","phases":[{"title":"Eins"},{"title":"Zwei"}]}""");
        return t;
    }
}
