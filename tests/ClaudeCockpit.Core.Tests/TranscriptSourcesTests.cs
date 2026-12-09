// TranscriptSourcesTests.cs – gemeinsame Quellen und Lesestand der Protokolle eines Projekts
// Stand: 2026-11-25
using System.IO.Compression;
using System.Text;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Transcripts;

namespace ClaudeCockpit.Core.Tests;

public sealed class TranscriptSourcesTests : IDisposable
{
    private const string Proj = "C--Projekt";
    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly DateTime Now = DateTime.UtcNow;

    private readonly TempDir _tmp = new();
    private readonly List<string> _junctions = [];

    public void Dispose()
    {
        // Ein Ordner mit einer Junction lässt sich nicht rekursiv löschen (FolderWalkTests); die Junction selbst schon.
        foreach (var junction in _junctions)
        {
            try { Directory.Delete(junction); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        _tmp.Dispose();
    }

    private string Projects => _tmp.Combine("claude", "projects");
    private string Ablage => _tmp.Combine("ablage");
    private string Ablage2 => _tmp.Combine("ablage2");
    private string Claude(params string[] parts) => Path.Combine([Projects, .. parts]);
    private static string Copy(string folder, params string[] parts) => Path.Combine([folder, "sessions", .. parts]);
    private static string Zip(string folder, string name) => Path.Combine(folder, "gepackt", name);

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text + "\n", Utf8);
    }

    private static void Write(string path, string text, DateTime mtime)
    {
        Write(path, text);
        File.SetLastWriteTimeUtc(path, mtime);
    }

    private static void MakeZip(string path, params (string Entry, string Content)[] entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var z = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, content) in entries)
        {
            using var s = z.CreateEntry(entry, CompressionLevel.Optimal).Open();
            s.Write(Utf8.GetBytes(content));
        }
    }

    /// <summary>Junction über <c>mklink /J</c> (braucht keine Rechte, Muster aus FolderWalkTests).</summary>
    private void Junction(string link, string target)
    {
        Directory.CreateDirectory(target);
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        _junctions.Add(link);
        var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (var arg in new[] { "/c", "mklink", "/J", link, target }) psi.ArgumentList.Add(arg);
        using var process = System.Diagnostics.Process.Start(psi)!;
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0 && Directory.Exists(link), $"Junction nicht angelegt (Exit {process.ExitCode}).");
        Assert.True(new DirectoryInfo(link).Attributes.HasFlag(FileAttributes.ReparsePoint));
    }

    private IReadOnlyList<TranscriptItem> Plan(string project = Proj, string[]? archives = null) =>
        TranscriptSources.Plan(Projects, project, archives ?? [Ablage], _ => null, CancellationToken.None);

    private static long Length(string path) => new FileInfo(path).Length;

    private static long Ticks(string path) => File.GetLastWriteTimeUtc(path).Ticks;

    // ------------------------------------------------------------------ Planung

    private static void Times(string path, DateTime created, DateTime changed)
    {
        File.SetLastWriteTimeUtc(path, changed);
        File.SetCreationTimeUtc(path, created);
    }

    private IReadOnlyList<TranscriptItem> PlanBorn(string[]? archives = null) =>
        TranscriptSources.Plan(Projects, Proj, archives ?? [Ablage], _ => null, CancellationToken.None, TranscriptOrder.CreatedOldestFirst);

    [Fact]
    public void Lesefolge_nach_Entstehung_aelteste_zuerst_unabhaengig_von_der_Aenderungszeit()
    {
        var s1 = Claude(Proj, "S1.jsonl");
        var s2 = Claude(Proj, "S2.jsonl");
        var s3 = Claude(Proj, "S3.jsonl");
        Write(s1, "eins");
        Write(s2, "zwei");
        Write(s3, "drei");
        Times(s1, Now.AddHours(-10), Now.AddHours(-5));
        Times(s2, Now.AddHours(-8), Now.AddHours(-1));
        Times(s3, Now.AddHours(-12), Now.AddMinutes(-1));

        Assert.Equal([@"claude:C--Projekt\S3.jsonl", @"claude:C--Projekt\S1.jsonl", @"claude:C--Projekt\S2.jsonl"], PlanBorn().Select(i => i.Key));
        // ohne Parameter bleibt die Folge nach Änderungszeit, die jüngste zuerst
        Assert.Equal([@"claude:C--Projekt\S3.jsonl", @"claude:C--Projekt\S2.jsonl", @"claude:C--Projekt\S1.jsonl"], Plan().Select(i => i.Key));
    }

    [Fact]
    public void Lesefolge_nach_Entstehung_Rohkopie_zaehlt_mit_der_Aenderungszeit_und_Agenten_hinter_dem_Hauptprotokoll()
    {
        var copy = Copy(Ablage, Proj, "S1.jsonl");
        var s2 = Claude(Proj, "S2.jsonl");
        Write(copy, "kopie");
        Write(s2, "zwei");
        Times(copy, Now, Now.AddHours(-9));
        Times(s2, Now.AddHours(-6), Now.AddHours(-2));
        var a1 = Claude(Proj, "S5", "subagents", "agent-a1.jsonl");
        var a2 = Claude(Proj, "S5", "subagents", "agent-a2.jsonl");
        Write(a1, "a1");
        Write(a2, "a2");
        Times(a1, Now.AddHours(-20), Now.AddHours(-1));
        Times(a2, Now.AddHours(-3), Now.AddMinutes(-5));
        var agent = Claude(Proj, "S2", "subagents", "agent-b.jsonl");
        Write(agent, "b");
        Times(agent, Now.AddHours(-30), Now.AddHours(-30));

        var keys = PlanBorn().Select(i => i.Key).ToList();

        Assert.Equal(
        [
            @"claude:C--Projekt\S5\subagents\agent-a1.jsonl", @"claude:C--Projekt\S5\subagents\agent-a2.jsonl",
            "archive:" + Ablage + @"|C--Projekt\S1.jsonl",
            @"claude:C--Projekt\S2.jsonl", @"claude:C--Projekt\S2\subagents\agent-b.jsonl",
        ], keys);
    }

    [Fact]
    public void Plan_Claude_vor_Archiv_vor_Zip_wie_bisher()
    {
        var s1 = Claude(Proj, "S1.jsonl");
        Write(s1, "eins", Now.AddHours(-1));
        Write(Claude(Proj, "S1", "subagents", "agent-a.jsonl"), "a");
        Write(Claude(Proj, "S5", "subagents", "agent-q.jsonl"), "q");          // bei Claude nur der Ordner der Sitzung
        Write(Copy(Ablage, Proj, "S1.jsonl"), "kopie", Now.AddHours(-9));      // bei Claude vorhanden: zählt nicht
        Write(Copy(Ablage, Proj, "S2.jsonl"), "zwei", Now.AddHours(-2));
        var b = Copy(Ablage, Proj, "S2", "subagents", "agent-b.jsonl");
        Write(b, "b");
        Write(Copy(Ablage, Proj, "S5.jsonl"), "fünf", Now.AddHours(-3));        // ergänzt den Ordner bei Claude
        Write(Copy(Ablage2, Proj, "S2.jsonl"), "zweiter Ort", Now);
        Write(Copy(Ablage2, Proj, "S6.jsonl"), "sechs", Now.AddHours(-4));
        var inClaude = _tmp.Combine("claude", "ablage");                       // ein Ort in Claudes Ordner zählt nicht
        Write(Copy(inClaude, Proj, "S7.jsonl"), "sieben");
        var zipNew = Zip(Ablage, "archiv-2026-11-03_2026-11-04.zip");
        MakeZip(zipNew, ("C--Projekt/S3.jsonl", "drei neu"), ("C--Projekt/S2.jsonl", "zwei gepackt"));
        var zipOld = Zip(Ablage, "archiv-2026-11-01_2026-11-02.zip");
        MakeZip(zipOld, ("C--Projekt/S1.jsonl", "eins gepackt"), ("C--Projekt/S3.jsonl", "drei alt"),
            ("C--Projekt/S3/subagents/agent-z.jsonl", "z"), ("C--Projekt/S4.jsonl", "vier"), ("C--Anderes/S9.jsonl", "neun"));
        string[] archives = [Ablage, Ablage2, inClaude];
        var opened = new List<string>();

        var plan = TranscriptSources.PlanProject(Projects, Proj, archives, _ => null, CancellationToken.None, opened.Add);

        Assert.False(plan.Cancelled);
        Assert.Equal(
            [
                @"claude:C--Projekt\S1.jsonl", @"claude:C--Projekt\S1\subagents\agent-a.jsonl",
                "archive:" + Ablage + @"|C--Projekt\S2.jsonl", "archive:" + Ablage + @"|C--Projekt\S2\subagents\agent-b.jsonl",
                "archive:" + Ablage + @"|C--Projekt\S5.jsonl", @"claude:C--Projekt\S5\subagents\agent-q.jsonl",
                "archive:" + Ablage2 + @"|C--Projekt\S6.jsonl",
                "zip:" + zipNew + @"|C--Projekt\S3.jsonl", "zip:" + zipOld + @"|C--Projekt\S4.jsonl",
            ],
            plan.Items.Select(i => i.Key));
        Assert.Equal(new TranscriptItem(TranscriptOrigin.Claude, @"claude:C--Projekt\S1.jsonl", @"claude:C--Projekt\S1.jsonl", s1,
            null, @"C--Projekt\S1.jsonl", "S1", false, null, null, null, Length(s1), Ticks(s1)), plan.Items[0]);
        Assert.Equal(new TranscriptItem(TranscriptOrigin.Archive, "archive:" + Ablage + @"|C--Projekt\S2\subagents\agent-b.jsonl",
            @"claude:C--Projekt\S2\subagents\agent-b.jsonl", b, null, @"C--Projekt\S2\subagents\agent-b.jsonl", "S2", true, "b",
            null, null, Length(b), Ticks(b)), plan.Items[3]);
        Assert.Equal(new TranscriptItem(TranscriptOrigin.Zip, "zip:" + zipNew + @"|C--Projekt\S3.jsonl", @"claude:C--Projekt\S3.jsonl",
            zipNew, @"C--Projekt\S3.jsonl", @"C--Projekt\S3.jsonl", "S3", false, null, null, null, Utf8.GetByteCount("drei neu"),
            Ticks(zipNew)), plan.Items[7]);
        // beide Zips aufgelistet (auch das, das kaum noch etwas hergibt): ihre Marken für das Ende eines Laufs
        Assert.Equal([zipNew, zipOld], opened);
        Assert.Equal(
            [
                new TranscriptZip(zipNew, "zip:" + zipNew + @"|C--Projekt\", new CatalogFileState(Length(zipNew), Ticks(zipNew), Length(zipNew), [])),
                new TranscriptZip(zipOld, "zip:" + zipOld + @"|C--Projekt\", new CatalogFileState(Length(zipOld), Ticks(zipOld), Length(zipOld), [])),
            ],
            plan.Zips, new ZipComparer());
        // die öffentliche Kurzform liefert dieselbe Liste
        Assert.Equal(plan.Items, TranscriptSources.Plan(Projects, Proj, archives, _ => null, CancellationToken.None));

        // mit stimmender Marke wird ein Zip nicht geöffnet; eine Marke, die nicht bis zum Ende reicht, zählt nicht
        var marks = plan.Zips.ToDictionary(z => z.MarkKey, z => z.Mark);
        opened.Clear();
        var marked = TranscriptSources.PlanProject(Projects, Proj, archives, k => marks.GetValueOrDefault(k), CancellationToken.None, opened.Add);
        Assert.Empty(opened);
        Assert.Empty(marked.Zips);
        Assert.Equal(plan.Items.Take(7), marked.Items);
        var half = TranscriptSources.PlanProject(Projects, Proj, archives,
            k => marks.TryGetValue(k, out var m) ? m with { Offset = m.Length - 1 } : null, CancellationToken.None, opened.Add);
        Assert.Equal([zipNew, zipOld], opened);
        Assert.Equal(plan.Items, half.Items);

        // Abbruch vor und während der Planung: leer und als abgebrochen gemeldet
        using var early = new CancellationTokenSource();
        early.Cancel();
        Assert.Empty(TranscriptSources.Plan(Projects, Proj, archives, _ => null, early.Token));
        Assert.True(TranscriptSources.PlanProject(Projects, Proj, archives, _ => null, early.Token).Cancelled);
        using var during = new CancellationTokenSource();
        var cut = TranscriptSources.PlanProject(Projects, Proj, archives, _ => null, during.Token, _ => during.Cancel());
        Assert.True(cut.Cancelled);
        Assert.Empty(cut.Items);
        Assert.Empty(cut.Zips);
    }

    [Fact]
    public void Plan_Hauptprotokoll_vor_seinen_Agenten()
    {
        Write(Claude(Proj, "S_neu.jsonl"), "neu", Now.AddHours(-1));
        Write(Claude(Proj, "S_neu", "subagents", "agent-n.jsonl"), "n", Now.AddHours(-2));
        Write(Claude(Proj, "S_alt.jsonl"), "alt", Now.AddHours(-3));
        // die jüngste Datei ist ein Agent der ältesten Sitzung: zählt nicht für die Folge der Sitzungen
        Write(Claude(Proj, "S_alt", "subagents", "workflows", "wf_x", "agent-w.jsonl"), "w", Now);
        Write(Claude(Proj, "S_alt", "subagents", "agent-b.jsonl"), "b", Now.AddMinutes(-10));
        // ohne Hauptprotokoll zählt die jüngste Agentendatei
        Write(Claude(Proj, "S_nur", "subagents", "agent-k.jsonl"), "k", Now.AddMinutes(-150));
        // Gleichstand: nach Kennung
        Write(Claude(Proj, "S_gb.jsonl"), "gb", Now.AddHours(-5));
        Write(Claude(Proj, "S_ga.jsonl"), "ga", Now.AddHours(-5));
        // im Zip steht der Agent zuerst
        var zip = Zip(Ablage, "archiv-2026-11-01_2026-11-02.zip");
        MakeZip(zip, ("C--Projekt/S_z/subagents/agent-1.jsonl", "1"), ("C--Projekt/S_z.jsonl", "z"));

        var plan = Plan();

        Assert.Equal(
            [
                @"claude:C--Projekt\S_neu.jsonl", @"claude:C--Projekt\S_neu\subagents\agent-n.jsonl",
                @"claude:C--Projekt\S_nur\subagents\agent-k.jsonl",
                @"claude:C--Projekt\S_alt.jsonl", @"claude:C--Projekt\S_alt\subagents\agent-b.jsonl",
                @"claude:C--Projekt\S_alt\subagents\workflows\wf_x\agent-w.jsonl",
                @"claude:C--Projekt\S_ga.jsonl", @"claude:C--Projekt\S_gb.jsonl",
                "zip:" + zip + @"|C--Projekt\S_z.jsonl", "zip:" + zip + @"|C--Projekt\S_z\subagents\agent-1.jsonl",
            ],
            plan.Select(i => i.Key));
        Assert.Equal(["S_neu", "S_neu", "S_nur", "S_alt", "S_alt", "S_alt", "S_ga", "S_gb", "S_z", "S_z"], plan.Select(i => i.SessionId));
        Assert.Equal([false, true, true, false, true, true, false, false, false, true], plan.Select(i => i.IsAgent));
        Assert.Equal([null, "n", "k", null, "b", "w", null, null, null, "1"], plan.Select(i => i.AgentId));
    }

    [Fact]
    public void Plan_Meta_neben_Agent_auch_im_Zip()
    {
        Write(Claude(Proj, "S1.jsonl"), "eins");
        Write(Claude(Proj, "S1", "subagents", "agent-a.jsonl"), "a");
        var aMeta = Claude(Proj, "S1", "subagents", "agent-a.meta.json");
        Write(aMeta, "{}");
        Write(Claude(Proj, "S1", "subagents", "agent-c.jsonl"), "c");                                  // ohne Meta
        Write(Claude(Proj, "S1", "subagents", "workflows", "wf_1", "agent-w.jsonl"), "w");
        var wMeta = Claude(Proj, "S1", "subagents", "workflows", "wf_1", "agent-w.meta.json");
        Write(wMeta, "{}");
        Write(Claude(Proj, "S1", "subagents", "agent-m.jsonl"), "m");
        Write(Claude(Proj, "S1", "subagents", "workflows", "agent-m.meta.json"), "{}");                // anderer Ordner
        Write(Claude(Proj, "S1", "subagents", "agent-o.meta.json"), "{}");                             // Meta ohne Protokoll
        Write(Claude(Proj, "S1.meta.json"), "{}");                                                     // Hauptprotokolle haben keine
        Write(Copy(Ablage, Proj, "S2.jsonl"), "zwei");
        Write(Copy(Ablage, Proj, "S2", "subagents", "agent-b.jsonl"), "b");
        var bMeta = Copy(Ablage, Proj, "S2", "subagents", "agent-b.meta.json");
        Write(bMeta, "{}");
        var zip = Zip(Ablage, "archiv-2026-11-01_2026-11-02.zip");
        MakeZip(zip, ("C--Projekt/S3.jsonl", "drei"), ("C--Projekt/S3.meta.json", "{}"),
            ("C--Projekt/S3/subagents/agent-z.jsonl", "z"), ("C--Projekt/S3/subagents/agent-z.meta.json", "{}"),
            ("C--Projekt/S3/subagents/agent-y.jsonl", "y"),
            ("C--Projekt/S3/subagents/workflows/wf_2/agent-v.jsonl", "v"), ("C--Projekt/S3/subagents/workflows/wf_2/agent-v.meta.json", "{}"),
            ("C--Projekt/S3/subagents/agent-u.jsonl", "u"), ("C--Projekt/S3/subagents/workflows/agent-u.meta.json", "{}"));

        var items = Plan().ToDictionary(i => i.Key);

        // keine Meta-Datei wird selbst zu einer Datei des Plans
        Assert.Equal(12, items.Count);
        Assert.All(items.Keys, k => Assert.EndsWith(".jsonl", k));
        (string?, string?) Meta(string key) => (items[key].MetaPath, items[key].MetaEntry);
        Assert.Equal((aMeta, null), Meta(@"claude:C--Projekt\S1\subagents\agent-a.jsonl"));
        Assert.Equal((wMeta, null), Meta(@"claude:C--Projekt\S1\subagents\workflows\wf_1\agent-w.jsonl"));
        Assert.Equal((null, null), Meta(@"claude:C--Projekt\S1\subagents\agent-c.jsonl"));
        Assert.Equal((null, null), Meta(@"claude:C--Projekt\S1\subagents\agent-m.jsonl"));
        Assert.Equal((null, null), Meta(@"claude:C--Projekt\S1.jsonl"));
        Assert.Equal((bMeta, null), Meta("archive:" + Ablage + @"|C--Projekt\S2\subagents\agent-b.jsonl"));
        Assert.Equal((null, null), Meta("archive:" + Ablage + @"|C--Projekt\S2.jsonl"));
        // im Zip: der Pfad des Zips und der Eintrag im selben Ordner wie der Agent
        Assert.Equal((zip, @"C--Projekt\S3\subagents\agent-z.meta.json"), Meta("zip:" + zip + @"|C--Projekt\S3\subagents\agent-z.jsonl"));
        Assert.Equal((zip, @"C--Projekt\S3\subagents\workflows\wf_2\agent-v.meta.json"),
            Meta("zip:" + zip + @"|C--Projekt\S3\subagents\workflows\wf_2\agent-v.jsonl"));
        Assert.Equal((null, null), Meta("zip:" + zip + @"|C--Projekt\S3\subagents\agent-y.jsonl"));
        Assert.Equal((null, null), Meta("zip:" + zip + @"|C--Projekt\S3\subagents\agent-u.jsonl"));
        Assert.Equal((null, null), Meta("zip:" + zip + @"|C--Projekt\S3.jsonl"));
    }

    [Fact]
    public void Plan_uebergeht_Fassungen_halbe_Kopien_und_Verknuepfungen()
    {
        // unsichere Namen, Fassungen, halbe Kopien und fremde Dateien bei Claude
        Write(Claude(Proj, "S1.jsonl"), "gut");
        Write(Claude(Proj, "bad.name.jsonl"), "punkt");
        Write(Claude(Proj, "bad.name", "subagents", "agent-x.jsonl"), "x");
        Write(Claude(Proj, "böse", "subagents", "agent-y.jsonl"), "y");
        Write(Claude(Proj, new string('a', 129) + ".jsonl"), "lang");
        Write(Claude(Proj, "S1", "subagents", "agent-a.fassung-20261101-101010.jsonl"), "fassung");
        Write(Claude(Proj, "S1", "subagents", "agent-a.jsonl.cockpit-part"), "halb");
        Write(Claude(Proj, "S1", "subagents", "notizen.txt"), "kein Protokoll");
        // im Archiv
        Write(Copy(Ablage, Proj, "S2.jsonl"), "aktuell");
        Write(Copy(Ablage, Proj, "S2.fassung-20261101-101010.jsonl"), "fassung");
        Write(Copy(Ablage, Proj, "S2.jsonl.cockpit-part"), "halb");
        Write(Copy(Ablage, Proj, "S2", "subagents", "agent-b.jsonl"), "b");
        Write(Copy(Ablage, Proj, "S2", "subagents", "agent-b.fassung-20261101-101010.jsonl"), "fassung");
        Write(Copy(Ablage, Proj, "S2", "subagents", "agent-b.jsonl.cockpit-part"), "halb");
        Write(Copy(Ablage, Proj, "S4.fassung-20261101-101010.jsonl"), "nur eine Fassung");
        Write(Copy(Ablage, Proj, "mit leer.jsonl"), "leer");
        // gepackt: Fassung, halbe Kopie und Fremdes als Einträge; *.zip.part und *.zipx sind keine Zips
        var zip = Zip(Ablage, "archiv-2026-11-01_2026-11-02.zip");
        MakeZip(zip, ("C--Projekt/S3.jsonl", "drei"), ("C--Projekt/S3.fassung-20261101-101010.jsonl", "fassung"),
            ("C--Projekt/S3/subagents/agent-c.jsonl.cockpit-part", "halb"), ("C--Projekt/S3/andere/agent-d.jsonl", "nicht unter subagents"),
            ("C--Projekt/bad.name.jsonl", "punkt"));
        MakeZip(Zip(Ablage, "archiv-2026-11-05_2026-11-06.zip.part"), ("C--Projekt/S8.jsonl", "halbes Zip"));
        MakeZip(Zip(Ablage, "archiv-2026-11-07_2026-11-08.zipx"), ("C--Projekt/S9.jsonl", "zipx"));
        // Verknüpfungen: subagents selbst, der Sitzungsordner, darunter und im Archiv zählen nicht
        Write(Claude(Proj, "S5.jsonl"), "fünf");
        Write(_tmp.Combine("fremd1", "agent-f1.jsonl"), "f1");
        Junction(Claude(Proj, "S5", "subagents"), _tmp.Combine("fremd1"));
        Write(_tmp.Combine("fremd2", "subagents", "agent-f2.jsonl"), "f2");
        Junction(Claude(Proj, "S6"), _tmp.Combine("fremd2"));
        Write(Claude(Proj, "S7", "subagents", "agent-ok.jsonl"), "ok");
        Write(_tmp.Combine("fremd3", "wf_z", "agent-f3.jsonl"), "f3");
        Junction(Claude(Proj, "S7", "subagents", "workflows"), _tmp.Combine("fremd3"));
        Write(Copy(Ablage, Proj, "S10.jsonl"), "zehn");
        Write(_tmp.Combine("fremd4", "agent-f4.jsonl"), "f4");
        Junction(Copy(Ablage, Proj, "S10", "subagents"), _tmp.Combine("fremd4"));
        // die Wurzel ‹projects›\‹projekt› darf eine Verknüpfung sein
        Write(_tmp.Combine("echt", "S11.jsonl"), "verlinkt");
        Junction(Claude("C--Verlinkt"), _tmp.Combine("echt"));

        Assert.Equal(
            new HashSet<string>
            {
                @"claude:C--Projekt\S1.jsonl", @"claude:C--Projekt\S5.jsonl", @"claude:C--Projekt\S7\subagents\agent-ok.jsonl",
                "archive:" + Ablage + @"|C--Projekt\S2.jsonl", "archive:" + Ablage + @"|C--Projekt\S2\subagents\agent-b.jsonl",
                "archive:" + Ablage + @"|C--Projekt\S10.jsonl", "zip:" + zip + @"|C--Projekt\S3.jsonl",
            },
            Plan().Select(i => i.Key).ToHashSet());
        Assert.Equal([@"claude:C--Verlinkt\S11.jsonl"], Plan(project: "C--Verlinkt").Select(i => i.Key));

        // Projektname, der kein einzelner Ordnername ist: nichts, nicht abgebrochen
        foreach (var bad in new[] { "", " ", ".", "..", @"C--Projekt\..\C--Anderes", "C--Projekt/x", "C:", "C--Projekt.", null })
        {
            var plan = TranscriptSources.PlanProject(Projects, bad, [Ablage], _ => null, CancellationToken.None);
            Assert.Empty(plan.Items);
            Assert.Empty(plan.Zips);
            Assert.False(plan.Cancelled);
        }
        // fehlende, relative und leere Orte liefern nichts; ohne Claudes Ordner zählen die Kopien
        Assert.Empty(TranscriptSources.Plan(null, Proj, [_tmp.Combine("fehlt"), "relativ", ""], _ => null, CancellationToken.None));
        Assert.Contains("archive:" + Ablage + @"|C--Projekt\S2.jsonl", TranscriptSources.Plan("", Proj, [Ablage], _ => null, CancellationToken.None).Select(i => i.Key));
    }

    // ------------------------------------------------------------------ Lesestand

    private static readonly byte[] Head = Utf8.GetBytes("{\"type\":\"user\",\"sessionId\":\"S1\",\"cwd\":\"C:\\\\Projekt\",\"message\":{\"role\":\"user\"}}")[..64];

    private static byte[] Other()
    {
        var other = Head.ToArray();
        other[2] ^= 1;
        return other;
    }

    [Fact]
    public void StartOffset_unveraendert_null()
    {
        // ReadHead: die ersten 64 Bytes, gleich wo der Stream steht; eine kurze Datei ganz
        var content = Utf8.GetBytes(new string('x', 10)).Concat(new byte[90]).ToArray();
        Head.CopyTo(content, 0);
        using var stream = new MemoryStream(content) { Position = 50 };
        var head = TranscriptSources.ReadHead(stream);
        Assert.Equal(Head, head);
        Assert.Equal(Head[..10], TranscriptSources.ReadHead(new MemoryStream(Head[..10]) { Position = 10 }));
        Assert.Empty(TranscriptSources.ReadHead(new MemoryStream()));

        var own = new CatalogFileState(100, 7, 100, Head);
        Assert.Null(TranscriptSources.StartOffset(own, null, 100, 7, head));
        // ein eigener Stand geht vor: der Stand des Originals ändert nichts
        Assert.Null(TranscriptSources.StartOffset(own, new CatalogFileState(50, 1, 10, Head), 100, 7, head));
        // in der Planung ist der Anfang unbekannt: der gemerkte gilt als gleich
        Assert.Null(TranscriptSources.StartOffset(own, null, 100, 7, own.Head));
        // gemerkt ist nur der Beginn eines kürzeren Anfangs
        Assert.Null(TranscriptSources.StartOffset(own with { Head = Head[..5] }, null, 100, 7, head));

        // nicht unverändert: andere Änderungszeit, halbe letzte Zeile (Offset vor der Länge), gewachsen
        Assert.Equal(100L, TranscriptSources.StartOffset(own, null, 100, 8, head));
        Assert.Equal(90L, TranscriptSources.StartOffset(own with { Offset = 90 }, null, 100, 7, head));
        Assert.Equal(100L, TranscriptSources.StartOffset(own, null, 120, 7, head));
        // ohne jeden Stand: von vorn
        Assert.Equal(0L, TranscriptSources.StartOffset(null, null, 100, 7, head));
    }

    [Fact]
    public void StartOffset_kuerzer_oder_anderer_Kopf_von_vorn()
    {
        var own = new CatalogFileState(100, 7, 80, Head);

        Assert.Equal(80L, TranscriptSources.StartOffset(own, null, 120, 8, Head));    // gewachsen, gleicher Anfang: ab Offset
        Assert.Equal(0L, TranscriptSources.StartOffset(own, null, 90, 8, Head));      // kürzer als die gemerkte Länge
        Assert.Equal(0L, TranscriptSources.StartOffset(own, null, 70, 8, Head));      // kürzer als der Offset
        Assert.Equal(0L, TranscriptSources.StartOffset(own, null, 120, 8, Other()));  // anderer Anfang
        Assert.Equal(0L, TranscriptSources.StartOffset(own, null, 120, 8, Head[..10])); // Anfang kürzer als gemerkt
        Assert.Equal(0L, TranscriptSources.StartOffset(own with { Offset = -1 }, null, 100, 7, Head));   // „versucht“
        // gleiche Länge und Zeit, ganz gelesen, aber ein anderer Anfang: nicht unverändert, von vorn
        Assert.Equal(0L, TranscriptSources.StartOffset(own with { Offset = 100 }, null, 100, 7, Other()));
        // ein kürzerer eigener Stand verhindert das Erbe (der Stand des Originals gäbe 80)
        Assert.Equal(0L, TranscriptSources.StartOffset(new CatalogFileState(200, 7, 200, Head), own, 120, 9, Head));
    }

    [Fact]
    public void StartOffset_Kopie_erbt_vom_Original_nur_wenn_laenger_und_gleicher_Kopf()
    {
        var original = new CatalogFileState(100, 7, 80, Head);

        Assert.Equal(80L, TranscriptSources.StartOffset(null, original, 120, 9, Head));     // länger, gleicher Anfang
        Assert.Equal(80L, TranscriptSources.StartOffset(null, original, 90, 9, Head));      // reicht bis zum Offset: genügt
        Assert.Equal(80L, TranscriptSources.StartOffset(null, original, 80, 9, Head));
        Assert.Equal(0L, TranscriptSources.StartOffset(null, original, 79, 9, Head));       // kürzer als der Offset: von vorn
        Assert.Equal(0L, TranscriptSources.StartOffset(null, original, 120, 9, Other()));   // anderer Anfang: von vorn
        // in der Planung mit dem gemerkten Anfang des Originals
        Assert.Equal(80L, TranscriptSources.StartOffset(null, original, 120, 9, original.Head));
        // ein geerbter Stand ist nie „unverändert“: erst das Lesen gibt der Kopie einen eigenen Stand
        Assert.Equal(100L, TranscriptSources.StartOffset(null, original with { Offset = 100 }, 100, 7, Head));
    }

    // ------------------------------------------------------------------ Zip-Leser

    private sealed class ZipComparer : IEqualityComparer<TranscriptZip>
    {
        public bool Equals(TranscriptZip? x, TranscriptZip? y) =>
            x is not null && y is not null && x.Path == y.Path && x.MarkKey == y.MarkKey && x.Mark.Length == y.Mark.Length
            && x.Mark.MTimeTicks == y.Mark.MTimeTicks && x.Mark.Offset == y.Mark.Offset && x.Mark.Head.SequenceEqual(y.Mark.Head);

        public int GetHashCode(TranscriptZip obj) => obj.Path.GetHashCode(StringComparison.Ordinal);
    }

    private static TranscriptItem ZipItem(string zip, string entry) =>
        new(TranscriptOrigin.Zip, "zip:" + zip + "|" + entry, "claude:" + entry, zip, entry, entry, "S1", false, null, null, null, 1, 0);

    private static TranscriptItem FileItem(string path) =>
        new(TranscriptOrigin.Claude, @"claude:C--Projekt\S9.jsonl", @"claude:C--Projekt\S9.jsonl", path, null, @"C--Projekt\S9.jsonl",
            "S9", false, null, null, null, 1, 0);

    /// <summary>true, solange ein ZipSource das Zip offen hält (es teilt nur Lesen und Löschen).</summary>
    private static bool IsOpen(string path)
    {
        try
        {
            using var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    private static string ReadAll(Stream stream)
    {
        using (stream)
        using (var reader = new StreamReader(stream, Utf8))
            return reader.ReadToEnd();
    }

    [Fact]
    public void ZipReader_gibt_frei_bei_anderer_Quelle_und_nach_64_MiB()
    {
        var zipA = Zip(Ablage, "archiv-2026-11-01_2026-11-02.zip");
        MakeZip(zipA, ("C--Projekt/S1.jsonl", "eins\n"), ("C--Projekt/S2.jsonl", "zweizwei\n"), ("C--Projekt/S3.jsonl", "drei\n"));
        var zipB = Zip(Ablage, "archiv-2026-11-03_2026-11-04.zip");
        MakeZip(zipB, ("C--Projekt/S4.jsonl", "vier\n"));
        var opened = new List<string>();

        using (var reader = new TranscriptZipReader(opened.Add))
        {
            Assert.Equal(TranscriptZipReader.DefaultReleaseBytes, reader.ReleaseBytes);
            Assert.Equal("eins\n", ReadAll(reader.Open(zipA, @"C--Projekt\S1.jsonl")));
            reader.After(ZipItem(zipA, @"C--Projekt\S2.jsonl"));          // nächste Datei aus demselben Zip: bleibt offen
            Assert.True(IsOpen(zipA));
            Assert.Equal("zweizwei\n", ReadAll(reader.Open(zipA, @"C--Projekt\S2.jsonl")));
            Assert.Equal([zipA], opened);
            reader.After(ZipItem(zipA.ToUpperInvariant(), @"C--Projekt\S3.jsonl"));   // Groß-/Kleinschreibung egal
            Assert.True(IsOpen(zipA));
            reader.After(ZipItem(zipB, @"C--Projekt\S4.jsonl"));          // andere Quelle: frei
            Assert.False(IsOpen(zipA));
            Assert.Equal("vier\n", ReadAll(reader.Open(zipB, @"C--Projekt\S4.jsonl")));
            reader.After(FileItem(_tmp.Combine("S9.jsonl")));              // eine Datei außerhalb eines Zips: frei
            Assert.False(IsOpen(zipB));
            Assert.Equal("vier\n", ReadAll(reader.Open(zipB, @"C--Projekt\S4.jsonl")));
            Assert.Equal([zipA, zipB, zipB], opened);
            reader.After(null);                                            // keine weitere Datei: frei
            Assert.False(IsOpen(zipB));
            ReadAll(reader.Open(zipA, @"C--Projekt\S1.jsonl"));
            Assert.True(IsOpen(zipA));
        }
        Assert.False(IsOpen(zipA));                                        // Dispose gibt frei

        // nach ReleaseBytes entpackten Bytes frei, auch wenn die nächste Datei aus demselben Zip kommt (Standard 64 MiB)
        Assert.Equal(64L << 20, TranscriptZipReader.DefaultReleaseBytes);
        opened.Clear();
        using var small = new TranscriptZipReader(opened.Add) { ReleaseBytes = 12 };
        ReadAll(small.Open(zipA, @"C--Projekt\S1.jsonl"));                // 5 Bytes
        small.After(ZipItem(zipA, @"C--Projekt\S2.jsonl"));
        Assert.True(IsOpen(zipA));
        ReadAll(small.Open(zipA, @"C--Projekt\S2.jsonl"));                // zusammen 14 Bytes
        small.After(ZipItem(zipA, @"C--Projekt\S3.jsonl"));
        Assert.False(IsOpen(zipA));
        Assert.Equal("drei\n", ReadAll(small.Open(zipA, @"C--Projekt\S3.jsonl")));
        Assert.Equal([zipA, zipA], opened);
    }
}
