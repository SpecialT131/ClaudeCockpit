// AgentDataTests.cs
// Stand: 2026-10-25
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Transcripts;

namespace ClaudeCockpit.Core.Tests;

public sealed class AgentDataTests : TrackerTestBase
{
    private const string Alpha = "aalpha-5432171543994897";

    private const string TeammateMeta =
        """{"agentType":"alpha","description":"Schreibe alpha.txt","name":"alpha","spawnDepth":0,"requestShape":"background","requestNonInteractive":true,"model":"haiku","taskKind":"in_process_teammate","teamName":"session-7e3cff90","color":"blue","planModeRequired":false,"spawnedAgentType":"general-purpose","permissionMode":"default"}""";

    private bool _sessionStarted;

    private static DiffLine Line(string op, string text) => new(op, text);

    private AgentSummary Agent(string id) => _tracker.Snapshot().Agents.Single(a => a.Id == id);

    private List<AgentEntryDto> Tools(string id) => _tracker.GetDetail(id)!.Entries.Where(e => e.Kind == "tool").ToList();

    /// <summary><c>SessionStart</c> der Hauptsitzung, einmal je Test (ein zweites <c>startup</c> beendete die Agenten).</summary>
    private void EnsureSession()
    {
        if (_sessionStarted) return;
        Start(Session);
        _sessionStarted = true;
    }

    /// <summary><c>SessionStart</c> (einmal) und <c>SubagentStart</c> mit <c>transcript_path</c> = <c>_main</c>; das Protokoll
    /// des Agenten liegt dann unter <see cref="TrackerTestBase.SubagentPath"/>.</summary>
    private void StartAgent(string id, string type = "Explore", string? cwd = null)
    {
        EnsureSession();
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, cwd, agent_id = id, agent_type = type }));
    }

    /// <summary>Schreibt die <c>.meta.json</c> neben das Protokoll des Agenten.</summary>
    private void WriteMeta(string id, string json)
    {
        var path = AgentMeta.MetaPathFor(SubagentPath(id));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json);
    }

    /// <summary>Antwort mit Text und einer eigenen Modellkennung (die Testhilfe schreibt immer
    /// <c>claude-test-model-20260101</c>).</summary>
    private static string Assistant(string id, string text, string model) =>
        T.AssistantText(id, text).Replace("claude-test-model-20260101", model, StringComparison.Ordinal);

    private static bool HasLoneSurrogate(string s)
    {
        for (var i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { i++; continue; }
            if (char.IsSurrogate(s[i])) return true;
        }
        return false;
    }

    // ------------------------------------------------------------------ AgentMeta (rein)

    [Fact]
    public void Meta_eines_Teammates()
    {
        var m = AgentMeta.Parse(TeammateMeta);
        Assert.NotNull(m);
        Assert.Equal(("alpha", "blue", "session-7e3cff90", "in_process_teammate", "haiku"), (m.Name, m.Color, m.TeamName, m.TaskKind, m.Model));
        Assert.Equal(("alpha", "Schreibe alpha.txt"), (m.AgentType, m.Description));
        Assert.Null(m.ToolUseId);   // fehlt bei Teammates
        Assert.Null(m.WorktreeBranch);
        Assert.Null(m.WorkflowPhase);
    }

    [Fact]
    public void Meta_eines_Worktree_Agenten()
    {
        var m = AgentMeta.Parse(
            """{"agentType":"general-purpose","worktreePath":"C:\\repo\\.claude\\worktrees\\agent-a0123456789abcdef","spawnedWithWorktree":true,"worktreeBranch":"worktree-agent-a0123456789abcdef","description":"Worktree-Probe","toolUseId":"toolu_x","spawnDepth":1,"requestShape":"background","requestNonInteractive":true,"model":"haiku","finished":true}""");
        Assert.NotNull(m);
        Assert.Equal("worktree-agent-a0123456789abcdef", m.WorktreeBranch);
        Assert.Equal(@"C:\repo\.claude\worktrees\agent-a0123456789abcdef", m.WorktreePath);
        Assert.Equal("toolu_x", m.ToolUseId);
        Assert.Equal(("general-purpose", "Worktree-Probe", "haiku"), (m.AgentType, m.Description, m.Model));
        Assert.Null(m.Name);
        Assert.Null(m.TaskKind);
    }

    [Fact]
    public void Meta_eines_Workflow_Agenten()
    {
        var m = AgentMeta.Parse(
            """{"agentType":"workflow-subagent","description":"review:documentation","workflowPhase":"Review","spawnDepth":1,"requestShape":"foreground","requestNonInteractive":false}""");
        Assert.NotNull(m);
        Assert.Equal(("Review", "review:documentation", "workflow-subagent"), (m.WorkflowPhase, m.Description, m.AgentType));
        Assert.Null(m.ToolUseId);
    }

    [Theory]
    [InlineData("""{"agentType":"x",""")]   // halb geschrieben
    [InlineData("[]")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("null")]
    [InlineData("\"text\"")]
    public void Halbe_oder_fremde_Meta_ist_null(string json) => Assert.Null(AgentMeta.Parse(json));

    [Fact]
    public void Meta_liest_nur_Texte()   // tolerant: falsche Typen und leere Texte → null
    {
        var m = AgentMeta.Parse(
            """{"name":5,"color":true,"teamName":{},"description":"","agentType":"  ","toolUseId":"toolu_\ud800","model":"hai\ud800ku","unbekannt":[1]}""");
        Assert.NotNull(m);
        Assert.All(new[] { m.Name, m.Color, m.TeamName, m.Description, m.AgentType }, v => Assert.Null(v));
        Assert.Null(m.ToolUseId);                 // Kennung mit einsamem Ersatzzeichen ist ungültig (streng)
        Assert.Equal("hai\uFFFDku", m.Model);     // Anzeigetext ersetzend
        Assert.NotNull(AgentMeta.Parse("\uFEFF{\"name\":\"a\"}"));   // BOM am Anfang wird übergangen
    }

    [Fact]
    public void MetaPathFor() =>
        Assert.Equal(@"C:\p\s\subagents\agent-a1.meta.json", AgentMeta.MetaPathFor(@"C:\p\s\subagents\agent-a1.jsonl"));

    // ------------------------------------------------------------------ DiffBuilder (rein)

    [Fact]
    public void Diff_aus_structuredPatch_mit_Kopf_je_Abschnitt()   // Präfixe „+“, „-“, „ “
    {
        var diff = DiffBuilder.FromPatch([
            new PatchHunk(3, 2, 3, 2, [" ctx", "-alt", "+neu"]),
            new PatchHunk(10, 1, 10, 1, [@"\ No newline at end of file"]),
        ]);
        Assert.Equal([
            Line("@", "@@ -3,2 +3,2 @@"), Line(" ", "ctx"), Line("-", "alt"), Line("+", "neu"),
            Line("@", "@@ -10,1 +10,1 @@"), Line(" ", @"\ No newline at end of file"),   // ohne bekanntes Präfix: ganze Zeile
        ], diff);
        Assert.Empty(DiffBuilder.FromPatch([]));
    }

    [Fact]
    public void Diff_aus_Strings_mit_gleichem_Anfang_und_Ende()   // kein LCS
    {
        Assert.Equal([Line(" ", "a"), Line("-", "b"), Line("+", "X"), Line(" ", "c")], DiffBuilder.FromStrings("a\nb\nc", "a\nX\nc"));
        // Alles zwischen gleichem Anfang und gleichem Ende ist alt bzw. neu, auch wenn Zeilen nur die Plätze tauschen.
        Assert.Equal([Line("-", "b"), Line("-", "c"), Line("+", "c"), Line("+", "b")], DiffBuilder.FromStrings("b\nc", "c\nb"));
        // Windows-Zeilenenden; ein abschließender Zeilenumbruch ergibt keine leere Zeile.
        Assert.Equal([Line("-", "alt"), Line("+", "neu")], DiffBuilder.FromStrings("alt\r\n", "neu\r\n"));
        // Leerer Text hat keine Zeilen.
        Assert.Equal([Line("+", "neu")], DiffBuilder.FromStrings("", "neu"));
    }

    [Fact]
    public void Diff_aus_dem_Inhalt()
    {
        Assert.Equal([Line("+", "x"), Line("+", "y")], DiffBuilder.FromContent("x\ny"));
        Assert.Equal([Line("+", "x"), Line("+", "")], DiffBuilder.FromContent("x\r\n\r\n"));
        Assert.Empty(DiffBuilder.FromContent(""));
    }

    [Fact]
    public void Diff_wird_begrenzt()   // MaxLines zählt Köpfe und Marker mit
    {
        Assert.Equal((300, 500), (DiffBuilder.MaxLines, DiffBuilder.MaxLineChars));

        var diff = DiffBuilder.FromPatch([new PatchHunk(1, 0, 1, 1000, Enumerable.Range(1, 1000).Select(i => $"+z{i}").ToArray())]);
        Assert.Equal(300, diff.Count);
        Assert.Equal(Line("@", "@@ -1,0 +1,1000 @@"), diff[0]);
        Assert.Equal(Line("+", "z1"), diff[1]);
        Assert.Equal(Line("+", "z298"), diff[298]);
        Assert.Equal(Line("@", "… 702 weitere Zeilen"), diff[299]);

        var content = DiffBuilder.FromContent(string.Join("\n", Enumerable.Range(1, 1000).Select(i => $"z{i}")));
        Assert.Equal(300, content.Count);
        Assert.Equal(Line("+", "z299"), content[298]);
        Assert.Equal(Line("@", "… 701 weitere Zeilen"), content[299]);

        // Eine Zeile mit 2.000 Zeichen → 500 Zeichen + „…“; nie mitten in einem Ersatzpaar.
        Assert.Equal(Line("+", new string('a', 500) + "…"), Assert.Single(DiffBuilder.FromContent(new string('a', 2000))));
        var pair = Assert.Single(DiffBuilder.FromContent(new string('a', 499) + "😀" + new string('b', 100)));
        Assert.Equal(new string('a', 499) + "…", pair.Text);
    }

    [Fact]
    public void Diff_bricht_nach_MaxLines_ab_und_zerlegt_den_Rest_nicht()
    {
        var content = string.Concat(Enumerable.Repeat("zeile\n", 1_000_000));
        DiffBuilder.FromContent("aufwärmen\n");   // JIT vor der Messung
        var before = GC.GetAllocatedBytesForCurrentThread();
        var diff = DiffBuilder.FromContent(content);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(DiffBuilder.MaxLines, diff.Count);
        Assert.Equal(new DiffLine("@", "… 999701 weitere Zeilen"), diff[^1]);
        Assert.True(allocated < 1_000_000, $"{allocated} Bytes");
    }

    [Fact]
    public void FromStrings_zerlegt_große_Texte_nicht()
    {
        var oldText = string.Concat(Enumerable.Repeat("a\n", 500_000));
        var newText = oldText + "b\n";
        DiffBuilder.FromStrings("x\ny\n", "x\nz\n");   // JIT vor der Messung
        var before = GC.GetAllocatedBytesForCurrentThread();
        var diff = DiffBuilder.FromStrings(oldText, newText);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(DiffBuilder.MaxLines, diff.Count);
        Assert.Equal(Line(" ", "a"), diff[0]);
        Assert.Equal(new DiffLine("@", "… 499702 weitere Zeilen"), diff[^1]);
        Assert.True(allocated < 1_000_000, $"{allocated} Bytes");
    }

    [Fact]
    public void Diff_Grenze_genau_an_MaxLines()   // Ausgabe Zeichen für Zeichen wie vorher
    {
        // Genau MaxLines Zeilen: alle gezeigt, kein Hinweis; eine mehr: MaxLines - 1 gezeigt und „… 2 weitere Zeilen“.
        var exact = string.Join("\n", Enumerable.Range(1, 300).Select(i => $"z{i}"));
        var full = DiffBuilder.FromContent(exact);
        Assert.Equal((300, Line("+", "z300")), (full.Count, full[^1]));
        Assert.Equal(Line("@", "… 2 weitere Zeilen"), DiffBuilder.FromContent(exact + "\nz301")[^1]);
        Assert.Equal(full, DiffBuilder.FromContent(exact + "\n"));   // abschließender Umbruch: keine leere Zeile

        var patch = DiffBuilder.FromPatch([new PatchHunk(1, 0, 1, 299, Enumerable.Range(1, 299).Select(i => $"+z{i}").ToArray())]);
        Assert.Equal((300, Line("+", "z299")), (patch.Count, patch[^1]));
        var two = DiffBuilder.FromPatch([new PatchHunk(1, 0, 1, 2, ["+a", "+b"]), new PatchHunk(9, 0, 9, 298, Enumerable.Range(1, 298).Select(i => $"+y{i}").ToArray())]);
        Assert.Equal((300, Line("@", "@@ -9,0 +9,298 @@"), Line("@", "… 3 weitere Zeilen")), (two.Count, two[3], two[^1]));   // 302 Einträge

        // Kontext am Ende über die Grenze: Präfix 1, alt 1, neu 1, Ende 400 → 403 Einträge.
        var tail = string.Concat(Enumerable.Range(1, 400).Select(i => $"e{i}\n"));
        var diff = DiffBuilder.FromStrings("k\nalt\n" + tail, "k\nneu\n" + tail);
        Assert.Equal([Line(" ", "k"), Line("-", "alt"), Line("+", "neu"), Line(" ", "e1")], diff.Take(4));
        Assert.Equal((Line(" ", "e296"), Line("@", "… 104 weitere Zeilen")), (diff[298], diff[299]));

        // Lange Zeilen werden auch beim Abbruch gekürzt (500 Zeichen + „…“).
        Assert.Equal(Line("-", new string('x', 500) + "…"), DiffBuilder.FromStrings(new string('x', 5000) + "\r\n", "y")[0]);
    }

    // ------------------------------------------------------------------ Pfadprüfung

    [Fact]
    public void Gesperrter_Protokollpfad_wird_nicht_gelesen()
    {
        EnsureSession();
        _tracker.Apply(T.Hook("SubagentStart", new
        {
            session_id = Session, transcript_path = _main, agent_id = "a1", agent_type = "Explore",
            agent_transcript_path = @"\\127.0.0.1\cockpit-test\agent-a1.jsonl",
        }));
        // transcript_path als UNC → kein abgeleiteter Pfad <Ordner>\sess-1\subagents\agent-a2.jsonl
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = @"\\127.0.0.1\cockpit-test\sess-1.jsonl", agent_id = "a2", agent_type = "Explore" }));
        _clock.Advance(1);
        _tracker.Poll();
        _tracker.Apply(T.Hook("SubagentStop", new
        {
            session_id = Session, transcript_path = _main, agent_id = "a1", agent_type = "Explore",
            agent_transcript_path = @"\\127.0.0.1\cockpit-test\agent-a1.jsonl", last_assistant_message = "fertig",
        }));
        _clock.Advance(1);
        _tracker.Poll();

        Assert.False(Agent("a1").HasTranscript);
        Assert.False(Agent("a2").HasTranscript);
        Assert.Equal("done", Agent("a1").State);
        Assert.DoesNotContain(_log, l => l.Contains("127.0.0.1", StringComparison.Ordinal));
        Assert.Single(_log, l => l == "Pfad gesperrt: Agent a1");   // einmal je Besitzer, ohne den Pfad
        Assert.Single(_log, l => l == "Pfad gesperrt: Agent a2");
    }

    [Fact]
    public void Sitzungskennung_geht_nur_mit_sicheren_Zeichen_in_den_Pfad()   // wie Agenten-Kennungen
    {
        // Eine absolute „session_id“ ersetzte in Path.Combine den Ordner des Hauptprotokolls.
        var evil = _tmp.Combine("anderswo");
        T.Append(Path.Combine(evil, "subagents", "agent-a3.jsonl"), T.UserText("Fremder Auftrag"));
        EnsureSession();
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = evil, transcript_path = _main, agent_id = "a3", agent_type = "Explore" }));
        _clock.Advance(1);
        _tracker.Poll();
        Assert.Null(Agent("a3").Task);
        Assert.False(Agent("a3").HasTranscript);
    }

    // ------------------------------------------------------------------ Detaildaten im Verlauf

    [Fact]
    public void Edit_Eintrag_hat_Pfad_und_Diff_aus_structuredPatch()
    {
        StartAgent("a1");
        T.Append(SubagentPath("a1"),
            T.UserText("Ändere a.cs"),
            T.AssistantTool("m1", "t1", "Edit", new { file_path = @"C:\x\a.cs", old_string = "alt", new_string = "neu" }),
            T.ToolResultWith("t1", "ok", toolUseResult: new
            {
                filePath = @"C:\x\a.cs", oldString = "alt", newString = "neu", originalFile = "…", replaceAll = false, userModified = false,
                structuredPatch = new[] { new { oldStart = 3, oldLines = 1, newStart = 3, newLines = 1, lines = new[] { "-alt", "+neu" } } },
            }));
        _tracker.Poll();
        var e = _tracker.GetDetail("a1")!.Entries.Single(x => x.Kind == "tool");
        Assert.Equal(("Edit", @"C:\x\a.cs"), (e.Tool, e.Path));
        Assert.Equal([new DiffLine("@", "@@ -3,1 +3,1 @@"), new DiffLine("-", "alt"), new DiffLine("+", "neu")], e.Diff);
    }

    [Fact]
    public void Edit_ohne_toolUseResult_Diff_aus_den_Eingaben()   // Workflow-Agenten haben selten toolUseResult
    {
        StartAgent("a1");
        T.Append(SubagentPath("a1"),
            T.UserText("Ändere b.txt"),
            T.AssistantTool("m1", "t1", "Edit", new { file_path = @"C:\x\b.txt", old_string = "a\nb\nc", new_string = "a\nX\nc" }),
            T.ToolResult("t1", "ok"));
        _tracker.Poll();
        var e = Assert.Single(Tools("a1"));
        Assert.Equal(("Edit", @"C:\x\b.txt"), (e.Tool, e.Path));
        Assert.Equal([Line(" ", "a"), Line("-", "b"), Line("+", "X"), Line(" ", "c")], e.Diff);
    }

    [Fact]
    public void Write_neu_Diff_aus_dem_Inhalt()   // leerer structuredPatch ersetzt nichts
    {
        StartAgent("a1");
        T.Append(SubagentPath("a1"),
            T.UserText("Lege n.txt an"),
            T.AssistantTool("m1", "t1", "Write", new { file_path = @"C:\x\n.txt", content = "x\ny" }),
            T.ToolResultWith("t1", @"File created successfully at: C:\x\n.txt", toolUseResult: new
            {
                type = "create", filePath = @"C:\x\n.txt", content = "x\ny", structuredPatch = Array.Empty<object>(), originalFile = (string?)null,
            }));
        _tracker.Poll();
        var e = Assert.Single(Tools("a1"));
        Assert.Equal(("Write", @"C:\x\n.txt"), (e.Tool, e.Path));
        Assert.Equal([Line("+", "x"), Line("+", "y")], e.Diff);
    }

    [Fact]
    public void Read_und_NotebookEdit_haben_Pfad_ohne_Diff()
    {
        StartAgent("a1");
        T.Append(SubagentPath("a1"),
            T.UserText("Lies und ändere das Notizbuch"),
            T.AssistantTool("m1", "t1", "Read", new { file_path = @"C:\x\r.txt" }),
            T.ToolResult("t1", "1\tInhalt"),
            T.AssistantTool("m2", "t2", "NotebookEdit", new { notebook_path = @"C:\x\n.ipynb", cell_id = "c1", new_source = "print(1)" }),
            T.ToolResult("t2", "ok"));
        _tracker.Poll();
        var tools = Tools("a1");
        Assert.Equal([("Read", @"C:\x\r.txt"), ("NotebookEdit", @"C:\x\n.ipynb")], tools.Select(t => (t.Tool, t.Path)));
        Assert.All(tools, t => Assert.Null(t.Diff));
    }

    [Fact]
    public void Ausgabe_wird_auf_20000_Zeichen_gekürzt()   // Vertrag von AgentEntryDto.Output
    {
        StartAgent("a1");
        var exact = new string('y', 20_000);
        var emojis = string.Concat(Enumerable.Repeat("😀", 10_000));
        T.Append(SubagentPath("a1"),
            T.UserText("Lies viel"),
            T.AssistantTool("m1", "t1", "Bash", new { command = "lang" }), T.ToolResult("t1", new string('x', 50_000)),
            T.AssistantTool("m2", "t2", "Bash", new { command = "genau" }), T.ToolResult("t2", exact),
            // Ersatzpaare um die Schnittstelle, in beiden Lagen (gerade und ungerade Zahl von „x“ davor)
            T.AssistantTool("m3", "t3", "Bash", new { command = "paar 1" }), T.ToolResult("t3", new string('x', 19_980) + emojis),
            T.AssistantTool("m4", "t4", "Bash", new { command = "paar 2" }), T.ToolResult("t4", new string('x', 19_981) + emojis));
        _tracker.Poll();
        var outputs = Tools("a1").Select(t => t.Output!).ToList();

        Assert.Equal(20_000, outputs[0].Length);
        Assert.EndsWith("… (gekürzt)", outputs[0]);
        Assert.Equal(exact, outputs[1]);
        foreach (var o in outputs.Skip(2))
        {
            Assert.InRange(o.Length, 19_990, 20_000);
            Assert.EndsWith("… (gekürzt)", o);
            Assert.False(HasLoneSurrogate(o));
        }
    }

    [Fact]
    public void Recent_zeigt_die_letzten_vier_Arbeitszeilen()
    {
        StartAgent("a1");
        T.Append(SubagentPath("a1"),
            T.UserText("Arbeite"),
            T.AssistantText("m1", "Erste Zeile\nzweite"),
            T.AssistantTool("m2", "t1", "Bash", new { command = "ls", description = "Liste" }),
            T.AssistantTool("m3", "t2", "Read", new { file_path = @"C:\x\r.txt" }),
            T.AssistantText("m4", "Fertig."),
            T.AssistantTool("m5", "t3", "Grep", new { pattern = "foo" }));
        _tracker.Poll();
        Assert.Equal(["Bash Liste", @"Read C:\x\r.txt", "Fertig.", "Grep foo"], Agent("a1").Recent);

        // Text: nur die erste Zeile, höchstens 120 Zeichen
        T.Append(SubagentPath("a1"), T.AssistantText("m6", new string('l', 300) + "\nzweite Zeile"));
        _tracker.Poll();
        var recent = Agent("a1").Recent;
        Assert.Equal(4, recent.Count);
        Assert.Equal([@"Read C:\x\r.txt", "Fertig.", "Grep foo"], recent.Take(3));
        Assert.InRange(recent[3].Length, 100, 120);
        Assert.StartsWith("lll", recent[3]);
        Assert.DoesNotContain("zweite", recent[3]);
    }

    [Fact]
    public void HasTranscript_ohne_Dateizugriff()   // Merker „mindestens eine Zeile gelesen“ statt File.Exists
    {
        StartAgent("a1");
        Assert.False(Agent("a1").HasTranscript);

        var path = SubagentPath("a1");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{\"type\":\"summary\",");   // Datei da, aber noch keine vollständige Zeile
        _clock.Advance(1);
        _tracker.Poll();
        Assert.False(Agent("a1").HasTranscript);

        File.AppendAllText(path, "\"summary\":\"Kurz\"}\n");   // erste Zeile, ohne message: zählt auch
        _clock.Advance(1);
        _tracker.Poll();
        Assert.True(Agent("a1").HasTranscript);
    }

    // ------------------------------------------------------------------ Modell, cwd, Worktree

    [Fact]
    public void Modell_nach_Vorrang()   // resolvedModel → message.model → .meta.json
    {
        EnsureSession();
        // (1) resolvedModel aus dem Agent-Aufruf vor Protokoll und Meta
        Async("a1");
        T.Append(SubagentPath("a1"), T.UserText("Erledige Suche A.\nDetails."), Assistant("m1", "Ok.", "claude-sonnet-5-5"));
        WriteMeta("a1", """{"agentType":"Explore","model":"opus"}""");
        // (2) ohne resolvedModel: Protokoll vor Meta
        StartAgent("a2");
        T.Append(SubagentPath("a2"), T.UserText("Suche B"), Assistant("m2", "Ok.", "claude-sonnet-5-5"));
        WriteMeta("a2", """{"agentType":"Explore","model":"haiku"}""");
        // (3) nur die Meta: Alias ohne Version als Rückfall
        StartAgent("a3");
        T.Append(SubagentPath("a3"), T.UserText("Suche C"));
        WriteMeta("a3", """{"agentType":"Explore","model":"haiku"}""");
        _clock.Advance(1);
        _tracker.Poll();

        Assert.Equal(("Haiku 5.5", "Sonnet 5.5", "Haiku"), (Agent("a1").Model, Agent("a2").Model, Agent("a3").Model));
    }

    [Fact]
    public void Echte_Modellkennung_aus_dem_Protokoll_wird_Anzeigename()   // roh lesen, erst ModelNames.Display
    {
        StartAgent("a1");
        T.Append(SubagentPath("a1"), T.UserText("Prüfe"), Assistant("m1", "Ok.", "claude-opus-5-5"));
        _tracker.Poll();
        Assert.Equal("Opus 5.5", Agent("a1").Model);
    }

    [Fact]
    public void Künstliche_Antwort_ändert_das_Modell_nicht()   // message.model „<synthetic>“ bei Fehlermeldungen der API
    {
        StartAgent("a1");
        T.Append(SubagentPath("a1"), T.UserText("Prüfe"), Assistant("m1", "Ok.", "claude-opus-5-5"), Assistant("m2", "API Error", "<synthetic>"));
        _tracker.Poll();
        Assert.Equal("Opus 5.5", Agent("a1").Model);
        Assert.Equal("API Error", Agent("a1").LastText);   // die Antwort selbst zählt
    }

    [Fact]
    public void Cwd_und_Worktree_Branch()
    {
        StartAgent("a1", cwd: @"C:\repo\.claude\worktrees\agent-a1");
        WriteMeta("a1", """{"agentType":"Explore","worktreeBranch":"worktree-agent-a1","worktreePath":"C:\\repo\\.claude\\worktrees\\agent-a1"}""");
        StartAgent("a2", cwd: @"C:\repo\.claude\worktrees\agent-a2");
        WriteMeta("a2", """{"agentType":"Explore","description":"Ohne Worktree-Feld"}""");
        _clock.Advance(1);
        _tracker.Poll();

        Assert.Equal((@"C:\repo\.claude\worktrees\agent-a1", "worktree-agent-a1"), (Agent("a1").Cwd, Agent("a1").WorktreeBranch));
        Assert.Equal(@"C:\repo\.claude\worktrees\agent-a2", Agent("a2").Cwd);
        Assert.Null(Agent("a2").WorktreeBranch);

        // Jedes Ereignis mit agent_id setzt das cwd des Agenten.
        _tracker.Apply(T.Hook("SubagentStop", new { session_id = Session, transcript_path = _main, cwd = @"C:\repo", agent_id = "a2", agent_type = "Explore", last_assistant_message = "fertig" }));
        Assert.Equal(@"C:\repo", Agent("a2").Cwd);
    }

    [Fact]
    public void Meta_nach_der_Frist_erst_beim_SubagentStop()   // Poll längstens TranscriptSearch ab der Zuordnung des Pfads
    {
        StartAgent("a1");
        _tracker.Poll();                 // Pfad bekannt, Frist beginnt
        _clock.Advance(31);              // TranscriptSearch = 30 s
        _tracker.Poll();
        WriteMeta("a1", """{"agentType":"Explore","worktreeBranch":"worktree-agent-a1"}""");
        _clock.Advance(1);
        _tracker.Poll();
        Assert.Null(Agent("a1").WorktreeBranch);

        _tracker.Apply(T.Hook("SubagentStop", new { session_id = Session, transcript_path = _main, agent_id = "a1", agent_type = "Explore", last_assistant_message = "fertig" }));
        Assert.Equal("worktree-agent-a1", Agent("a1").WorktreeBranch);   // beim SubagentStop noch einmal gelesen
    }

    [Fact]
    public void Meta_über_64_KiB_wird_nicht_gelesen()
    {
        // Gültiges JSON, mit Leerzeichen auf genau so viele Bytes aufgefüllt (ASCII, UTF-8 ohne BOM)
        static string Padded(string json, int bytes) => json + new string(' ', bytes - json.Length);
        StartAgent("a1");
        StartAgent("a2");
        WriteMeta("a1", Padded("""{"agentType":"Explore","color":"blue"}""", 64 * 1024));       // genau an der Grenze
        WriteMeta("a2", Padded("""{"agentType":"Explore","color":"blue"}""", 64 * 1024 + 1));   // ein Byte darüber
        _clock.Advance(1);
        _tracker.Poll();
        Assert.Equal(("blue", (string?)null), (Agent("a1").Color, Agent("a2").Color));

        WriteMeta("a2", """{"agentType":"Explore","color":"red"}""");      // jetzt klein: Poll versucht es nicht mehr …
        _clock.Advance(1);
        _tracker.Poll();
        Assert.Null(Agent("a2").Color);
        _tracker.Apply(T.Hook("SubagentStop", new { session_id = Session, transcript_path = _main, agent_id = "a2", agent_type = "Explore", last_assistant_message = "fertig" }));
        Assert.Equal("red", Agent("a2").Color);                            // … erst der SubagentStop liest sie noch einmal
    }

    [Fact]
    public void Meta_und_cwd_erhöhen_die_Version()   // Version je Agent steigt mit jedem angezeigten Feld
    {
        StartAgent(Alpha, "alpha");
        _clock.Advance(1);
        _tracker.Poll();
        var before = Agent(Alpha).Version;

        WriteMeta(Alpha, TeammateMeta);
        _clock.Advance(1);
        Assert.True(_tracker.Poll());
        var afterMeta = Agent(Alpha).Version;
        Assert.True(afterMeta > before);

        _tracker.Apply(T.Hook("PreToolUse", new { session_id = Session, transcript_path = _main, cwd = @"C:\anderswo", agent_id = Alpha, tool_name = "Bash", tool_input = new { command = "ls" } }));
        Assert.True(Agent(Alpha).Version > afterMeta);
        Assert.Equal(@"C:\anderswo", Agent(Alpha).Cwd);
    }

    // ------------------------------------------------------------------ Art und Name aus der Meta

    [Fact]
    public void Teammate_Art_auch_aus_der_Meta()   // ohne Agent-Aufruf: nur SubagentStart und .meta.json
    {
        StartAgent(Alpha, "alpha");
        WriteMeta(Alpha, TeammateMeta);
        _clock.Advance(1);
        _tracker.Poll();

        var a = Agent(Alpha);
        Assert.Equal(("teammate", "blue", "session-7e3cff90"), (a.Kind, a.Color, a.TeamName));
        Assert.Equal("alpha", a.Name);
        Assert.True(a.Background);   // Vertrag: Teammates zählen als Hintergrund
    }

    [Fact]
    public void Vordergrund_Agent_wird_über_toolUseId_benannt()
    {
        EnsureSession();
        _tracker.Apply(T.Hook("PreToolUse", new
        {
            session_id = Session, transcript_path = _main, tool_name = "Agent", tool_use_id = "toolu_9",
            tool_input = new { name = "reviewer", description = "Code prüfen", prompt = "Ganz anderer Text", subagent_type = "general-purpose" },
        }));
        StartAgent("a9", "general-purpose");
        WriteMeta("a9", """{"toolUseId":"toolu_9","agentType":"general-purpose"}""");
        T.Append(SubagentPath("a9"), T.UserText("Prüfe bitte den Code in src und berichte."));   // Auftrag weicht ab
        _clock.Advance(1);
        _tracker.Poll();

        var a = Agent("a9");
        Assert.Equal(("reviewer (general-purpose)", "Code prüfen"), (a.Name, a.Description));
    }

    /// <summary>Zwei Vordergrund-Aufrufe mit gleichem Auftrag (der Abgleich über den Anfang kann sie nicht trennen).</summary>
    private void TwoSpawnsWithSamePrompt()
    {
        EnsureSession();
        foreach (var (toolUseId, name) in new[] { ("toolu_1", "eins"), ("toolu_2", "zwei") })
            _tracker.Apply(T.Hook("PreToolUse", new
            {
                session_id = Session, transcript_path = _main, tool_name = "Agent", tool_use_id = toolUseId,
                tool_input = new { name, description = $"Teil {name}", prompt = "Gleicher Auftrag", subagent_type = "general-purpose" },
            }));
    }

    [Fact]
    public void Gleicher_Auftrag_mit_toolUseId_nimmt_keinen_fremden_Aufruf()   // toolUseId ersetzt den Abgleich über den Auftrag
    {
        TwoSpawnsWithSamePrompt();
        StartAgent("a2", "general-purpose");
        WriteMeta("a2", """{"toolUseId":"toolu_2","agentType":"general-purpose"}""");
        T.Append(SubagentPath("a2"), T.UserText("Gleicher Auftrag"));
        _clock.Advance(1);
        _tracker.Poll();
        Assert.Equal("zwei (general-purpose)", Agent("a2").Name);   // nicht der erste passende Aufruf („eins“)

        StartAgent("a1", "general-purpose");   // ohne Meta: Abgleich über den Auftrag, der übrige Aufruf
        T.Append(SubagentPath("a1"), T.UserText("Gleicher Auftrag"));
        _clock.Advance(1);
        _tracker.Poll();
        Assert.Equal("eins (general-purpose)", Agent("a1").Name);
    }

    [Fact]
    public void Falsch_zugeordneter_Aufruf_wird_über_toolUseId_berichtigt()   // Protokoll vor der Meta gelesen
    {
        TwoSpawnsWithSamePrompt();
        StartAgent("a2", "general-purpose");
        T.Append(SubagentPath("a2"), T.UserText("Gleicher Auftrag"));
        _clock.Advance(1);
        _tracker.Poll();
        Assert.Equal("eins (general-purpose)", Agent("a2").Name);   // geraten: der erste passende Aufruf

        StartAgent("a1", "general-purpose");
        WriteMeta("a2", """{"toolUseId":"toolu_2","agentType":"general-purpose"}""");
        WriteMeta("a1", """{"toolUseId":"toolu_1","agentType":"general-purpose"}""");
        _clock.Advance(1);
        _tracker.Poll();
        Assert.Equal(("zwei (general-purpose)", "Teil zwei"), (Agent("a2").Name, Agent("a2").Description));
        Assert.Equal(("eins (general-purpose)", "Teil eins"), (Agent("a1").Name, Agent("a1").Description));   // Aufruf war schon vergeben
    }
}
