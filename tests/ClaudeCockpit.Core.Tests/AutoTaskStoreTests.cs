// AutoTaskStoreTests.cs – Aufgabe (AutoTask) und Aufgaben-Datei tasks.json unter einem benannten Mutex (AutoTaskStore)
// Stand: 2026-12-17
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json.Nodes;
using ClaudeCockpit.Core.AutoTasks;
using Xunit;
using static System.DayOfWeek;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskStoreTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 17, 9, 0, 0, TimeSpan.FromHours(1));
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(100);
    private static readonly DateOnly Day = new(2026, 11, 17);

    /// <summary>Eigener Mutex je Test, damit kein Test ein laufendes Cockpit oder einen anderen Test trifft.</summary>
    private static string NewMutexName() => @"Local\ClaudeCockpit.Tests.AutoTasks." + Guid.NewGuid().ToString("N");

    private static TimeOnly H(int hour, int minute = 0) => new(hour, minute);

    private static readonly AutoTaskSchedule Daily15 = new(ScheduleKind.Daily, Times: [H(15)]);

    /// <summary>Gültige Aufgabe mit festen Werten; jeder Test ändert nur, was er braucht.</summary>
    internal static AutoTask Sample(string id = "0000000a", string name = "Nachrichten", AutoTaskSchedule? schedule = null) => new(
        id, name, "Fasse die Nachrichten von heute zusammen.", @"C:\Projekte\Beispiel", schedule ?? Daily15,
        Model: null, Effort: null, ApprovalMode.Inherit, AllowedTools: [], MaxBudgetUsd: null,
        MaxMinutes: AutoTask.DefaultMaxMinutes, ToastOnDone: false, Active: true, CreatedAt: T0, ActiveSince: T0,
        LastScheduledRun: null);

    /// <summary>Der JSON-Eintrag einer Aufgabe, wie der Store ihn schreibt (über eine eigene Datei).</summary>
    private static JsonObject JsonOf(AutoTask task)
    {
        using var dir = new TempDir();
        var path = dir.Combine("eine.json");
        Assert.NotNull(AutoTaskStore.Update(path, _ => [task], Wait, NewMutexName()));
        return JsonNode.Parse(File.ReadAllText(path))!["tasks"]![0]!.DeepClone().AsObject();
    }

    /// <summary>Datei <c>{"version":1,"tasks":[…]}</c> aus fertigen Einträgen (kompakt, wie von Hand bearbeitet).</summary>
    private static string FileText(params string[] entries) => """{"version":1,"tasks":[""" + string.Join(",", entries) + "]}";

    private static string Compact(JsonNode node) => node.ToJsonString();

    private static string[] TmpFiles(TempDir dir) => Directory.GetFiles(dir.Root, "*.tmp", SearchOption.AllDirectories);

    // -----------------------------------------------------------------------------------------------------------------
    // Schreiben und Lesen

    [Fact]
    public void Schreiben_und_Lesen_ergibt_dieselben_Aufgaben()
    {
        using var dir = new TempDir();
        var path = dir.Combine("ClaudeCockpit", "tasks.json");   // Ordner fehlt noch
        var summer = new DateTimeOffset(2026, 7, 1, 10, 30, 15, 250, TimeSpan.FromHours(2));
        AutoTaskSchedule[] schedules =
        [
            new(ScheduleKind.EveryHours, 4, StartDate: Day, StartTime: H(8)),
            new(ScheduleKind.Daily, Times: [H(9), H(15)]),
            new(ScheduleKind.EveryDays, 2, Times: [H(15)], StartDate: Day),
            new(ScheduleKind.Weekdays, Days: [Monday, Wednesday, Friday], Times: [H(15)]),
            new(ScheduleKind.EveryWeeks, 2, Days: [Monday, Sunday], Times: [H(9, 30)], StartDate: Day),
            new(ScheduleKind.Monthly, DayOfMonth: 0, Times: [H(18)]),
            new(ScheduleKind.Once, OnceAt: new DateTime(2026, 11, 20, 15, 0, 0)),
            new(ScheduleKind.Cron, Cron: "0 15 * * 1-5"),
            new(ScheduleKind.Manual),
        ];
        ApprovalMode[] approvals = [ApprovalMode.Inherit, ApprovalMode.Default, ApprovalMode.AcceptEdits, ApprovalMode.Auto];
        var tasks = schedules.Select((s, i) =>
        {
            Assert.Null(s.Validate());
            return Sample($"{i + 1:x8}", $"Aufgabe {i + 1}", s) with
            {
                Prompt = $"Sag \"hallo\" & <prüfe> {i}%\nzweite Zeile – Grüße",
                Folder = $@"D:\Projekte\Größe {i}",
                Model = i % 2 == 0 ? "sonnet" : null,
                Effort = i % 3 == 0 ? "low" : null,
                Approval = approvals[i % approvals.Length],
                AllowedTools = i % 2 == 0 ? ["WebSearch", "WebFetch(domain:example.com)", "Bash(git log *)"] : [],
                MaxBudgetUsd = i % 2 == 1 ? 0.5m + i : null,
                MaxMinutes = 5 + i * 20,
                ToastOnDone = i % 2 == 1,
                Active = i != 4,
                CreatedAt = i == 3 ? summer : T0.AddDays(-i),
                ActiveSince = T0.AddHours(i),
                LastScheduledRun = i % 3 == 1 ? T0.AddMinutes(i) : null,
            };
        }).ToArray();

        var written = AutoTaskStore.Update(path, _ => tasks, Wait, NewMutexName());

        Assert.NotNull(written);
        Assert.False(written.Unreadable);
        Assert.Empty(written.Warnings);
        Assert.Equal(tasks, written.Tasks);
        var read = AutoTaskStore.Read(path);
        Assert.False(read.Unreadable);
        Assert.Empty(read.Warnings);
        Assert.Equal(tasks, read.Tasks);
        // DateTimeOffset vergleicht nur den Zeitpunkt; der Offset bleibt trotzdem erhalten.
        Assert.Equal(TimeSpan.FromHours(2), read.Tasks[3].CreatedAt.Offset);
        Assert.Equal(summer.Ticks, read.Tasks[3].CreatedAt.Ticks);
        Assert.Empty(TmpFiles(dir));
        Assert.Equal((byte)'{', File.ReadAllBytes(path)[0]);   // ohne BOM

        // Form der Datei.
        var root = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.Equal(1, (int)root["version"]!);
        var items = root["tasks"]!.AsArray();
        Assert.Equal(9, items.Count);
        Assert.Equal("00000001", (string)items[0]!["id"]!);
        Assert.Equal("everyHours", (string)items[0]!["schedule"]!["kind"]!);
        Assert.Equal("08:00", (string)items[0]!["schedule"]!["startTime"]!);
        Assert.Equal("2026-11-17", (string)items[0]!["schedule"]!["startDate"]!);
        Assert.Equal("inherit", (string)items[0]!["approval"]!);
        Assert.Equal("2026-11-17T09:00:00+01:00", (string)items[0]!["createdAt"]!);
        Assert.Equal(["09:00", "15:00"], items[1]!["schedule"]!["times"]!.AsArray().Select(t => (string)t!));
        Assert.Equal("default", (string)items[1]!["approval"]!);
        Assert.Equal("acceptEdits", (string)items[2]!["approval"]!);
        Assert.Equal("auto", (string)items[3]!["approval"]!);
        Assert.Equal([1, 3, 5], items[3]!["schedule"]!["days"]!.AsArray().Select(d => (int)d!));
        Assert.Equal("2026-07-01T10:30:15.25+02:00", (string)items[3]!["createdAt"]!);
        Assert.Equal([1, 0], items[4]!["schedule"]!["days"]!.AsArray().Select(d => (int)d!));   // 0 = Sonntag
        Assert.Equal(0, (int)items[5]!["schedule"]!["dayOfMonth"]!);
        Assert.Equal("2026-11-20T15:00", (string)items[6]!["schedule"]!["onceAt"]!);
        Assert.Equal("0 15 * * 1-5", (string)items[7]!["schedule"]!["cron"]!);
        Assert.Equal("manual", (string)items[8]!["schedule"]!["kind"]!);
        Assert.Equal(1.5m, (decimal)items[1]!["maxBudgetUsd"]!);
        Assert.Null(items[0]!["maxBudgetUsd"]);
        Assert.Null(items[0]!["lastScheduledRun"]);
        Assert.Equal(["WebSearch", "WebFetch(domain:example.com)", "Bash(git log *)"],
                     items[0]!["allowedTools"]!.AsArray().Select(t => (string)t!));
        Assert.Contains("Größe", File.ReadAllText(path));   // Umlaute roh, nicht als \u-Escape
    }

    [Fact]
    public void Fehlende_Datei_ist_leer_und_lesbar()
    {
        using var dir = new TempDir();

        foreach (var path in new[] { dir.Combine("tasks.json"), dir.Combine("fehlt", "tasks.json") })
        {
            var file = AutoTaskStore.Read(path);
            Assert.Empty(file.Tasks);
            Assert.Empty(file.Warnings);
            Assert.False(file.Unreadable);
        }
        Assert.Empty(Directory.GetFileSystemEntries(dir.Root));   // Lesen legt nichts an
        Assert.Throws<ArgumentNullException>(() => AutoTaskStore.Read(null!));

        // Update auf einer fehlenden Datei bekommt eine leere Liste und legt Datei samt Ordner an.
        var target = dir.Combine("neu", "tasks.json");
        IReadOnlyList<AutoTask>? seen = null;
        var result = AutoTaskStore.Update(target, list => { seen = list; return [.. list, Sample()]; }, Wait, NewMutexName());
        Assert.NotNull(seen);
        Assert.Empty(seen);
        Assert.Equal([Sample()], result!.Tasks);
        Assert.Equal([Sample()], AutoTaskStore.Read(target).Tasks);
    }

    [Fact]
    public void Unlesbarer_Eintrag_bleibt_beim_Schreiben_erhalten()
    {
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        var good = JsonOf(Sample("0000000a", "Gut"));
        var broken = JsonOf(Sample("0000000b", "Kaputt"));
        broken["schedule"] = new JsonObject { ["kind"] = "daily", ["interval"] = 1, ["times"] = new JsonArray("09:00", "09:30") };
        var brokenText = Compact(broken);
        File.WriteAllText(path, FileText(Compact(good), brokenText));

        var read = AutoTaskStore.Read(path);
        Assert.False(read.Unreadable);
        Assert.Equal([Sample("0000000a", "Gut")], read.Tasks);
        var warning = Assert.Single(read.Warnings);
        Assert.Contains("2", warning);                          // nennt den Eintrag
        Assert.DoesNotContain("Kaputt", warning);               // keine Inhalte der Aufgabe (Protokoll)

        var added = Sample("0000000c", "Neu");
        var updated = AutoTaskStore.Update(path, list => [.. list, added], Wait, NewMutexName());

        Assert.NotNull(updated);
        Assert.Equal([Sample("0000000a", "Gut"), added], updated.Tasks);
        Assert.Single(updated.Warnings);
        var text = File.ReadAllText(path);
        Assert.Contains(brokenText, text);                       // Zeichen für Zeichen unverändert
        var items = JsonNode.Parse(text)!["tasks"]!.AsArray();
        Assert.Equal(3, items.Count);
        Assert.Contains(items, item => JsonNode.DeepEquals(item, broken));
        var again = AutoTaskStore.Read(path);
        Assert.Equal([Sample("0000000a", "Gut"), added], again.Tasks);
        Assert.Single(again.Warnings);

        // Auch wenn die lesbare Aufgabe gelöscht wird, bleibt der unlesbare Eintrag.
        Assert.NotNull(AutoTaskStore.Update(path, _ => [], Wait, NewMutexName()));
        Assert.Contains(brokenText, File.ReadAllText(path));
        Assert.Empty(AutoTaskStore.Read(path).Tasks);
    }

    [Fact]
    public void Ungueltiger_Takt_ist_unlesbarer_Eintrag()
    {
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        var good = Compact(JsonOf(Sample("0000000a")));

        JsonObject With(string id, Action<JsonObject> change)
        {
            var node = JsonOf(Sample(id));
            change(node);
            return node;
        }

        JsonObject[] broken =
        [
            // Takt besteht Validate nicht: Abstand unter 60 min, n außerhalb 1–24, Art unbekannt.
            With("00000001", n => n["schedule"] = new JsonObject { ["kind"] = "daily", ["times"] = new JsonArray("09:00", "09:30") }),
            With("00000002", n => n["schedule"] = new JsonObject { ["kind"] = "everyHours", ["interval"] = 25, ["startTime"] = "08:00" }),
            With("00000003", n => n["schedule"] = new JsonObject { ["kind"] = "hourly" }),
            With("00000004", n => n["schedule"] = new JsonObject { ["kind"] = "weekdays", ["days"] = new JsonArray(7), ["times"] = new JsonArray("09:00") }),
            With("00000005", n => n["schedule"] = new JsonObject { ["kind"] = "daily", ["times"] = new JsonArray("9 Uhr") }),
            // Datumswerte außerhalb der Jahre 2000–9000.
            With("00000006", n => n["schedule"] = new JsonObject { ["kind"] = "once", ["onceAt"] = "9999-12-31T23:59" }),
            With("00000007", n => n["schedule"] = new JsonObject { ["kind"] = "everyDays", ["interval"] = 2, ["times"] = new JsonArray("09:00"), ["startDate"] = "1999-12-31" }),
            With("00000008", n => n["createdAt"] = "1999-12-31T23:00:00+01:00"),
            With("00000009", n => n["activeSince"] = "9001-01-01T00:00:00+00:00"),
            With("0000000b", n => n["lastScheduledRun"] = "0001-01-01T00:00:00+00:00"),
            // Zeitpunkt ohne Offset.
            With("0000000c", n => n["createdAt"] = "2026-11-17T09:00:00"),
        ];
        File.WriteAllText(path, FileText([good, .. broken.Select(Compact)]));

        var read = AutoTaskStore.Read(path);

        Assert.False(read.Unreadable);
        Assert.Equal([Sample("0000000a")], read.Tasks);
        Assert.Equal(broken.Length, read.Warnings.Count);
        Assert.Contains(read.Warnings, w => w.Contains("Zwischen zwei Terminen muss mindestens 1 Stunde liegen"));   // Satz von Validate
        var updated = AutoTaskStore.Update(path, list => list, Wait, NewMutexName());
        Assert.NotNull(updated);
        var text = File.ReadAllText(path);
        foreach (var node in broken) Assert.Contains(Compact(node), text);
    }

    [Fact]
    public void Warnung_ist_kurz_und_ohne_Steuerzeichen()
    {
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        var entries = new List<string>();
        foreach (var (cron, i) in new[] { new string('x', 5000) + " * * * *", "a\u0001b\u007f\n * * * *" }.Select((c, i) => (c, i)))
        {
            var node = JsonOf(Sample($"0000000{i}"));
            node["schedule"] = new JsonObject { ["kind"] = "cron", ["cron"] = cron };
            entries.Add(Compact(node));
        }
        File.WriteAllText(path, FileText([.. entries]));

        var read = AutoTaskStore.Read(path);

        Assert.Empty(read.Tasks);
        Assert.Equal(2, read.Warnings.Count);
        foreach (var warning in read.Warnings)
        {
            Assert.True(warning.Length < 300, warning.Length.ToString());
            Assert.DoesNotContain(warning, c => char.IsControl(c));
        }
        Assert.EndsWith("…", read.Warnings[0]);
    }

    [Fact]
    public void Kennung_nur_aus_acht_Hexzeichen_und_eindeutig()
    {
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        string[] ids = ["0000000a", @"..\..\x", "ABCDEF12", "abc", "0000000a1", "0000000a"];   // die letzte doppelt
        var template = JsonOf(Sample("0000000f"));
        string Entry(string id)
        {
            var node = template.DeepClone().AsObject();
            node["id"] = id;
            return Compact(node);
        }
        File.WriteAllText(path, FileText(ids.Select(Entry).ToArray()));

        var read = AutoTaskStore.Read(path);

        Assert.Equal(["0000000a"], read.Tasks.Select(t => t.Id));
        Assert.Equal(5, read.Warnings.Count);
        Assert.True(AutoTask.IsValidId("0123abcd"));
        Assert.False(AutoTask.IsValidId("0123ABCD"));
        Assert.False(AutoTask.IsValidId(null));
        for (var i = 0; i < 20; i++) Assert.True(AutoTask.IsValidId(AutoTask.NewId()));
        Assert.NotEqual(AutoTask.NewId(), AutoTask.NewId());
    }

    [Fact]
    public void Unlesbare_Datei_wird_nie_ueberschrieben()
    {
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        var good = Compact(JsonOf(Sample()));
        byte[] notUtf8 = [.. Encoding.UTF8.GetBytes("{\"version\":1,\"tasks\":[{\"name\":\""), 0xFF, 0xFE, .. Encoding.UTF8.GetBytes("\"}]}")];
        var cases = new List<byte[]>
        {
            Encoding.UTF8.GetBytes("{kaputt"),
            Array.Empty<byte>(),
            Encoding.UTF8.GetBytes("[1,2]"),
            Encoding.UTF8.GetBytes("""{"version":1}"""),
            Encoding.UTF8.GetBytes("""{"version":1,"tasks":{}}"""),
            Encoding.UTF8.GetBytes("""{"version":1,"version":1,"tasks":[]}"""),                  // doppelter Schlüssel
            Encoding.UTF8.GetBytes("""{"version":1,"tasks":[]} // Kommentar"""),
            Encoding.UTF8.GetBytes("""{"version":1,"tasks":[],"\ud800":1}"""),                  // Schlüssel mit einzelnem Ersatzzeichen
            Encoding.UTF8.GetBytes("""{"version":1,"tasks":[{"\ud800":1}]}"""),
            notUtf8,                                                                              // kein UTF-8
            Encoding.UTF8.GetBytes(FileText(good) + new string(' ', 1024 * 1024)),                // über 1 MiB
        };

        foreach (var bytes in cases)
        {
            File.WriteAllBytes(path, bytes);
            var read = AutoTaskStore.Read(path);
            Assert.True(read.Unreadable);
            Assert.Empty(read.Tasks);
            Assert.NotEmpty(read.Warnings);

            var called = false;
            Assert.Null(AutoTaskStore.Update(path, l => { called = true; return [.. l, Sample()]; }, Wait, NewMutexName()));
            Assert.False(called);
            Assert.Equal(bytes, File.ReadAllBytes(path));
        }

        // Grenze 1 MiB: genau 1 MiB wird gelesen.
        var exact = FileText(good);
        File.WriteAllText(path, exact + new string(' ', 1024 * 1024 - exact.Length));
        Assert.False(AutoTaskStore.Read(path).Unreadable);

        // Gesperrt: nicht lesbar, nichts geschrieben.
        File.WriteAllText(path, FileText(good));
        var before = File.ReadAllBytes(path);
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.True(AutoTaskStore.Read(path).Unreadable);
            Assert.Null(AutoTaskStore.Update(path, l => [], Wait, NewMutexName()));
        }
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Empty(TmpFiles(dir));

        // Mit BOM: lesbar.
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(FileText(good))]);
        Assert.Equal([Sample()], AutoTaskStore.Read(path).Tasks);
    }

    [Fact]
    public void Unbekannte_Version_ist_unlesbar()
    {
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        var good = Compact(JsonOf(Sample()));

        foreach (var version in new[] { "2", "0", "\"1\"", "1.5", "null" })
        {
            var text = $$"""{"version":{{version}},"tasks":[{{good}}]}""";
            File.WriteAllText(path, text);
            var read = AutoTaskStore.Read(path);
            Assert.True(read.Unreadable);
            Assert.Empty(read.Tasks);
            Assert.NotEmpty(read.Warnings);
            Assert.Null(AutoTaskStore.Update(path, l => l, Wait, NewMutexName()));
            Assert.Equal(text, File.ReadAllText(path));
        }

        File.WriteAllText(path, $$"""{"tasks":[{{good}}]}""");   // ohne Version
        Assert.True(AutoTaskStore.Read(path).Unreadable);
    }

    [Fact]
    public void Fehlendes_activeSince_gilt_ab_createdAt()
    {
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        var created = new DateTimeOffset(2026, 11, 1, 8, 0, 0, TimeSpan.FromHours(1));
        var missing = JsonOf(Sample("0000000a") with { CreatedAt = created, ActiveSince = T0 });
        Assert.True(missing.Remove("activeSince"));
        var nulled = JsonOf(Sample("0000000b") with { CreatedAt = created, ActiveSince = T0 });
        nulled["activeSince"] = null;
        File.WriteAllText(path, FileText(Compact(missing), Compact(nulled)));

        var read = AutoTaskStore.Read(path);

        Assert.Empty(read.Warnings);
        Assert.All(read.Tasks, t =>
        {
            Assert.Equal(created, t.ActiveSince);
            Assert.Equal(created.Offset, t.ActiveSince.Offset);
        });
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Anlage, Fortsetzen, Änderung (ActiveSince)

    [Fact]
    public void Neue_Aufgabe_bekommt_Anlagezeit()
    {
        var now = T0.AddDays(3);
        var edited = Sample("", "Neu") with
        {
            CreatedAt = T0.AddYears(-1), ActiveSince = T0.AddYears(-1), LastScheduledRun = T0,
        };

        var saved = AutoTask.ForSave(null, edited, now);

        Assert.True(AutoTask.IsValidId(saved.Id));
        Assert.Equal(now, saved.CreatedAt);
        Assert.Equal(now, saved.ActiveSince);
        Assert.Null(saved.LastScheduledRun);
        Assert.Equal(edited with { Id = saved.Id, CreatedAt = now, ActiveSince = now, LastScheduledRun = null }, saved);

        // Eine Kennung aus der Seite gilt bei einer neuen Aufgabe nicht.
        Assert.NotEqual("0000000a", AutoTask.ForSave(null, Sample("0000000a"), now).Id);
    }

    [Fact]
    public void Fortsetzen_setzt_ActiveSince()
    {
        var task = Sample();
        var t1 = T0.AddHours(1);
        var t2 = T0.AddHours(5);

        var paused = task.WithActive(false, t1);
        Assert.False(paused.Active);
        Assert.Equal(T0, paused.ActiveSince);                  // Pausieren ändert ActiveSince nicht

        var resumed = paused.WithActive(true, t2);
        Assert.True(resumed.Active);
        Assert.Equal(t2, resumed.ActiveSince);
        Assert.Equal(task with { ActiveSince = t2 }, resumed);

        Assert.Equal(resumed, resumed.WithActive(true, t2.AddHours(1)));   // schon aktiv: unverändert
        Assert.Equal(paused, paused.WithActive(false, t2));
    }

    [Fact]
    public void Neuer_Takt_setzt_ActiveSince_gleicher_behaelt_ihn()
    {
        var previous = Sample("0000000a") with
        {
            Schedule = new AutoTaskSchedule(ScheduleKind.Weekdays, Days: [Monday, Friday], Times: [H(9)]),
            CreatedAt = T0, ActiveSince = T0.AddHours(1), LastScheduledRun = T0.AddHours(2),
        };
        var now = T0.AddDays(1);

        // Gleicher Takt als neues Objekt (Listen neu angelegt): Record-Gleichheit.
        var sameSchedule = new AutoTaskSchedule(ScheduleKind.Weekdays, Days: new List<DayOfWeek> { Monday, Friday }, Times: new List<TimeOnly> { H(9) });
        var edited = previous with
        {
            Id = "", Name = "Umbenannt", Schedule = sameSchedule, CreatedAt = now, ActiveSince = now, LastScheduledRun = null,
        };
        var kept = AutoTask.ForSave(previous, edited, now);
        Assert.Equal("0000000a", kept.Id);
        Assert.Equal("Umbenannt", kept.Name);
        Assert.Equal(T0, kept.CreatedAt);
        Assert.Equal(T0.AddHours(1), kept.ActiveSince);
        Assert.Equal(T0.AddHours(2), kept.LastScheduledRun);

        var changed = AutoTask.ForSave(previous, edited with { Schedule = Daily15 }, now);
        Assert.Equal("0000000a", changed.Id);
        Assert.Equal(T0, changed.CreatedAt);
        Assert.Equal(now, changed.ActiveSince);
        Assert.Equal(T0.AddHours(2), changed.LastScheduledRun);
        Assert.Equal(Daily15, changed.Schedule);
    }

    [Fact]
    public void Aktivieren_beim_Speichern_setzt_ActiveSince()
    {
        // Eigene Entscheidung: Schaltet das Formular eine pausierte Aufgabe wieder an, ist das ein
        // „Fortsetzen“ – sonst liefe nach dem Speichern ein Nachlauf aus der Pause.
        var previous = Sample() with { Active = false, ActiveSince = T0 };
        var now = T0.AddDays(2);

        Assert.Equal(now, AutoTask.ForSave(previous, previous with { Active = true }, now).ActiveSince);
        Assert.Equal(T0, AutoTask.ForSave(previous, previous with { Name = "x" }, now).ActiveSince);
        Assert.Equal(T0, AutoTask.ForSave(Sample(), Sample() with { Active = false }, now).ActiveSince);
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Mutex

    [Fact]
    public void Gleichzeitige_Updates_verlieren_keine_Aufgabe()
    {
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        var mutex = NewMutexName();
        using var start = new Barrier(2);
        var errors = new ConcurrentQueue<Exception>();
        var failed = 0;

        Thread Worker(char prefix) => new(() =>
        {
            try
            {
                if (!start.SignalAndWait(Wait)) throw new TimeoutException("Barriere");
                for (var i = 0; i < 10; i++)
                {
                    var task = Sample($"{prefix}{i:x7}", $"{prefix}{i}");
                    if (AutoTaskStore.Update(path, list => [.. list, task], Wait, mutex) is null)
                        Interlocked.Increment(ref failed);
                }
            }
            catch (Exception e)
            {
                errors.Enqueue(e);
            }
        });

        var a = Worker('a');
        var b = Worker('b');
        a.Start();
        b.Start();
        Assert.True(a.Join(Wait));
        Assert.True(b.Join(Wait));

        Assert.Empty(errors);
        Assert.Equal(0, Volatile.Read(ref failed));
        var expected = Enumerable.Range(0, 10).SelectMany(i => new[] { $"a{i:x7}", $"b{i:x7}" }).Order(StringComparer.Ordinal);
        Assert.Equal(expected, AutoTaskStore.Read(path).Tasks.Select(t => t.Id).Order(StringComparer.Ordinal));
        Assert.Empty(TmpFiles(dir));
    }

    [Fact]
    public void Update_liefert_null_wenn_der_Mutex_belegt_bleibt()
    {
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        var mutex = NewMutexName();
        Assert.NotNull(AutoTaskStore.Update(path, _ => [Sample()], Wait, mutex));
        var before = File.ReadAllBytes(path);

        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        Exception? holderError = null;
        // Eigener Thread: Der Mutex gehört dem Thread, der ihn hält; der Test-Thread bekäme ihn sonst erneut.
        var holder = new Thread(() =>
        {
            try
            {
                using var m = new Mutex(initiallyOwned: false, mutex);
                if (!m.WaitOne(Wait)) throw new TimeoutException("Mutex");
                held.Set();
                release.Wait(Wait);
                m.ReleaseMutex();
            }
            catch (Exception e)
            {
                holderError = e;
                held.Set();
            }
        });
        holder.Start();
        try
        {
            Assert.True(held.Wait(Wait));
            Assert.Null(holderError);
            var called = false;
            var result = AutoTaskStore.Update(path, l => { called = true; return []; }, Short, mutex);
            Assert.Null(result);
            Assert.False(called);
            Assert.Equal(before, File.ReadAllBytes(path));
        }
        finally
        {
            release.Set();
            Assert.True(holder.Join(Wait));
        }
        Assert.Null(holderError);
        Assert.NotNull(AutoTaskStore.Update(path, l => l, Wait, mutex));   // danach wieder frei
    }

    [Fact]
    public void Update_schreibt_nur_bei_einer_Aenderung_und_gibt_den_Mutex_bei_Ausnahmen_frei()
    {
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        var mutex = NewMutexName();
        Assert.NotNull(AutoTaskStore.Update(path, _ => [Sample()], Wait, mutex));
        var stamp = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, stamp);

        Assert.Equal([Sample()], AutoTaskStore.Update(path, l => l, Wait, mutex)!.Tasks);
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));

        Assert.Throws<InvalidOperationException>(() =>
            AutoTaskStore.Update(path, _ => throw new InvalidOperationException("Test"), Wait, mutex));
        AutoTaskFile? other = null;
        var thread = new Thread(() => other = AutoTaskStore.Update(path, l => l, Short, mutex));
        thread.Start();
        Assert.True(thread.Join(Wait));
        Assert.NotNull(other);
        Assert.Throws<ArgumentNullException>(() => AutoTaskStore.Update(path, _ => null!, Wait, mutex));
    }

    [Fact]
    public void DefaultPath_und_MutexName()
    {
        Assert.Equal(@"C:\Users\Owner\AppData\Roaming\ClaudeCockpit\tasks.json",
                     AutoTaskStore.DefaultPath(@"C:\Users\Owner\AppData\Roaming"));
        Assert.Equal(@"Local\ClaudeCockpit.AutoTasks", AutoTaskStore.MutexName);
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Prüfung der Felder

    [Theory]
    [InlineData("install")]
    [InlineData("update")]
    [InlineData("hallo")]
    public void Auftrag_aus_einem_Wort_wird_abgelehnt(string prompt)
    {
        var errors = (Sample() with { Prompt = prompt }).Validate();
        Assert.Equal(["prompt"], errors.Keys);
        Assert.Contains("mindestens zwei Wörter", errors["prompt"]);
    }

    [Theory]
    [InlineData('\u202A')]
    [InlineData('\u202B')]
    [InlineData('\u202C')]
    [InlineData('\u202D')]
    [InlineData('\u202E')]
    [InlineData('\u2066')]
    [InlineData('\u2067')]
    [InlineData('\u2068')]
    [InlineData('\u2069')]
    public void Validate_laesst_Steuerzeichen_der_Schreibrichtung_zu(char mark)
    {
        var ok = Sample();
        Assert.Empty((ok with { Name = "Bericht " + mark + "x" }).Validate());
        Assert.Empty((ok with { Prompt = "Fasse zusammen " + mark + "und prüfe alles" }).Validate());
    }

    [Fact]
    public void Update_meldet_zu_grosse_Datei_ueber_tooLarge()
    {
        // über 1 MiB → null mit tooLarge (der Server sagt „zu groß“ statt „belegt“); Datei bleibt.
        var dir = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "store-gross-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "tasks.json");
            Assert.NotNull(AutoTaskStore.Update(path, l => [.. l, Sample("0000000a", "Eins")], TimeSpan.FromSeconds(2),
                "ClaudeCockpit.Test.Gross." + Guid.NewGuid().ToString("N"), out var small));
            Assert.False(small);
            var before = File.ReadAllBytes(path);

            var huge = Sample("0000000b", "Zwei") with { Prompt = "Fasse " + new string('x', AutoTaskStore.MaxBytes) };
            var file = AutoTaskStore.Update(path, l => [.. l, huge], TimeSpan.FromSeconds(2),
                "ClaudeCockpit.Test.Gross." + Guid.NewGuid().ToString("N"), out var tooLarge);
            Assert.Null(file);
            Assert.True(tooLarge);
            Assert.Equal(before, File.ReadAllBytes(path));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Validate_laesst_andere_Formatzeichen_im_Auftrag()
    {
        // Richtungsmarken und Trenner bleiben ebenso erlaubt.
        Assert.Empty((Sample() with { Prompt = "Fasse \u200Ezusammen\u200F und \u200Bprüfe \u00ADdas", Name = "Bericht\u200E" }).Validate());
        // Ordner und Regeln auch nicht (sie stehen im Fenster nicht als Auftrag).
        Assert.Empty((Sample() with { Folder = "C:\\Projekte\\\u202Ex" }).Validate());
    }

    [Fact]
    public void Validate_meldet_jedes_Feld()
    {
        var ok = Sample() with { AllowedTools = ["WebSearch", "Bash(git log *)"], MaxBudgetUsd = 0.01m };
        Assert.Empty(ok.Validate());
        Assert.Empty((ok with { Name = new string('n', AutoTask.NameMax), Prompt = string.Concat(Enumerable.Repeat("p ", AutoTask.PromptMax / 2)) }).Validate());
        Assert.Empty((ok with { MaxMinutes = AutoTask.MinMaxMinutes }).Validate());
        Assert.Empty((ok with { MaxMinutes = AutoTask.MaxMaxMinutes }).Validate());
        Assert.Empty((ok with { MaxBudgetUsd = null, AllowedTools = [] }).Validate());
        Assert.Equal((80, 8000, 5, 240, 30), (AutoTask.NameMax, AutoTask.PromptMax, AutoTask.MinMaxMinutes, AutoTask.MaxMaxMinutes, AutoTask.DefaultMaxMinutes));

        void Only(AutoTask task, string field)
        {
            var errors = task.Validate();
            Assert.Equal([field], errors.Keys);
            Assert.False(string.IsNullOrWhiteSpace(errors[field]));
        }

        Only(ok with { Name = "" }, "name");
        Only(ok with { Name = "   " }, "name");
        Only(ok with { Name = new string('n', 81) }, "name");
        Only(ok with { Prompt = "" }, "prompt");
        Only(ok with { Prompt = new string('p', 8001) }, "prompt");
        Only(ok with { Prompt = "-x" }, "prompt");
        Only(ok with { Folder = @"\\server\x" }, "folder");
        Only(ok with { Folder = "relativ" }, "folder");
        Only(ok with { Folder = "" }, "folder");
        Only(ok with { AllowedTools = ["WebFetch(domain:a.com,b.com)"] }, "allowedTools");
        Only(ok with { AllowedTools = ["WebSearch", " "] }, "allowedTools");
        Only(ok with { MaxMinutes = 4 }, "maxMinutes");
        Only(ok with { MaxMinutes = 241 }, "maxMinutes");
        Only(ok with { MaxBudgetUsd = 0m }, "maxBudgetUsd");
        Only(ok with { MaxBudgetUsd = -1m }, "maxBudgetUsd");

        var badSchedule = new AutoTaskSchedule(ScheduleKind.Daily, Times: [H(9), H(9, 30)]);
        var scheduleErrors = (ok with { Schedule = badSchedule }).Validate();
        Assert.Equal(["schedule"], scheduleErrors.Keys);
        Assert.Equal(badSchedule.Validate(), scheduleErrors["schedule"]);   // Satz des Takts weitergegeben

        // Regel nicht mit „-“; Steuerzeichen und NUL; Modell und Effort nur aus sicheren Zeichen.
        Only(ok with { AllowedTools = ["--dangerously-skip-permissions"] }, "allowedTools");
        Only(ok with { AllowedTools = ["-x"] }, "allowedTools");
        Only(ok with { Name = "a\0b" }, "name");
        Only(ok with { Name = "a\nb" }, "name");
        Only(ok with { Folder = "C:\\a\0b" }, "folder");
        Only(ok with { Folder = "C:\\a\nb" }, "folder");
        Only(ok with { Prompt = "a\0b" }, "prompt");
        Only(ok with { Prompt = "a\u0001b" }, "prompt");
        Assert.Empty((ok with { Prompt = "Zeile 1\r\nZeile 2\tTab" }).Validate());
        foreach (var good in new[] { "sonnet", "claude-opus-5-5", "claude-sonnet-5-5[1m]", "a", "opus:fast", "x.y_z" })
            Assert.Empty((ok with { Model = good }).Validate());
        foreach (var good in new[] { "low", "medium", "high", "xhigh", "max" })
            Assert.Empty((ok with { Effort = good }).Validate());
        Assert.Empty((ok with { Model = null, Effort = null }).Validate());
        foreach (var bad in new[] { "", " ", "-x", "--model", "a b", "a\0b", "a\nb", "a,b", "ä", "a\n", new string('m', 65) })
        {
            Only(ok with { Model = bad }, "model");
            Only(ok with { Effort = bad }, "effort");
        }

        // ein einzelnes Wort könnte Claude als Unterbefehl verstehen.
        foreach (var one in new[] { "install", "update", "hallo", " hallo ", "hallo\n" })
        {
            Only(ok with { Prompt = one }, "prompt");
            Assert.Equal("Der Auftrag braucht mindestens zwei Wörter (ein einzelnes Wort könnte Claude als eigenen Befehl verstehen).",
                (ok with { Prompt = one }).Validate()["prompt"]);
        }
        Assert.Empty((ok with { Prompt = "zwei Wörter" }).Validate());

        // Leerraum außerhalb von Klammern machte aus einer Regel mehrere; in Klammern bleibt er.
        Only(ok with { AllowedTools = ["Read Bash"] }, "allowedTools");
        Only(ok with { AllowedTools = ["Bash(git log *) Read"] }, "allowedTools");
        Only(ok with { AllowedTools = ["Bash(git log *) "] }, "allowedTools");
        Assert.Contains("Leerraum", (ok with { AllowedTools = ["Read Bash"] }).Validate()["allowedTools"]);
        Assert.Empty((ok with { AllowedTools = ["Bash(git log *)", "Bash(npm run test *)"] }).Validate());

        Assert.Contains("Komma", (ok with { AllowedTools = ["a,b"] }).Validate()["allowedTools"]);
        var all = (ok with { Name = "", Prompt = "-x", Folder = "x", Schedule = badSchedule, AllowedTools = ["a,b"], MaxBudgetUsd = 0m, MaxMinutes = 4 }).Validate();
        Assert.Equal(new[] { "name", "prompt", "folder", "schedule", "allowedTools", "maxBudgetUsd", "maxMinutes" }.Order(StringComparer.Ordinal),
                     all.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Validate_lehnt_verbotene_Woerter_je_Feld_ab()
    {
        // dieselben Wörter wie AutoTaskLaunch.Create, aber schon beim Speichern und mit dem
        // Feld – sonst speicherte das Formular, und jeder Lauf endete mit „verbotener Wert in der Befehlszeile“.
        var ok = Sample();
        string[] words = ["bypassPermissions", "dangerously-skip-permissions", "--settings", "--bare"];
        foreach (var word in words)
        {
            var rule = (ok with { AllowedTools = ["Read", $"Bash(git clone {word} *)"] }).Validate();
            Assert.Equal(["allowedTools"], rule.Keys);
            Assert.Contains(word, rule["allowedTools"], StringComparison.Ordinal);
        }
        var upper = (ok with { AllowedTools = ["Bash(x --BARE *)"] }).Validate();   // ohne Groß/Klein wie Create
        Assert.Equal(["allowedTools"], upper.Keys);
        foreach (var value in new[] { "bypassPermissions", "xBYPASSPERMISSIONSx", "a-dangerously-skip-permissions", "a--settings", "x--bare" })
        {
            var model = (ok with { Model = value }).Validate();
            Assert.Equal(["model"], model.Keys);
            var effort = (ok with { Effort = value }).Validate();
            Assert.Equal(["effort"], effort.Keys);
        }
        Assert.Contains("bypassPermissions", (ok with { Model = "bypassPermissions" }).Validate()["model"], StringComparison.Ordinal);

        // Im Auftrag, im Namen und im Ordner bleiben die Wörter erlaubt (der Auftrag ist ein einziges Argument).
        Assert.Empty((ok with { Prompt = "Erkläre --bare und bypassPermissions", Name = "--settings prüfen" }).Validate());
        Assert.Empty((ok with { Folder = @"C:\Projekte\bypassPermissions" }).Validate());
    }

    [Fact]
    public void Validate_hoechstens_100_Regeln_zu_je_500_Zeichen()
    {
        // dieselben Grenzen wie das Formular und task-allow (AutoTaskStore.Draft) – sonst häufte
        // „Erlauben und erneut starten“ mehr an, als das Formular danach speichern lässt.
        var ok = Sample();
        var hundred = Enumerable.Range(0, AutoTask.MaxRules).Select(i => $"Bash(git log {i} *)").ToList();
        Assert.Empty((ok with { AllowedTools = hundred }).Validate());
        Assert.Empty((ok with { AllowedTools = ["Bash(" + new string('a', AutoTask.MaxRuleChars - 6) + ")"] }).Validate());
        Assert.Equal((100, 500), (AutoTask.MaxRules, AutoTask.MaxRuleChars));

        var many = (ok with { AllowedTools = [.. hundred, "Read"] }).Validate();
        Assert.Equal(["allowedTools"], many.Keys);
        Assert.Equal("Höchstens 100 Regeln.", many["allowedTools"]);
        var longRule = (ok with { AllowedTools = ["Bash(" + new string('a', AutoTask.MaxRuleChars - 5) + ")"] }).Validate();
        Assert.Equal(["allowedTools"], longRule.Keys);
        Assert.Equal("Eine Regel darf höchstens 500 Zeichen haben.", longRule["allowedTools"]);
    }

    [Fact]
    public void Update_ohne_Aenderung_schreibt_nicht()
    {
        // Eine von Hand formatierte Datei mit BOM und eigenem Schlüssel bleibt Byte für Byte erhalten,
        // wenn change nichts ändert (dieselbe Liste oder gleiche Aufgaben, Speichern mit Formfehler, Pausieren einer
        // verschwundenen Aufgabe); eine fehlende Datei entsteht dabei nicht.
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        var node = JsonOf(Sample());
        node["eigenerSchluessel"] = "bleibt";
        byte[] original = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("{ \"version\" : 1 ,\n\t\"tasks\" : [ " + Compact(node) + " ] }")];
        File.WriteAllBytes(path, original);
        var stamp = File.GetLastWriteTimeUtc(path).AddHours(-1);
        File.SetLastWriteTimeUtc(path, stamp);
        var read = AutoTaskStore.Read(path);

        var same = AutoTaskStore.Update(path, list => list, Wait, NewMutexName());
        var copy = AutoTaskStore.Update(path, list => list.ToList(), Wait, NewMutexName());
        var failedSave = AutoTaskStore.Update(path, list =>
            AutoTaskEdits.Save(list, null, Sample() with { Id = "", Name = "" }, T0, out _, out _), Wait, NewMutexName());
        var missingTask = AutoTaskStore.Update(path, list => AutoTaskEdits.SetActive(list, "0000000f", false, T0, null, out _, out _), Wait,
                                               NewMutexName());

        foreach (var result in new[] { same, copy, failedSave, missingTask })
        {
            Assert.NotNull(result);
            Assert.Equal(read.Tasks, result.Tasks);
            Assert.False(result.Unreadable);
        }
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));
        Assert.Empty(TmpFiles(dir));

        // Eine echte Änderung schreibt (und dann in der Form des Cockpits).
        Assert.NotNull(AutoTaskStore.Update(path, list => [.. list, Sample("0000000b", "Zweite")], Wait, NewMutexName()));
        Assert.NotEqual(original, File.ReadAllBytes(path));

        // Fehlt die Datei, legt ein Update ohne Änderung keine an.
        var missing = dir.Combine("neu", "tasks.json");
        var empty = AutoTaskStore.Update(missing, list => list, Wait, NewMutexName());
        Assert.NotNull(empty);
        Assert.Empty(empty.Tasks);
        Assert.False(File.Exists(missing));
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Vermerke „von Claude“ und „bitte prüfen“

    private static readonly DateTimeOffset Claude0900 = new(2026, 11, 18, 9, 0, 0, TimeSpan.FromHours(1));

    /// <summary>Eine gültige Aufgabe und je Änderung ein eigener Eintrag (Kennungen ab 00000010): Jeder geänderte muss
    /// unlesbar sein und beim nächsten Schreiben Zeichen für Zeichen erhalten bleiben. Liefert die Warnungen.</summary>
    private static IReadOnlyList<string> UnreadableWarnings(params Action<JsonObject>[] changes)
    {
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        var broken = changes.Select((change, i) =>
        {
            var node = JsonOf(Sample($"{i + 0x10:x8}"));
            change(node);
            return Compact(node);
        }).ToArray();
        File.WriteAllText(path, FileText([Compact(JsonOf(Sample("0000000a"))), .. broken]));

        var read = AutoTaskStore.Read(path);

        Assert.False(read.Unreadable);
        Assert.Equal([Sample("0000000a")], read.Tasks);
        Assert.Equal(broken.Length, read.Warnings.Count);
        Assert.NotNull(AutoTaskStore.Update(path, list => [.. list, Sample("0000000f", "Neu")], Wait, NewMutexName()));
        var text = File.ReadAllText(path);
        foreach (var entry in broken) Assert.Contains(entry, text);
        return read.Warnings;
    }

    /// <summary>Eintrag mit gültigem Vermerk „von Claude“ (09:00+01:00).</summary>
    private static void WithClaude(JsonObject node)
    {
        node["changedBy"] = "claude";
        node["changedAt"] = "2026-11-18T09:00:00+01:00";
    }

    [Fact]
    public void Vermerke_schreiben_und_lesen()
    {
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        var review = Sample() with { Active = false, ClaudeChangedAt = Claude0900, NeedsReview = true };
        var onlyClaude = Sample("0000000b", "Zweite") with { ClaudeChangedAt = Claude0900.AddMinutes(5) };

        var written = AutoTaskStore.Update(path, _ => [review, onlyClaude], Wait, NewMutexName());

        Assert.NotNull(written);
        Assert.Equal([review, onlyClaude], written.Tasks);
        var text = File.ReadAllText(path);
        Assert.Contains("\"changedBy\": \"claude\"", text);
        Assert.Contains("\"changedAt\": \"2026-11-18T09:00:00+01:00\"", text);
        Assert.Contains("\"needsReview\": true", text);
        var read = AutoTaskStore.Read(path);
        Assert.Empty(read.Warnings);
        Assert.Equal([review, onlyClaude], read.Tasks);   // die Vermerke zählen zur Gleichheit (Update erkennt die Änderung)
        Assert.Equal(Claude0900, read.Tasks[0].ClaudeChangedAt);
        Assert.Equal(TimeSpan.FromHours(1), read.Tasks[0].ClaudeChangedAt!.Value.Offset);
        Assert.True(read.Tasks[0].NeedsReview);
        Assert.Equal(Claude0900.AddMinutes(5), read.Tasks[1].ClaudeChangedAt);
        Assert.False(read.Tasks[1].NeedsReview);
        Assert.NotEqual(Sample("0000000b", "Zweite"), read.Tasks[1]);

        // Neue Schlüssel stehen hinter lastScheduledRun; needsReview nur, wenn gesetzt.
        var items = JsonNode.Parse(text)!["tasks"]!.AsArray();
        Assert.Equal(["lastScheduledRun", "changedBy", "changedAt", "needsReview"], items[0]!.AsObject().Select(p => p.Key).TakeLast(4));
        Assert.Equal(["lastScheduledRun", "changedBy", "changedAt"], items[1]!.AsObject().Select(p => p.Key).TakeLast(3));
        Assert.Equal(1, (int)JsonNode.Parse(text)!["version"]!);   // version bleibt 1
    }

    [Fact]
    public void Ohne_Vermerk_keine_neuen_Schluessel()
    {
        string[] stage6 = ["id", "name", "prompt", "folder", "schedule", "model", "effort", "approval", "allowedTools",
                           "maxBudgetUsd", "maxMinutes", "toastOnDone", "active", "createdAt", "activeSince", "lastScheduledRun"];
        foreach (var task in new[] { Sample(), Sample() with { NeedsReview = false, ClaudeChangedAt = null } })
        {
            var node = JsonOf(task);
            Assert.Equal(stage6, node.Select(p => p.Key));
            foreach (var key in new[] { "changedBy", "changedAt", "needsReview" }) Assert.False(node.ContainsKey(key), key);
        }

        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        var nulls = JsonOf(Sample("0000000b", "Zweite"));
        nulls["changedBy"] = null;
        nulls["changedAt"] = null;
        nulls["needsReview"] = null;
        var notReview = JsonOf(Sample("0000000c", "Dritte"));
        notReview["needsReview"] = false;
        File.WriteAllText(path, FileText(Compact(JsonOf(Sample())), Compact(nulls), Compact(notReview)));
        var read = AutoTaskStore.Read(path);
        Assert.Empty(read.Warnings);
        Assert.Equal([Sample(), Sample("0000000b", "Zweite"), Sample("0000000c", "Dritte")], read.Tasks);
        Assert.All(read.Tasks, t => Assert.Null(t.ClaudeChangedAt));
        Assert.All(read.Tasks, t => Assert.False(t.NeedsReview));
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Vorstand beforeClaude

    /// <summary>Datei von 1.4.0 (zwei Aufgaben, die zweite mit Vermerken), erzeugt mit dem unveränderten Schreiber von
    /// <c>891fd9dc</c>; der Schreiber setzt CRLF (Indented, Environment.NewLine), die .cs-Datei steht mit LF.</summary>
    private static readonly string File140 = """
        {
          "version": 1,
          "tasks": [
            {
              "id": "0000000a",
              "name": "Nachrichten",
              "prompt": "Fasse die Nachrichten von heute zusammen.",
              "folder": "C:\\Projekte\\Beispiel",
              "schedule": {
                "kind": "daily",
                "interval": 1,
                "times": [
                  "15:00"
                ]
              },
              "model": null,
              "effort": null,
              "approval": "inherit",
              "allowedTools": [],
              "maxBudgetUsd": null,
              "maxMinutes": 30,
              "toastOnDone": false,
              "active": true,
              "createdAt": "2026-11-17T09:00:00+01:00",
              "activeSince": "2026-11-17T09:00:00+01:00",
              "lastScheduledRun": null
            },
            {
              "id": "0000000b",
              "name": "Zweite",
              "prompt": "Fasse die Nachrichten von heute zusammen.",
              "folder": "C:\\Projekte\\Beispiel",
              "schedule": {
                "kind": "daily",
                "interval": 1,
                "times": [
                  "15:00"
                ]
              },
              "model": "sonnet",
              "effort": null,
              "approval": "inherit",
              "allowedTools": [],
              "maxBudgetUsd": null,
              "maxMinutes": 30,
              "toastOnDone": false,
              "active": false,
              "createdAt": "2026-11-17T09:00:00+01:00",
              "activeSince": "2026-11-17T09:00:00+01:00",
              "lastScheduledRun": null,
              "changedBy": "claude",
              "changedAt": "2026-11-18T09:00:00+01:00",
              "needsReview": true
            }
          ]
        }
        """.ReplaceLineEndings("\r\n");

    private const string BeforeBase =
        """{"name":"Nachrichten","prompt":"Fasse die Nachrichten von heute zusammen.","schedule":{"kind":"daily","interval":1,"times":["15:00"]},"model":null,"effort":null,"maxMinutes":30,"toastOnDone":false,"active":true}""";

    private static AutoTask ReviewTask() => Sample() with { Active = false, ClaudeChangedAt = Claude0900, NeedsReview = true };

    /// <summary>Eintrag einer Aufgabe mit Vermerk und „bitte prüfen“, dahinter ein rohes <c>beforeClaude</c> (Text, damit auch
    /// ein einzelnes Ersatzzeichen ankommt).</summary>
    private static string EntryWithBefore(string rawBefore, bool needsReview = true)
    {
        var node = JsonOf(ReviewTask());
        if (!needsReview) node.Remove("needsReview");
        return Compact(node)[..^1] + ",\"beforeClaude\":" + rawBefore + "}";
    }

    [Fact]
    public void Vorstand_schreiben_und_lesen()
    {
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        var review = ReviewTask() with { BeforeClaude = AutoTaskBeforeClaude.Of(Sample() with { Model = "sonnet" }) };

        Assert.NotNull(AutoTaskStore.Update(path, _ => [review], Wait, NewMutexName()));

        var read = AutoTaskStore.Read(path);
        Assert.Empty(read.Warnings);
        Assert.Equal([review], read.Tasks);
        Assert.Equal("sonnet", read.Tasks[0].BeforeClaude!.Model);
        var text = File.ReadAllText(path);
        var item = JsonNode.Parse(text)!["tasks"]![0]!.AsObject();
        Assert.Equal(["lastScheduledRun", "changedBy", "changedAt", "needsReview", "beforeClaude"], item.Select(p => p.Key).TakeLast(5));
        Assert.Equal(["name", "prompt", "schedule", "model", "effort", "maxMinutes", "toastOnDone", "active"],
            item["beforeClaude"]!.AsObject().Select(p => p.Key));
        Assert.Equal(["kind", "interval", "times"], item["beforeClaude"]!["schedule"]!.AsObject().Select(p => p.Key));
        Assert.Equal(1, (int)JsonNode.Parse(text)!["version"]!);
    }

    [Fact]
    public void Ohne_Vorstand_kein_neuer_Schluessel()
    {
        var node = JsonOf(Sample() with { ClaudeChangedAt = Claude0900, NeedsReview = true });
        Assert.Equal("needsReview", node.Last().Key);
        Assert.False(node.ContainsKey("beforeClaude"));
    }

    [Fact]
    public void Datei_von_1_4_0_bleibt_bytegleich()
    {
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        var bytes = new UTF8Encoding(false).GetBytes(File140);
        File.WriteAllBytes(path, bytes);

        var read = AutoTaskStore.Read(path);

        Assert.Empty(read.Warnings);
        Assert.False(read.Unreadable);
        Assert.All(read.Tasks, t => Assert.Null(t.BeforeClaude));
        Assert.True(read.Tasks[1].NeedsReview);
        Assert.NotNull(AutoTaskStore.Update(path, l => l, Wait, NewMutexName()));
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.NotNull(AutoTaskStore.Update(path, l => l.ToList(), Wait, NewMutexName()));
        Assert.Equal(bytes, File.ReadAllBytes(path));
        var other = dir.Combine("andere.json");
        Assert.NotNull(AutoTaskStore.Update(other, _ => read.Tasks, Wait, NewMutexName()));
        Assert.Equal(bytes, File.ReadAllBytes(other));   // der heutige Schreiber erzeugt genau File140
    }

    public static TheoryData<string> BrokenBefores()
    {
        string Without(string key) => System.Text.RegularExpressions.Regex.Replace(BeforeBase, "\"" + key + "\":(\"[^\"]*\"|[^,}]*),?", "").Replace(",}", "}");
        return new TheoryData<string>
        {
            "1", "\"x\"", "[]", "{}", Without("prompt"),
            BeforeBase.Replace("\"name\":\"Nachrichten\"", "\"name\":5"),
            BeforeBase.Replace("Fasse die Nachrichten von heute zusammen.", "eins"),
            BeforeBase.Replace("\"maxMinutes\":30", "\"maxMinutes\":999"),
            BeforeBase.Replace("\"kind\":\"daily\",\"interval\":1,\"times\":[\"15:00\"]", "\"kind\":\"nie\""),
            BeforeBase.Replace("\"model\":null", "\"model\":\"a b\""),
            BeforeBase.Replace("\"active\":true", "\"active\":\"ja\""),
            BeforeBase.Replace("Fasse die", "Fasse\\ud800 die"),
        };
    }

    [Theory]
    [MemberData(nameof(BrokenBefores))]
    public void Kaputter_Vorstand_laesst_den_Eintrag_lesbar(string rawBefore)
    {
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        File.WriteAllText(path, FileText(EntryWithBefore(rawBefore)));
        var bytes = File.ReadAllBytes(path);

        var read = AutoTaskStore.Read(path);

        Assert.False(read.Unreadable);
        Assert.Equal([ReviewTask()], read.Tasks);
        Assert.Null(read.Tasks[0].BeforeClaude);
        Assert.True(read.Tasks[0].NeedsReview);
        var warning = Assert.Single(read.Warnings);
        Assert.StartsWith("Eintrag 1 der Aufgaben-Datei", warning);
        Assert.DoesNotContain("Fasse", warning);
        Assert.NotNull(AutoTaskStore.Update(path, l => l, Wait, NewMutexName()));
        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact]
    public void Vorstand_ohne_needsReview_wird_uebergangen()
    {
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        File.WriteAllText(path, FileText(EntryWithBefore(BeforeBase, needsReview: false)));

        var read = AutoTaskStore.Read(path);

        Assert.Equal(["Eintrag 1 der Aufgaben-Datei: Der gemerkte Stand vor Claudes Änderung wurde übergangen (unlesbar oder ohne „bitte prüfen“)."], read.Warnings);
        Assert.Equal([ReviewTask() with { NeedsReview = false }], read.Tasks);
        Assert.Null(read.Tasks[0].BeforeClaude);
    }

    [Fact]
    public void Vorstand_null_gilt_als_fehlend()
    {
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        File.WriteAllText(path, FileText(EntryWithBefore("null")));

        var read = AutoTaskStore.Read(path);

        Assert.Empty(read.Warnings);
        Assert.Equal([ReviewTask()], read.Tasks);
    }

    [Fact]
    public void Unbekannte_Schluessel_im_Vorstand_werden_uebergangen()
    {
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        File.WriteAllText(path, FileText(EntryWithBefore(BeforeBase[..^1] + ",\"x\":1}")));

        var read = AutoTaskStore.Read(path);

        Assert.Empty(read.Warnings);
        Assert.Equal(AutoTaskBeforeClaude.Of(Sample()), read.Tasks[0].BeforeClaude);
    }

    [Fact]
    public void Unbekannter_changedBy_macht_den_Eintrag_unlesbar()
    {
        var warnings = UnreadableWarnings(
            n => { WithClaude(n); n["changedBy"] = "owner"; },
            n => { WithClaude(n); n["changedBy"] = "Claude"; },   // genau „claude“ (ordinal)
            n => { WithClaude(n); n["changedBy"] = ""; },
            n => { WithClaude(n); n["changedBy"] = 1; },
            n => { WithClaude(n); n["changedBy"] = true; },
            n => { WithClaude(n); n["changedBy"] = new JsonArray("claude"); });

        Assert.All(warnings, w => Assert.Contains("„changedBy“", w));
        Assert.All(warnings, w => Assert.DoesNotContain("owner", w));
    }

    [Fact]
    public void changedBy_ohne_changedAt_unlesbar()
    {
        var warnings = UnreadableWarnings(
            n => { WithClaude(n); n.Remove("changedAt"); },
            n => { WithClaude(n); n["changedAt"] = null; },
            // Ein Zeitpunkt mit Offset in den Jahren 2000–9000 wie die übrigen Zeitpunkte.
            n => { WithClaude(n); n["changedAt"] = "2026-11-18T09:00:00"; },
            n => { WithClaude(n); n["changedAt"] = "1999-12-31T23:00:00+01:00"; },
            n => { WithClaude(n); n["changedAt"] = "9001-01-01T00:00:00+00:00"; },
            n => { WithClaude(n); n["changedAt"] = 20261118; });

        Assert.EndsWith(": „changedBy“ ohne „changedAt“.", warnings[0]);
        Assert.EndsWith(": „changedBy“ ohne „changedAt“.", warnings[1]);   // null wie fehlend
        Assert.All(warnings, w => Assert.Contains("„changedAt“", w));
    }

    [Fact]
    public void changedAt_ohne_changedBy_unlesbar()
    {
        // ein Zeitpunkt ohne Urheber ist kein Vermerk, sondern ein Fehler in der Datei.
        var warnings = UnreadableWarnings(
            n => { WithClaude(n); n.Remove("changedBy"); },
            n => { WithClaude(n); n["changedBy"] = null; });

        Assert.All(warnings, w => Assert.EndsWith(": „changedAt“ ohne „changedBy“.", w));
    }

    [Fact]
    public void needsReview_kein_Wahrheitswert_unlesbar()
    {
        var warnings = UnreadableWarnings(
            n => { WithClaude(n); n["needsReview"] = "true"; },
            n => { WithClaude(n); n["needsReview"] = 1; },
            n => { WithClaude(n); n["needsReview"] = "ja"; },
            n => { WithClaude(n); n["needsReview"] = new JsonObject(); });

        Assert.All(warnings, w => Assert.Contains("„needsReview“ ist weder true noch false.", w));
    }

    [Fact]
    public void needsReview_ohne_Vermerk_von_Claude_unlesbar()
    {
        var warnings = UnreadableWarnings(n => n["needsReview"] = true);

        Assert.EndsWith(": „needsReview“ ohne „changedBy“.", Assert.Single(warnings));
    }

    [Fact]
    public void HasRights_nach_Freigabemodus_und_Regeln()
    {
        // Freigabemodus ≠ „Nur erlaubte Werkzeuge“ oder mindestens eine Regel; die Kostengrenze begrenzt nur.
        var plain = Sample() with { Approval = ApprovalMode.Default };
        Assert.False(plain.HasRights);
        Assert.True((plain with { AllowedTools = ["WebSearch"] }).HasRights);
        foreach (var mode in new[] { ApprovalMode.Inherit, ApprovalMode.AcceptEdits, ApprovalMode.Auto })
            Assert.True((plain with { Approval = mode }).HasRights, mode.ToString());
        Assert.False((plain with { MaxBudgetUsd = 1m }).HasRights);
        Assert.True((plain with { MaxBudgetUsd = 1m, AllowedTools = ["Read"] }).HasRights);
    }

    [Fact]
    public void Fortsetzen_mit_Stand_in_ganzen_Sekunden_trotz_Bruchteilen_in_der_Datei()
    {
        // Die Datei behält Bruchteile (FormatTime), das Fenster zeigt und schickt den Stand auf die Sekunde
        // (AutoTaskView.Iso); SetActive vergleicht deshalb auf ganze Sekunden.
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        var changed = new DateTimeOffset(2026, 11, 18, 9, 5, 12, TimeSpan.FromHours(1)).AddTicks(3_456_789);
        var review = Sample() with { Active = false, ClaudeChangedAt = changed, NeedsReview = true };
        Assert.NotNull(AutoTaskStore.Update(path, _ => [review], Wait, NewMutexName()));
        Assert.Contains("\"changedAt\": \"2026-11-18T09:05:12.3456789+01:00\"", File.ReadAllText(path));

        var shown = new DateTimeOffset(2026, 11, 18, 8, 5, 12, TimeSpan.Zero);   // derselbe Stand in UTC, ohne Bruchteile
        var now = Claude0900.AddHours(1);
        var found = false;
        var stale = true;
        var result = AutoTaskStore.Update(path, list =>
        {
            var changedList = AutoTaskEdits.SetActive(list, review.Id, true, now, shown, out var f, out var s);
            found = f;
            stale = s;
            return changedList;
        }, Wait, NewMutexName());

        Assert.NotNull(result);
        Assert.True(found);
        Assert.False(stale);
        var resumed = Assert.Single(result.Tasks);
        Assert.True(resumed.Active);
        Assert.Equal(now, resumed.ActiveSince);
        Assert.Null(resumed.ClaudeChangedAt);
        Assert.False(resumed.NeedsReview);
        var text = File.ReadAllText(path);
        foreach (var key in new[] { "changedBy", "changedAt", "needsReview" }) Assert.DoesNotContain(key, text);

        // Eine andere Sekunde ist ein anderer Stand – auch knapp davor.
        AutoTaskEdits.SetActive([review], review.Id, true, now, shown.AddSeconds(1), out _, out var later);
        Assert.True(later);
        AutoTaskEdits.SetActive([review], review.Id, true, now, shown.AddTicks(-1), out _, out var earlier);
        Assert.True(earlier);
        AutoTaskEdits.SetActive([review], review.Id, true, now, shown.AddTicks(9_999_999), out _, out var sameSecond);
        Assert.False(sameSecond);
    }

    // -----------------------------------------------------------------------------------------------------------------
    // RuleError, ProposedRuleError, ProposedTools in Gleichheit und Datei

    public static TheoryData<string> RuleCases => new()
    {
        "", new string('a', 501), "-x", "Bash(a,b)", "Read Bash", "Bash(--settings x)", "Re\u0001ad", "bypassPermissions", "Read",
    };

    [Theory]
    [MemberData(nameof(RuleCases))]
    public void RuleError_liefert_denselben_Satz_wie_Validate(string rule)
    {
        var errors = Sample() with { AllowedTools = [rule] };
        var expected = errors.Validate().GetValueOrDefault("allowedTools");
        Assert.Equal(expected, AutoTask.RuleError(rule));
    }

    [Fact]
    public void RuleError_nennt_nur_den_Fehler_der_Regel()
    {
        Assert.Null(AutoTask.RuleError("Bash(git log *)"));
        Assert.NotNull(AutoTask.RuleError("Bash(a,b)"));
        Assert.Null(AutoTask.ProposedRuleError("Bash(git log *)"));
        Assert.NotNull(AutoTask.ProposedRuleError("Read\u202e"));
        Assert.Equal("Eine vorgeschlagene Regel enthält Steuerzeichen der Schreibrichtung.", AutoTask.ProposedRuleError("Read\u2066"));
        Assert.Equal(AutoTask.RuleError("a,b"), AutoTask.ProposedRuleError("a,b"));
    }

    [Fact]
    public void Vorschlag_zaehlt_zur_Gleichheit()
    {
        var a = ReviewTask() with { ProposedTools = ["A"] };
        Assert.NotEqual(ReviewTask(), a);
        Assert.NotEqual(a, ReviewTask() with { ProposedTools = ["B"] });
        Assert.Equal(a, ReviewTask() with { ProposedTools = new List<string> { "A" } });
        Assert.Empty(Sample().ProposedTools);
        Assert.Throws<ArgumentNullException>(() => Sample() with { ProposedTools = null! });
    }

    [Fact]
    public void Vorschlag_hin_und_zurueck()
    {
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        var withBefore = ReviewTask() with
        {
            BeforeClaude = AutoTaskBeforeClaude.Of(Sample() with { Model = "sonnet" }),
            ProposedTools = ["Read", "Bash(git log *)"],
        };
        var noBefore = ReviewTask() with { Id = "0000000b", ProposedTools = ["Read", "Bash(git log *)"] };

        Assert.NotNull(AutoTaskStore.Update(path, _ => [withBefore, noBefore], Wait, NewMutexName()));

        var read = AutoTaskStore.Read(path);
        Assert.Empty(read.Warnings);
        Assert.Equal([withBefore, noBefore], read.Tasks);
        var items = JsonNode.Parse(File.ReadAllText(path))!["tasks"]!.AsArray();
        Assert.Equal(["needsReview", "beforeClaude", "proposedTools"], items[0]!.AsObject().Select(p => p.Key).TakeLast(3));
        Assert.Equal(["changedAt", "needsReview", "proposedTools"], items[1]!.AsObject().Select(p => p.Key).TakeLast(3));
        Assert.Equal(["Read", "Bash(git log *)"], items[1]!["proposedTools"]!.AsArray().Select(n => (string)n!));
        Assert.Equal(1, (int)JsonNode.Parse(File.ReadAllText(path))!["version"]!);
    }

    [Fact]
    public void Ohne_Vorschlag_kein_neuer_Schluessel()
    {
        Assert.False(JsonOf(ReviewTask()).ContainsKey("proposedTools"));
        Assert.False(JsonOf(Sample()).ContainsKey("proposedTools"));
    }

    [Fact]
    public void Datei_ohne_Vorschlag_bleibt_bytegleich()
    {
        // eine Datei aus 1.4.3 (changedBy, needsReview, beforeClaude) bleibt Byte für Byte gleich.
        var review = ReviewTask() with { BeforeClaude = AutoTaskBeforeClaude.Of(Sample() with { Model = "sonnet" }) };
        var other = Sample("0000000b", "Zweite");
        using var dir = new TempDir();

        // Von Hand geschrieben (kompakt): unverändert zurückgeben schreibt nichts.
        var handPath = dir.Combine("hand.json");
        var hand = new UTF8Encoding(false).GetBytes(FileText(Compact(JsonOf(review)), Compact(JsonOf(other))));
        File.WriteAllBytes(handPath, hand);
        var read = AutoTaskStore.Read(handPath);
        Assert.Empty(read.Warnings);
        Assert.Equal([review, other], read.Tasks);
        Assert.NotNull(AutoTaskStore.Update(handPath, l => l, Wait, NewMutexName()));
        Assert.Equal(hand, File.ReadAllBytes(handPath));

        // Vom Schreiber erzeugt: die Änderung an einer anderen Aufgabe lässt die erste Byte für Byte gleich.
        var path = dir.Combine("tasks.json");
        Assert.NotNull(AutoTaskStore.Update(path, _ => [review, other], Wait, NewMutexName()));
        var before = File.ReadAllBytes(path);
        Assert.NotNull(AutoTaskStore.Update(path, l => l, Wait, NewMutexName()));
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.NotNull(AutoTaskStore.Update(path, l => [l[0], l[1] with { Name = "Dritte" }], Wait, NewMutexName()));
        var after = File.ReadAllBytes(path);
        var text = new UTF8Encoding(false).GetString(before);
        var boundary = new UTF8Encoding(false).GetByteCount(text[..text.IndexOf("\"0000000b\"", StringComparison.Ordinal)]);
        Assert.Equal(before[..boundary], after[..boundary]);
        Assert.DoesNotContain("proposedTools", new UTF8Encoding(false).GetString(after));
    }

    private const string ProposalWarning =
        "Eintrag 1 der Aufgaben-Datei: Die von Claude vorgeschlagenen Werkzeuge wurden übergangen (unlesbar oder ohne „bitte prüfen“).";

    public static TheoryData<string, bool> BrokenProposals => new()
    {
        { "\"Read\"", true },
        { "[]", true },
        { "[\"\"]", true },
        { "[\"a,b\"]", true },
        { "[1]", true },
        { "[" + string.Join(",", Enumerable.Range(0, 101).Select(i => $"\"Tool{i}\"")) + "]", true },
        { "[\"Read\"]", false },
        { """["Read\u202e"]""", true },
    };

    [Fact]
    public void Vorschlag_null_gilt_als_keiner_ohne_Warnung()   // wie beforeClaude „fehlt oder null = keiner“
    {
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        File.WriteAllText(path, FileText(Compact(JsonOf(ReviewTask()))[..^1] + ",\"proposedTools\":null}"), new UTF8Encoding(false));

        var read = AutoTaskStore.Read(path);

        Assert.Single(read.Tasks);
        Assert.Empty(read.Tasks[0].ProposedTools);
        Assert.True(read.Tasks[0].NeedsReview);
        Assert.Empty(read.Warnings);
    }

    [Theory]
    [MemberData(nameof(BrokenProposals))]
    public void Kaputter_Vorschlag_wird_uebergangen(string raw, bool needsReview)
    {
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        var node = JsonOf(ReviewTask());
        if (!needsReview) node.Remove("needsReview");
        File.WriteAllText(path, FileText(Compact(node)[..^1] + ",\"proposedTools\":" + raw + "}"), new UTF8Encoding(false));

        var read = AutoTaskStore.Read(path);

        Assert.Single(read.Tasks);
        Assert.Empty(read.Tasks[0].ProposedTools);
        Assert.Equal(needsReview, read.Tasks[0].NeedsReview);
        Assert.Equal([ProposalWarning], read.Warnings);
        Assert.NotNull(AutoTaskStore.Update(path, l => [l[0] with { Name = "Geändert" }], Wait, NewMutexName()));
        Assert.DoesNotContain("proposedTools", File.ReadAllText(path));
    }

    [Fact]
    public void Vorschlag_ueber_der_Grenze_mit_erlaubten_wird_uebergangen()
    {
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        var allowed = Enumerable.Range(0, 60).Select(i => $"Allowed{i}").ToArray();
        var node = JsonOf(ReviewTask() with { AllowedTools = allowed });
        var raw = "[" + string.Join(",", Enumerable.Range(0, 41).Select(i => $"\"Tool{i}\"")) + "]";
        File.WriteAllText(path, FileText(Compact(node)[..^1] + ",\"proposedTools\":" + raw + "}"), new UTF8Encoding(false));

        var read = AutoTaskStore.Read(path);

        Assert.Empty(read.Tasks[0].ProposedTools);
        Assert.Equal([ProposalWarning], read.Warnings);

        // Genau an der Grenze (60 + 40) wird gelesen.
        raw = "[" + string.Join(",", Enumerable.Range(0, 40).Select(i => $"\"Tool{i}\"")) + "]";
        File.WriteAllText(path, FileText(Compact(node)[..^1] + ",\"proposedTools\":" + raw + "}"), new UTF8Encoding(false));
        read = AutoTaskStore.Read(path);
        Assert.Empty(read.Warnings);
        Assert.Equal(40, read.Tasks[0].ProposedTools.Count);
    }

    [Fact]
    public void Doppelte_Regeln_im_Vorschlag_fallen_still_weg()
    {
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        File.WriteAllText(path, FileText(Compact(JsonOf(ReviewTask()))[..^1] + ",\"proposedTools\":[\"Read\",\"Read\",\"read\"]}"), new UTF8Encoding(false));

        var read = AutoTaskStore.Read(path);

        Assert.Empty(read.Warnings);
        Assert.Equal(["Read", "read"], read.Tasks[0].ProposedTools);
    }

    [Fact]
    public void Kaputter_Vorschlag_einer_uebergangenen_Aufgabe_warnt_nicht_zusaetzlich()
    {
        // Doppelte Kennung: die zweite Aufgabe wird nicht übernommen, ihre Warnung ist nur die der Kennung.
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        var entry = Compact(JsonOf(ReviewTask()));
        var broken = entry[..^1] + ",\"proposedTools\":\"Read\"}";
        File.WriteAllText(path, FileText(entry, broken), new UTF8Encoding(false));

        var read = AutoTaskStore.Read(path);

        Assert.Single(read.Tasks);
        Assert.DoesNotContain(read.Warnings, w => w.Contains("vorgeschlagenen", StringComparison.Ordinal));
    }
}
