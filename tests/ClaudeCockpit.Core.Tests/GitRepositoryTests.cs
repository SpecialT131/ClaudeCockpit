// GitRepositoryTests.cs – Repository finden (GitRepository.Locate: .git als Ordner oder Datei mit gitdir/commondir,
//                         aufwärts bis zur Laufwerkswurzel), Branch aus HEAD, der kleine Dateileser; dazu
//                         WorktreeFallbackTests: Worktree-Branch eines Agenten aus seinem cwd im AgentTracker
// Stand: 2026-10-25
using System.Text.Json;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Git;

namespace ClaudeCockpit.Core.Tests;

public sealed class GitRepositoryTests
{
    private static GitLayout? Locate(string cwd, string[] dirs, Dictionary<string, string> files) =>
        GitRepository.Locate(cwd, d => dirs.Contains(d, StringComparer.OrdinalIgnoreCase),
            f => files.TryGetValue(f, out var t) ? t : null);

    [Fact]
    public void Worktree_über_gitdir_und_commondir()
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [@"C:\wt\.git"] = "gitdir: C:/repo/.git/worktrees/wt\n",
            [@"C:\repo\.git\worktrees\wt\commondir"] = "../..\n",
        };
        Assert.Equal(new GitLayout(@"C:\wt", @"C:\repo\.git\worktrees\wt", @"C:\repo\.git"), Locate(@"C:\wt\src", [], files));
    }

    [Fact]
    public void Repository_im_Oberordner()
    {
        Assert.Equal(new GitLayout(@"C:\repo", @"C:\repo\.git", @"C:\repo\.git"), Locate(@"C:\repo\src\app", [@"C:\repo\.git"], new()));
        // cwd selbst mit „\“ am Ende: Ergebnis ohne „\“ am Ende
        Assert.Equal(new GitLayout(@"C:\repo", @"C:\repo\.git", @"C:\repo\.git"), Locate(@"C:\repo\", [@"C:\repo\.git"], new()));
    }

    [Fact]
    public void Laufwerkswurzel_wird_geprüft()
    {
        Assert.Equal(new GitLayout(@"C:\", @"C:\.git", @"C:\.git"), Locate(@"C:\a\b", [@"C:\.git"], new()));
        Assert.Equal(new GitLayout(@"C:\", @"C:\.git", @"C:\.git"), Locate(@"C:\", [@"C:\.git"], new()));
        Assert.Null(Locate(@"C:\a\b", [], new()));
        Assert.Null(Locate(@"C:\a\b", [@"D:\.git"], new()));
    }

    [Fact]
    public void Relativer_gitdir()
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [@"C:\wt\.git"] = "gitdir: ../repo/.git/worktrees/wt" };
        Assert.Equal(new GitLayout(@"C:\wt", @"C:\repo\.git\worktrees\wt", @"C:\repo\.git\worktrees\wt"), Locate(@"C:\wt", [], files));
    }

    [Fact]
    public void Gitdir_mit_Schrägstrich_am_Ende_und_absoluter_commondir()
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [@"C:\wt\.git"] = "gitdir: C:/repo/.git/worktrees/wt/\r\n",
            [@"C:\repo\.git\worktrees\wt\commondir"] = @"D:\gemeinsam\.git\",
        };
        Assert.Equal(new GitLayout(@"C:\wt", @"C:\repo\.git\worktrees\wt", @"D:\gemeinsam\.git"), Locate(@"C:\wt", [], files));
    }

    [Theory]
    [InlineData(@"gitdir: \\server\s\.git")]
    [InlineData(@"gitdir: //server/s/.git")]
    [InlineData(@"gitdir: \\?\C:\repo\.git")]
    [InlineData(@"gitdir: \ohne\laufwerk")]
    [InlineData("gitdir: C:relativ")]
    [InlineData("gitdir:")]
    [InlineData("hallo")]
    [InlineData("")]   // vorhanden, aber unlesbar (der Leser liefert „“)
    public void Gesperrte_oder_ungültige_git_Datei_ergibt_null(string text)   // nicht weitersuchen
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [@"C:\wt\.git"] = text };
        Assert.Null(Locate(@"C:\wt\src", [@"C:\.git"], files));
    }

    [Theory]
    [InlineData(@"\\server\s")]
    [InlineData("C:relativ")]
    [InlineData("")]
    public void Gesperrter_oder_unlesbarer_commondir_ergibt_null(string text)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [@"C:\wt\.git"] = "gitdir: C:/repo/.git/worktrees/wt\n",
            [@"C:\repo\.git\worktrees\wt\commondir"] = text,
        };
        Assert.Null(Locate(@"C:\wt", [@"C:\.git"], files));
    }

    [Fact]
    public void Ordner_vor_Datei_und_nächster_Treffer_gewinnt()
    {
        // Ein Ordner .git im Unterordner gewinnt gegen das Repository darüber.
        Assert.Equal(new GitLayout(@"C:\repo\sub", @"C:\repo\sub\.git", @"C:\repo\sub\.git"),
            Locate(@"C:\repo\sub\x", [@"C:\repo\sub\.git", @"C:\repo\.git"], new()));
    }

    [Theory]
    [InlineData("ref: refs/heads/main\n", "main")]
    [InlineData("ref: refs/heads/feature/x", "feature/x")]
    [InlineData("ref:refs/heads/ohne-leerzeichen\r\n", "ohne-leerzeichen")]
    [InlineData("1234567890abcdef1234567890abcdef12345678\n", null)]
    [InlineData("ref: refs/remotes/origin/main", null)]
    [InlineData("ref: refs/heads/", null)]
    [InlineData("ref: refs/heads/mit\u001bsteuerzeichen", null)]
    [InlineData("", null)]
    public void Branch_aus_HEAD(string head, string? expected)
    {
        Assert.Equal(expected, GitRepository.BranchFromHead(head));
    }

    [Fact]
    public void Kleiner_Dateileser()   // fehlt → null; sonst Lesefehler, Ordner oder zu groß → „“
    {
        using var dir = new TempDir();
        var small = dir.Combine("HEAD");
        File.WriteAllText(small, "ref: refs/heads/main\n");
        var big = dir.Combine("gross");
        File.WriteAllText(big, new string('x', 4097));
        var exact = dir.Combine("genau");
        File.WriteAllText(exact, new string('y', 4096));

        Assert.Equal("ref: refs/heads/main\n", GitRepository.ReadSmallText(small));
        Assert.Equal(4096, GitRepository.ReadSmallText(exact)!.Length);
        Assert.Equal("", GitRepository.ReadSmallText(big));
        Assert.Equal("", GitRepository.ReadSmallText(dir.Root));
        Assert.Null(GitRepository.ReadSmallText(dir.Combine("fehlt")));
        Assert.Null(GitRepository.ReadSmallText(dir.Combine("fehlt", "auch")));

        using (new FileStream(small, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Equal("", GitRepository.ReadSmallText(small));   // gesperrt: vorhanden, aber unlesbar
        using (new FileStream(small, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
            Assert.Equal("ref: refs/heads/main\n", GitRepository.ReadSmallText(small));   // git schreibt gerade: lesbar
    }
}

/// <summary>Worktree-Branch eines Agenten aus seinem <c>cwd</c>, wenn die <c>.meta.json</c> keinen nennt. Echte
/// Ordner unter <c>%TEMP%\cockpit-wt-&lt;guid&gt;</c>: <c>repo</c> (Arbeitsordner, mit <c>.git</c>) und die Worktrees unter
/// <c>repo\.claude\worktrees\&lt;name&gt;</c> wie bei <c>isolation: "worktree"</c>.</summary>
public sealed class WorktreeFallbackTests : TrackerTestBase
{
    private readonly string _root;
    private readonly string _repo;
    private readonly string _wt;
    private readonly List<AgentTracker> _others = [];   // weitere Tracker mit eigenem Arbeitsordner (TrackerIn)
    private bool _sessionStarted;

    // Der Pfad unter _tmp kann nicht an base(...) gehen; deshalb eine eigene Wurzel.
    public WorktreeFallbackTests() : this(Path.Combine(Path.GetTempPath(), "cockpit-wt-" + Guid.NewGuid().ToString("N"))) { }

    private WorktreeFallbackTests(string root)
        : base(new TrackerOptions { WorkflowIdle = TimeSpan.FromSeconds(10), WorkingDirectory = Path.Combine(root, "repo") })
    {
        _root = root;
        _repo = Path.Combine(root, "repo");
        _wt = Path.Combine(_repo, ".claude", "worktrees", "agent-a1");
        Directory.CreateDirectory(Path.Combine(_repo, ".git"));
        File.WriteAllText(Path.Combine(_repo, ".git", "HEAD"), "ref: refs/heads/main\n");
    }

    public override void Dispose()
    {
        _tracker.PendingWorktreeReads().Wait(TimeSpan.FromSeconds(10));
        foreach (var other in _others)
        {
            other.PendingWorktreeReads().Wait(TimeSpan.FromSeconds(10));
            other.Dispose();
        }
        base.Dispose();
        try { Directory.Delete(_root, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private AgentSummary Agent(string id) => _tracker.Snapshot().Agents.Single(a => a.Id == id);

    private void EnsureSession()
    {
        if (_sessionStarted) return;
        Start(Session);
        _sessionStarted = true;
    }

    private void StartAgent(string id, string type = "Explore", string? cwd = null)
    {
        EnsureSession();
        _tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, cwd, agent_id = id, agent_type = type }));
    }

    private void WriteMeta(string id, string json)
    {
        var path = AgentMeta.MetaPathFor(SubagentPath(id));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json);
    }

    /// <summary>Ein weiteres Ereignis des Agenten mit neuem <c>cwd</c> (jedes Ereignis mit <c>agent_id</c> setzt es).</summary>
    private void MoveAgent(string id, string cwd) =>
        _tracker.Apply(T.Hook("PreToolUse", new { session_id = Session, transcript_path = _main, cwd, agent_id = id, agent_type = "Explore",
                                                  tool_name = "Bash", tool_use_id = "toolu_" + Guid.NewGuid().ToString("N"), tool_input = new { command = "dir" } }));

    /// <summary>Verknüpfter Worktree wie nach <c>git worktree add</c>: <c>repo\.git\worktrees\&lt;name&gt;</c> mit
    /// <c>commondir</c> und <c>HEAD</c>, Ordner <c>repo\.claude\worktrees\&lt;name&gt;</c> mit der Datei <c>.git</c>.</summary>
    private string MakeWorktree(string name, string branch)
    {
        var gitDir = Path.Combine(_repo, ".git", "worktrees", name);
        var dir = Path.Combine(_repo, ".claude", "worktrees", name);
        Directory.CreateDirectory(gitDir);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, ".git"), $"gitdir: {gitDir.Replace('\\', '/')}\n");
        File.WriteAllText(Path.Combine(gitDir, "commondir"), "../..\n");
        File.WriteAllText(Path.Combine(gitDir, "HEAD"), $"ref: refs/heads/{branch}\n");
        return dir;
    }

    /// <summary>Weiterer Tracker mit eigenem Arbeitsordner (etwa einem verknüpften Worktree) und gestarteter Sitzung;
    /// im <see cref="Dispose"/> nach seinen Lesevorgängen freigegeben.</summary>
    private AgentTracker TrackerIn(string workingDirectory)
    {
        var tracker = new AgentTracker(new TrackerOptions { WorkflowIdle = TimeSpan.FromSeconds(10), WorkingDirectory = workingDirectory },
                                       () => _clock.Now, _log.Add);
        _others.Add(tracker);
        tracker.Apply(T.Hook("SessionStart", new { session_id = Session, source = "startup", transcript_path = _main }));
        return tracker;
    }

    private void StartAgentIn(AgentTracker tracker, string id, string cwd) =>
        tracker.Apply(T.Hook("SubagentStart", new { session_id = Session, transcript_path = _main, cwd, agent_id = id, agent_type = "Explore" }));

    private static AgentSummary AgentIn(AgentTracker tracker, string id) => tracker.Snapshot().Agents.Single(a => a.Id == id);

    [Fact]
    public async Task Kein_Rückfall_im_Unterordner_des_Arbeitsordners()   // Notizen 5A, Nr. 4: derselbe Worktree wie die Sitzung
    {
        var wt = MakeWorktree("sitzung", "sitzungs-branch");
        var session = Path.Combine(wt, "src");                 // Arbeitsordner = Unterordner eines verknüpften Worktrees
        Directory.CreateDirectory(Path.Combine(session, "tief"));
        var tracker = TrackerIn(session);
        StartAgentIn(tracker, "a1", Path.Combine(session, "tief"));   // Unterordner des Arbeitsordners
        StartAgentIn(tracker, "a2", wt);                              // Wurzel desselben Worktrees (über dem Arbeitsordner)
        tracker.Poll();
        await tracker.PendingWorktreeReads();
        Assert.Null(AgentIn(tracker, "a1").WorktreeBranch);
        Assert.Null(AgentIn(tracker, "a2").WorktreeBranch);
    }

    [Fact]
    public async Task Kein_Rückfall_im_Unterordner_wenn_der_Arbeitsordner_ein_Worktree_ist()   // Notizen 5A, Nr. 4
    {
        var wt = MakeWorktree("sitzung", "sitzungs-branch");
        Directory.CreateDirectory(Path.Combine(wt, "docs"));
        var tracker = TrackerIn(wt);
        StartAgentIn(tracker, "a1", Path.Combine(wt, "docs"));
        tracker.Poll();
        await tracker.PendingWorktreeReads();
        Assert.Equal(1, tracker.WorktreeReads);
        Assert.Null(AgentIn(tracker, "a1").WorktreeBranch);
    }

    [Fact]
    public async Task Claudes_Worktree_unter_dem_Repository_bleibt_erkannt()   // eigener WorkTree unter <repo>\.claude\worktrees
    {
        var wt = MakeWorktree("agent-a1", "worktree-agent-a1");
        Directory.CreateDirectory(Path.Combine(wt, "src"));
        StartAgent("a1", cwd: Path.Combine(wt, "src"));          // Sitzung im Hauptrepository, Agent im Unterordner seines Worktrees
        var session = MakeWorktree("sitzung", "sitzungs-branch");
        var tracker = TrackerIn(session);
        StartAgentIn(tracker, "b1", wt);                         // Sitzung selbst in einem Worktree, Agent in einem anderen
        _tracker.Poll();
        tracker.Poll();
        await _tracker.PendingWorktreeReads();
        await tracker.PendingWorktreeReads();
        Assert.Equal("worktree-agent-a1", Agent("a1").WorktreeBranch);
        Assert.Equal("worktree-agent-a1", AgentIn(tracker, "b1").WorktreeBranch);
    }

    [Fact]
    public async Task Ohne_Repository_im_Arbeitsordner_gilt_die_Regel_ohne_Vergleich()   // Worktree der Sitzung nicht bestimmbar
    {
        var plain = Path.Combine(_root, "ohne-repo");
        Directory.CreateDirectory(plain);
        var wt = MakeWorktree("agent-a1", "worktree-agent-a1");
        var tracker = TrackerIn(plain);
        StartAgentIn(tracker, "a1", wt);
        tracker.Poll();
        await tracker.PendingWorktreeReads();
        Assert.Equal("worktree-agent-a1", AgentIn(tracker, "a1").WorktreeBranch);
    }

    [Fact]
    public async Task Worktree_der_Sitzung_nach_einem_Fehlschlag_erneut_bestimmt()   // nicht für immer gemerkt
    {
        var wt = MakeWorktree("sitzung", "sitzungs-branch");
        var session = Path.Combine(wt, "src");                    // Arbeitsordner = Unterordner eines verknüpften Worktrees
        foreach (var dir in new[] { "src", "a", "b", "c" })
            Directory.CreateDirectory(Path.Combine(wt, dir));
        var blocker = Path.Combine(session, ".git");              // gesperrt: Locate des Arbeitsordners endet dort ohne Ergebnis
        var tracker = TrackerIn(session);
        using (new FileStream(blocker, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
        {
            StartAgentIn(tracker, "a1", Path.Combine(wt, "a"));
            tracker.Poll();
            await tracker.PendingWorktreeReads();
        }
        // Worktree der Sitzung nicht bestimmbar: Die Regel gilt ohne Vergleich (bekannter Rückfall).
        Assert.Equal("sitzungs-branch", AgentIn(tracker, "a1").WorktreeBranch);
        File.Delete(blocker);

        _clock.Advance(5);   // vor RetryingLookup.RetryInterval: kein neuer Versuch
        StartAgentIn(tracker, "a2", Path.Combine(wt, "b"));
        tracker.Poll();
        await tracker.PendingWorktreeReads();
        Assert.Equal("sitzungs-branch", AgentIn(tracker, "a2").WorktreeBranch);

        _clock.Advance(5);   // RetryInterval nach dem ersten Versuch: neu bestimmt, derselbe Worktree wie die Sitzung
        StartAgentIn(tracker, "a3", Path.Combine(wt, "c"));
        tracker.Poll();
        await tracker.PendingWorktreeReads();
        Assert.Null(AgentIn(tracker, "a3").WorktreeBranch);
        Assert.Equal(3, tracker.WorktreeReads);
    }

    [Fact]
    public async Task Branch_aus_cwd_wenn_meta_keinen_nennt()
    {
        var wtGit = Path.Combine(_repo, ".git", "worktrees", "agent-a1");
        Directory.CreateDirectory(wtGit); Directory.CreateDirectory(_wt);
        File.WriteAllText(Path.Combine(_wt, ".git"), $"gitdir: {wtGit.Replace('\\', '/')}\n");
        File.WriteAllText(Path.Combine(wtGit, "commondir"), "../..\n");
        File.WriteAllText(Path.Combine(wtGit, "HEAD"), "ref: refs/heads/worktree-agent-a1\n");
        StartAgent("a1", cwd: _wt);
        WriteMeta("a1", """{"agentType":"Explore"}""");
        _clock.Advance(1); _tracker.Poll();
        await _tracker.PendingWorktreeReads();
        Assert.Equal("worktree-agent-a1", Agent("a1").WorktreeBranch);
        Assert.Equal(1, _tracker.WorktreeReads);
    }

    [Fact]
    public void Meta_hat_Vorrang()
    {
        var wt = MakeWorktree("agent-a1", "worktree-agent-a1");
        StartAgent("a1", cwd: wt);
        WriteMeta("a1", """{"agentType":"Explore","worktreeBranch":"aus-meta"}""");
        _clock.Advance(1); _tracker.Poll();
        Assert.True(_tracker.PendingWorktreeReads().IsCompleted);
        Assert.Equal(0, _tracker.WorktreeReads);
        Assert.Equal("aus-meta", Agent("a1").WorktreeBranch);
    }

    [Fact]
    public async Task Meta_später_ersetzt_den_Rückfall()
    {
        var wt = MakeWorktree("agent-a1", "worktree-agent-a1");
        StartAgent("a1", cwd: wt);
        _tracker.Poll();   // noch keine .meta.json: Rückfall aus dem cwd
        await _tracker.PendingWorktreeReads();
        Assert.Equal("worktree-agent-a1", Agent("a1").WorktreeBranch);

        WriteMeta("a1", """{"agentType":"Explore","worktreeBranch":"aus-meta"}""");
        _clock.Advance(1); _tracker.Poll();
        Assert.Equal("aus-meta", Agent("a1").WorktreeBranch);
    }

    [Fact]
    public async Task Kein_Rückfall_im_Arbeitsordner()
    {
        StartAgent("a1", cwd: _repo);
        StartAgent("a2", cwd: Path.Combine(_root, "REPO") + @"\");   // gleicher Ordner in anderer Schreibweise, mit „\“
        _clock.Advance(1); _tracker.Poll();
        await _tracker.PendingWorktreeReads();
        Assert.Equal(0, _tracker.WorktreeReads);
        Assert.Null(Agent("a1").WorktreeBranch);
        Assert.Null(Agent("a2").WorktreeBranch);
    }

    [Fact]
    public async Task Kein_Rückfall_im_Unterordner_des_Hauptrepositorys()   // nur verknüpfte Worktrees: GitDir ≠ CommonDir
    {
        var src = Path.Combine(_repo, "src");
        Directory.CreateDirectory(src);
        StartAgent("a1", cwd: src);
        _clock.Advance(1); _tracker.Poll();
        await _tracker.PendingWorktreeReads();
        Assert.Equal(1, _tracker.WorktreeReads);
        Assert.Null(Agent("a1").WorktreeBranch);
    }

    [Fact]
    public async Task Neues_cwd_liest_neu()
    {
        var wt1 = MakeWorktree("agent-a1", "worktree-agent-a1");
        var wt2 = MakeWorktree("agent-b", "zweiter");
        StartAgent("a1", cwd: wt1);
        _tracker.Poll();
        await _tracker.PendingWorktreeReads();
        Assert.Equal(("worktree-agent-a1", 1), (Agent("a1").WorktreeBranch, _tracker.WorktreeReads));

        MoveAgent("a1", wt2);
        _tracker.Poll();
        await _tracker.PendingWorktreeReads();
        Assert.Equal(("zweiter", 2), (Agent("a1").WorktreeBranch, _tracker.WorktreeReads));

        // Dasselbe cwd noch einmal: kein neues Lesen.
        MoveAgent("a1", wt2);
        _tracker.Poll();
        _tracker.Poll();
        await _tracker.PendingWorktreeReads();
        Assert.Equal(("zweiter", 2), (Agent("a1").WorktreeBranch, _tracker.WorktreeReads));

        // Zurück in den Arbeitsordner: kein Branch mehr, ohne Lesen.
        MoveAgent("a1", _repo);
        _tracker.Poll();
        Assert.Equal(((string?)null, 2), (Agent("a1").WorktreeBranch, _tracker.WorktreeReads));
    }

    [Fact]
    public async Task Version_steigt()
    {
        var wt = MakeWorktree("agent-a1", "worktree-agent-a1");
        var src = Path.Combine(_repo, "src");
        Directory.CreateDirectory(src);
        StartAgent("a1", cwd: wt);    // verknüpfter Worktree: der Branch kommt im Hintergrund
        StartAgent("a2", cwd: src);   // gleicher Ablauf ohne Branch (Vergleich)
        var before = (Agent("a1").Version, Agent("a2").Version);
        _tracker.Poll();
        await _tracker.PendingWorktreeReads();
        var a1 = Agent("a1").Version - before.Item1;
        var a2 = Agent("a2").Version - before.Item2;
        Assert.Equal(a2 + 1, a1);   // genau die Änderung des Branches mehr
    }

    [Fact]
    public async Task Branch_aus_dem_Hintergrund_erreicht_den_nächsten_Tick()   // _version++ nach dem Lesen
    {
        var mono = TimeSpan.Zero;
        var plain = Path.Combine(_root, "ohne-repo");
        Directory.CreateDirectory(plain);
        var wt = MakeWorktree("agent-a1", "worktree-agent-a1");
        StartAgent("a1", cwd: plain);   // außerhalb jedes Repositorys: gelesen, kein Branch
        _tracker.Poll();
        await _tracker.PendingWorktreeReads();
        var publisher = new TrackerPublisher(_tracker, hooksActive: true, () => mono);
        publisher.PageLoaded();

        // Ruhig: ein weiterer Poll ändert nichts (sonst sagte der letzte Tick nichts über den Hintergrund).
        _tracker.Poll();
        mono += TimeSpan.FromSeconds(1);
        Assert.DoesNotContain(publisher.Tick(windowActive: false, notifyDone: false), m => TypeOf(m) == "agents");

        MoveAgent("a1", wt);   // neues cwd über den Hook; gelesen wird erst im nächsten Poll
        mono += TimeSpan.FromSeconds(1);
        Assert.Contains(publisher.Tick(windowActive: false, notifyDone: false), m => TypeOf(m) == "agents");

        _tracker.Poll();       // startet das Lesen im Hintergrund, ändert selbst nichts
        await _tracker.PendingWorktreeReads();
        mono += TimeSpan.FromSeconds(1);
        var agents = Assert.Single(publisher.Tick(windowActive: false, notifyDone: false), m => TypeOf(m) == "agents");
        var a1 = JsonDocument.Parse(agents).RootElement.GetProperty("snapshot").GetProperty("agents").EnumerateArray()
            .Single(a => a.GetProperty("id").GetString() == "a1");
        Assert.Equal("worktree-agent-a1", a1.GetProperty("worktreeBranch").GetString());
    }

    private static string TypeOf(string json) => JsonDocument.Parse(json).RootElement.GetProperty("type").GetString()!;

    [Fact]
    public async Task Gesperrtes_cwd_wird_nicht_gelesen()
    {
        StartAgent("a1", cwd: @"\\server\freigabe\wt");
        StartAgent("a2", cwd: @"\\server\freigabe\wt2");
        _tracker.Poll();
        await _tracker.PendingWorktreeReads();
        Assert.Equal(0, _tracker.WorktreeReads);
        Assert.Null(Agent("a1").WorktreeBranch);
        Assert.Single(_log, l => l == "Pfad gesperrt: Worktree");   // einmal, nie der Pfad
    }
}
