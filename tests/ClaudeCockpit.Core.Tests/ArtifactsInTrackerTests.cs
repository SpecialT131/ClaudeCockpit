// ArtifactsInTrackerTests.cs – Artefakte im AgentTracker: PostToolUse Artifact aus Hauptsitzung, Agent und Hintergrund-Sitzung,
//                              Sitzungen nach /clear, Typen aus quickstart, Edit bleibt bei den Workfiles, Nachlesen
// Stand: 2026-12-15
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Hooks;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArtifactsInTrackerTests : TrackerTestBase
{
    private const string Link = "https://claude.ai/artifact/AbCdEfGhIjKlMnOpQrStUv";
    private const string Uuid = "26ab2924-1111-4222-8333-444455556666";

    private static object Result(string title = "Prüfung", bool updated = false) =>
        new { url = Link, path = @"C:\x\seite.html", artifact_id = Uuid, title, updated, owned = true, version = "1794405117-e051" };

    private static object Input() => new { file_path = @"C:\x\seite.html" };

    private HookEvent Post(string toolUseId, string session = Session, string? agent = null, object? result = null) =>
        agent is null
            ? T.Hook("PostToolUse", new { session_id = session, transcript_path = MainTranscript(session), tool_name = "Artifact", tool_use_id = toolUseId, tool_input = Input(), tool_response = result ?? Result() })
            : T.Hook("PostToolUse", new { session_id = session, transcript_path = MainTranscript(session), agent_id = agent, agent_type = "general-purpose", tool_name = "Artifact", tool_use_id = toolUseId, tool_input = Input(), tool_response = result ?? Result() });

    [Fact]
    public void PostToolUse_Artifact_des_Leads_ergibt_Eintrag()
    {
        Start(Session);
        _tracker.Apply(Post("t1"));
        var e = Assert.Single(_tracker.Artifacts().Artifacts);
        Assert.Equal(ArtifactWhoKind.Lead, e.WhoKind);
        Assert.Equal(Uuid, e.Key);
        Assert.Equal("Prüfung", e.Title);
        Assert.True(e.CurrentSession);
        Assert.True(e.Unseen);
        Assert.Equal(_tracker.ArtifactsVersion, _tracker.Artifacts().Version);
    }

    [Fact]
    public void Agent_mit_Namen()
    {
        Start(Session);
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = "a1", agent_type = "general-purpose" }));
        _tracker.Apply(Post("t1", agent: "a1"));
        var e = Assert.Single(_tracker.Artifacts().Artifacts);
        Assert.Equal(ArtifactWhoKind.Agent, e.WhoKind);
        Assert.False(string.IsNullOrEmpty(e.WhoName));
        Assert.Equal(Summary("a1").Name, e.WhoName);
    }

    [Fact]
    public void Spaeter_bekannter_Agentenname_hebt_die_Version()
    {
        Start(Session);
        _tracker.Apply(Post("t1", agent: "a1"));   // Agent beim Hook noch unbekannt
        Assert.Null(Assert.Single(_tracker.Artifacts().Artifacts).WhoName);
        var v = _tracker.ArtifactsVersion;
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = "a1", agent_type = "general-purpose" }));
        Assert.True(_tracker.ArtifactsVersion > v);
        var e = Assert.Single(_tracker.Artifacts().Artifacts);
        Assert.False(string.IsNullOrEmpty(e.WhoName));
        Assert.Equal(Summary("a1").Name, e.WhoName);
        var v2 = _tracker.ArtifactsVersion;
        _tracker.Apply(T.Hook("UserPromptSubmit", new { session_id = Session, transcript_path = _main, prompt = "x" }));
        Assert.Equal(v2, _tracker.ArtifactsVersion);   // ohne Namensänderung bleibt sie
    }

    [Fact]
    public void Hintergrund_Sitzung_erscheint_und_bleibt_aktuell()
    {
        Start(Session);
        _tracker.Apply(T.Bg("PostToolUse", new { session_id = "fremd", transcript_path = @"C:\x\fremd.jsonl", tool_name = "Artifact", tool_use_id = "b1", tool_input = Input(), tool_response = Result() }));
        var e = Assert.Single(_tracker.Artifacts().Artifacts);
        Assert.Equal(ArtifactWhoKind.Background, e.WhoKind);
        Assert.Equal("e111df78", e.WhoName);   // nur die Kurzkennung; „Hintergrund-Sitzung …“ setzt die Seite davor
        Assert.True(e.CurrentSession);
    }

    [Fact]
    public void Nach_clear_gehoeren_alte_Eintraege_zur_frueheren_Sitzung()
    {
        Start(Session);
        _tracker.Apply(Post("t1"));
        var v = _tracker.ArtifactsVersion;
        Start(Session2, "clear");
        Assert.False(_tracker.Artifacts().Artifacts.Single().CurrentSession);
        Assert.True(_tracker.ArtifactsVersion > v);
    }

    [Fact]
    public void Nach_clear_geaendertes_altes_Artefakt_ist_wieder_aktuell()
    {
        Start(Session);
        _tracker.Apply(Post("t1"));
        Start(Session2, "clear");
        _clock.Advance(60);
        _tracker.Apply(Post("t2", session: Session2, result: Result(updated: true)));
        var e = Assert.Single(_tracker.Artifacts().Artifacts);
        Assert.True(e.CurrentSession);
        Assert.Equal(ArtifactChange.Updated, e.Change);
    }

    [Fact]
    public void Quickstart_im_Hook_liefert_Typen()
    {
        const string typeUrl = "https://claude.ai/artifact/TypIdTypIdTypIdTypIdTy";
        Start(Session);
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = Session, transcript_path = _main, tool_name = "Artifact", tool_use_id = "q1",
            tool_input = new { action = "quickstart", intent = "other" },
            tool_response = new { quickstart = new { intent = "other", types = new[] { new { title = "Whiteboard", type_url = typeUrl } } } },
        }));
        Assert.Empty(_tracker.Artifacts().Artifacts);
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = Session, transcript_path = _main, tool_name = "Artifact", tool_use_id = "t1",
            tool_input = new { file_path = @"C:\x\a.html" },
            tool_response = new { created_from_type = true, url = Link, version = "1-a", title = "Entwurf", type = new { url = typeUrl, release = "r" } },
        }));
        Assert.Equal("Whiteboard", Assert.Single(_tracker.Artifacts().Artifacts).TypeTitle);
    }

    [Fact]
    public void Edit_bleibt_bei_den_Workfiles()
    {
        Start(Session);
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = Session, transcript_path = _main, tool_name = "Edit", tool_use_id = "e1",
            tool_input = new { file_path = @"C:\proj\a.cs", old_string = "a", new_string = "b" },
            tool_response = new { filePath = @"C:\proj\a.cs", url = Link },
        }));
        Assert.Empty(_tracker.Artifacts().Artifacts);
    }

    [Fact]
    public void Nachlesen_zaehlt_Hook_Aufruf_nicht_doppelt()
    {
        Start(Session);
        _tracker.Apply(Post("t1"));
        var v = _tracker.ArtifactsVersion;
        var call = new ArtifactCall("t1", Uuid, "https://claude.ai/code/artifact/" + Uuid, "Prüfung", ArtifactKind.Page, null, 1, ArtifactChange.Created, Link);
        _tracker.ApplyArtifactBackfill([new BackfilledArtifactCall(call, DateTimeOffset.Now, Session, null)], []);
        Assert.Equal(v, _tracker.ArtifactsVersion);
        Assert.True(_tracker.MarkArtifactSeen(Uuid));
    }

    [Fact]
    public void Resume_meldet_ResumedTranscript()
    {
        Assert.True(File.Exists(_main));   // das Hauptprotokoll besteht vor dem SessionStart
        Start(Session, "resume");
        Assert.Equal(_main, _tracker.ResumedTranscript);
    }

    [Fact]
    public void Neue_Sitzung_meldet_keins()
    {
        var neu = MainTranscript("sess-3");
        Assert.False(File.Exists(neu));
        Start("sess-3");
        Assert.Null(_tracker.ResumedTranscript);
        Start(Session2, "clear");   // /clear: die Datei der neuen Sitzung besteht hier schon, die alte gilt nicht mehr als „Fortsetzen“
        Assert.NotNull(_tracker.ResumedTranscript);   // sie besteht tatsächlich schon (Testaufbau)
        Start("sess-4", "clear");
        Assert.Null(_tracker.ResumedTranscript);
    }

    [Fact]
    public void Nachgelesene_Eintraege_ohne_Punkt_und_als_Backfilled()
    {
        Start(Session);
        var call = new ArtifactCall("n1", Uuid, Link, "Prüfung", ArtifactKind.Page, null, 1, ArtifactChange.Created, null);
        _tracker.ApplyArtifactBackfill([new BackfilledArtifactCall(call, DateTimeOffset.Now, Session, null)], []);
        var e = Assert.Single(_tracker.Artifacts().Artifacts);
        Assert.False(e.Unseen);
        Assert.True(e.Backfilled);
    }

    [Fact]   // neu angelegt aus Hooks für die Hinweisleiste, nie aus dem Nachlesen
    public void Neu_angelegte_aus_Hooks_und_Nachschlagen()
    {
        Start(Session);
        Assert.Empty(_tracker.TakeCreatedArtifacts());
        _tracker.Apply(Post("t1"));
        Assert.Equal([new ArtifactCreatedNotice(Uuid, "Prüfung")], _tracker.TakeCreatedArtifacts());
        Assert.Empty(_tracker.TakeCreatedArtifacts());
        Assert.Equal(new ArtifactLookup(Uuid, Link, "Prüfung", false), _tracker.LookupArtifact(Link));
        Assert.Equal(_tracker.LookupArtifact(Link), _tracker.LookupArtifact(Uuid));
        Assert.Null(_tracker.LookupArtifact("unbekannt"));

        var call = new ArtifactCall("n1", "Zwei", "https://claude.ai/artifact/Zwei", "Zwei", ArtifactKind.Page, null, 1, ArtifactChange.Created, null);
        _tracker.ApplyArtifactBackfill([new BackfilledArtifactCall(call, DateTimeOffset.Now, Session, null)], []);
        Assert.Empty(_tracker.TakeCreatedArtifacts());                                // nachgelesen: kein Hinweis
        Assert.NotNull(_tracker.LookupArtifact("Zwei"));

        _tracker.Apply(T.Bg("PostToolUse", new { session_id = "fremd", transcript_path = @"C:\x\fremd.jsonl", tool_name = "Artifact", tool_use_id = "b1", tool_input = Input(),
            tool_response = new { url = "https://claude.ai/artifact/Drei", path = @"C:\x\drei.html", title = "Drei", updated = false, owned = true, version = "1-a" } }));
        Assert.Equal([new ArtifactCreatedNotice("https://claude.ai/artifact/Drei", "Drei")], _tracker.TakeCreatedArtifacts());   // Hintergrund-Sitzung
    }

    // ---- gelesen, geöffnet, verlinkt; Live-Bezüge für das Verzeichnis

    private const string Cwd = @"C:\proj";

    private static string L(string id) => "https://claude.ai/artifact/" + id;

    /// <summary>Live-Bezüge ohne Projektordner.</summary>
    private List<ArtifactRef> Refs() => [.. _tracker.TakeCatalogRefs().Select(r => r.Ref)];

    private HookEvent ArtifactHook(string toolUseId, object input, object response, string session = Session, string? agent = null,
                                   string cwd = Cwd) =>
        agent is null
            ? T.Hook("PostToolUse", new { session_id = session, transcript_path = MainTranscript(session), cwd, tool_name = "Artifact", tool_use_id = toolUseId, tool_input = input, tool_response = response })
            : T.Hook("PostToolUse", new { session_id = session, transcript_path = MainTranscript(session), cwd, agent_id = agent, agent_type = "general-purpose", tool_name = "Artifact", tool_use_id = toolUseId, tool_input = input, tool_response = response });

    private HookEvent PublishHook(string toolUseId, string url, string title, string? agent = null) =>
        ArtifactHook(toolUseId, Input(), new { url, path = @"C:\x\seite.html", title, updated = false, owned = true, version = "1-a" }, agent: agent);

    private HookEvent ReadHook(string toolUseId, string url) =>
        ArtifactHook(toolUseId, new { action = "read", url }, new { file_read = new { size_bytes = 1 } });

    private HookEvent OpenHook(string toolUseId, string url) =>
        ArtifactHook(toolUseId, new { action = "open", url }, new { opened = true });

    private HookEvent DeleteHook(string toolUseId, string url) =>
        ArtifactHook(toolUseId, new { action = "delete", url }, new { deleted = true });

    private HookEvent PromptHook(string prompt, string session = Session, string? agent = null) =>
        agent is null
            ? T.Hook("UserPromptSubmit", new { session_id = session, transcript_path = MainTranscript(session), cwd = Cwd, prompt })
            : T.Hook("UserPromptSubmit", new { session_id = session, transcript_path = MainTranscript(session), cwd = Cwd, agent_id = agent, agent_type = "general-purpose", prompt });

    [Fact]
    public void Zahl_zaehlt_gelesene_mit()
    {
        Start(Session);
        _tracker.Apply(Post("t1"));                                       // neu
        _tracker.Apply(ReadHook("r1", L("Zwei")));                        // gelesen
        _tracker.Apply(OpenHook("o1", L("Drei")));                        // geöffnet
        _tracker.Apply(PromptHook("Schau dir " + L("Fuenf") + " an"));    // verlinkt
        _tracker.Apply(PublishHook("p4", L("Vier"), "Vier"));
        _tracker.Apply(DeleteHook("d4", L("Vier")));                      // gelöscht
        var list = _tracker.Artifacts().Artifacts;
        Assert.Equal(5, list.Count);
        Assert.Equal(4, list.Count(a => a.CurrentSession && !a.Deleted));
        Assert.True(list.Single(a => a.Key == L("Vier")).Deleted);
        Assert.Equal([Uuid], list.Where(a => a.Unseen).Select(a => a.Key));   // nur „neu“ trägt einen Punkt

        Start(Session2, "clear");                                         // nach /clear: frühere Sitzung, nicht mehr aktuell
        Assert.Equal(0, _tracker.Artifacts().Artifacts.Count(a => a.CurrentSession && !a.Deleted));
    }

    [Fact]
    public void Prompt_mit_Link_ist_verlinkt()
    {
        Start(Session);
        const string prompt = "Bitte lies https://claude.ai/artifact/P1";
        _tracker.Apply(PromptHook(prompt));
        var e = Assert.Single(_tracker.Artifacts().Artifacts);
        Assert.Equal(ArtifactChange.Linked, e.Change);
        Assert.Equal(L("P1"), e.Url);
        Assert.Equal(L("P1"), e.Key);
        Assert.Equal(ArtifactWhoKind.Lead, e.WhoKind);
        Assert.True(e.CurrentSession);
        Assert.False(e.Unseen);
        Assert.False(e.Deleted);
        Assert.Equal(_clock.Now, e.At);
        Assert.Empty(_tracker.TakeCreatedArtifacts());

        // Kennung wie beim Nachlesen (RefId über Sitzung, Text, Link): derselbe Bezug aus dem Protokoll zählt nicht noch einmal
        var v = _tracker.ArtifactsVersion;
        var refId = ArtifactPromptLinks.RefId(Session, prompt, L("P1"));
        _tracker.ApplyArtifactBackfill([new BackfilledArtifactCall(ArtifactPromptLinks.Call(L("P1"), refId), _clock.Now, Session, null)], []);
        Assert.Equal(v, _tracker.ArtifactsVersion);

        // Abfrage und Anker fallen weg, beide Linkformen in einem Text: je Link ein Eintrag
        _tracker.Apply(PromptHook("Vergleiche " + L("P1") + "?tab=2#oben mit https://claude.ai/code/artifact/" + Uuid));
        var list = _tracker.Artifacts().Artifacts;
        Assert.Equal(2, list.Count);
        Assert.All(list, a => Assert.Equal(ArtifactChange.Linked, a.Change));
        Assert.Contains(list, a => a.Key == Uuid);
    }

    [Fact]
    public void Prompt_einer_Hintergrund_Sitzung_zaehlt_nicht()
    {
        Start(Session);
        _tracker.Apply(T.Bg("UserPromptSubmit", new { session_id = "fremd", transcript_path = @"C:\x\fremd.jsonl", cwd = Cwd, prompt = "Lies " + L("P1") }));
        _tracker.Apply(PromptHook("Lies " + L("P2"), agent: "a1"));            // Agent
        _tracker.Apply(PromptHook("Lies " + L("P3"), session: "andere"));     // fremde Sitzung aus dem eigenen Prozess
        Assert.Empty(_tracker.Artifacts().Artifacts);
        Assert.Empty(_tracker.TakeCatalogRefs());
    }

    [Fact]
    public void Prompt_aus_Meldung_oder_Befehl_zaehlt_nicht()
    {
        Start(Session);
        _tracker.Apply(PromptHook("<task-notification>\n<task-id>x1</task-id>\n<status>completed</status>\n<result>Fertig: " + L("P1") + "</result>\n</task-notification>"));
        _tracker.Apply(PromptHook("<system-reminder>Siehe " + L("P2") + "</system-reminder>"));
        _tracker.Apply(PromptHook("/review " + L("P3")));                        // lokaler Befehl
        _tracker.Apply(PromptHook("Kein Link: https://claude.ai/artifacts/P4 und https://example.com/artifact/P5"));
        Assert.Empty(_tracker.Artifacts().Artifacts);
        Assert.Empty(_tracker.TakeCatalogRefs());
    }

    [Fact]
    public void TakeCatalogRefs_liefert_Live_und_leert()
    {
        Start(Session);
        Assert.Empty(_tracker.TakeCatalogRefs());
        _tracker.Apply(Post("t1", result: Result()));
        _clock.Advance(1);
        _tracker.Apply(ReadHook("r1", Link));
        var refs = Refs();
        Assert.Equal(["t1", "r1"], refs.Select(r => r.Call.ToolUseId));
        Assert.Equal([ArtifactChange.Created, ArtifactChange.Read], refs.Select(r => r.Call.Change));
        Assert.All(refs, r => Assert.Equal(Session, r.SessionId));
        Assert.All(refs, r => Assert.Null(r.AgentId));
        Assert.Null(refs[0].Cwd);                                              // Post ohne cwd
        Assert.Equal(Cwd, refs[1].Cwd);
        Assert.Equal(_clock.Now, refs[1].At);
        Assert.Equal(Uuid, refs[0].Call.Key);
        Assert.Empty(_tracker.TakeCatalogRefs());                              // zweiter Aufruf leer

        // Nachgelesenes nie
        var call = new ArtifactCall("n1", "Zwei", L("Zwei"), "Zwei", ArtifactKind.Page, null, 1, ArtifactChange.Created, null);
        _tracker.ApplyArtifactBackfill([new BackfilledArtifactCall(call, _clock.Now, Session, null)], []);
        Assert.Empty(_tracker.TakeCatalogRefs());
    }

    [Fact]
    public void TakeCatalogRefs_mit_Agent_Hintergrund_und_Link()
    {
        Start(Session);
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = "a1", agent_type = "general-purpose" }));
        _tracker.Apply(PublishHook("p1", L("Agent"), "Vom Agenten", agent: "a1"));
        _tracker.Apply(T.Bg("PostToolUse", new { session_id = "fremd", transcript_path = @"C:\x\fremd.jsonl", cwd = @"C:\bg", tool_name = "Artifact", tool_use_id = "b1", tool_input = Input(),
            tool_response = new { url = L("Bg"), path = @"C:\x\bg.html", title = "Bg", updated = false, owned = true, version = "1-a" } }));
        const string prompt = "Hier: https://claude.ai/artifact/P1";
        _tracker.Apply(PromptHook(prompt));
        _tracker.Apply(T.Hook("PostToolUse", new { session_id = Session, transcript_path = _main, cwd = Cwd, tool_name = "Artifact", tool_use_id = "l1",
            tool_input = new { action = "list" }, tool_response = new { artifacts = Array.Empty<object>() } }));   // list: kein Bezug

        var refs = Refs();
        Assert.Equal(3, refs.Count);
        Assert.Equal("a1", refs[0].AgentId);
        Assert.Equal(Session, refs[0].SessionId);
        Assert.Equal(Cwd, refs[0].Cwd);
        Assert.Null(refs[1].AgentId);                                         // Hintergrund-Sitzung: ihre Sitzung, ihr cwd
        Assert.Equal("fremd", refs[1].SessionId);
        Assert.Equal(@"C:\bg", refs[1].Cwd);
        Assert.Equal(ArtifactChange.Linked, refs[2].Call.Change);
        Assert.Equal(ArtifactPromptLinks.RefId(Session, prompt, L("P1")), refs[2].Call.ToolUseId);
        Assert.Equal(Session, refs[2].SessionId);
        Assert.Equal(Cwd, refs[2].Cwd);
        Assert.Null(refs[2].AgentId);
    }

    [Fact]   // Das Nachlesen kann einen Aufruf vor seinem Hook bringen; das Verzeichnis bekommt den Live-Bezug trotzdem (es entdoppelt selbst)
    public void TakeCatalogRefs_auch_wenn_schon_nachgelesen()
    {
        Start(Session);
        var call = new ArtifactCall("r1", Link, Link, null, null, null, null, ArtifactChange.Read, null);
        _tracker.ApplyArtifactBackfill([new BackfilledArtifactCall(call, _clock.Now, Session, null)], []);
        var v = _tracker.ArtifactsVersion;
        _tracker.Apply(ReadHook("r1", Link));
        Assert.Equal(v, _tracker.ArtifactsVersion);                           // der Tracker zählt ihn nicht noch einmal
        var r = Assert.Single(Refs());
        Assert.Equal("r1", r.Call.ToolUseId);
        Assert.Equal(Cwd, r.Cwd);
    }

    [Fact]
    public void TakeCatalogRefs_merkt_hoechstens_5000()
    {
        Assert.Equal(5_000, AgentTracker.MaxCatalogRefs);
        Start(Session);
        for (var i = 0; i < AgentTracker.MaxCatalogRefs + 5; i++) _tracker.Apply(ReadHook("r" + i, L("K" + i)));
        var refs = Refs();
        Assert.Equal(AgentTracker.MaxCatalogRefs, refs.Count);
        Assert.Equal("r5", refs[0].Call.ToolUseId);                           // die ältesten fielen weg
        Assert.Equal("r" + (AgentTracker.MaxCatalogRefs + 4), refs[^1].Call.ToolUseId);
        Assert.Empty(_tracker.TakeCatalogRefs());
    }

    [Fact]   // Jeder Live-Bezug nennt Claudes Projektordner seines Hooks (Elternordner von transcript_path)
    public void TakeCatalogRefs_mit_Projektordner_des_Hooks()
    {
        Start(Session);
        _tracker.Apply(PublishHook("p1", L("Lead"), "Lead"));
        _tracker.Apply(T.Bg("PostToolUse", new { session_id = "fremd", transcript_path = _tmp.Combine("projects", "F--anderes-Projekt", "fremd.jsonl"),
            cwd = @"F:\anderes Projekt", tool_name = "Artifact", tool_use_id = "b1", tool_input = Input(), tool_response = Result() }));
        _tracker.Apply(T.Bg("PostToolUse", new { session_id = "fremd", transcript_path = @"C:\x y\fremd.jsonl", tool_name = "Artifact",
            tool_use_id = "b2", tool_input = Input(), tool_response = Result() }));                       // Leerzeichen: kein sicherer Name
        _tracker.Apply(T.Bg("PostToolUse", new { session_id = "fremd", transcript_path = @"C:\..\fremd.jsonl", tool_name = "Artifact",
            tool_use_id = "b3", tool_input = Input(), tool_response = Result() }));                       // „..“
        _tracker.Apply(T.Bg("PostToolUse", new { session_id = "fremd", tool_name = "Artifact", tool_use_id = "b4", tool_input = Input(),
            tool_response = Result() }));                                                                 // ohne transcript_path
        _tracker.Apply(PromptHook("Hier: " + L("P1")));

        var refs = _tracker.TakeCatalogRefs();
        Assert.Equal(["p1", "b1", "b2", "b3", "b4"], refs.Take(5).Select(r => r.Ref.Call.ToolUseId));
        Assert.Equal(["demo", "F--anderes-Projekt", null, null, null, "demo"], refs.Select(r => r.ProjectDir));
    }

    [Fact]   // je Projekt in der Reihenfolge des ersten Auftretens; ohne Projektordner das der Hauptsitzung
    public void Live_Bezuege_je_Projekt_gruppiert()
    {
        ArtifactRef R(string id) => new(new ArtifactCall(id, L(id), L(id), null, null, null, null, ArtifactChange.Read, null), _clock.Now, Session, null, null);
        LiveCatalogRef[] refs = [new(R("a"), "demo"), new(R("b"), "anderes"), new(R("c"), null), new(R("d"), "DEMO")];

        var (batches, held) = LiveCatalogRef.ByProject(refs, "demo");
        Assert.Equal(["demo", "anderes"], batches.Select(b => b.Project));
        Assert.Equal(["a", "c", "d"], batches[0].Refs.Select(r => r.Call.ToolUseId));   // Groß/klein wie im Verzeichnis (NOCASE)
        Assert.Equal(["b"], batches[1].Refs.Select(r => r.Call.ToolUseId));
        Assert.Empty(held);

        var (early, waiting) = LiveCatalogRef.ByProject(refs, null);                    // Hauptsitzung noch unbekannt
        Assert.Equal(["demo", "anderes"], early.Select(b => b.Project));
        Assert.Equal(["a", "d"], early[0].Refs.Select(r => r.Call.ToolUseId));
        Assert.Equal([refs[2]], waiting);                                                // wartet auf das Projekt der Hauptsitzung

        var (none, rest) = LiveCatalogRef.ByProject([], "demo");
        Assert.Empty(none);
        Assert.Empty(rest);
    }


    private HookEvent StopHook(string message, string session = Session, bool active = false) =>
        T.Hook("Stop", new { session_id = session, transcript_path = MainTranscript(session), cwd = Cwd, stop_hook_active = active, last_assistant_message = message });

    [Fact]
    public void Stop_mit_Markdown_Link_ergibt_genannt_vom_Lead()
    {
        Start(Session);
        _tracker.Apply(StopHook("Neu veröffentlicht: [Dashboard](" + L("d1") + ")"));
        var e = Assert.Single(_tracker.Artifacts().Artifacts);
        Assert.Equal(ArtifactChange.Mentioned, e.Change);
        Assert.Equal(L("d1"), e.Url);
        Assert.Equal("Dashboard", e.Title);
        Assert.Equal(ArtifactWhoKind.Lead, e.WhoKind);
        Assert.True(e.CurrentSession);
        Assert.False(e.Unseen);
        Assert.False(e.Backfilled);
        Assert.Equal(_clock.Now, e.At);
        Assert.Empty(_tracker.TakeCreatedArtifacts());
        Assert.Empty(_tracker.TakeCatalogRefs());
    }

    [Fact]
    public void SubagentStop_mit_Link_ergibt_genannt_vom_Agenten()
    {
        Start(Session);
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, agent_id = "a1", agent_type = "general-purpose" }));
        _tracker.Apply(T.Hook("SubagentStop", new { session_id = Session, transcript_path = _main, cwd = Cwd, agent_id = "a1", agent_type = "general-purpose", last_assistant_message = "Fertig, siehe " + L("s1") }));
        var e = Assert.Single(_tracker.Artifacts().Artifacts);
        Assert.Equal(ArtifactChange.Mentioned, e.Change);
        Assert.Equal(ArtifactWhoKind.Agent, e.WhoKind);
        Assert.False(string.IsNullOrEmpty(e.WhoName));
        Assert.Equal(Summary("a1").Name, e.WhoName);
        Assert.Null(e.Title);
        Assert.Empty(_tracker.TakeCatalogRefs());

        // ein beim SubagentStop erst angelegter Agent (mit agent_type) nennt ebenso
        _tracker.Apply(T.Hook("SubagentStop", new { session_id = Session, transcript_path = _main, agent_id = "a2", agent_type = "Explore", last_assistant_message = "Siehe " + L("s2") }));
        Assert.Equal(ArtifactWhoKind.Agent, _tracker.Artifacts().Artifacts.Single(a => a.Url == L("s2")).WhoKind);
    }

    [Fact]
    public void Gleicher_Stop_zweimal_zaehlt_einmal()
    {
        Start(Session);
        var text = "Hier: [G](" + L("g1") + ")";
        _tracker.Apply(StopHook(text));
        var v = _tracker.ArtifactsVersion;
        _clock.Advance(5);
        _tracker.Apply(StopHook(text, active: true));                        // stop_hook_active: derselbe Text noch einmal
        Assert.Equal(v, _tracker.ArtifactsVersion);
        Assert.Single(_tracker.Artifacts().Artifacts);
    }

    [Fact]
    public void Hook_und_Nachlesen_ein_Eintrag()
    {
        Start(Session);
        var text = "Neu: [Seite](" + L("h1") + ")";
        _tracker.Apply(StopHook(text));
        var v = _tracker.ArtifactsVersion;
        var refId = ArtifactMentions.RefId(Session, text, L("h1"));
        _tracker.ApplyArtifactBackfill([new BackfilledArtifactCall(ArtifactMentions.Call(L("h1"), "Seite", refId), _clock.Now, Session, null)], []);
        Assert.Equal(v, _tracker.ArtifactsVersion);                         // dieselbe Kennung: zählt nicht noch einmal

        // anderer Text im Protokoll (Annahme der Gleichheit verletzt): andere Kennung, weiter genau ein Eintrag
        var other = ArtifactMentions.RefId(Session, text + "\n", L("h1"));
        _tracker.ApplyArtifactBackfill([new BackfilledArtifactCall(ArtifactMentions.Call(L("h1"), null, other), _clock.Now, Session, null)], []);
        var e = Assert.Single(_tracker.Artifacts().Artifacts);
        Assert.Equal(ArtifactChange.Mentioned, e.Change);
        Assert.Equal("Seite", e.Title);
    }

    [Fact]
    public void Hilfsagent_und_StopFailure_nennen_nichts()
    {
        Start(Session);
        // interner Hilfsagent: ohne agent_type, unbekannte agent_id, Text wie ein Prompt-Vorschlag
        _tracker.Apply(T.Hook("SubagentStop", new { session_id = Session, transcript_path = _main, agent_id = "helper1", last_assistant_message = "Öffne " + L("x1") }));
        // ausgelassener Agententyp (skipAgentTypes)
        _tracker.Apply(T.Hook("SubagentStop", new { session_id = Session, transcript_path = _main, agent_id = "sl1", agent_type = "statusline-setup", last_assistant_message = "Siehe " + L("x2") }));
        _tracker.Apply(T.Hook("StopFailure", new { session_id = Session, transcript_path = _main, error = "rate_limit", last_assistant_message = "Fehler bei " + L("x3") }));
        Assert.Empty(_tracker.Artifacts().Artifacts);
        Assert.Empty(_tracker.TakeCatalogRefs());
    }

    [Fact]
    public void Hintergrund_Stop_nennt_als_Hintergrund()
    {
        // Nennungen von Hintergrund-Sitzungen auch live, wie ihre Werkzeugaufrufe (Wer = Hintergrund)
        Start(Session);
        _tracker.Apply(T.Bg("Stop", new { session_id = "fremd", transcript_path = @"C:\x\fremd.jsonl", cwd = Cwd, last_assistant_message = "Fertig: [Bg](" + L("bg1") + ")" }));
        var e = Assert.Single(_tracker.Artifacts().Artifacts);
        Assert.Equal(ArtifactChange.Mentioned, e.Change);
        Assert.Equal(ArtifactWhoKind.Background, e.WhoKind);
        Assert.Equal("e111df78", e.WhoName);
        Assert.Equal("Bg", e.Title);
        Assert.True(e.CurrentSession);
        Assert.False(e.Unseen);
        Assert.Empty(_tracker.TakeCreatedArtifacts());
        Assert.Empty(_tracker.TakeCatalogRefs());                             // nie ins Verzeichnis

        // Agent der Hintergrund-Sitzung mit agent_type: ebenso; ohne agent_type (Hilfsagent) und StopFailure: nichts
        _tracker.Apply(T.Bg("SubagentStop", new { session_id = "fremd", agent_id = "ba1", agent_type = "general-purpose", last_assistant_message = "Siehe " + L("bg2") }));
        _tracker.Apply(T.Bg("SubagentStop", new { session_id = "fremd", agent_id = "bh1", last_assistant_message = "Siehe " + L("bg3") }));
        _tracker.Apply(T.Bg("SubagentStop", new { session_id = "fremd", agent_id = "bs1", agent_type = "statusline-setup", last_assistant_message = "Siehe " + L("bg4") }));
        _tracker.Apply(T.Bg("StopFailure", new { session_id = "fremd", last_assistant_message = "Siehe " + L("bg5") }));
        var list = _tracker.Artifacts().Artifacts;
        Assert.Equal([L("bg2"), L("bg1")], list.Select(a => a.Url));
        Assert.All(list, a => Assert.Equal(ArtifactWhoKind.Background, a.WhoKind));
        Assert.Empty(_tracker.TakeCatalogRefs());
    }

    [Fact]
    public void Stop_ohne_Link_aendert_nichts()
    {
        Start(Session);
        var v = _tracker.ArtifactsVersion;
        _tracker.Apply(StopHook("Fertig, nichts veröffentlicht."));
        _tracker.Apply(StopHook(""));
        _tracker.Apply(StopHook("Kein Link: https://claude.ai/artifacts/P4 und http://claude.ai/artifact/P5"));
        Assert.Equal(v, _tracker.ArtifactsVersion);
        Assert.Empty(_tracker.Artifacts().Artifacts);
        Assert.Empty(_tracker.TakeCatalogRefs());
    }

    [Fact]
    public void MainProjectDir_aus_Protokollpfad()
    {
        Assert.Null(_tracker.MainProjectDir);                                 // vor dem ersten Ereignis
        Start(Session);
        Assert.Equal(_tracker.MainTranscript, _main);
        Assert.Equal("demo", _tracker.MainProjectDir);                        // …\projects\demo\sess-1.jsonl
    }

    // Claudes Schlussantwort nennt das Artefakt, das er eben veröffentlicht hat – es
    // bleibt „neu“ (Punkt, Zeit und Wer des Werkzeugs); erst eine Nennung mehr als 10 Minuten danach ist „von Claude genannt“.
    [Fact]
    public void Stop_kurz_nach_Veroeffentlichen_bleibt_neu()
    {
        Start(Session);
        _tracker.Apply(PublishHook("p1", L("f1"), "Frisch", agent: "a1"));
        var published = Assert.Single(_tracker.Artifacts().Artifacts);
        _clock.Advance(60);
        _tracker.Apply(StopHook("Veröffentlicht: [hier](" + L("f1") + ")"));
        var e = Assert.Single(_tracker.Artifacts().Artifacts);
        Assert.Equal((ArtifactChange.Created, published.At, ArtifactWhoKind.Agent), (e.Change, e.At, e.WhoKind));
        Assert.Equal(("Frisch", false), (e.Title, e.TitleWeak));                      // der Linktext ersetzt den Titel nicht
        Assert.True(e.Unseen);

        _clock.Advance(11 * 60);
        _tracker.Apply(StopHook("Noch einmal: " + L("f1")));
        e = Assert.Single(_tracker.Artifacts().Artifacts);
        Assert.Equal((ArtifactChange.Mentioned, _clock.Now, ArtifactWhoKind.Lead), (e.Change, e.At, e.WhoKind));
    }

    // ---- Fix „Artefakte nur mit kryptischem Namen“: PostToolUse des Servers claude-artifacts (tool_response als Liste, Objekt oder Zeichenkette)
    [Theory]
    [InlineData("list")]
    [InlineData("object")]
    [InlineData("string")]
    public void PostToolUse_publish_files_des_Servers_ergibt_Eintrag_mit_Titel(string shape)
    {
        const string shortLink = "https://claude.ai/artifact/KurzLinkKurzLinkKurz01";
        var summary = new { seq = 1, slug = Uuid, title = "Beispielbericht", url = shortLink };
        object response = shape switch
        {
            "list" => new object[] { new { type = "text", text = System.Text.Json.JsonSerializer.Serialize(summary) }, new { type = "text", text = "Once …" } },
            "object" => summary,
            _ => System.Text.Json.JsonSerializer.Serialize(summary),
        };
        Start(Session);
        _tracker.Apply(T.Hook("PostToolUse", new
        {
            session_id = Session, transcript_path = MainTranscript(Session), tool_name = "mcp__claude-artifacts__publish_files", tool_use_id = "s1",
            tool_input = new { title = "Beispielbericht", files = new[] { new { @as = "index.html", path = "p" } } }, tool_response = response,
        }));
        var e = Assert.Single(_tracker.Artifacts().Artifacts);
        Assert.Equal((Uuid, "Beispielbericht", ArtifactChange.Created), (e.Key, e.Title, e.Change));
    }
}
