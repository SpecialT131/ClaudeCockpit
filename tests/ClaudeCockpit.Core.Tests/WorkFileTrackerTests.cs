// WorkFileTrackerTests.cs – Workfiles ohne AgentTracker: Übernahme von Änderungen und Lesezugriffen, Art und Zeile,
//                          Zähler je Agent, Reihenfolge, Sitzung, Grenzen (Dateien, Patches, Diff-Speicher,
//                          gemerkte Kennungen) und die Datei-Ereignisse aus dem Hook PostToolUse Edit|Write|NotebookEdit
// Stand: 2026-10-25
using System.Text;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Transcripts;

namespace ClaudeCockpit.Core.Tests;

public sealed class WorkFileTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 24, 10, 0, 0, TimeSpan.Zero);

    private static readonly Func<string, string> NameOf = id => id == "main" ? "Hauptsitzung" : "Agent " + id;
    private static readonly Func<string?, bool> Current = s => s != "alt";

    private readonly WorkFileTracker _t = new(@"C:\proj");

    private static IReadOnlyList<PatchHunk> EditPatch(int newStart) => [new PatchHunk(newStart, 1, newStart, 2, ["-alt", "+neu", "+neu2"])];

    private bool Edit(string agent, string path, string? id, int newStart = 12, int at = 0, string? session = "neu", bool staged = false) =>
        _t.RecordChange(new WorkFileChange(agent, session, id, "Edit", path, null, staged, EditPatch(newStart), null, T0.AddSeconds(at)));

    private bool Create(string agent, string path, string? id, string content, int at = 0) =>
        _t.RecordChange(new WorkFileChange(agent, "neu", id, "Write", path, "create", false, [], content, T0.AddSeconds(at)));

    private bool Read(string agent, string path, string? id, int? offset, int at = 0, string? session = "neu") =>
        _t.RecordRead(new WorkFileRead(agent, session, id, path, offset, T0.AddSeconds(at)));

    private IReadOnlyList<WorkFileEntry> Files(bool includeReads = true) => _t.Snapshot(NameOf, Current, includeReads, T0).Files;

    private WorkFileEntry Entry(string path, bool includeReads = true) =>
        Files(includeReads).Single(f => f.Path.Equals(path, StringComparison.OrdinalIgnoreCase));

    // ------------------------------------------------------------------ WorkFileTracker

    [Fact]
    public void Edit_ergibt_Eintrag_mit_Zeile_und_Zählern()
    {
        Assert.True(Edit("a1", @"C:\proj\src\a.cs", "toolu_1", newStart: 12));
        var e = Assert.Single(_t.Snapshot(NameOf, Current, includeReads: true, T0).Files);
        Assert.Equal((@"C:\proj\src\a.cs", @"src\a.cs", "modified", 2, 1, 12, 1, true, true),
                     (e.Path, e.RelPath, e.Kind, e.Added, e.Removed, e.Line, e.Count, e.HasChanges, e.CurrentSession));
        var touch = Assert.Single(e.Touches);
        Assert.Equal(("a1", "Agent a1", "modified", T0, "neu"), (touch.AgentId, touch.Name, touch.Kind, touch.Last, touch.SessionId));
        Assert.Equal(1, _t.Version);
    }

    [Fact]
    public void Write_create_ist_neu_angelegt_mit_Zeile_1_und_Zeilenzahl()
    {
        Assert.True(Create("main", @"C:\proj\plan.md", "t1", "a\nb\nc\n"));
        var e = Entry(@"C:\proj\plan.md");
        Assert.Equal(("created", 1, 3, 0, "Hauptsitzung"), (e.Kind, e.Line, e.Added, e.Removed, e.Touches[0].Name));
        var change = Assert.Single(_t.Changes(@"C:\proj\plan.md", NameOf)!.Changes);
        Assert.Equal([new DiffLine("+", "a"), new DiffLine("+", "b"), new DiffLine("+", "c")], change.Diff);
        Assert.Equal(("main", "Hauptsitzung", "created", 1, 3, 0), (change.AgentId, change.Name, change.Kind, change.Line, change.Added, change.Removed));
    }

    [Fact]
    public void Art_nach_Stärke()   // created > modified > staged > read
    {
        const string X = @"C:\proj\x.cs", Y = @"C:\proj\y.md", Z = @"C:\proj\z.ipynb";
        Edit("a1", X, "t1", staged: true);
        Assert.Equal("staged", Entry(X).Kind);
        Assert.Equal("staged", Assert.Single(_t.Changes(X, NameOf)!.Changes).Kind);
        Edit("a1", X, "t2");
        Assert.Equal("modified", Entry(X).Kind);

        Create("a1", Y, "t3", "neu\n");
        Edit("a1", Y, "t4", newStart: 7);
        Assert.Equal(("created", 7), (Entry(Y).Kind, Entry(Y).Line));   // die Zeile folgt der letzten Änderung

        Assert.True(_t.RecordChange(new WorkFileChange("a1", "neu", "t5", "NotebookEdit", Z, null, false, null, null, T0)));
        var notebook = Entry(Z);
        Assert.Equal(("modified", 1, false, 0, 0), (notebook.Kind, notebook.Line, notebook.HasChanges, notebook.Added, notebook.Removed));
        Assert.Null(_t.Changes(Z, NameOf)!.Changes.FirstOrDefault());

        // Über alle Agenten die stärkste Art.
        Edit("main", X, "t6", staged: true);
        Assert.Equal("modified", Entry(X).Kind);
        Read("a2", Y, "r1", 1);
        Assert.Equal("created", Entry(Y).Kind);
    }

    [Fact]
    public void LastChangeLine_ist_die_Zeile_der_letzten_Übernahme()   // für AutoOpenRequest (Teil B), gleiche Regel wie Line
    {
        const string X = @"C:\proj\x.cs";
        Assert.Equal(0, _t.LastChangeLine);
        Edit("a1", X, "t1", newStart: 12);
        Assert.Equal(12, _t.LastChangeLine);
        Create("a1", @"C:\proj\neu.md", "t2", "a\n");
        Assert.Equal(1, _t.LastChangeLine);
        _t.RecordChange(new WorkFileChange("a1", "neu", "t3", "Edit", X, null, false, null, null, T0));   // ohne Patch: die bisherige
        Assert.Equal(12, _t.LastChangeLine);
        _t.RecordChange(new WorkFileChange("a2", "neu", "t4", "NotebookEdit", X, null, false, null, null, T0));   // anderer Agent: 1
        Assert.Equal(1, _t.LastChangeLine);
        Assert.False(Edit("a1", X, "t1", newStart: 40));   // nicht übernommen → unverändert
        Read("a1", X, "r1", 70);
        Assert.Equal(1, _t.LastChangeLine);
    }

    [Fact]
    public void Gleiche_tool_use_id_zählt_einmal()
    {
        const string X = @"C:\proj\x.cs", Y = @"C:\proj\y.cs", Z = @"C:\proj\z.cs";
        Assert.True(Edit("a1", X, "toolu_1"));
        Assert.False(Edit("a1", X, "toolu_1"));
        Assert.Equal((1, 1), (Entry(X).Count, _t.Version));
        Assert.True(Edit("a1", Y, null));
        Assert.True(Edit("a1", Y, null));
        Assert.Equal(2, Entry(Y).Count);

        var version = _t.Version;
        Assert.True(Read("main", Z, "toolu_r", 1));
        Assert.False(Read("main", Z, "toolu_r", 1));
        Assert.False(Read("main", X, "toolu_1", 1));   // eine Menge für Änderungen und Lesezugriffe
        Assert.Equal((1, version + 1), (Entry(Z).Count, _t.Version));
        Assert.True(Read("main", Z, null, 1));
        Assert.True(Read("main", Z, "", 1));
        Assert.Equal(3, Entry(Z).Count);
    }

    [Fact]
    public void Gemerkte_Kennungen_sind_begrenzt()   // höchstens 20 000, die älteste wird vergessen
    {
        Assert.Equal(20_000, WorkFileTracker.MaxRememberedToolUseIds);
        for (var i = 0; i <= WorkFileTracker.MaxRememberedToolUseIds; i++) Read("a1", @"C:\proj\x.cs", $"r{i}", 1);
        Assert.False(Read("a1", @"C:\proj\x.cs", $"r{WorkFileTracker.MaxRememberedToolUseIds}", 1));
        Assert.True(Read("a1", @"C:\proj\x.cs", "r0", 1));   // vergessen → zählt wieder
    }

    [Theory]
    [InlineData(@"\\server\share\a.cs")]
    [InlineData(@"C:relativ.cs")]
    [InlineData(@"\\?\C:\proj\a.cs")]
    [InlineData("")]
    public void Gesperrter_Pfad_wird_nicht_übernommen(string path)
    {
        Assert.False(Edit("a1", path, "t1"));
        Assert.False(Create("a1", path, "t2", "x"));
        Assert.False(Read("a1", path, "t3", 3));
        Assert.Empty(Files());
        Assert.Equal((0, (0, 0)), (_t.Version, _t.CountsFor("a1")));
        Assert.True(Edit("a1", @"C:\proj\a.cs", "t1"));   // die Kennung wurde nicht gemerkt
    }

    [Fact]
    public void Datenstrom_wird_übernommen()   // die Liste zeigt, was Claude tat; Aktionen darauf sperren spätere Aufgaben
    {
        Assert.True(Edit("a1", @"C:\proj\x.md:strom", "t1"));
        Assert.True(_t.IsWorkfile(@"C:\proj\x.md:strom"));
        Assert.Equal(@"x.md:strom", Entry(@"C:\proj\x.md:strom").RelPath);
    }

    [Fact]
    public void Groß_und_Kleinschreibung_ist_dieselbe_Datei()
    {
        Edit("a1", @"C:\proj\A.cs", "t1");
        Edit("a1", @"c:\PROJ\a.cs", "t2");
        var e = Assert.Single(Files());
        Assert.Equal((@"C:\proj\A.cs", "A.cs", 2), (e.Path, e.RelPath, e.Count));
        Assert.True(_t.IsWorkfile(@"C:\PROJ\A.CS"));
        Assert.False(_t.IsWorkfile(@"C:\proj\B.cs"));
    }

    [Fact]
    public void Workfile_Ausnahme_faltet_nur_A_bis_Z()   // dieselbe Regel wie die Ordnergrenze
    {
        const string Micro = "D:\\notes\\\u00B5C.md", GreekMu = "D:\\notes\\\u039CC.md";   // auf NTFS zwei Dateien
        Edit("a1", Micro, "t1");
        Assert.False(_t.IsWorkfile(GreekMu));
        Assert.True(_t.IsWorkfile(@"d:\NOTES\" + "\u00B5c.MD"));                           // andere ASCII-Schreibweise
        Assert.Null(_t.Changes(GreekMu, NameOf));
        Assert.Equal(SessionPaths.OutsideRoot, SessionPaths.CheckPreview(GreekMu, @"C:\proj", _t.IsWorkfile).DeniedReason);
        Assert.Equal(Micro, SessionPaths.CheckPreview(Micro, @"C:\proj", _t.IsWorkfile).Path);

        Edit("a1", GreekMu, "t2");
        Assert.Equal(2, Files().Count);
    }

    [Fact]
    public void Read_zählt_als_gelesen_mit_offset()
    {
        Assert.True(Read("a1", @"C:\proj\x.md", "r1", offset: 40));
        var e = Entry(@"C:\proj\x.md");
        Assert.Equal(("read", 40, false, 0, 0, (DateTimeOffset?)null), (e.Kind, e.Line, e.HasChanges, e.Added, e.Removed, e.LastChanged));
        Assert.Equal(("read", 40), (e.Touches[0].Kind, e.Touches[0].Line));
        Read("a1", @"C:\proj\ohne.md", "r2", offset: null);
        Read("a1", @"C:\proj\null.md", "r3", offset: 0);
        Read("a1", @"C:\proj\minus.md", "r4", offset: -5);
        Assert.Equal((1, 1, 1), (Entry(@"C:\proj\ohne.md").Line, Entry(@"C:\proj\null.md").Line, Entry(@"C:\proj\minus.md").Line));
        Assert.Empty(_t.Snapshot(NameOf, Current, includeReads: false, T0).Files);
        Assert.True(_t.IsWorkfile(@"C:\proj\x.md"));
    }

    [Fact]
    public void Read_nach_Änderung_ändert_die_Art_nicht()
    {
        const string X = @"C:\proj\x.cs";
        Edit("a1", X, "t1", newStart: 12, at: 0);
        Read("a1", X, "r1", offset: 3, at: 1);
        var touch = Assert.Single(Entry(X).Touches);
        Assert.Equal(("modified", 12, 2, T0.AddSeconds(1)), (touch.Kind, touch.Line, touch.Count, touch.Last));
        Assert.Equal(("modified", 12, T0.AddSeconds(1), (DateTimeOffset?)T0), (Entry(X).Kind, Entry(X).Line, Entry(X).Last, Entry(X).LastChanged));

        var changesOnly = Assert.Single(Entry(X, includeReads: false).Touches);
        Assert.Equal((1, T0, T0), (changesOnly.Count, changesOnly.First, changesOnly.Last));
        Assert.Equal((1, T0), (Entry(X, includeReads: false).Count, Entry(X, includeReads: false).Last));
    }

    [Fact]
    public void Zwei_Agenten_neueste_zuerst()
    {
        const string X = @"C:\proj\x.cs";
        Edit("main", X, "t1", newStart: 5, at: 0);
        Edit("a1", X, "t2", newStart: 9, at: 1);
        var e = Entry(X);
        Assert.Equal(["a1", "main"], e.Touches.Select(t => t.AgentId));
        Assert.Equal(["Agent a1", "Hauptsitzung"], e.Touches.Select(t => t.Name));
        Assert.Equal((2, 4, 2, 9, T0, T0.AddSeconds(1)), (e.Count, e.Added, e.Removed, e.Line, e.First, e.Last));
        Assert.Equal(["a1", "main"], _t.AgentsOf(X));

        Read("a2", X, "r1", 1, at: 2);
        Assert.Equal(["a1", "main"], _t.AgentsOf(X));          // nur ändernde Agenten
        Assert.Equal(["a2", "a1", "main"], Entry(X).Touches.Select(t => t.AgentId));
        Assert.Equal(9, Entry(X).Line);                          // Zeile der letzten Änderung, nicht des Lesens
        Edit("main", X, "t3", newStart: 30, at: 3);
        Assert.Equal(["main", "a1"], _t.AgentsOf(@"C:\PROJ\X.CS"));
        Assert.Empty(_t.AgentsOf(@"C:\proj\unbekannt.cs"));
    }

    [Fact]
    public void Reihenfolge_nach_letzter_Änderung()
    {
        const string A = @"C:\proj\a.cs", B = @"C:\proj\b.cs", C = @"C:\proj\c.cs";
        Edit("a1", A, "t1", at: 0);
        Read("a1", B, "r1", 1, at: 1);
        Edit("a1", C, "t2", at: 2);
        Read("a1", A, "r2", 1, at: 3);
        Assert.Equal([C, B, A], Files().Select(f => f.Path));
        Assert.Equal([C, A], Files(includeReads: false).Select(f => f.Path));
    }

    [Fact]
    public void ForAgent_filtert_Touches()
    {
        const string X = @"C:\proj\x.cs";
        Edit("a1", X, "t1");
        Read("main", X, "r1", 7);
        var e = Assert.Single(_t.ForAgent("a1", NameOf, Current, includeReads: true));
        var touch = Assert.Single(e.Touches);
        Assert.Equal(("a1", 1, "modified", 12), (touch.AgentId, e.Count, e.Kind, e.Line));
        Assert.Empty(_t.ForAgent("main", NameOf, Current, includeReads: false));
        var read = Assert.Single(_t.ForAgent("main", NameOf, Current, includeReads: true));
        Assert.Equal(("read", 7, "Hauptsitzung"), (read.Kind, read.Line, Assert.Single(read.Touches).Name));
        Assert.True(read.HasChanges);   // „Änderungen“ zeigt die Patches der Datei, auch von anderen Agenten
        Assert.Empty(_t.ForAgent("unbekannt", NameOf, Current, includeReads: true));
    }

    [Fact]
    public void CountsFor_zählt_geänderte_und_nur_gelesene_Dateien()
    {
        Edit("a1", @"C:\proj\x.cs", "t1");
        Read("a1", @"C:\proj\y.cs", "r1", 1);
        Read("a1", @"C:\proj\x.cs", "r2", 1);
        Assert.Equal((1, 1), _t.CountsFor("a1"));
        Assert.Equal((0, 0), _t.CountsFor("unbekannt"));

        Read("a2", @"C:\proj\z.cs", "r3", 1);
        Assert.Equal((0, 1), _t.CountsFor("a2"));
        Edit("a2", @"C:\proj\z.cs", "t2");
        Assert.Equal((1, 0), _t.CountsFor("a2"));               // aus „nur gelesen“ wird „geändert“
        Assert.Equal((1, 1), _t.CountsFor("a1"));
    }

    [Fact]
    public void Frühere_Sitzung()
    {
        const string X = @"C:\proj\x.cs";
        Edit("a1", X, "t1", session: "alt");
        Assert.False(Entry(X).CurrentSession);
        Assert.Equal((false, "alt"), (Assert.Single(Entry(X).Touches).CurrentSession, Entry(X).Touches[0].SessionId));
        Edit("main", X, "t2", session: "neu");
        Assert.True(Entry(X).CurrentSession);
        Assert.Equal([("main", true), ("a1", false)], Entry(X).Touches.Select(t => (t.AgentId, t.CurrentSession)));

        // Sitzung des letzten Zugriffs: ein Lesen in der neuen Sitzung holt den Touch in die laufende Sitzung,
        // ohne Lesezugriffe bleibt er bei der Sitzung seiner Änderung.
        Read("a1", X, "r1", 1, session: "neu");
        Assert.True(Entry(X).Touches.Single(t => t.AgentId == "a1").CurrentSession);
        Assert.False(Entry(X, includeReads: false).Touches.Single(t => t.AgentId == "a1").CurrentSession);
    }

    [Fact]
    public void Sitzung_null_fragt_mit_null()   // isCurrentSession(null) = laufende Sitzung (entscheidet der Aufrufer)
    {
        Edit("a1", @"C:\proj\x.cs", "t1", session: null);
        var asked = new List<string?>();
        var e = Assert.Single(_t.Snapshot(NameOf, s => { asked.Add(s); return s is null; }, true, T0).Files);
        Assert.Equal((true, true, (string?)null), (e.CurrentSession, e.Touches[0].CurrentSession, e.Touches[0].SessionId));
        Assert.All(asked, s => Assert.Null(s));
        Assert.NotEmpty(asked);
    }

    [Fact]
    public void Änderungen_neueste_zuerst_höchstens_20()
    {
        const string X = @"C:\proj\x.cs";
        Assert.Equal(20, WorkFileTracker.MaxChangesPerFile);
        for (var i = 1; i <= 25; i++) Edit("a1", X, $"t{i}", newStart: i, at: i);
        var changes = _t.Changes(X, NameOf)!;
        Assert.Equal((X, 20, 25, 6, true), (changes.Path, changes.Changes.Count, changes.Changes[0].Line, changes.Changes[19].Line, changes.Truncated));
        Assert.All(changes.Changes, c => Assert.Equal(("a1", "Agent a1", "modified", 2, 1), (c.AgentId, c.Name, c.Kind, c.Added, c.Removed)));
        Assert.Equal((T0.AddSeconds(25), T0.AddSeconds(6)), (changes.Changes[0].At, changes.Changes[19].At));
        Assert.Equal(new DiffLine("@", "@@ -25,1 +25,2 @@"), changes.Changes[0].Diff[0]);
        Assert.Equal((25, true), (Entry(X).Count, Entry(X).HasChanges));   // gezählt wird jede Änderung
        Assert.NotNull(_t.Changes(@"C:\PROJ\X.CS", NameOf));
        Assert.Null(_t.Changes(@"C:\proj\unbekannt.cs", NameOf));
        Assert.Null(_t.Changes(@"\\server\share\x.cs", NameOf));

        Edit("a1", @"C:\proj\wenige.cs", "w1");
        Assert.False(_t.Changes(@"C:\proj\wenige.cs", NameOf)!.Truncated);
    }

    [Fact]
    public void Höchstens_2000_Dateien_älteste_gelesene_zuerst()
    {
        const string R = @"C:\proj\gelesen.md";
        Assert.Equal(2000, WorkFileTracker.MaxFiles);
        Read("a1", R, "r", 1, at: 0);
        for (var i = 1; i < WorkFileTracker.MaxFiles; i++) Edit("a1", $@"C:\proj\f{i}.cs", $"t{i}", at: i);
        Assert.Equal((2000, (1999, 1)), (Files().Count, _t.CountsFor("a1")));

        var version = _t.Version;
        Edit("a1", @"C:\proj\neu1.cs", "n1", at: 3000);
        Assert.Equal((2000, false, (2000, 0)), (Files().Count, _t.IsWorkfile(R), _t.CountsFor("a1")));
        Assert.True(_t.Version > version);

        Edit("a1", @"C:\proj\neu2.cs", "n2", at: 3001);
        Assert.Equal((2000, (2000, 0)), (Files().Count, _t.CountsFor("a1")));
        Assert.False(_t.IsWorkfile(@"C:\proj\f1.cs"));                 // älteste geänderte
        Assert.True(_t.IsWorkfile(@"C:\proj\f2.cs") && _t.IsWorkfile(@"C:\proj\neu1.cs") && _t.IsWorkfile(@"C:\proj\neu2.cs"));
        Assert.Null(_t.Changes(@"C:\proj\f1.cs", NameOf));
        Assert.Empty(_t.AgentsOf(@"C:\proj\f1.cs"));
    }

    [Fact]
    public void Speicher_für_Diffs_ist_begrenzt()   // insgesamt höchstens MaxStoredDiffLines Diff-Zeilen
    {
        var hunk = new PatchHunk(1, 0, 1, 299, Enumerable.Range(1, 299).Select(i => $"+z{i}").ToArray());
        for (var f = 0; f < 40; f++)
            for (var k = 0; k < 10; k++)
                _t.RecordChange(new WorkFileChange("a1", "neu", $"t{f}-{k}", "Edit", $@"C:\proj\d{f}.cs", null, false, [hunk], null, T0.AddSeconds(f * 10 + k)));

        var stored = Enumerable.Range(0, 40).Sum(f => _t.Changes($@"C:\proj\d{f}.cs", NameOf)!.Changes.Sum(c => c.Diff.Count));
        Assert.True(stored <= WorkFileTracker.MaxStoredDiffLines, $"{stored} Diff-Zeilen");
        Assert.True(stored > WorkFileTracker.MaxStoredDiffLines - DiffBuilder.MaxLines, $"{stored} Diff-Zeilen");   // nur so viel wie nötig verdrängt

        var first = _t.Changes(@"C:\proj\d0.cs", NameOf)!;
        Assert.Equal((0, true), (first.Changes.Count, first.Truncated));
        Assert.Equal((10, false), (Entry(@"C:\proj\d0.cs").Count, Entry(@"C:\proj\d0.cs").HasChanges));
        var last = _t.Changes(@"C:\proj\d39.cs", NameOf)!;
        Assert.Equal((10, false), (last.Changes.Count, last.Truncated));
    }

    [Fact]
    public void Speicher_für_Diffs_ist_auch_in_Zeichen_begrenzt()   // insgesamt höchstens MaxStoredDiffChars
    {
        Assert.Equal(10_000_000, WorkFileTracker.MaxStoredDiffChars);
        var wide = "+" + new string('x', DiffBuilder.MaxLineChars);   // längste ungekürzte Zeile (minifiziertes JS, CSV …)
        var hunk = new PatchHunk(1, 0, 1, 299, Enumerable.Repeat(wide, 299).ToArray());
        for (var f = 0; f < 10; f++)
            for (var k = 0; k < 10; k++)
                _t.RecordChange(new WorkFileChange("a1", "neu", $"t{f}-{k}", "Edit", $@"C:\proj\w{f}.cs", null, false, [hunk], null, T0.AddSeconds(f * 10 + k)));

        var diffs = Enumerable.Range(0, 10).SelectMany(f => _t.Changes($@"C:\proj\w{f}.cs", NameOf)!.Changes).Select(c => c.Diff).ToList();
        var perChange = diffs[0].Sum(l => l.Text.Length);
        var chars = diffs.Sum(d => d.Sum(l => (long)l.Text.Length));
        Assert.True(chars <= WorkFileTracker.MaxStoredDiffChars, $"{chars} Zeichen");
        Assert.True(chars > WorkFileTracker.MaxStoredDiffChars - perChange, $"{chars} Zeichen");   // nur so viel wie nötig verdrängt
        Assert.True(diffs.Sum(d => d.Count) < WorkFileTracker.MaxStoredDiffLines);              // die Zeichen begrenzen, nicht die Zeilen

        var first = _t.Changes(@"C:\proj\w0.cs", NameOf)!;
        Assert.Equal((0, true), (first.Changes.Count, first.Truncated));
        Assert.Equal((10, false), (Entry(@"C:\proj\w0.cs").Count, Entry(@"C:\proj\w0.cs").HasChanges));
        var last = _t.Changes(@"C:\proj\w9.cs", NameOf)!;
        Assert.Equal((10, false), (last.Changes.Count, last.Truncated));
    }

    [Fact]
    public void Datei_außerhalb_ohne_RelPath()
    {
        Edit("a1", @"D:\pläne\plan.md", "t1");
        Edit("a1", @"C:\proj", "t2");             // die Wurzel selbst
        Edit("a1", @"C:\proj2\x.cs", "t3");       // Geschwister mit gleichem Anfang
        Assert.Null(Entry(@"D:\pläne\plan.md").RelPath);
        Assert.Null(Entry(@"C:\proj").RelPath);
        Assert.Null(Entry(@"C:\proj2\x.cs").RelPath);
        var snapshot = _t.Snapshot(NameOf, Current, true, T0.AddMinutes(5));
        Assert.Equal((@"C:\proj", _t.Version, T0.AddMinutes(5)), (snapshot.Root, snapshot.Version, snapshot.At));

        foreach (var root in new[] { null, @"\\server\share", "proj" })   // der Konstruktor prüft die Wurzel
        {
            var other = new WorkFileTracker(root);
            Assert.True(other.RecordChange(new WorkFileChange("a1", null, "t1", "Edit", @"C:\proj\a.cs", null, false, EditPatch(1), null, T0)));
            var s = other.Snapshot(NameOf, Current, true, T0);
            Assert.Equal(((string?)null, (string?)null), (s.Root, Assert.Single(s.Files).RelPath));
        }

        var slash = new WorkFileTracker("C:/proj/");
        slash.RecordChange(new WorkFileChange("a1", null, "t1", "Edit", @"C:\proj\docs\a.md", null, false, EditPatch(1), null, T0));
        var normalized = slash.Snapshot(NameOf, Current, true, T0);
        Assert.Equal((@"C:\proj\", @"docs\a.md"), (normalized.Root, Assert.Single(normalized.Files).RelPath));
    }

    // ------------------------------------------------------------------ WorkFileEvents (Hook PostToolUse)

    private static readonly object EditPatchJson = new[] { new { oldStart = 12, oldLines = 1, newStart = 12, newLines = 2, lines = new[] { "-alt", "+neu", "+neu2" } } };

    private static HookEvent RawHook(string json) =>
        HookEvent.TryParse("PostToolUse", Encoding.UTF8.GetBytes(json), T0) ?? throw new InvalidOperationException("Hook-JSON ungültig");

    [Fact]
    public void Edit_Hook_ergibt_Änderung()
    {
        var hook = T.Hook("PostToolUse", new
        {
            session_id = "sess-1", agent_id = "agent-a1", agent_type = "general-purpose", tool_name = "Edit", tool_use_id = "toolu_e1",
            tool_input = new { file_path = @"C:\proj\src\a.cs", old_string = "alt", new_string = "neu\nneu2" },
            tool_response = new { filePath = @"C:\proj\src\a.cs", originalFile = "riesig", structuredPatch = EditPatchJson },
        });
        var c = WorkFileEvents.FromHook(hook, T0)!;
        Assert.Equal(("a1", "sess-1", "toolu_e1", "Edit", @"C:\proj\src\a.cs", (string?)null, false),
                     (c.AgentId, c.SessionId, c.ToolUseId, c.Tool, c.RawPath, c.WriteType, c.Staged));
        Assert.Equal(12, Assert.Single(c.Patch!).NewStart);
        Assert.Equal(((string?)null, T0), (c.CreatedContent, c.At));

        var withEmptyError = T.Hook("PostToolUse", new
        {
            tool_name = "Edit", tool_input = new { file_path = @"C:\proj\a.cs" },
            tool_response = new { filePath = @"C:\proj\a.cs", error = "", structuredPatch = EditPatchJson },
        });
        Assert.NotNull(WorkFileEvents.FromHook(withEmptyError, T0));   // leeres error ist kein Fehler
    }

    [Fact]
    public void Write_create_bringt_den_Inhalt()   // ganz, nie content oder originalFile der Antwort
    {
        var hook = T.Hook("PostToolUse", new
        {
            session_id = "sess-1", tool_name = "Write", tool_use_id = "toolu_w1",
            tool_input = new { file_path = @"C:\proj\plan.md", content = "x\ny\n" },
            tool_response = new { type = "create", filePath = @"C:\proj\plan.md", content = "anders", structuredPatch = Array.Empty<object>(), originalFile = (string?)null },
        });
        var c = WorkFileEvents.FromHook(hook, T0)!;
        Assert.Equal(("Write", "create", "x\ny\n"), (c.Tool, c.WriteType, c.CreatedContent));
        Assert.Empty(c.Patch!);

        var update = T.Hook("PostToolUse", new
        {
            tool_name = "Write", tool_input = new { file_path = @"C:\proj\plan.md", content = "neu\n" },
            tool_response = new { type = "update", filePath = @"C:\proj\plan.md", structuredPatch = EditPatchJson, originalFile = "alt\n" },
        });
        var u = WorkFileEvents.FromHook(update, T0)!;
        Assert.Equal(("update", (string?)null, 1), (u.WriteType, u.CreatedContent, u.Patch!.Count));

        var unknownType = T.Hook("PostToolUse", new
        {
            tool_name = "Write", tool_input = new { file_path = @"C:\proj\plan.md", content = "neu\n" },
            tool_response = new { type = "overwrite", filePath = @"C:\proj\plan.md" },
        });
        Assert.Equal(((string?)null, (string?)null), (WorkFileEvents.FromHook(unknownType, T0)!.WriteType, WorkFileEvents.FromHook(unknownType, T0)!.CreatedContent));

        // Ersetzend gelesen: ein einsames Ersatzzeichen im Inhalt wird U+FFFD, die Änderung bleibt.
        var lone = RawHook("""{"tool_name":"Write","tool_input":{"file_path":"C:\\proj\\a.md","content":"a\ud800b"},"tool_response":{"type":"create","structuredPatch":[]}}""");
        Assert.Equal("a\uFFFDb", WorkFileEvents.FromHook(lone, T0)!.CreatedContent);
    }

    [Fact]
    public void Hauptsitzung_heißt_main()
    {
        object Input() => new { file_path = @"C:\proj\a.cs" };
        object Response() => new { structuredPatch = EditPatchJson };
        Assert.Equal("main", WorkFileEvents.FromHook(T.Hook("PostToolUse", new { tool_name = "Edit", tool_input = Input(), tool_response = Response() }), T0)!.AgentId);
        Assert.Equal("main", WorkFileEvents.FromHook(T.Hook("PostToolUse", new { agent_id = "", tool_name = "Edit", tool_input = Input(), tool_response = Response() }), T0)!.AgentId);
        Assert.Equal("a2", WorkFileEvents.FromHook(T.Hook("PostToolUse", new { agent_id = "a2", tool_name = "Edit", tool_input = Input(), tool_response = Response() }), T0)!.AgentId);
        var noSession = WorkFileEvents.FromHook(T.Hook("PostToolUse", new { session_id = "", tool_name = "Edit", tool_use_id = "", tool_input = Input(), tool_response = Response() }), T0)!;
        Assert.Equal(((string?)null, (string?)null), (noSession.SessionId, noSession.ToolUseId));
    }

    [Fact]
    public void staged_wird_gelesen()
    {
        WorkFileChange? With(object staged) => WorkFileEvents.FromHook(T.Hook("PostToolUse", new
        {
            tool_name = "Edit", tool_input = new { file_path = @"C:\proj\a.cs" },
            tool_response = new { staged, structuredPatch = EditPatchJson },
        }), T0);
        Assert.True(With(true)!.Staged);
        Assert.False(With(false)!.Staged);
        Assert.False(With("true")!.Staged);   // nur JSON true
    }

    [Fact]
    public void NotebookEdit_Pfad_aus_notebook_path()
    {
        var hook = T.Hook("PostToolUse", new
        {
            tool_name = "NotebookEdit", tool_use_id = "toolu_n1",
            tool_input = new { notebook_path = @"C:\proj\n.ipynb", file_path = @"C:\proj\falsch.cs", new_source = "x = 1" },
            tool_response = new { notebook_path = @"C:\proj\n.ipynb", new_source = "x = 1", structuredPatch = EditPatchJson },
        });
        var c = WorkFileEvents.FromHook(hook, T0)!;
        Assert.Equal(("NotebookEdit", @"C:\proj\n.ipynb"), (c.Tool, c.RawPath));
        Assert.Null(c.Patch);

        var fallback = T.Hook("PostToolUse", new
        {
            tool_name = "NotebookEdit", tool_input = new { new_source = "x" },
            tool_response = new { notebook_path = @"C:\proj\m.ipynb", filePath = @"C:\proj\falsch.cs" },
        });
        Assert.Equal(@"C:\proj\m.ipynb", WorkFileEvents.FromHook(fallback, T0)!.RawPath);
    }

    [Fact]
    public void Rückfall_auf_tool_response_filePath()   // der erste gültige der beiden Werte
    {
        WorkFileChange? With(object input) => WorkFileEvents.FromHook(T.Hook("PostToolUse", new
        {
            tool_name = "Edit", tool_input = input,
            tool_response = new { filePath = @"C:\proj\aus-antwort.cs", structuredPatch = EditPatchJson },
        }), T0);
        Assert.Equal(@"C:\proj\aus-antwort.cs", With(new { old_string = "a" })!.RawPath);
        Assert.Equal(@"C:\proj\aus-antwort.cs", With(new { file_path = "" })!.RawPath);
        Assert.Equal(@"C:\proj\aus-antwort.cs", With(new { file_path = "  " })!.RawPath);
        Assert.Equal(@"C:\proj\aus-antwort.cs", With(new { file_path = 5 })!.RawPath);   // streng: keine Zahl als Pfad
        Assert.Equal(@"C:\proj\eingabe.cs", With(new { file_path = @"C:\proj\eingabe.cs" })!.RawPath);

        var lone = RawHook("""{"tool_name":"Edit","tool_input":{"file_path":"C:\\a\ud800.cs"},"tool_response":{"filePath":"C:\\proj\\b.cs","structuredPatch":[]}}""");
        Assert.Equal(@"C:\proj\b.cs", WorkFileEvents.FromHook(lone, T0)!.RawPath);
    }

    [Fact]
    public void Kein_Pfad_oder_Fehler_ergibt_null()
    {
        Assert.Null(WorkFileEvents.FromHook(T.Hook("PostToolUse", new
        {
            tool_name = "Edit", tool_input = new { old_string = "a" }, tool_response = new { structuredPatch = EditPatchJson },
        }), T0));
        Assert.Null(WorkFileEvents.FromHook(T.Hook("PostToolUse", new
        {
            tool_name = "Edit", tool_input = new { file_path = @"C:\proj\a.cs" }, tool_response = "Error: String to replace not found in file.",
        }), T0));
        Assert.Null(WorkFileEvents.FromHook(T.Hook("PostToolUse", new
        {
            tool_name = "Edit", tool_input = new { file_path = @"C:\proj\a.cs" },
        }), T0));
        Assert.Null(WorkFileEvents.FromHook(T.Hook("PostToolUse", new
        {
            tool_name = "NotebookEdit", tool_input = new { notebook_path = @"C:\proj\n.ipynb" }, tool_response = new { error = "x" },
        }), T0));
        Assert.Null(WorkFileEvents.FromHook(T.Hook("PostToolUse", new
        {
            tool_name = "Bash", tool_input = new { file_path = @"C:\proj\a.cs", command = "dir" }, tool_response = new { stdout = "" },
        }), T0));
        Assert.Null(WorkFileEvents.FromHook(T.Hook("PreToolUse", new
        {
            tool_name = "Edit", tool_input = new { file_path = @"C:\proj\a.cs" }, tool_response = new { structuredPatch = EditPatchJson },
        }), T0));
        Assert.Null(WorkFileEvents.FromHook(RawHook(
            """{"tool_name":"Edit","tool_input":{"file_path":"C:\\a\ud800.cs"},"tool_response":{"structuredPatch":[]}}"""), T0));
    }
}
