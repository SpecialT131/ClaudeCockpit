// ArchiveMergeReviewTests.cs
// Zweck: Verschieben eines Orts, den sich mehrere Einträge teilen (Standardort, archive.projects): alle Einträge zeigen
//        danach auf das Ziel; archive-move bestimmt den stillschweigenden Standardort vor dem Verschieben; ein Ort in anderer Groß-/Kleinschreibung wird weiter nachgeführt.
//        Worker-Fälle über WorkerBed (ArchiveWorkerTests.cs), nie im echten ~/.claude oder %LOCALAPPDATA%.
//        Wechsel zum Standardordner schreibt ihn ausdrücklich, Wechsel
//        vom Standardort weg ohne Verschieben macht ihn zum früheren Ort.
//        SetWithoutMove rechnet den geltenden Ort aus der Konfiguration beim Schreiben –
//        ein während der offenen Frage gesetzter archive.folder mit Archiv wird früherer Ort statt still überschrieben.
// Stand: 2026-12-04
using System.Text.Json.Nodes;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArchiveMergeReviewTests
{
    private const string Suggested = @"C:\Users\x\AppData\Local\ClaudeCockpit\archiv";

    private static Dictionary<string, string> Values(IReadOnlyList<KeyValuePair<string, JsonNode?>> values) =>
        values.ToDictionary(v => v.Key, v => v.Value?.ToJsonString() ?? "null");

    private static string Projects(params (string Path, string Folder)[] items) =>
        new JsonArray(items.Select(i => (JsonNode?)new JsonObject { ["path"] = i.Path, ["folder"] = i.Folder }).ToArray()).ToJsonString();

    private static bool Has(string _) => true;

    // ── geteilter Ort beim Verschieben ─────────────────────────────────────────────────────────

    [Fact]
    public void Verschieben_eines_geteilten_Orts_biegt_alle_Eintraege_um()
    {
        var c = new CockpitConfig
        {
            ArchiveProjects = [new(@"C:\P1", @"E:\X"), new(@"C:\P2", @"e:\x\"), new(@"C:\P3", @"E:\Z")],
            ArchiveFormerFolders = [@"F:\Y"],
        };

        var project = Values(ArchiveConfigEdit.SetProject(c, null, @"C:\P1", @"F:\Y", moved: true, Has));
        Assert.Equal(Projects((@"C:\P1", @"F:\Y"), (@"C:\P2", @"F:\Y"), (@"C:\P3", @"E:\Z")), project[ArchiveConfigEdit.ProjectsKey]);
        Assert.Equal("[]", project[ArchiveConfigEdit.FormerKey]);
        Assert.False(project.ContainsKey(ArchiveConfigEdit.FolderKey));

        var keep = Values(ArchiveConfigEdit.SetProject(c, null, @"C:\P1", @"F:\Y", moved: false, Has));
        Assert.Equal(Projects((@"C:\P1", @"F:\Y"), (@"C:\P2", @"e:\x\"), (@"C:\P3", @"E:\Z")), keep[ArchiveConfigEdit.ProjectsKey]);
        Assert.False(keep.ContainsKey(ArchiveConfigEdit.FolderKey));

        // Standardort und Projekte teilen den Ort: beide Wege ziehen die anderen Einträge mit.
        var shared = c with { ArchiveFolder = @"e:\x" };
        var fromProject = Values(ArchiveConfigEdit.SetProject(shared, @"e:\x", @"C:\P1", @"F:\Y", moved: true, Has));
        Assert.Equal("\"F:\\\\Y\"", fromProject[ArchiveConfigEdit.FolderKey]);
        Assert.Equal(Projects((@"C:\P1", @"F:\Y"), (@"C:\P2", @"F:\Y"), (@"C:\P3", @"E:\Z")), fromProject[ArchiveConfigEdit.ProjectsKey]);
        var fromDefault = Values(ArchiveConfigEdit.SetDefault(shared, @"e:\x", @"F:\Y", moved: true, Has));
        Assert.Equal("\"F:\\\\Y\"", fromDefault[ArchiveConfigEdit.FolderKey]);
        Assert.Equal(Projects((@"C:\P1", @"F:\Y"), (@"C:\P2", @"F:\Y"), (@"C:\P3", @"E:\Z")), fromDefault[ArchiveConfigEdit.ProjectsKey]);
        Assert.Equal("[]", fromDefault[ArchiveConfigEdit.FormerKey]);

        // Standardort ohne Verschieben: die Projekte bleiben, wo sie sind.
        var defaultKeep = Values(ArchiveConfigEdit.SetDefault(shared, @"e:\x", @"F:\Y", moved: false, Has));
        Assert.False(defaultKeep.ContainsKey(ArchiveConfigEdit.ProjectsKey));

        // Stillschweigender Standardort (archive.folder leer, Archiv im vorgeschlagenen Ordner), den ein Projekt teilt:
        // archive.folder wird das Ziel.
        var quiet = new CockpitConfig { ArchiveProjects = [new(@"C:\P1", Suggested)] };
        var fromQuiet = Values(ArchiveConfigEdit.SetProject(quiet, Suggested, @"C:\P1", @"F:\Y", moved: true, Has));
        Assert.Equal("\"F:\\\\Y\"", fromQuiet[ArchiveConfigEdit.FolderKey]);
        Assert.Equal(Projects((@"C:\P1", @"F:\Y")), fromQuiet[ArchiveConfigEdit.ProjectsKey]);
    }

    // Im laufenden Dienst: Standardort und Projekt teilen den Ort; der Standardort wird mit Verschieben geändert, die Werte
    // gehen wie im Fenster über config.json (ConfigStore) an ApplyConfig. Neue Sitzungen des Projekts kommen ans Ziel.
    [Fact]
    public async Task Geteilter_Ort_verschoben_neue_Sitzungen_des_anderen_Eintrags_kommen_ans_Ziel()
    {
        var tmp = new TempDir();
        var folder = tmp.Combine("ort");
        var config = CockpitConfig.Default with { ArchiveFolder = folder, ArchiveProjects = [new(@"C:\Projekte\Demo", folder)] };
        using var bed = new WorkerBed(config, tmp: tmp);   // ArchiveTree.User schreibt cwd C:\Projekte\Demo
        bed.Session("s1", "Erstfisch");
        bed.Start();
        bed.TickUntil(() => bed.Hits("Erstfisch") == 1);
        var target = tmp.Combine("neu");

        var effectiveDefault = ArchiveConfigEdit.EffectiveDefault(bed.Config, tmp.Combine("vorschlag"), ArchiveRequests.HasArchive);
        var moved = await bed.Worker.MoveAsync(folder, target);
        Assert.Null(moved.Error);
        var path = tmp.Combine("config.json");
        File.WriteAllText(path, "{}");
        Assert.Null(ConfigStore.SaveJsonValues(path, [
            new(ArchiveConfigEdit.FolderKey, JsonValue.Create(folder)),
            new(ArchiveConfigEdit.ProjectsKey, new JsonArray(new JsonObject { ["path"] = @"C:\Projekte\Demo", ["folder"] = folder })),
        ]));
        Assert.Equal(config.ArchiveProjects, ConfigStore.Load(path).Config.ArchiveProjects);   // Ausgangslage wie bed.Config
        Assert.Null(ConfigStore.SaveJsonValues(path, ArchiveConfigEdit.SetDefault(bed.Config, effectiveDefault, target, moved: true, ArchiveRequests.HasArchive)));
        var loaded = ConfigStore.Load(path).Config;
        bed.Worker.ApplyConfig(loaded);
        bed.Tick();
        bed.Session("s2", "Zweitfisch");

        bed.TickUntil(() => bed.Hits("Zweitfisch") == 1);   // vorher: Ort des Projekts verschoben → „belegt“, nichts kopiert
        Assert.Single(Directory.GetFiles(Path.Combine(target, "sessions"), "s2.jsonl", SearchOption.AllDirectories));
        Assert.False(Directory.Exists(folder));   // der alte Ort entsteht nicht neu
        Assert.Equal(target, loaded.ArchiveFolder);
        Assert.Equal(target, Assert.Single(loaded.ArchiveProjects).Folder);
    }

    // ── archive-move und der stillschweigende Standardort ───────────────────────────────────

    [Fact]
    public async Task Archive_move_bestimmt_den_Standardort_vor_dem_Verschieben()
    {
        var archives = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Suggested };
        var c = new CockpitConfig { ArchiveFormerFolders = [@"H:\Anderer"] };   // archive.folder leer, Archiv eingeschaltet

        var outcome = await ArchiveConfigEdit.MoveAsync(c, Suggested, archives.Contains, Suggested, @"G:\Neu", (from, to) =>
        {
            archives.Remove(from);   // der Mover entfernt archive.db am alten Ort
            archives.Add(to);
            return Task.FromResult(new ArchiveMoveResult(3, 1024, null));
        });

        Assert.Equal(3, outcome.Result.Files);
        var values = Values(outcome.Values(c));
        Assert.Equal("\"G:\\\\Neu\"", values[ArchiveConfigEdit.FolderKey]);   // archive.folder = Ziel
        Assert.False(values.ContainsKey(ArchiveConfigEdit.FormerKey));        // das Ziel ist ein jetziger Ort, kein früherer
    }

    [Fact]
    public void Geltender_Standardort_wie_ArchiveSchedule_Locations()
    {
        Assert.Equal(@"D:\Ort", ArchiveConfigEdit.EffectiveDefault(new CockpitConfig { ArchiveFolder = @"D:\Ort\" }, Suggested, _ => false));
        Assert.Equal(Suggested, ArchiveConfigEdit.EffectiveDefault(new CockpitConfig(), Suggested, f => f == Suggested));
        Assert.Null(ArchiveConfigEdit.EffectiveDefault(new CockpitConfig(), Suggested, _ => false));
        Assert.Null(ArchiveConfigEdit.EffectiveDefault(new CockpitConfig { ArchiveEnabled = false }, Suggested, _ => true));
    }

    // ── Wechsel zum und vom Standardort ─────────────────────

    [Fact]
    public void SetDefault_Standardordner_wird_ausdruecklich()
    {
        // Kein archive.folder; der Nutzer wählt den Standardordner selbst: er steht danach ausdrücklich in archive.folder und
        // fällt aus archive.formerFolders (er ist wieder ein jetziger Ort) – mit und ohne Archiv dort.
        var c = new CockpitConfig { ArchiveFormerFolders = [Suggested.ToUpperInvariant(), @"F:\Alt"] };
        foreach (var effectiveDefault in new[] { Suggested, null })
        {
            var values = Values(ArchiveConfigEdit.SetDefault(c, effectiveDefault, Suggested + @"\", moved: false, Has));
            Assert.Equal(JsonValue.Create(Suggested).ToJsonString(), values[ArchiveConfigEdit.FolderKey]);
            Assert.Equal("[\"F:\\\\Alt\"]", values[ArchiveConfigEdit.FormerKey]);
            Assert.False(values.ContainsKey(ArchiveConfigEdit.ProjectsKey));
        }
    }

    [Fact]
    public void SetDefault_vom_Standardort_weg_ohne_Verschieben()
    {
        // Archiv am Standardort, archive.folder leer: „Nein“ auf die Frage → der Standardort wird früherer Ort und bleibt
        // durchsuchbar (Ablauf 6.2.4); ohne Archiv dort (Frage gar nicht gestellt) kommt er nicht in die Liste.
        var c = new CockpitConfig();
        var effectiveDefault = ArchiveConfigEdit.EffectiveDefault(c, Suggested, f => f == Suggested);
        Assert.Equal(Suggested, effectiveDefault);
        var values = Values(ArchiveConfigEdit.SetDefault(c, effectiveDefault, @"D:\Archiv", moved: false, f => f == Suggested));
        Assert.Equal("\"D:\\\\Archiv\"", values[ArchiveConfigEdit.FolderKey]);
        Assert.Equal(new JsonArray(JsonValue.Create(Suggested)).ToJsonString(), values[ArchiveConfigEdit.FormerKey]);
        var empty = Values(ArchiveConfigEdit.SetDefault(c, ArchiveConfigEdit.EffectiveDefault(c, Suggested, _ => false), @"D:\Archiv", moved: false, _ => false));
        Assert.Equal("[]", empty[ArchiveConfigEdit.FormerKey]);
    }

    // ── „Nein“ mit dem Ort, der beim Schreiben gilt ───────────────────────

    [Fact]
    public void SetWithoutMove_rechnet_den_geltenden_Ort_beim_Schreiben()
    {
        // Archiv am Standardort D (archive.folder leer); „Ändern …“ → B → „Ja“, das Verschieben dauert;
        // währenddessen „Ändern …“ → C, gefragt mit D als bisherigem Ort. Das Verschieben endet: archive.folder = B, in D liegt kein
        // Archiv mehr. Dann „Nein“ auf die Frage zu C.
        const string moved = @"E:\Verschoben", target = @"G:\Neu";
        var atQuestion = new CockpitConfig();
        Assert.Equal(Suggested, ArchiveConfigEdit.EffectiveDefault(atQuestion, Suggested, f => f == Suggested));   // die Frage nennt D
        var afterMove = atQuestion with { ArchiveFolder = moved };   // MoveFolderAsync hat archive.folder = B geschrieben
        bool HasAfter(string f) => string.Equals(f, moved, StringComparison.OrdinalIgnoreCase);   // das Archiv liegt jetzt in B

        var values = Values(ArchiveConfigEdit.SetWithoutMove(afterMove, Suggested, isDefault: true, project: null, target, HasAfter));

        Assert.Equal(JsonValue.Create(target).ToJsonString(), values[ArchiveConfigEdit.FolderKey]);
        Assert.Equal(new JsonArray(JsonValue.Create(moved)).ToJsonString(), values[ArchiveConfigEdit.FormerKey]);   // B bleibt durchsuchbar
        // Vorher schrieb „Nein“ mit dem gemerkten Ort D zur Zeit der Frage: B verschwand ohne Spur aus der Konfiguration.
        var stale = Values(ArchiveConfigEdit.SetDefault(afterMove, Suggested, target, moved: false, HasAfter));
        Assert.Equal("[]", stale[ArchiveConfigEdit.FormerKey]);

        // Ein zweites Cockpit setzt archive.folder auf einen Ort mit Archiv, während die Frage offen ist: ebenso früherer Ort.
        var other = Values(ArchiveConfigEdit.SetWithoutMove(new CockpitConfig { ArchiveFolder = @"H:\Fremd\" }, Suggested, isDefault: true,
            project: null, target, f => f is @"H:\Fremd" || f == Suggested));
        Assert.Equal(new JsonArray(JsonValue.Create(@"H:\Fremd")).ToJsonString(), other[ArchiveConfigEdit.FormerKey]);
    }

    [Fact]
    public void SetWithoutMove_ohne_Aenderung_wie_SetDefault_und_SetProject()
    {
        // Ohne Änderung dazwischen dasselbe wie bisher: der Standardort mit Archiv wird früherer Ort; Ort eines Projekts wie SetProject.
        var c = new CockpitConfig { ArchiveProjects = [new ArchiveProject(@"C:\Projekte\Demo", @"E:\Demo")] };
        Assert.Equal(Values(ArchiveConfigEdit.SetDefault(c, Suggested, @"D:\Archiv", moved: false, f => f == Suggested)),
            Values(ArchiveConfigEdit.SetWithoutMove(c, Suggested, isDefault: true, project: null, @"D:\Archiv", f => f == Suggested)));
        Assert.Equal(Values(ArchiveConfigEdit.SetProject(c, Suggested, @"C:\Projekte\Demo", @"F:\Demo", moved: false, Has)),
            Values(ArchiveConfigEdit.SetWithoutMove(c, Suggested, isDefault: false, project: @"C:\Projekte\Demo", @"F:\Demo", Has)));
        Assert.Throws<ArgumentNullException>(() => ArchiveConfigEdit.SetWithoutMove(null!, Suggested, true, null, @"D:\A", Has));
        Assert.Throws<ArgumentNullException>(() => ArchiveConfigEdit.SetWithoutMove(c, Suggested, true, null, @"D:\A", null!));
        Assert.Throws<ArgumentException>(() => ArchiveConfigEdit.SetWithoutMove(c, Suggested, isDefault: false, project: null, @"D:\A", Has));
    }

    // ── Ort in anderer Groß-/Kleinschreibung ───────────────────────────────────────────────────

    [Fact]
    public void Ort_in_anderer_Schreibweise_wird_weiter_nachgefuehrt()
    {
        using var bed = new WorkerBed();
        bed.Session("s1", "Erstfisch");
        bed.Start();
        bed.TickUntil(() => bed.Hits("Erstfisch") == 1);

        // Derselbe Ordner in anderer Schreibweise (z. B. aus dem Ordnerdialog): kein neuer Ort, kein Verschieben.
        var other = bed.Folder.ToUpperInvariant();
        Assert.NotEqual(bed.Folder, other);
        bed.Worker.ApplyConfig(bed.Config with { ArchiveFolder = other });
        bed.Tick();
        bed.Session("s2", "Zweitfisch");

        bed.TickUntil(() => bed.Hits("Zweitfisch") == 1);
        Assert.Single(bed.Worker.LiveIndexes);
    }
}
