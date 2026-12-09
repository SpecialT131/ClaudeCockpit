// AutoTaskQueueFileTests.cs – Warteschlange des Ausführers als Datei (AutoTaskQueueFile, task-runs\queue.json)
// Zweck: Der Ausführer schreibt die wartenden Läufe nach jeder Änderung
//        der Schlange, das Fenster jedes Cockpits liest sie („wartet“). Rundreise in der Reihenfolge der Schlange,
//        Überschreiben, leere Schlange, Ordner wird angelegt, keine Reste; fehlende, kaputte und zu große Dateien ergeben
//        eine leere Liste (Read wirft nie); Einträge mit ungültiger Kennung oder falschen Typen werden übergangen; Write
//        lehnt ungültige Läufe ab und kürzt eine zu lange Schlange vorn; Delete wirft nie; Ort neben den Laufordnern.
//        Alles in Temp-Ordnern.
// Stand: 2026-11-17
using System.Text;
using ClaudeCockpit.Core.AutoTasks;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskQueueFileTests : IDisposable
{
    private static readonly TimeSpan Winter = TimeSpan.FromHours(1);
    private static DateTimeOffset Nov(int day, int hour, int minute = 0) => new(2026, 11, day, hour, minute, 0, Winter);

    private static PlannedRun Timed(string id, DateTimeOffset at, bool catchUp = false) => new(id, at, catchUp, Manual: false);
    private static PlannedRun Now(string id) => new(id, Scheduled: null, CatchUp: false, Manual: true);

    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private string QueuePath => _dir.Combine("task-runs", "queue.json");

    private string WriteText(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(QueuePath)!);
        File.WriteAllText(QueuePath, text, new UTF8Encoding(false));
        return QueuePath;
    }

    [Fact]
    public void Rundreise_in_der_Reihenfolge_der_Schlange()
    {
        var queue = new AutoTaskQueue();
        queue.Enqueue(Timed("0000000b", Nov(17, 10)));
        queue.Enqueue(Timed("0000000a", Nov(17, 9), catchUp: true));
        queue.Enqueue(Now("0000000c"));
        queue.Enqueue(Timed("0000000c", new DateTimeOffset(2026, 11, 17, 8, 30, 0, TimeSpan.Zero)));   // anderer Offset
        queue.Enqueue(Now("0000000a"));
        var waiting = queue.Snapshot();

        AutoTaskQueueFile.Write(QueuePath, waiting);   // der Ordner task-runs fehlt noch: Write legt ihn an
        var read = AutoTaskQueueFile.Read(QueuePath);

        Assert.Equal(waiting, read);
        // Dieselbe Reihenfolge, in der der Ausführer sie startet.
        var started = new List<PlannedRun>();
        while (queue.Dequeue() is { } next) started.Add(next);
        Assert.Equal(started, read);
        // Zeitpunkt mit Offset wie in tasks.json; keine temporären Reste.
        var text = File.ReadAllText(QueuePath);
        Assert.Contains("\"version\": 1", text, StringComparison.Ordinal);
        Assert.Contains("\"scheduled\": \"2026-11-17T09:00:00+01:00\"", text, StringComparison.Ordinal);
        Assert.Contains("\"scheduled\": null", text, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(_dir.Root, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public void Ueberschreiben_und_leere_Schlange()
    {
        AutoTaskQueueFile.Write(QueuePath, [Now("0000000a"), Timed("0000000b", Nov(17, 9))]);
        AutoTaskQueueFile.Write(QueuePath, [Timed("0000000b", Nov(17, 9))]);
        Assert.Equal([Timed("0000000b", Nov(17, 9))], AutoTaskQueueFile.Read(QueuePath));

        AutoTaskQueueFile.Write(QueuePath, []);
        Assert.True(File.Exists(QueuePath));            // leere Schlange: Datei mit leerer Liste
        Assert.Empty(AutoTaskQueueFile.Read(QueuePath));
    }

    [Fact]
    public void Fehlende_Datei_ist_leer()
    {
        Assert.Empty(AutoTaskQueueFile.Read(QueuePath));
        Assert.Empty(AutoTaskQueueFile.Read(_dir.Combine("gibt-es-nicht", "queue.json")));
        Assert.Empty(AutoTaskQueueFile.Read(_dir.Root));   // ein Ordner statt einer Datei
        Assert.Empty(AutoTaskQueueFile.Read(""));
    }

    [Theory]
    [InlineData("")]
    [InlineData("kein JSON")]
    [InlineData("""[{"taskId":"0000000a","scheduled":null,"manual":true,"catchUp":false}]""")]            // kein Objekt
    [InlineData("""{"runs":[{"taskId":"0000000a","scheduled":null,"manual":true,"catchUp":false}]}""")]   // version fehlt
    [InlineData("""{"version":2,"runs":[{"taskId":"0000000a","scheduled":null,"manual":true,"catchUp":false}]}""")]
    [InlineData("""{"version":"1","runs":[{"taskId":"0000000a","scheduled":null,"manual":true,"catchUp":false}]}""")]
    [InlineData("""{"version":1}""")]                                                                        // runs fehlt
    [InlineData("""{"version":1,"runs":{"taskId":"0000000a"}}""")]                                         // runs keine Liste
    [InlineData("""{"version":1,"runs":[{"taskId":"0000000a","scheduled":null,"manual":true,"catchUp":false}],}""")]   // Komma am Ende
    [InlineData("""{"version":1,"runs":[]} // Kommentar""")]
    [InlineData("""{"version":1,"version":1,"runs":[{"taskId":"0000000a","scheduled":null,"manual":true,"catchUp":false}]}""")]   // doppelt
    [InlineData("""{"version":1,"runs":[{"taskId":"0000000a","scheduled":null,"manual":true,"catchUp":false}]""")]   // abgeschnitten
    public void Kaputte_Datei_ist_leer(string text)
        => Assert.Empty(AutoTaskQueueFile.Read(WriteText(text)));

    [Fact]
    public void Unlesbare_Bytes_und_zu_grosse_Datei_sind_leer()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(QueuePath)!);
        File.WriteAllBytes(QueuePath, [0x7B, 0xFF, 0xFE, 0x7D]);   // kein UTF-8
        Assert.Empty(AutoTaskQueueFile.Read(QueuePath));

        // Gültiges JSON, aber größer als 64 KiB (Leerraum am Ende).
        var valid = """{"version":1,"runs":[{"taskId":"0000000a","scheduled":null,"manual":true,"catchUp":false}]}""";
        Assert.Single(AutoTaskQueueFile.Read(WriteText(valid)));
        Assert.Empty(AutoTaskQueueFile.Read(WriteText(valid + new string(' ', AutoTaskQueueFile.MaxBytes))));

        // Mit BOM: wird überlesen.
        File.WriteAllText(QueuePath, valid, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        Assert.Single(AutoTaskQueueFile.Read(QueuePath));
    }

    [Fact]
    public void Eintraege_mit_ungueltiger_Kennung_oder_falschem_Typ_werden_uebergangen()
    {
        const string text = """
            {"version":1,"neu":true,"runs":[
              {"taskId":"0000000a","scheduled":null,"manual":true,"catchUp":false},
              {"taskId":"0000000A","scheduled":null,"manual":true,"catchUp":false},
              {"taskId":"..\\..\\x","scheduled":null,"manual":true,"catchUp":false},
              {"taskId":7,"scheduled":null,"manual":true,"catchUp":false},
              {"scheduled":null,"manual":true,"catchUp":false},
              {"taskId":"\ud800","scheduled":null,"manual":true,"catchUp":false},
              {"taskId":"0000000c","scheduled":"2026-11-17T09:00:00","manual":false,"catchUp":false},
              {"taskId":"0000000c","scheduled":5,"manual":false,"catchUp":false},
              {"taskId":"0000000c","scheduled":null,"manual":false,"catchUp":false},
              {"taskId":"0000000c","scheduled":"2026-11-17T09:00:00+01:00","manual":"nein","catchUp":false},
              {"taskId":"0000000c","scheduled":"2026-11-17T09:00:00+01:00","manual":false},
              "0000000d",
              null,
              {"taskId":"0000000b","scheduled":"2026-11-17T09:00:00+01:00","manual":false,"catchUp":true,"neu":1},
              {"taskId":"0000000e","manual":true,"catchUp":false}
            ]}
            """;

        var read = AutoTaskQueueFile.Read(WriteText(text));

        Assert.Equal([Now("0000000a"), Timed("0000000b", Nov(17, 9), catchUp: true), Now("0000000e")], read);
    }

    [Fact]
    public void Write_lehnt_ungueltige_Laeufe_ab()
    {
        PlannedRun[][] invalid =
        [
            [Now("0000000a"), Now("0000000A")],
            [Now(@"..\x")],
            [new PlannedRun("0000000a", null, CatchUp: false, Manual: false)],   // zeitlich ohne Termin
            [Now("0000000a"), null!],
        ];
        foreach (var runs in invalid)
            Assert.ThrowsAny<ArgumentException>(() => AutoTaskQueueFile.Write(QueuePath, runs));
        Assert.Throws<ArgumentNullException>(() => AutoTaskQueueFile.Write(QueuePath, null!));
        Assert.Throws<ArgumentNullException>(() => AutoTaskQueueFile.Write(null!, []));
        Assert.False(File.Exists(QueuePath));
    }

    [Fact]
    public void Zu_lange_Schlange_wird_vorn_gekuerzt()
    {
        // Mehr Läufe, als in 64 KiB passen: Die Datei bleibt lesbar und zeigt die vorderen (die nächsten).
        var runs = Enumerable.Range(0, 3000).Select(i => Timed(i.ToString("x8"), Nov(17, 9).AddMinutes(i))).ToList();

        AutoTaskQueueFile.Write(QueuePath, runs);
        var read = AutoTaskQueueFile.Read(QueuePath);

        Assert.True(new FileInfo(QueuePath).Length <= AutoTaskQueueFile.MaxBytes);
        Assert.InRange(read.Count, 100, runs.Count - 1);
        Assert.Equal(runs.Take(read.Count), read);
    }

    [Fact]
    public void Delete_entfernt_die_Datei_und_wirft_nie()
    {
        AutoTaskQueueFile.Write(QueuePath, [Now("0000000a")]);
        AutoTaskQueueFile.Delete(QueuePath);
        Assert.False(File.Exists(QueuePath));

        AutoTaskQueueFile.Delete(QueuePath);                                  // fehlt schon
        AutoTaskQueueFile.Delete(_dir.Combine("gibt-es-nicht", "queue.json"));
        AutoTaskQueueFile.Delete(_dir.Root);                                  // ein Ordner: bleibt
        Assert.True(Directory.Exists(_dir.Root));

        AutoTaskQueueFile.Write(QueuePath, [Now("0000000a")]);
        using (new FileStream(QueuePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            AutoTaskQueueFile.Delete(QueuePath);                              // gerade offen: kein Fehler
    }

    [Fact]
    public void Ort_der_Datei_neben_den_Laufordnern()
    {
        var standard = AutoTaskPaths.Default(@"C:\Users\Owner\AppData\Roaming", @"C:\Users\Owner\AppData\Local");
        Assert.Equal(@"C:\Users\Owner\AppData\Local\ClaudeCockpit\task-runs\queue.json", standard.QueueFile);

        var folder = _dir.Combine("s6", "daten");
        var testing = AutoTaskPaths.ForTesting(folder);
        Assert.Equal(Path.Combine(folder, "task-runs", "queue.json"), testing.QueueFile);
        Assert.Equal(Path.Combine(testing.RunsRoot, "queue.json"), testing.QueueFile);
        // Kein gültiger Name eines Aufgabenordners: Waisensuche und Aufräumen übergehen die Datei.
        Assert.False(AutoTask.IsValidId(Path.GetFileName(testing.QueueFile)));
    }
}
