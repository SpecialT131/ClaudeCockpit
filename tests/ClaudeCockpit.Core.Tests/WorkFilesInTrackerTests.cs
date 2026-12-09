// WorkFilesInTrackerTests.cs – Workfiles im AgentTracker: Änderungen aus dem Hook PostToolUse Edit|Write|NotebookEdit
//                              je Agent und für die Hauptsitzung, Lesezugriffe aus den Protokollen, Hook-Patch im
//                              Verlauf (B-b11), Zeile im Verlauf (AgentEntryDto.Line), Sitzungswechsel, TrackReads,
//                              Anfragen für editor.openOnEdit, Pfadregel, ausgeblendete Agententypen und Namen,
//                              Version der Agenten bei geändertem HasChanges und beim Verdrängen
// Stand: 2026-10-27
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Git;

namespace ClaudeCockpit.Core.Tests;

public sealed class WorkFilesInTrackerTests()
    : TrackerTestBase(new TrackerOptions { WorkflowIdle = TimeSpan.FromSeconds(10), WorkingDirectory = @"C:\proj" })
{
    private bool _sessionStarted;

    /// <summary><c>SessionStart</c> der Hauptsitzung, einmal je Test.</summary>
    private void EnsureSession()
    {
        if (_sessionStarted) return;
        Start(Session);
        _sessionStarted = true;
    }

    /// <summary><c>SessionStart</c> (einmal) und <c>SubagentStart</c> mit <c>transcript_path</c> = <c>_main</c>; das Protokoll
    /// des Agenten liegt dann unter <see cref="TrackerTestBase.SubagentPath"/>.</summary>
    private void StartAgent(string id, string type = "general-purpose")
    {
        EnsureSession();
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = id, agent_type = type }));
    }

    /// <summary>Eintrag aus <c>Files(true)</c>.</summary>
    private WorkFileEntry FileEntry(string path) =>
        _tracker.Files(true).Files.Single(f => f.Path.Equals(path, StringComparison.OrdinalIgnoreCase));

    private List<AgentEntryDto> Tools(string id) => _tracker.GetDetail(id)!.Entries.Where(e => e.Kind == "tool").ToList();

    /// <summary><c>structuredPatch</c> mit einem Abschnitt ab <paramref name="newStart"/> (2 neue Zeilen, 1 alte);
    /// <paramref name="context"/> Kontextzeilen davor (und nach der Änderung drei danach) wie in Claudes echtem Patch.</summary>
    private static object EditPatch(int newStart, int context = 0) =>
        new[] { new { oldStart = newStart, oldLines = 1 + 2 * context, newStart, newLines = 2 + 2 * context,
            lines = Enumerable.Range(0, context).Select(i => " k" + i).Concat(["-alt", "+neu", "+neu2"]).Concat(Enumerable.Range(0, context).Select(i => " n" + i)).ToArray() } };

    /// <summary><c>PostToolUse</c> Edit mit <c>tool_response.structuredPatch</c>; <paramref name="agentId"/> null =
    /// Hauptsitzung (ohne <c>agent_id</c> und <c>agent_type</c>).</summary>
    private void EditHook(string? agentId, string path, string toolUseId, int newStart, string session = Session,
                          string agentType = "general-purpose", bool staged = false, int context = 0)
    {
        var input = new { file_path = path, old_string = "alt", new_string = "neu\nneu2" };
        object response = staged
            ? new { filePath = path, structuredPatch = EditPatch(newStart, context), staged = true }
            : new { filePath = path, structuredPatch = EditPatch(newStart, context) };
        var transcript = MainTranscript(session);
        _tracker.Apply(agentId is null
            ? T.Hook("PostToolUse", new { session_id = session, transcript_path = transcript, tool_name = "Edit", tool_use_id = toolUseId, tool_input = input, tool_response = response })
            : T.Hook("PostToolUse", new { session_id = session, transcript_path = transcript, agent_id = agentId, agent_type = agentType, tool_name = "Edit", tool_use_id = toolUseId, tool_input = input, tool_response = response }));
    }

    /// <summary><c>PostToolUse</c> Write mit <c>type</c> <c>create</c> und leerem Patch eines Agenten.</summary>
    private void CreateHook(string agentId, string path, string toolUseId, string content) =>
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = Session, transcript_path = _main, agent_id = agentId, agent_type = "general-purpose",
            tool_name = "Write", tool_use_id = toolUseId,
            tool_input = new { file_path = path, content },
            tool_response = new { type = "create", filePath = path, content, structuredPatch = Array.Empty<object>() },
        }));

    /// <summary>Schreibt die <c>.meta.json</c> neben das Protokoll des Agenten.</summary>
    private void WriteMeta(string id, string json)
    {
        var path = AgentMeta.MetaPathFor(SubagentPath(id));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json);
    }

    /// <summary>Workflow-Agent „w1“ (ohne Lauf) mit eigenem Protokoll im Ordner <c>wf_r1</c>; liefert den Pfad.</summary>
    private string StartWorkflowAgent()
    {
        var own = _tmp.Combine("projects", "demo", Session, "subagents", "workflows", "wf_r1", "agent-w1.jsonl");
        Start(Session);
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = "w1",
                                                     agent_type = "workflow-subagent", agent_transcript_path = own }));
        return own;
    }

    // ------------------------------------------------------------------ Änderungen aus dem Hook

    [Fact]
    public void Edit_eines_Subagenten_erscheint_in_seinen_Dateien_mit_der_Zeile()   // Abnahme 5.2.1
    {
        StartAgent("a1");
        var before = Summary("a1").Version;
        EditHook("a1", @"C:\proj\src\Auth.cs", "toolu_e1", newStart: 42);
        var summary = Summary("a1");
        Assert.Equal((1, 0), (summary.ChangedFiles, summary.ReadFiles));
        Assert.True(summary.Version > before);   // sonst schickt DetailFollower nichts
        var file = Assert.Single(_tracker.GetDetail("a1")!.Files);
        Assert.Equal((@"src\Auth.cs", "modified", 42), (file.RelPath, file.Kind, file.Line));
        Assert.Equal(("a1", summary.Name), (file.Touches[0].AgentId, file.Touches[0].Name));
        Assert.Equal(@"C:\proj", _tracker.Files(true).Root);
    }

    [Fact]
    public void Zeile_ist_die_erste_geaenderte_Zeile_nicht_der_Anfang_des_Abschnitts()   // Lauf mit echtem Claude 2.1.309
    {
        StartAgent("a1");
        EditHook("a1", @"C:\proj\z.txt", "toolu_k1", newStart: 117, context: 3);   // Abschnitt ab 117, Änderung in 120
        var file = Assert.Single(_tracker.GetDetail("a1")!.Files);
        Assert.Equal(120, file.Line);
        Assert.Equal(120, Assert.Single(file.Touches).Line);
        Assert.Equal(120, Assert.Single(_tracker.TakeAutoOpen()).Line);   // LastChangeLine (editor.openOnEdit)
    }

    [Fact]
    public void Zeile_im_Verlauf_ist_die_erste_geaenderte_Zeile_mit_Kontext()   // AgentEntryDto.Line, echte Form
    {
        var own = StartWorkflowAgent();
        T.Append(own, T.UserText("Ändere a.cs"),
            T.AssistantTool("m1", "toolu_w1", "Edit", new { file_path = @"C:\proj\a.cs", old_string = "a\nb", new_string = "a\nX" }),


            T.ToolResult("toolu_w1", "ok"));
        _tracker.Poll();
        EditHook("w1", @"C:\proj\a.cs", "toolu_w1", newStart: 117, agentType: "workflow-subagent", context: 3);
        Assert.Equal(120, _tracker.GetDetail("w1")!.Entries.Single(e => e.Kind == "tool").Line);
    }

    [Fact]
    public void Hook_Patch_ersetzt_den_Eingabe_Diff_eines_Workflow_Agenten()
    {
        var own = StartWorkflowAgent();
        T.Append(own, T.UserText("Ändere a.cs"),
            T.AssistantTool("m1", "toolu_w1", "Edit", new { file_path = @"C:\proj\a.cs", old_string = "a\nb", new_string = "a\nX" }),
            T.ToolResult("toolu_w1", "ok"));   // Workflow-Agenten: ohne toolUseResult
        _tracker.Poll();
        Assert.Null(_tracker.GetDetail("w1")!.Entries.Single(e => e.Kind == "tool").Line);
        var version = Summary("w1").Version;
        EditHook("w1", @"C:\proj\a.cs", "toolu_w1", newStart: 17, agentType: "workflow-subagent");
        var entry = _tracker.GetDetail("w1")!.Entries.Single(e => e.Kind == "tool");
        Assert.Equal((new DiffLine("@", "@@ -17,1 +17,2 @@"), (int?)17), (entry.Diff![0], entry.Line));
        Assert.True(Summary("w1").Version > version);
        var touch = Assert.Single(FileEntry(@"C:\proj\a.cs").Touches);
        Assert.Equal(("w1", 17), (touch.AgentId, touch.Line));
    }

    [Fact]
    public void Hook_vor_der_Protokollzeile()   // B-b11: der Hook kommt meist vor der Zeile des Protokolls
    {
        var own = StartWorkflowAgent();
        EditHook("w1", @"C:\proj\a.cs", "toolu_w1", newStart: 17, agentType: "workflow-subagent");
        T.Append(own, T.UserText("Ändere a.cs"),
            T.AssistantTool("m1", "toolu_w1", "Edit", new { file_path = @"C:\proj\a.cs", old_string = "a\nb", new_string = "a\nX" }));
        _tracker.Poll();
        var entry = Tools("w1").Single();
        Assert.Equal((new DiffLine("@", "@@ -17,1 +17,2 @@"), (int?)17), (entry.Diff![0], entry.Line));

        T.Append(own, T.ToolResult("toolu_w1", "ok"));   // ohne Patch: ändert Diff und Zeile nicht
        _tracker.Poll();
        entry = Tools("w1").Single();
        Assert.Equal((new DiffLine("@", "@@ -17,1 +17,2 @@"), (int?)17, "ok"), (entry.Diff![0], entry.Line, entry.Output));
    }

    [Fact]
    public void Gemerkte_Hook_Patches_sind_je_Agent_begrenzt()   // höchstens 100, älteste raus
    {
        var own = StartWorkflowAgent();
        for (var i = 0; i <= 100; i++) EditHook("w1", $@"C:\proj\f{i}.cs", $"toolu_{i}", newStart: 50, agentType: "workflow-subagent");
        T.Append(own, T.UserText("Ändere"),
            T.AssistantTool("m1", "toolu_0", "Edit", new { file_path = @"C:\proj\f0.cs", old_string = "a", new_string = "b" }),
            T.AssistantTool("m2", "toolu_100", "Edit", new { file_path = @"C:\proj\f100.cs", old_string = "a", new_string = "b" }));
        _tracker.Poll();
        var tools = Tools("w1");
        Assert.Equal([new DiffLine("-", "a"), new DiffLine("+", "b")], tools[0].Diff);   // vergessen: Diff aus den Eingaben
        Assert.Null(tools[0].Line);
        Assert.Equal((new DiffLine("@", "@@ -50,1 +50,2 @@"), (int?)50), (tools[1].Diff![0], tools[1].Line));
    }

    [Fact]
    public void Nach_clear_klappen_die_Dateien_der_alten_Sitzung_ein()
    {
        Start(Session);
        Async("a1");
        EditHook(null, @"C:\proj\alt.md", "toolu_m1", 1);
        var version = _tracker.FilesVersion;
        Start(Session2, "clear");
        Assert.True(_tracker.FilesVersion > version);
        Assert.False(FileEntry(@"C:\proj\alt.md").CurrentSession);
        EditHook("a1", @"C:\proj\agent.md", "toolu_a1", 3, session: Session2);   // läuft über /clear weiter
        EditHook(null, @"C:\proj\neu.md", "toolu_m2", 1, session: Session2);
        Assert.Equal((false, Session), (FileEntry(@"C:\proj\agent.md").CurrentSession, FileEntry(@"C:\proj\agent.md").Touches[0].SessionId));
        Assert.True(FileEntry(@"C:\proj\neu.md").CurrentSession);
    }

    // ------------------------------------------------------------------ Lesezugriffe

    [Fact]
    public void Read_im_Protokoll_eines_Agenten_zählt_beim_Ergebnis_ohne_Fehler()
    {
        StartAgent("a1");
        T.Append(SubagentPath("a1"), T.UserText("Lies den Plan"),
            T.AssistantTool("m1", "t1", "Read", new { file_path = @"C:\proj\docs\plan.md", offset = 30 }));
        _tracker.Poll();
        Assert.Equal(0, Summary("a1").ReadFiles);
        Assert.Empty(_tracker.Files(true).Files);

        T.Append(SubagentPath("a1"), T.ToolResult("t1", "Inhalt"));
        _tracker.Poll();
        Assert.Equal(1, Summary("a1").ReadFiles);
        var file = FileEntry(@"C:\proj\docs\plan.md");
        Assert.Equal(("read", 30, @"docs\plan.md"), (file.Kind, file.Line, file.RelPath));
        Assert.Equal(30, Tools("a1")[0].Line);

        T.Append(SubagentPath("a1"), T.AssistantTool("m2", "t2", "Read", new { file_path = @"C:\proj\docs\fehlt.md" }),
            T.ToolResult("t2", "File does not exist.", isError: true));
        _tracker.Poll();
        Assert.Equal(1, Summary("a1").ReadFiles);
        Assert.Single(_tracker.Files(true).Files);
    }

    [Fact]
    public void Read_der_Hauptsitzung_zählt_beim_Ergebnis()
    {
        Start(Session);
        T.Append(_main, T.AssistantTool("m1", "toolu_r1", "Read", new { file_path = @"C:\proj\README.md", offset = 7 }));
        _tracker.Poll();
        Assert.Empty(_tracker.Files(true).Files);

        var version = _tracker.FilesVersion;
        T.Append(_main, T.ToolResult("toolu_r1", "Inhalt"));
        Assert.True(_tracker.Poll());
        Assert.True(_tracker.FilesVersion > version);
        var file = Assert.Single(_tracker.Files(true).Files);
        Assert.Equal(("README.md", "read", 7), (file.RelPath, file.Kind, file.Line));
        Assert.Equal(("main", "Hauptsitzung", Session), (file.Touches[0].AgentId, file.Touches[0].Name, file.Touches[0].SessionId));

        T.Append(_main, T.AssistantTool("m2", "toolu_r2", "Read", new { file_path = @"C:\proj\fehlt.md" }),
            T.ToolResult("toolu_r2", "File does not exist.", isError: true));
        _tracker.Poll();
        Assert.Single(_tracker.Files(true).Files);
        Assert.Empty(_tracker.Files(false).Files);
    }

    [Fact]
    public void Resume_liest_alte_Reads_nicht_nach()   // Sitzungsumfang ab dem Start des Cockpits
    {
        T.Append(_main2, T.AssistantTool("m1", "toolu_alt", "Read", new { file_path = @"C:\proj\alt.md" }), T.ToolResult("toolu_alt", "x"));
        Start(Session);
        Start(Session2, "resume");
        _tracker.Poll();
        Assert.Empty(_tracker.Files(true).Files);

        T.Append(_main2, T.AssistantTool("m2", "toolu_neu", "Read", new { file_path = @"C:\proj\neu.md" }), T.ToolResult("toolu_neu", "x"));
        _tracker.Poll();
        Assert.Equal(@"C:\proj\neu.md", Assert.Single(_tracker.Files(true).Files).Path);
    }

    [Fact]
    public void TrackReads_aus_blendet_gelesene_Dateien_aus()   // es wird immer gezählt
    {
        StartAgent("a1");
        StartAgent("a2");
        T.Append(SubagentPath("a1"), T.UserText("Lies"),
            T.AssistantTool("m1", "t1", "Read", new { file_path = @"C:\proj\r.md" }), T.ToolResult("t1", "x"));
        T.Append(SubagentPath("a2"), T.UserText("Lies und ändere"),
            T.AssistantTool("m2", "t2", "Read", new { file_path = @"C:\proj\x.cs" }), T.ToolResult("t2", "x"));
        _tracker.Poll();
        EditHook("a1", @"C:\proj\e.cs", "toolu_e1", 5);
        EditHook("a2", @"C:\proj\x.cs", "toolu_e2", 9);   // a2 ändert und liest dieselbe Datei: Read == 0
        Assert.True(_tracker.TrackReads);
        Assert.Equal((1, 1), (Summary("a1").ChangedFiles, Summary("a1").ReadFiles));
        Assert.Equal((1, 0), (Summary("a2").ChangedFiles, Summary("a2").ReadFiles));
        Assert.Equal(2, Assert.Single(_tracker.GetDetail("a2")!.Files).Count);

        var (v1, v2, files, tracker) = (Summary("a1").Version, Summary("a2").Version, _tracker.FilesVersion, _tracker.Version);
        _tracker.TrackReads = false;
        Assert.False(_tracker.TrackReads);
        Assert.Equal((1, 0), (Summary("a1").ChangedFiles, Summary("a1").ReadFiles));
        Assert.Equal([@"C:\proj\e.cs"], _tracker.GetDetail("a1")!.Files.Select(f => f.Path));
        Assert.Equal(1, Assert.Single(_tracker.GetDetail("a2")!.Files).Count);
        Assert.True(Summary("a1").Version > v1);
        Assert.True(Summary("a2").Version > v2);   // Detail ändert sich auch ohne nur gelesene Dateien
        Assert.True(_tracker.FilesVersion > files);
        Assert.True(_tracker.Version > tracker);

        var same = (Summary("a1").Version, _tracker.FilesVersion);
        _tracker.TrackReads = false;   // kein Wechsel: nichts
        Assert.Equal(same, (Summary("a1").Version, _tracker.FilesVersion));

        _tracker.TrackReads = true;
        Assert.Equal((1, 1), (Summary("a1").ChangedFiles, Summary("a1").ReadFiles));
        Assert.Equal(2, _tracker.GetDetail("a1")!.Files.Count);
    }

    [Fact]
    public void TrackReads_kommt_aus_der_Konfiguration()
    {
        var config = CockpitConfig.Default with { WorkfilesTrackReads = false };
        Assert.False(TrackerOptions.FromConfig(config).TrackReads);
        Assert.True(TrackerOptions.FromConfig(CockpitConfig.Default).TrackReads);
        Assert.Null(TrackerOptions.FromConfig(config).WorkingDirectory);   // setzt die App (HookSession.Start)
        using var tracker = new AgentTracker(TrackerOptions.FromConfig(config));
        Assert.False(tracker.TrackReads);
    }

    // ------------------------------------------------------------------ Anfragen für editor.openOnEdit

    [Fact]
    public void TakeAutoOpen_liefert_jede_Änderung_einmal()
    {
        StartAgent("a1");
        EditHook(null, @"C:\proj\a.cs", "toolu_1", 9);
        Assert.Equal([new AutoOpenRequest(@"C:\proj\a.cs", 9, true)], _tracker.TakeAutoOpen());
        Assert.Empty(_tracker.TakeAutoOpen());

        CreateHook("a1", @"C:\proj\neu.md", "toolu_2", "x\ny\n");
        Assert.Equal([new AutoOpenRequest(@"C:\proj\neu.md", 1, false)], _tracker.TakeAutoOpen());

        EditHook(null, @"C:\proj\b.cs", "toolu_3", 4, staged: true);   // vorgemerkt: Datei unverändert
        EditHook(null, @"\\server\share\c.cs", "toolu_4", 4);          // gesperrt
        T.Append(_main, T.AssistantTool("m1", "toolu_5", "Read", new { file_path = @"C:\proj\r.md" }), T.ToolResult("toolu_5", "x"));
        _tracker.Poll();
        Assert.Equal(4, _tracker.Files(true).Files.Count);   // a.cs, neu.md, b.cs (vorgemerkt), r.md (gelesen)
        Assert.Empty(_tracker.TakeAutoOpen());

        for (var i = 1; i <= 25; i++) EditHook(null, $@"C:\proj\n{i}.cs", $"toolu_n{i}", i);
        var open = _tracker.TakeAutoOpen();
        Assert.Equal(20, open.Count);
        Assert.Equal((@"C:\proj\n6.cs", 6), (open[0].Path, open[0].Line));
        Assert.Equal((@"C:\proj\n25.cs", 25), (open[^1].Path, open[^1].Line));
    }

    [Fact]
    public void TakeAutoOpen_nicht_für_fremde_Sitzungen()   // wie Hinweise
    {
        Start(Session);
        EditHook(null, @"C:\proj\fremd.cs", "toolu_f", 3, session: "fremd-1");
        Assert.Equal(3, FileEntry(@"C:\proj\fremd.cs").Line);   // das Workfile entsteht
        Assert.Empty(_tracker.TakeAutoOpen());
    }

    // ------------------------------------------------------------------ Abfragen

    [Fact]
    public void GetFileChanges_prüft_den_Pfad()
    {
        Start(Session);
        EditHook(null, @"C:\proj\src\A.cs", "toolu_1", 3);
        Assert.Null(_tracker.GetFileChanges(@"\\server\x.cs"));
        Assert.Null(_tracker.GetFileChanges(@"C:\proj\unbekannt.cs"));
        var changes = _tracker.GetFileChanges(@"c:/PROJ/src/a.cs");
        Assert.NotNull(changes);
        Assert.Equal(@"C:\proj\src\A.cs", changes.Path);
        var change = Assert.Single(changes.Changes);
        Assert.Equal(("main", "Hauptsitzung", "modified", 3, 2, 1), (change.AgentId, change.Name, change.Kind, change.Line, change.Added, change.Removed));
        Assert.True(_tracker.IsWorkfile(@"C:\PROJ\SRC\A.CS"));
        Assert.False(_tracker.IsWorkfile(@"C:\proj\src\B.cs"));
    }

    [Fact]
    public void AgentNamesOfFile_nur_ändernde_Agenten()
    {
        StartAgent("a1");
        T.Append(_main, T.AssistantTool("m1", "toolu_r", "Read", new { file_path = @"C:\proj\x.md" }), T.ToolResult("toolu_r", "x"));
        _tracker.Poll();
        Assert.Empty(_tracker.AgentNamesOfFile(@"C:\proj\x.md"));
        EditHook("a1", @"C:\proj\x.md", "toolu_e", 2);
        Assert.Equal([Summary("a1").Name], _tracker.AgentNamesOfFile(@"C:\proj\x.md"));
        EditHook(null, @"C:\proj\x.md", "toolu_m", 4);
        Assert.Equal(["Hauptsitzung", Summary("a1").Name], _tracker.AgentNamesOfFile(@"C:\proj\x.md"));
        Assert.Empty(_tracker.AgentNamesOfFile(@"C:\proj\y.md"));
    }

    [Fact]
    public void AgentNamesOfFile_für_einen_Ordner_nennt_die_Workfiles_darunter()   // „\“ am Ende = Ordner
    {
        StartAgent("a1", "Explore");
        StartAgent("a2", "Plan");
        StartAgent("a3", "prüfer");
        StartAgent("a4", "Explore");   // gleicher Name wie a1
        EditHook("a1", @"C:\proj\src\feature\a.cs", "toolu_1", 2, agentType: "Explore");
        EditHook(null, @"C:\proj\src\feature\tief\b.cs", "toolu_2", 2);
        EditHook("a4", @"C:\proj\src\feature\b2.cs", "toolu_3", 2, agentType: "Explore");
        EditHook("a2", @"C:\proj\src\c.cs", "toolu_4", 2, agentType: "Plan");             // daneben
        EditHook("a3", @"C:\proj\src\feat\d.cs", "toolu_5", 2, agentType: "prüfer");      // Geschwister mit gleichem Präfix
        T.Append(_main, T.AssistantTool("m1", "toolu_r", "Read", new { file_path = @"C:\proj\src\feat\r.md" }), T.ToolResult("toolu_r", "x"));
        _tracker.Poll();   // die Hauptsitzung liest nur
        string a1 = Summary("a1").Name, a2 = Summary("a2").Name, a3 = Summary("a3").Name;
        Assert.Equal(a1, Summary("a4").Name);

        // Neueste Änderung zuerst (a4, Hauptsitzung, a1), ordinal ohne Doppelte; Unterordner zählen mit.
        Assert.Equal([a1, "Hauptsitzung"], _tracker.AgentNamesOfFile(@"C:\proj\src\feature\"));
        Assert.Equal([a1, "Hauptsitzung"], _tracker.AgentNamesOfFile(@"C:\PROJ\src\FEATURE\"));   // A–Z wie PathComparer
        Assert.Equal([a3], _tracker.AgentNamesOfFile(@"C:\proj\src\feat\"));                        // nicht src\feature
        Assert.Equal([a3, a2, a1, "Hauptsitzung"], _tracker.AgentNamesOfFile(@"C:\proj\src\"));
        Assert.Empty(_tracker.AgentNamesOfFile(@"C:\proj\src\fea\"));
        Assert.Empty(_tracker.AgentNamesOfFile(@"C:\proj\src\feature"));                           // ohne „\“: eine Datei
        Assert.Equal([a1], _tracker.AgentNamesOfFile(@"C:\proj\src\feature\a.cs"));
    }

    [Fact]
    public void Combine_ordnet_einen_nicht_verfolgten_Ordner_zu()   // git fasst neue Ordner zusammen
    {
        StartAgent("a1", "Explore");
        EditHook("a1", @"C:\proj\neu\a.cs", "toolu_1", 1, agentType: "Explore");
        EditHook(null, @"C:\proj\neu\tief\b.cs", "toolu_2", 1);
        EditHook(null, @"C:\proj\neues\c.cs", "toolu_3", 1);   // Geschwister mit gleichem Präfix
        var status = new GitStatusParse("abcdef1234567", "main", null, 0, 0,
            [new("??", "neu/", null, false, true), new("??", "neues/", null, false, true), new("??", "ne/", null, false, true),
             new(".M", "neu.md", null, false, false)]);
        var snap = GitStatusReader.Combine(status, [], @"C:\proj", @"C:\proj", _tracker.AgentNamesOfFile, version: 1,
                                           at: DateTimeOffset.UnixEpoch);
        var agents = snap.Changed.ToDictionary(c => c.RelPath, c => c.Agents);
        Assert.Equal(4, agents.Count);
        Assert.Empty(agents[@"ne\"]);
        Assert.Equal(["Hauptsitzung", Summary("a1").Name], agents[@"neu\"]);   // neueste Änderung zuerst, auch im Unterordner
        Assert.Empty(agents["neu.md"]);
        Assert.Equal(["Hauptsitzung"], agents[@"neues\"]);
    }

    [Fact]
    public void Gesperrter_Workfile_Pfad_einmal_im_Protokoll()
    {
        Start(Session);
        EditHook(null, @"\\server\share\a.cs", "toolu_1", 1);
        EditHook(null, @"\\server\share\b.cs", "toolu_2", 1);
        Assert.Single(_log, l => l == "Pfad gesperrt: Workfiles");
        Assert.DoesNotContain(_log, l => l.Contains(@"\\server", StringComparison.Ordinal));
        Assert.Empty(_tracker.Files(true).Files);
    }

    [Fact]
    public void Übersprungener_Agententyp_hinterlässt_keine_Workfiles()   // skipAgentTypes
    {
        Start(Session);
        EditHook("s1", @"C:\proj\statusline.ps1", "toolu_s", 1, agentType: "statusline-setup");
        Assert.Empty(_tracker.Files(true).Files);
        Assert.Empty(_tracker.TakeAutoOpen());
    }

    [Fact]
    public void Neuer_Agentenname_erscheint_in_den_Workfiles()
    {
        StartAgent("a1");
        EditHook("a1", @"C:\proj\a.cs", "toolu_1", 1);
        var (name, version) = (FileEntry(@"C:\proj\a.cs").Touches[0].Name, _tracker.FilesVersion);
        WriteMeta("a1", """{"agentType":"general-purpose","name":"alpha"}""");
        _tracker.Poll();
        Assert.True(_tracker.FilesVersion > version);
        var touchName = FileEntry(@"C:\proj\a.cs").Touches[0].Name;
        Assert.Equal(Summary("a1").Name, touchName);
        Assert.NotEqual(name, touchName);
    }

    // ------------------------------------------------------------------ Version der Agenten

    /// <summary><c>PostToolUse</c> Edit der Hauptsitzung mit einem Patch von <see cref="DiffBuilder.MaxLines"/>
    /// Diff-Zeilen (Kopf und <c>MaxLines - 1</c> Zeilen „+“, ungekürzt).</summary>
    private void LargeMainEdit(string path, string toolUseId)
    {
        const int lines = DiffBuilder.MaxLines - 1;
        var patch = new[] { new { oldStart = 1, oldLines = 0, newStart = 1, newLines = lines, lines = Enumerable.Range(1, lines).Select(i => $"+z{i}").ToArray() } };
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = Session, transcript_path = _main, tool_name = "Edit", tool_use_id = toolUseId,
            tool_input = new { file_path = path, old_string = "", new_string = "z" },
            tool_response = new { filePath = path, structuredPatch = patch },
        }));
    }

    /// <summary>Agent liest <paramref name="path"/> in seinem Protokoll (gezählt beim Ergebnis).</summary>
    private void AgentReads(string id, string path)
    {
        T.Append(SubagentPath(id), T.UserText("Lies"), T.AssistantTool("m1", "t1", "Read", new { file_path = path }), T.ToolResult("t1", "x"));
        _tracker.Poll();
    }

    [Fact]
    public void Patch_der_Hauptsitzung_auf_eine_gelesene_Datei_gibt_dem_Leser_eine_neue_Version()   // HasChanges false → true
    {
        const string X = @"C:\proj\src\a.cs";
        StartAgent("a1", "Explore");
        AgentReads("a1", X);
        Assert.False(Assert.Single(_tracker.GetDetail("a1")!.Files).HasChanges);

        var version = Summary("a1").Version;
        EditHook(null, X, "toolu_m1", 3);   // die Hauptsitzung ändert dieselbe Datei; a1s Zähler bleiben (0, 1)
        Assert.True(Summary("a1").Version > version);   // sonst schickt DetailFollower das Detail von a1 nicht neu
        var file = Assert.Single(_tracker.GetDetail("a1")!.Files);
        Assert.Equal(("read", true), (file.Kind, file.HasChanges));
        Assert.Equal((0, 1), (Summary("a1").ChangedFiles, Summary("a1").ReadFiles));
    }

    [Fact]
    public void Verdrängter_letzter_Patch_gibt_dem_Leser_eine_neue_Version()   // HasChanges true → false (globale Grenze)
    {
        const string X = @"C:\proj\src\a.cs";
        StartAgent("a1", "Explore");
        AgentReads("a1", X);
        EditHook(null, X, "toolu_m1", 3);   // 4 Diff-Zeilen (Kopf und drei Zeilen): die älteste gespeicherte Änderung
        Assert.True(Assert.Single(_tracker.GetDetail("a1")!.Files).HasChanges);

        // Andere Dateien der Hauptsitzung bis knapp unter die Grenze der gespeicherten Diff-Zeilen …
        var fill = (WorkFileTracker.MaxStoredDiffLines - 4) / DiffBuilder.MaxLines;
        for (var i = 0; i < fill; i++) LargeMainEdit($@"C:\proj\gross{i}.cs", $"toolu_g{i}");
        Assert.Single(_tracker.GetFileChanges(X)!.Changes);
        var version = Summary("a1").Version;

        // … die nächste verdrängt den Patch von a.cs.
        LargeMainEdit(@"C:\proj\gross-letzte.cs", "toolu_g-letzte");
        Assert.Equal((0, true), (_tracker.GetFileChanges(X)!.Changes.Count, _tracker.GetFileChanges(X)!.Truncated));
        Assert.True(Summary("a1").Version > version);
        Assert.False(Assert.Single(_tracker.GetDetail("a1")!.Files).HasChanges);
    }

    [Fact]
    public void Verdrängte_gelesene_Datei_gibt_dem_Agenten_eine_neue_Version()   // Zählerabgleich in SyncFileAgents
    {
        StartAgent("b1");
        AgentReads("b1", @"C:\proj\r.md");
        Assert.Equal(1, Summary("b1").ReadFiles);

        for (var i = 1; i < WorkFileTracker.MaxFiles; i++) EditHook(null, $@"C:\proj\m{i}.cs", $"toolu_m{i}", 1);
        Assert.Equal(1, Summary("b1").ReadFiles);   // genau MaxFiles Dateien
        var version = Summary("b1").Version;

        EditHook(null, @"C:\proj\voll.cs", "toolu_voll", 1);   // eine mehr: die nur gelesene Datei fällt zuerst
        Assert.Equal(0, Summary("b1").ReadFiles);
        Assert.True(Summary("b1").Version > version);   // Kachel und Detail von b1 werden neu geschickt
        Assert.Empty(_tracker.GetDetail("b1")!.Files);
    }

    // ------------------------------------------------------------------ Zeile im Verlauf

    [Fact]
    public void Zeile_im_Verlauf()   // AgentEntryDto.Line
    {
        StartAgent("a1");
        T.Append(SubagentPath("a1"), T.UserText("Arbeite"),
            T.AssistantTool("m1", "t1", "Edit", new { file_path = @"C:\proj\a.cs", old_string = "alt", new_string = "neu" }),
            T.ToolResultWith("t1", "ok", new { filePath = @"C:\proj\a.cs", structuredPatch = EditPatch(3) }),
            T.AssistantTool("m2", "t2", "Edit", new { file_path = @"C:\proj\b.cs", old_string = "alt", new_string = "neu" }),
            T.ToolResult("t2", "ok"),
            T.AssistantTool("m3", "t3", "Write", new { file_path = @"C:\proj\c.md", content = "x\n" }),
            T.ToolResult("t3", "ok"),
            T.AssistantTool("m4", "t4", "Read", new { file_path = @"C:\proj\d.md", offset = 7 }),
            T.AssistantTool("m5", "t5", "Read", new { file_path = @"C:\proj\e.md" }),
            T.AssistantTool("m6", "t6", "Read", new { file_path = @"C:\proj\f.md", offset = "7" }),   // nur JSON-Zahlen
            T.AssistantTool("m7", "t7", "Bash", new { command = "ls" }));
        _tracker.Poll();
        Assert.Equal([3, null, 1, 7, 1, 1, null], Tools("a1").Select(e => e.Line));
    }
}
