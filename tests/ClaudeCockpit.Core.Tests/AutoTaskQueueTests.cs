// AutoTaskQueueTests.cs – Warteschlange der Läufe (AutoTaskQueue) und Anfrage-Dateien an den Ausführer (AutoTaskRequest)
// Stand: 2026-12-13
using System.Text;
using ClaudeCockpit.Core.AutoTasks;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskQueueTests
{
    private static readonly TimeSpan Winter = TimeSpan.FromHours(1);
    private static DateTimeOffset Nov(int day, int hour, int minute = 0) => new(2026, 11, day, hour, minute, 0, Winter);

    private static PlannedRun Timed(string id, DateTimeOffset at, bool catchUp = false) => new(id, at, catchUp, Manual: false);
    private static PlannedRun Now(string id) => new(id, Scheduled: null, CatchUp: false, Manual: true);

    // -----------------------------------------------------------------------------------------------------------------
    // Warteschlange

    [Fact]
    public void Warteschlange_Manual_zuerst_und_ohne_Doppel()
    {
        var queue = new AutoTaskQueue();

        queue.Enqueue(Timed("0000000b", Nov(17, 10)));
        queue.Enqueue(Timed("0000000a", Nov(17, 9), catchUp: true));
        queue.Enqueue(Now("0000000c"));
        queue.Enqueue(Timed("0000000c", Nov(17, 9)));
        queue.Enqueue(Now("0000000a"));
        queue.Enqueue(Timed("0000000a", Nov(17, 9)));                                     // derselbe Termin
        queue.Enqueue(Timed("0000000a", new DateTimeOffset(2026, 11, 17, 8, 0, 0, TimeSpan.Zero)));   // derselbe in UTC
        queue.Enqueue(Now("0000000c"));                                                    // zweimal „Jetzt starten“

        Assert.Equal(5, queue.Count);
        Assert.Equal(Now("0000000c"), queue.Dequeue());
        Assert.Equal(Now("0000000a"), queue.Dequeue());
        Assert.Equal(Timed("0000000a", Nov(17, 9), catchUp: true), queue.Dequeue());       // der erste bleibt
        Assert.Equal(Timed("0000000c", Nov(17, 9)), queue.Dequeue());                      // gleiche Fälligkeit: Reihenfolge
        Assert.Equal(Timed("0000000b", Nov(17, 10)), queue.Dequeue());
        Assert.Null(queue.Dequeue());
        Assert.Equal(0, queue.Count);
    }

    [Fact]
    public void Requeue_stellt_einen_abgeholten_Lauf_an_den_Anfang_zurück()
    {
        var queue = new AutoTaskQueue();
        var a = Timed("0000000a", Nov(17, 9));
        var b = Timed("0000000b", Nov(17, 10));
        queue.Enqueue(a);
        queue.Enqueue(b);
        Assert.Equal(a, queue.Dequeue());

        queue.Requeue(a);
        Assert.Equal([a, b], queue.Snapshot());

        // Ein später eingereihter Lauf derselben Aufgabe folgt der Regel von Enqueue: jüngerer Termin ersetzt, älterer wird übergangen.
        queue.Enqueue(Timed("0000000a", Nov(17, 8)));
        Assert.Equal([a, b], queue.Snapshot());
        var newer = Timed("0000000a", Nov(17, 11));
        queue.Enqueue(newer);
        Assert.Equal([b, newer], queue.Snapshot());

        // Auch ein von Hand gestarteter Lauf wird vorn zurückgestellt.
        var queue2 = new AutoTaskQueue();
        queue2.Enqueue(Now("0000000c"));
        queue2.Enqueue(a);
        var manual = queue2.Dequeue()!;
        queue2.Requeue(manual);
        Assert.Equal([manual, a], queue2.Snapshot());
        Assert.Throws<ArgumentNullException>(() => queue2.Requeue(null!));
    }

    [Fact]
    public void Warteschlange_nach_dem_Abholen_wieder_frei()
    {
        var queue = new AutoTaskQueue();
        queue.Enqueue(Now("0000000a"));
        Assert.Equal(Now("0000000a"), queue.Dequeue());

        queue.Enqueue(Now("0000000a"));
        queue.Enqueue(Timed("0000000a", Nov(17, 9)));

        Assert.Equal(2, queue.Count);
        Assert.Equal(Now("0000000a"), queue.Dequeue());
        Assert.Equal(Timed("0000000a", Nov(17, 9)), queue.Dequeue());
    }

    [Fact]
    public void Von_Hand_mit_Termin_teilt_den_Schluessel_nicht_mit_dem_zeitlichen()
    {
        // derselbe (TaskId, Scheduled) als „Jetzt starten“ und als zeitlicher Lauf – beide stehen darin.
        var queue = new AutoTaskQueue();
        queue.Enqueue(Timed("0000000a", Nov(17, 9)));
        queue.Enqueue(new PlannedRun("0000000a", Nov(17, 9), CatchUp: false, Manual: true));

        Assert.Equal(2, queue.Count);
        Assert.True(queue.Dequeue()!.Manual);
        Assert.False(queue.Dequeue()!.Manual);
    }

    [Fact]
    public void Warteschlange_zeigt_die_wartenden_in_der_Reihenfolge_des_Abholens()
    {
        // der Ausführer schreibt die wartenden Läufe als Datei (AutoTaskQueueFile) – in der Reihenfolge, in der
        // Dequeue sie liefert, als Kopie.
        var queue = new AutoTaskQueue();
        Assert.Empty(queue.Snapshot());

        queue.Enqueue(Timed("0000000b", Nov(17, 10)));
        queue.Enqueue(Timed("0000000a", Nov(17, 9), catchUp: true));
        queue.Enqueue(Now("0000000c"));
        queue.Enqueue(Timed("0000000a", Nov(17, 9)));   // Doppel: übergangen
        queue.Enqueue(Now("0000000a"));

        var snapshot = queue.Snapshot();
        Assert.Equal([Now("0000000c"), Now("0000000a"), Timed("0000000a", Nov(17, 9), catchUp: true), Timed("0000000b", Nov(17, 10))],
                     snapshot);

        var dequeued = new List<PlannedRun>();
        while (queue.Dequeue() is { } next) dequeued.Add(next);
        Assert.Equal(dequeued, snapshot);
        Assert.Equal(4, snapshot.Count);   // eine Kopie: das Abholen ändert sie nicht
        Assert.Empty(queue.Snapshot());
    }

    [Fact]
    public void Warteschlange_zeitlicher_Lauf_ohne_Termin_wirft()
    {
        var queue = new AutoTaskQueue();
        Assert.Throws<ArgumentException>(() => queue.Enqueue(new PlannedRun("0000000a", null, CatchUp: false, Manual: false)));
        Assert.Throws<ArgumentNullException>(() => queue.Enqueue(null!));
        Assert.Equal(0, queue.Count);
    }

    [Fact]
    public void Wartender_zeitlicher_Lauf_wird_vom_juengeren_Termin_derselben_Aufgabe_ersetzt()
    {
        // je Aufgabe wartet höchstens ein zeitlicher Lauf; der jüngere Termin gilt, ein
        // älterer wird übergangen. „Jetzt starten“ und andere Aufgaben bleiben unberührt.
        var queue = new AutoTaskQueue();
        queue.Enqueue(Timed("0000000a", Nov(17, 9)));
        queue.Enqueue(Now("0000000a"));
        queue.Enqueue(Timed("0000000b", Nov(17, 9, 30)));
        queue.Enqueue(Timed("0000000a", Nov(17, 10)));   // ersetzt 09:00
        queue.Enqueue(Timed("0000000a", Nov(17, 8)));    // älter: übergangen
        queue.Enqueue(Timed("0000000a", new DateTimeOffset(2026, 11, 17, 9, 0, 0, TimeSpan.Zero)));   // 10:00 in UTC: derselbe

        Assert.Equal(3, queue.Count);
        Assert.Equal([Now("0000000a"), Timed("0000000b", Nov(17, 9, 30)), Timed("0000000a", Nov(17, 10))], queue.Snapshot());

        // Der ersetzte Termin ist frei: nach dem Abholen nimmt die Schlange wieder jeden jüngeren Termin an.
        Assert.Equal(Now("0000000a"), queue.Dequeue());
        Assert.Equal(Timed("0000000b", Nov(17, 9, 30)), queue.Dequeue());
        Assert.Equal(Timed("0000000a", Nov(17, 10)), queue.Dequeue());
        queue.Enqueue(Timed("0000000a", Nov(17, 9)));
        Assert.Equal([Timed("0000000a", Nov(17, 9))], queue.Snapshot());
    }

    [Fact]
    public void Ersatz_behaelt_den_Nachlauf_Merker()
    {
        // Wartete ein Nachlauf (Übernahme, Aufwachen), bleibt der Lauf, der ihn ersetzt, ein Nachlauf – sonst liefe nach
        // der Übernahme für diese Aufgabe kein gekennzeichneter Nachlauf.
        var queue = new AutoTaskQueue();
        queue.Enqueue(Timed("0000000a", Nov(17, 7), catchUp: true));
        queue.Enqueue(Timed("0000000a", Nov(17, 8)));
        Assert.Equal([Timed("0000000a", Nov(17, 8), catchUp: true)], queue.Snapshot());

        // Ein später gefundener Nachlauf ersetzt einen pünktlichen und bleibt Nachlauf.
        var late = new AutoTaskQueue();
        late.Enqueue(Timed("0000000a", Nov(17, 8)));
        late.Enqueue(Timed("0000000a", Nov(17, 9), catchUp: true));
        Assert.Equal([Timed("0000000a", Nov(17, 9), catchUp: true)], late.Snapshot());

        // Zwei pünktliche: der jüngere bleibt pünktlich.
        var punctual = new AutoTaskQueue();
        punctual.Enqueue(Timed("0000000a", Nov(17, 8)));
        punctual.Enqueue(Timed("0000000a", Nov(17, 9)));
        Assert.Equal([Timed("0000000a", Nov(17, 9))], punctual.Snapshot());

        // Ein älterer Nachlauf nach einem jüngeren Termin wird übergangen, sein Merker bleibt am wartenden.
        var older = new AutoTaskQueue();
        older.Enqueue(Timed("0000000a", Nov(17, 9)));
        older.Enqueue(Timed("0000000a", Nov(17, 8), catchUp: true));
        Assert.Equal([Timed("0000000a", Nov(17, 9), catchUp: true)], older.Snapshot());
    }

    [Fact]
    public void Haengender_Lauf_von_vier_Stunden_danach_genau_ein_Lauf_der_stuendlichen_Aufgabe()
    {
        // Der Ausführer reiht jede Minute die fälligen Läufe ein, auch während ein Lauf läuft.
        // Hängt der Lauf von 08:00 bis zu seinem Zeitlimit (240 min), wartet danach genau ein Lauf: der jüngste Termin.
        using var dir = new TempDir();
        var queueFile = dir.Combine("task-runs", "queue.json");
        var berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        var hourly = new AutoTaskSchedule(ScheduleKind.EveryHours, Interval: 1, StartTime: new TimeOnly(0, 0));
        var task = AutoTaskStoreTests.Sample(schedule: hourly) with
        {
            CreatedAt = Nov(17, 7), ActiveSince = Nov(17, 7), LastScheduledRun = Nov(17, 8), MaxMinutes = AutoTask.MaxMaxMinutes,
        };
        var queue = new AutoTaskQueue();
        var lastTick = Nov(17, 8);
        for (var now = Nov(17, 8, 1); now <= Nov(17, 12); now = now.AddMinutes(1))
        {
            foreach (var run in AutoTaskPlanner.Due([task], lastTick, now, berlin))
                queue.Enqueue(run);
            lastTick = now;
            AutoTaskQueueFile.Write(queueFile, queue.Snapshot());   // wie der Ausführer nach jeder Änderung
            Assert.True(queue.Count <= 1, $"{now:HH:mm}: {queue.Count} wartende Läufe");
        }

        var expected = Timed("0000000a", Nov(17, 12));
        Assert.Equal([expected], queue.Snapshot());
        Assert.Equal([expected], AutoTaskQueueFile.Read(queueFile));   // das Fenster zeigt genau eine Zeile „wartet“

        var next = queue.Dequeue()!;
        Assert.Same(task, AutoTaskRunPolicy.Resolve(next, [task]));
        task = AutoTaskRunPolicy.AfterStart(task, next);
        Assert.Equal(Nov(17, 12), task.LastScheduledRun);
        Assert.Null(queue.Dequeue());
        Assert.Empty(AutoTaskPlanner.Due([task], lastTick, Nov(17, 12, 59), berlin));   // bis 13:00 nichts mehr
    }

    [Fact]
    public void Zuruecknehmen_wartet_kurz_auf_einen_der_nur_liest()
    {
        // Ein ausgeschalteter Ausführer öffnet „run-now“ alle 2 s zum Lesen.
        // Trifft das Zurücknehmen genau diesen Moment, ist die Anfrage nicht abgeholt – sie wird nach kurzem Warten
        // zurückgenommen (sonst bliebe der Hinweis „Kein Cockpit führt Aufgaben aus“ aus).
        using var dir = new TempDir();
        var path = AutoTaskRequest.Write(dir.Root, new AutoTaskRequest(AutoTaskRequest.RunNow, "0000000a", null, null));
        var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var release = new Thread(() =>
        {
            Thread.Sleep(150);
            reader.Dispose();
        });
        release.Start();

        var withdrawn = AutoTaskRequest.Withdraw(path, attempts: 40, delay: TimeSpan.FromMilliseconds(50));
        release.Join();

        Assert.True(withdrawn);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Zuruecknehmen_abgeholt_nur_wenn_die_Anfrage_fehlt_oder_offen_bleibt()
    {
        using var dir = new TempDir();
        Assert.False(AutoTaskRequest.Withdraw(dir.Combine("fehlt.json")));                 // abgeholt
        Assert.False(AutoTaskRequest.Withdraw(dir.Combine("gibt-es-nicht", "x.json")));    // Ordner fehlt

        var path = AutoTaskRequest.Write(dir.Root, new AutoTaskRequest(AutoTaskRequest.RunNow, "0000000a", null, null));
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))   // der Ausführer holt sie gerade ab
            Assert.False(AutoTaskRequest.Withdraw(path, attempts: 3, delay: TimeSpan.FromMilliseconds(10)));
        Assert.True(File.Exists(path));

        Assert.True(AutoTaskRequest.Withdraw(path));   // liegt frei: zurückgenommen
        Assert.False(File.Exists(path));
        Assert.Throws<ArgumentNullException>(() => AutoTaskRequest.Withdraw(null!));
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Anfragen

    private static string[] Files(string folder) =>
        Directory.Exists(folder) ? Directory.GetFiles(folder).Select(p => Path.GetFileName(p)).Order(StringComparer.Ordinal).ToArray() : [];

    private static (IReadOnlyList<AutoTaskRequest> Requests, List<string> Warnings) Take(string folder)
    {
        var warnings = new List<string>();
        var requests = AutoTaskRequest.TakeAll(folder, warnings.Add);
        return (requests, warnings);
    }

    [Fact]
    public void Anfragen_schreiben_und_abholen()
    {
        using var dir = new TempDir();
        var folder = dir.Combine("task-runs", "requests");   // fehlt noch: Write legt ihn an
        var runNow = new AutoTaskRequest(AutoTaskRequest.RunNow, "0000000a", RunId: null, Rules: null);
        var stop = new AutoTaskRequest(AutoTaskRequest.Stop, "0000000b", RunId: "20261117-080000", Rules: null);

        var first = AutoTaskRequest.Write(folder, runNow);
        var second = AutoTaskRequest.Write(folder, stop);
        File.WriteAllText(Path.Combine(folder, Guid.NewGuid().ToString("D") + ".json"), """{"kind":"run-now","taskId":""");

        Assert.Equal(folder, Path.GetDirectoryName(first));
        Assert.True(Guid.TryParseExact(Path.GetFileNameWithoutExtension(first), "D", out _));
        Assert.Equal(".json", Path.GetExtension(first));
        Assert.NotEqual(first, second);
        Assert.Equal(3, Files(folder).Length);

        var (requests, warnings) = Take(folder);

        Assert.Equal(2, requests.Count);
        Assert.Contains(runNow, requests);
        Assert.Contains(stop, requests);
        var warning = Assert.Single(warnings);
        Assert.Contains("unlesbar", warning);
        Assert.Empty(Files(folder));
        Assert.Empty(Take(folder).Requests);
    }

    [Fact]
    public void Anfrage_jeder_Art_uebersteht_die_Rundreise()
    {
        using var dir = new TempDir();
        var requests = new[]
        {
            new AutoTaskRequest(AutoTaskRequest.RunNow, "0000000a", RunId: null, Rules: null),
            new AutoTaskRequest(AutoTaskRequest.Stop, "0000000a", RunId: "20261117-080000-2", Rules: null),
            new AutoTaskRequest(AutoTaskRequest.Stop, "0000000a", RunId: null, Rules: null),
            new AutoTaskRequest(AutoTaskRequest.AllowAndRun, "0000000a", RunId: "20261117-080000",
                                Rules: ["WebFetch(domain:example.com)", "Bash(git log *)", "mcp__ä_ö__größe"]),
        };
        foreach (var request in requests)
            AutoTaskRequest.Write(dir.Root, request);

        var (taken, warnings) = Take(dir.Root);

        Assert.Empty(warnings);
        Assert.Equal(requests.Length, taken.Count);
        foreach (var request in requests)
            Assert.Contains(request, taken);   // Regeln nach Inhalt verglichen
        Assert.Empty(Files(dir.Root));
    }

    [Theory]
    [InlineData("""{"kind":"start","taskId":"0000000a"}""")]                                    // unbekannte Art
    [InlineData("""{"taskId":"0000000a"}""")]                                                   // Art fehlt
    [InlineData("""{"kind":1,"taskId":"0000000a"}""")]                                          // Art kein Text
    [InlineData("""{"kind":"run-now"}""")]                                                      // Kennung fehlt
    [InlineData("""{"kind":"run-now","taskId":"0000000A"}""")]                                  // Großbuchstaben
    [InlineData("""{"kind":"run-now","taskId":"..\\..\\x"}""")]                                 // Pfadteile
    [InlineData("""{"kind":"stop","taskId":"0000000a","runId":"..\\..\\Windows"}""")]           // Laufkennung mit Pfad
    [InlineData("""{"kind":"stop","taskId":"0000000a","runId":"20261117-080000\\.."}""")]
    [InlineData("""{"kind":"stop","taskId":"0000000a","runId":"20261117-080000-0"}""")]         // Zusatz -0
    [InlineData("""{"kind":"stop","taskId":"0000000a","runId":"20261117-080000-1"}""")]         // Zusatz -1 gibt es nicht
    [InlineData("""{"kind":"stop","taskId":"0000000a","runId":"20261117-080000-02"}""")]        // führende Null
    [InlineData("""{"kind":"stop","taskId":"0000000a","runId":"20261317-080000"}""")]           // Monat 13
    [InlineData("""{"kind":"stop","taskId":"0000000a","runId":""}""")]
    [InlineData("""{"kind":"stop","taskId":"0000000a","runId":5}""")]
    [InlineData("""{"kind":"run-now","taskId":"0000000a","rules":["Read"]}""")]                 // Regeln nur bei allow-and-run
    [InlineData("""{"kind":"stop","taskId":"0000000a","rules":[]}""")]
    [InlineData("""{"kind":"allow-and-run","taskId":"0000000a"}""")]                            // ohne Regeln
    [InlineData("""{"kind":"allow-and-run","taskId":"0000000a","rules":[]}""")]
    [InlineData("""{"kind":"allow-and-run","taskId":"0000000a","rules":["Read",""]}""")]        // leere Regel
    [InlineData("""{"kind":"allow-and-run","taskId":"0000000a","rules":["Read",7]}""")]
    [InlineData("""{"kind":"allow-and-run","taskId":"0000000a","rules":["Re\u0007ad"]}""")]    // Steuerzeichen
    [InlineData("""{"kind":"allow-and-run","taskId":"0000000a","rules":["\ud800"]}""")]         // einzelnes Ersatzzeichen
    [InlineData("""{"kind":"stop","taskId":"0000000a","runId":"\ud800"}""")]
    [InlineData("""{"kind":"allow-and-run","taskId":"0000000a","rules":"Read"}""")]
    [InlineData("""{"kind":"run-now","taskId":"0000000a","kind":"stop"}""")]                    // doppelter Schlüssel
    [InlineData("""["run-now","0000000a"]""")]                                                  // kein Objekt
    [InlineData("""{"kind":"run-now","taskId":"0000000a"} // Kommentar""")]
    [InlineData("")]
    public void Ungueltige_Anfrage_wird_mit_Warnung_geloescht(string text)
    {
        using var dir = new TempDir();
        var name = Guid.NewGuid().ToString("D");
        File.WriteAllText(Path.Combine(dir.Root, name + ".json"), text, new UTF8Encoding(false));

        var (requests, warnings) = Take(dir.Root);

        Assert.Empty(requests);
        var warning = Assert.Single(warnings);
        Assert.Contains(name, warning);
        Assert.DoesNotContain("Windows", warning);   // nie der Inhalt
        Assert.Empty(Files(dir.Root));
    }

    [Fact]
    public void Unlesbare_Bytes_und_zu_grosse_Datei_werden_geloescht()
    {
        using var dir = new TempDir();
        File.WriteAllBytes(dir.Combine("a.json"), [0x7B, 0xFF, 0xFE, 0x7D]);   // kein UTF-8
        var big = """{"kind":"allow-and-run","taskId":"0000000a","rules":["GEHEIM""" + new string('x', AutoTaskRequest.MaxBytes) + "\"]}";
        File.WriteAllText(dir.Combine("b.json"), big);

        var (requests, warnings) = Take(dir.Root);

        Assert.Empty(requests);
        Assert.Equal(2, warnings.Count);
        Assert.All(warnings, w => Assert.DoesNotContain("GEHEIM", w));
        Assert.Contains(warnings, w => w.Contains("64 KiB"));
        Assert.Empty(Files(dir.Root));
    }

    [Fact]
    public void Unbekannte_Schluessel_und_BOM_werden_uebergangen()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.Combine("fremd.json"),
                          """{"kind":"stop","taskId":"0000000a","runId":null,"rules":null,"neu":{"x":1}}""",
                          new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var (requests, warnings) = Take(dir.Root);

        Assert.Empty(warnings);
        Assert.Equal(new AutoTaskRequest(AutoTaskRequest.Stop, "0000000a", null, null), Assert.Single(requests));
    }

    [Fact]
    public void Write_lehnt_ungueltige_Anfragen_ab()
    {
        using var dir = new TempDir();
        AutoTaskRequest[] invalid =
        [
            new("start", "0000000a", null, null),
            new(AutoTaskRequest.RunNow, "../x", null, null),
            new(AutoTaskRequest.Stop, "0000000a", @"..\..\x", null),
            new(AutoTaskRequest.Stop, "0000000a", "20261117-080000", ["Read"]),
            new(AutoTaskRequest.AllowAndRun, "0000000a", null, null),
            new(AutoTaskRequest.AllowAndRun, "0000000a", null, []),
            new(AutoTaskRequest.AllowAndRun, "0000000a", null, ["Read", " "]),
            new(AutoTaskRequest.AllowAndRun, "0000000a", null, ["Re\u0007ad"]),
            new(AutoTaskRequest.AllowAndRun, "0000000a", null, ["\ud800"]),
            new(AutoTaskRequest.AllowAndRun, "0000000a", null, [new string('x', AutoTaskRequest.MaxBytes)]),   // zu groß
        ];

        foreach (var request in invalid)
            Assert.Throws<ArgumentException>(() => AutoTaskRequest.Write(dir.Root, request));
        Assert.Throws<ArgumentNullException>(() => AutoTaskRequest.Write(dir.Root, null!));
        Assert.Empty(Files(dir.Root));
    }

    [Fact]
    public void Temporaere_und_fremde_Dateien_bleiben_liegen()
    {
        using var dir = new TempDir();
        var valid = """{"kind":"run-now","taskId":"0000000a"}""";
        File.WriteAllText(dir.Combine("x.json.0123.tmp"), valid);
        File.WriteAllText(dir.Combine("y.tmp"), valid);
        File.WriteAllText(dir.Combine("z.txt"), valid);
        File.WriteAllText(dir.Combine("w.jsonx"), valid);
        Directory.CreateDirectory(dir.Combine("ordner.json"));

        var (requests, warnings) = Take(dir.Root);

        Assert.Empty(requests);
        Assert.Empty(warnings);
        Assert.Equal(["w.jsonx", "x.json.0123.tmp", "y.tmp", "z.txt"], Files(dir.Root));
        Assert.True(Directory.Exists(dir.Combine("ordner.json")));
    }

    [Fact]
    public void Gerade_entstehende_Datei_bleibt_bis_zum_naechsten_Mal()
    {
        using var dir = new TempDir();
        var path = dir.Combine(Guid.NewGuid().ToString("D") + ".json");
        var bytes = Encoding.UTF8.GetBytes("""{"kind":"run-now","taskId":"0000000a"}""");

        using (var writing = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
        {
            writing.Write(bytes, 0, 10);   // halb geschrieben, noch offen
            var (during, warningsDuring) = Take(dir.Root);
            Assert.Empty(during);
            Assert.Empty(warningsDuring);
            Assert.True(File.Exists(path));
            writing.Write(bytes, 10, bytes.Length - 10);
        }

        var (after, warnings) = Take(dir.Root);
        Assert.Empty(warnings);
        Assert.Equal(new AutoTaskRequest(AutoTaskRequest.RunNow, "0000000a", null, null), Assert.Single(after));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Abholen_mit_Filter_laesst_Abgelehntes_unberuehrt_liegen()
    {
        // ein ausgeschalteter Ausführer holt nur „stop“ ab; run-now bleibt als Datei liegen (nicht als unlesbar gelöscht).
        using var dir = new TempDir();
        var runNow = AutoTaskRequest.Write(dir.Root, new AutoTaskRequest(AutoTaskRequest.RunNow, "0000000a", null, null));
        AutoTaskRequest.Write(dir.Root, new AutoTaskRequest(AutoTaskRequest.Stop, "0000000a", "20261117-080000", null));
        var garbage = Path.Combine(dir.Root, Guid.NewGuid().ToString("D") + ".json");
        File.WriteAllText(garbage, "kein json");

        var warnings = new List<string>();
        var taken = AutoTaskRequest.TakeAll(dir.Root, warnings.Add, kind => kind == AutoTaskRequest.Stop);
        Assert.Equal(AutoTaskRequest.Stop, Assert.Single(taken).Kind);
        Assert.True(File.Exists(runNow));
        Assert.False(File.Exists(garbage));   // Unlesbares wird weiter gelöscht
        Assert.Single(warnings);

        Assert.Equal(AutoTaskRequest.RunNow, Assert.Single(AutoTaskRequest.TakeAll(dir.Root)).Kind);   // ohne Filter: alles
        Assert.False(File.Exists(runNow));
    }

    [Fact]
    public void Fehlender_Ordner_leer()
    {
        using var dir = new TempDir();
        var (requests, warnings) = Take(dir.Combine("gibt-es-nicht"));
        Assert.Empty(requests);
        Assert.Empty(warnings);
        Assert.Empty(AutoTaskRequest.TakeAll(dir.Combine("gibt-es-nicht")));   // ohne Warnungsempfänger
    }

    [Fact]
    public void Write_schreibt_atomar_ohne_Reste()
    {
        using var dir = new TempDir();
        var path = AutoTaskRequest.Write(dir.Root, new AutoTaskRequest(AutoTaskRequest.AllowAndRun, "0000000a", null, ["Read"]));

        Assert.Equal([Path.GetFileName(path)], Files(dir.Root));
        var text = File.ReadAllText(path);
        Assert.Contains("\"kind\": \"allow-and-run\"", text);
        Assert.DoesNotContain("runId", text);   // nicht gesetzt: nicht geschrieben
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Erlauben mit „Automatisch“: eigene Art statt eines neuen Felds

    private static readonly string AllowAndRun140 = """
        {
          "kind": "allow-and-run",
          "taskId": "0000000a",
          "runId": "20261117-080000",
          "rules": [
            "Read",
            "mcp__ä_ö__größe"
          ]
        }
        """.ReplaceLineEndings("\r\n");

    [Fact]
    public void Erlauben_ohne_Modus_bleibt_wie_1_4_0()
    {
        // Schutztest, vorher grün: ohne Modus dieselbe Datei wie 1.4.0, Byte für Byte; ohne Regeln wirft Write wie bisher.
        using var dir = new TempDir();
        var request = AutoTaskRequest.Allow("0000000a", "20261117-080000", ["Read", "mcp__ä_ö__größe"], null);
        Assert.Equal(new AutoTaskRequest(AutoTaskRequest.AllowAndRun, "0000000a", "20261117-080000", ["Read", "mcp__ä_ö__größe"]), request);
        Assert.Null(request.Approval);
        var path = AutoTaskRequest.Write(dir.Root, request);
        Assert.Equal(new UTF8Encoding(false).GetBytes(AllowAndRun140), File.ReadAllBytes(path));
        Assert.Equal(request, Assert.Single(Take(dir.Root).Requests));

        Assert.Throws<ArgumentException>(() => AutoTaskRequest.Write(dir.Root, AutoTaskRequest.Allow("0000000a", null, [], null)));
        Assert.Empty(Files(dir.Root));
    }

    [Fact]
    public void Erlauben_mit_Automatisch_hat_eigene_Art()
    {
        using var dir = new TempDir();
        // Mit Regel: eigene Art, kein Feld „approval“ (ein Ausführer 1.4.0 übergeht unbekannte Schlüssel, löscht aber eine
        // unbekannte Art – er übernimmt nie Regeln ohne den Modus).
        var withRule = AutoTaskRequest.Allow("0000000a", "20261117-080000", ["Read"], ApprovalMode.Auto);
        var text = File.ReadAllText(AutoTaskRequest.Write(dir.Root, withRule));
        Assert.Contains("\"kind\": \"allow-auto-and-run\"", text);
        Assert.DoesNotContain("approval", text);
        Assert.Equal(AutoTaskRequest.AllowAutoAndRun, withRule.Kind);
        Assert.Equal(ApprovalMode.Auto, withRule.Approval);
        var taken = Assert.Single(Take(dir.Root).Requests);
        Assert.Equal(withRule, taken);
        Assert.Equal(ApprovalMode.Auto, taken.Approval);

        // Ohne Regel: nur der Modus; „rules“ steht als leere Liste in der Datei.
        var modeOnly = AutoTaskRequest.Allow("0000000a", "20261117-080000", [], ApprovalMode.Auto);
        text = File.ReadAllText(AutoTaskRequest.Write(dir.Root, modeOnly));
        Assert.Contains("\"kind\": \"allow-auto-and-run\"", text);
        Assert.Contains("\"rules\": []", text);
        Assert.DoesNotContain("approval", text);
        var (requests, warnings) = Take(dir.Root);
        Assert.Empty(warnings);
        taken = Assert.Single(requests);
        Assert.Equal(modeOnly, taken);
        Assert.Equal(ApprovalMode.Auto, taken.Approval);
        Assert.Empty(taken.Rules!);
        Assert.Empty(Files(dir.Root));

        // Von Hand mit fremdem Feld „approval“: übergangen, die Art entscheidet.
        File.WriteAllText(dir.Combine(Guid.NewGuid().ToString("D") + ".json"),
                          """{"kind":"allow-auto-and-run","taskId":"0000000a","rules":[],"approval":"default"}""", new UTF8Encoding(false));
        Assert.Equal(ApprovalMode.Auto, Assert.Single(Take(dir.Root).Requests).Approval);

        // Ausgeschalteter Ausführer: die gültige Anfrage bleibt unberührt liegen.
        var waiting = AutoTaskRequest.Write(dir.Root, modeOnly);
        var refusedWarnings = new List<string>();
        Assert.Empty(AutoTaskRequest.TakeAll(dir.Root, refusedWarnings.Add, kind => AutoTaskRunPolicy.TakesRequest(kind, enabled: false)));
        Assert.Empty(refusedWarnings);
        Assert.True(File.Exists(waiting));
        Assert.Equal(modeOnly, Assert.Single(Take(dir.Root).Requests));

        // Von Hand ungültig: gelöscht mit Warnung (nur der Dateiname).
        foreach (var bad in new[]
                 {
                     """{"kind":"allow-auto-and-run","taskId":"0000000a"}""",                         // ohne „rules“
                     """{"kind":"allow-auto-and-run","taskId":"0000000a","rules":null}""",            // null gilt als fehlend
                     """{"kind":"allow-auto-and-run","taskId":"0000000a","rules":["Read",""]}""",     // leere Regel
                     """{"kind":"allow-auto-and-run","taskId":"0000000a","rules":[" "]}""",
                     """{"kind":"allow-auto-and-run","taskId":"0000000a","rules":["Re\u0007ad"]}""",  // Steuerzeichen
                     """{"kind":"allow-auto-and-run","taskId":"0000000a","rules":["\ud800"]}""",      // einzelnes Ersatzzeichen
                     """{"kind":"allow-auto-and-run","taskId":"0000000a","rules":"Read"}""",
                     """{"kind":"allow-auto-and-run","taskId":"0000000A","rules":[]}""",
                     """{"kind":"allow-auto-and-run","taskId":"0000000a","runId":"..\\x","rules":[]}""",
                 })
        {
            var name = Guid.NewGuid().ToString("D");
            File.WriteAllText(dir.Combine(name + ".json"), bad, new UTF8Encoding(false));
            var (none, badWarnings) = Take(dir.Root);
            Assert.Empty(none);
            Assert.Contains(name, Assert.Single(badWarnings));
            Assert.Empty(Files(dir.Root));
        }

        // Write lehnt dieselben Fälle ab.
        Assert.Throws<ArgumentException>(() => AutoTaskRequest.Write(dir.Root, new AutoTaskRequest(AutoTaskRequest.AllowAutoAndRun, "0000000a", null, null)));
        Assert.Throws<ArgumentException>(() => AutoTaskRequest.Write(dir.Root, AutoTaskRequest.Allow("0000000a", null, [" "], ApprovalMode.Auto)));
        Assert.Throws<ArgumentException>(() => AutoTaskRequest.Write(dir.Root, AutoTaskRequest.Allow("0000000a", null, ["Re\u0007ad"], ApprovalMode.Auto)));
        Assert.Empty(Files(dir.Root));
    }

    [Fact]
    public void Erlauben_nur_ohne_Modus_oder_mit_Automatisch()
    {
        // Allow kennt nur „Automatisch“ (eigene Art) oder keinen Modus (allow-and-run); jeder andere Modus wirft.
        foreach (var mode in new[] { ApprovalMode.Inherit, ApprovalMode.Default, ApprovalMode.AcceptEdits, (ApprovalMode)99 })
            Assert.Throws<ArgumentOutOfRangeException>(() => AutoTaskRequest.Allow("0000000a", null, ["Read"], mode));
        Assert.Throws<ArgumentNullException>(() => AutoTaskRequest.Allow(null!, null, ["Read"], null));
        Assert.Throws<ArgumentNullException>(() => AutoTaskRequest.Allow("0000000a", null, null!, ApprovalMode.Auto));

        // Nur die neue Art trägt einen Modus.
        Assert.Null(new AutoTaskRequest(AutoTaskRequest.RunNow, "0000000a", null, null).Approval);
        Assert.Null(new AutoTaskRequest(AutoTaskRequest.Stop, "0000000a", null, null).Approval);
        Assert.Null(new AutoTaskRequest(AutoTaskRequest.AllowAndRun, "0000000a", null, ["Read"]).Approval);
        Assert.Equal(ApprovalMode.Auto, new AutoTaskRequest(AutoTaskRequest.AllowAutoAndRun, "0000000a", null, []).Approval);
    }

    [Fact]
    public void Laufkennungen_nach_der_Form_der_Laufordner()
    {
        Assert.True(AutoTaskRunFolders.IsRunId("20261117-080000"));
        Assert.True(AutoTaskRunFolders.IsRunId("20261117-080000-2"));
        Assert.True(AutoTaskRunFolders.IsRunId("20261117-080000-10"));
        Assert.False(AutoTaskRunFolders.IsRunId(null));
        Assert.False(AutoTaskRunFolders.IsRunId(""));
        Assert.False(AutoTaskRunFolders.IsRunId("20261117-080000-1"));
        Assert.False(AutoTaskRunFolders.IsRunId("20261117-246000"));
        Assert.False(AutoTaskRunFolders.IsRunId(@"20261117-080000\.."));
        Assert.False(AutoTaskRunFolders.IsRunId(" 20261117-080000"));
    }
}
