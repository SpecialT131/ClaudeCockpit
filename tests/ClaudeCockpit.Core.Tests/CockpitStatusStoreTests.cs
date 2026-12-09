// CockpitStatusStoreTests.cs – Statusdatei je Cockpit (CockpitStatusPaths, CockpitStatusStore)
// Stand: 2026-12-03
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Tests;

public sealed class CockpitStatusStoreTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 10, 0, 0, TimeSpan.Zero);
    private const long Started = 1795131913123;

    private static bool AllAlive(int pid, long startedMs) => true;

    /// <summary>Ein voller Eintrag einer Sitzung (alle Felder gesetzt, innen ein null).</summary>
    private static CockpitStatus Full(int pid = 4711, long started = Started) => new(
        Kind: CockpitStatusKinds.Session, Pid: pid, Started: started, Hwnd: 132456,
        Cwd: @"C:\Projekte\Cockpit", ProjectDir: @"C:\Users\nutzer\.claude\projects\C--Projekte-Cockpit",
        SessionId: "2ccd1790-c4cc-4117-b171-ba522a56c8b9", Title: "Statusdatei prüfen", State: CockpitStates.Waiting,
        WaitingFor: "permission", Since: T0, Seen: T0.AddSeconds(-30), Model: "claude-opus-5-5", Effort: "high",
        Context: new StatusContext(52_000, 200_000), Agents: new StatusAgents(2, 1), Background: 1,
        Quota: new StatusQuota(
            [new StatusQuotaWindow("five_hour", 42, T0.AddHours(2)), new StatusQuotaWindow("seven_day", 17, null)],
            T0.AddSeconds(-5)),
        EndHint: "no-conversation", Updated: T0.AddMilliseconds(1250), ClaudePid: 4712, AttachedTo: "ab12cd34");

    /// <summary>Ein Eintrag der Zentrale: alle freiwilligen Felder null.</summary>
    private static CockpitStatus Bare(int pid = 8, long started = 1795131900000) => new(
        CockpitStatusKinds.Central, pid, started, 0, null, null, null, null, CockpitStates.Idle, null, null, null, null,
        null, null, null, 0, null, null, T0);

    private static string PathOf(string folder, CockpitStatus s) =>
        Path.Combine(folder, CockpitStatusPaths.FileName(s.Pid, s.Started));

    private static string[] TmpFiles(TempDir dir) =>
        Directory.GetFiles(dir.Root, "*.tmp", SearchOption.AllDirectories);

    [Fact]
    public void FileName_und_Zerlegen()
    {
        Assert.Equal("4711-1795131913123.json", CockpitStatusPaths.FileName(4711, 1795131913123));
        Assert.True(CockpitStatusPaths.TryParseFileName("4711-1795131913123.json", out var pid, out var started));
        Assert.Equal(4711, pid);
        Assert.Equal(1795131913123, started);
        Assert.True(CockpitStatusPaths.TryParseFileName("8-0.json", out pid, out started));
        Assert.Equal((8, 0L), (pid, started));

        string[] rejected =
        [
            "central-quota.json", "4711.json", "-1-5.json", "4711-abc.json",
            "0-5.json",                        // Nummer 0
            "04711-5.json", "4711-05.json",    // führende Nullen: nicht die Form von FileName
            "4711--5.json", "4711-+5.json", "+4711-5.json", "4711-5-6.json",
            "4711-5.JSON", "4711-5.json.tmp", "4711-5.json.0f3a.tmp", "4711-5.json ", " 4711-5.json",
            "99999999999-5.json",              // über int
            "4711-99999999999999999999.json",  // über long
            "４７１１-5.json",                 // keine ASCII-Ziffern
            "-5.json", "4711-.json", ".json", "", "notes.json",
        ];
        foreach (var name in rejected)
        {
            Assert.False(CockpitStatusPaths.TryParseFileName(name, out pid, out started), name);
            Assert.Equal((0, 0L), (pid, started));
        }
        Assert.False(CockpitStatusPaths.TryParseFileName(null, out _, out _));

        Assert.Throws<ArgumentOutOfRangeException>(() => CockpitStatusPaths.FileName(0, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => CockpitStatusPaths.FileName(-1, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => CockpitStatusPaths.FileName(4711, -1));

        Assert.Equal(@"C:\Users\nutzer\AppData\Local\ClaudeCockpit\cockpits",
                     CockpitStatusPaths.Default(@"C:\Users\nutzer\AppData\Local"));
        Assert.Equal("central-quota.json", CockpitStatusPaths.QuotaFileName);
        Assert.Equal(65536, CockpitStatusStore.MaxBytes);
    }

    [Fact]
    public void Format_woertlich()
    {
        using var dir = new TempDir();
        var full = Full();
        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(dir.Root, full));
        var path = Path.Combine(dir.Root, "4711-1795131913123.json");
        Assert.Equal(
            """{"kind":"session","pid":4711,"started":1795131913123,"hwnd":132456,"cwd":"C:\\Projekte\\Cockpit","projectDir":"C:\\Users\\nutzer\\.claude\\projects\\C--Projekte-Cockpit","sessionId":"2ccd1790-c4cc-4117-b171-ba522a56c8b9","title":"Statusdatei pr\u00FCfen","state":"waiting","waitingFor":"permission","since":"2026-11-20T10:00:00+00:00","seen":"2026-11-20T09:59:30+00:00","model":"claude-opus-5-5","effort":"high","context":{"used":52000,"size":200000},"agents":{"running":2,"waiting":1},"background":1,"quota":{"windows":[{"name":"five_hour","percent":42,"resetsAt":"2026-11-20T12:00:00+00:00"},{"name":"seven_day","percent":17,"resetsAt":null}],"at":"2026-11-20T09:59:55+00:00"},"endHint":"no-conversation","updated":"2026-11-20T10:00:01.25+00:00","claudePid":4712,"attachedTo":"ab12cd34"}""",
            File.ReadAllText(path));
        Assert.Equal((byte)'{', File.ReadAllBytes(path)[0]);   // ohne BOM

        var bare = Bare();
        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(dir.Root, bare));
        Assert.Equal(
            """{"kind":"central","pid":8,"started":1795131900000,"hwnd":0,"cwd":null,"projectDir":null,"sessionId":null,"title":null,"state":"idle","waitingFor":null,"since":null,"seen":null,"model":null,"effort":null,"context":null,"agents":null,"background":0,"quota":null,"endHint":null,"updated":"2026-11-20T10:00:00+00:00","claudePid":null,"attachedTo":null}""",
            File.ReadAllText(Path.Combine(dir.Root, "8-1795131900000.json")));

        // Lesen ergibt dieselben Einträge (auch die Liste im Kontingent gleicht nach Inhalt), geordnet nach started.
        Assert.Equal([bare, full], CockpitStatusStore.ReadAll(dir.Root, AllAlive, deleteDead: false));
        var quota = full.Quota!;
        var other = Full().Quota!;
        Assert.Equal(other, quota);
        Assert.Equal(other.GetHashCode(), quota.GetHashCode());
        Assert.NotEqual(other, quota with { Windows = [new StatusQuotaWindow("five_hour", 42, T0.AddHours(2))] });
        Assert.NotEqual(other, quota with { At = T0 });
    }

    [Fact]
    public void Format_mit_frame_am_Ende()   // Lage im Rahmen der Zentrale
    {
        using var dir = new TempDir();
        // Mit Wert: "frame" ganz hinten, nach attachedTo.
        var framed = Full() with { Frame = CockpitFrameStates.Framed };
        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(dir.Root, framed));
        var path = Path.Combine(dir.Root, "4711-1795131913123.json");
        Assert.Equal(
            """{"kind":"session","pid":4711,"started":1795131913123,"hwnd":132456,"cwd":"C:\\Projekte\\Cockpit","projectDir":"C:\\Users\\nutzer\\.claude\\projects\\C--Projekte-Cockpit","sessionId":"2ccd1790-c4cc-4117-b171-ba522a56c8b9","title":"Statusdatei pr\u00FCfen","state":"waiting","waitingFor":"permission","since":"2026-11-20T10:00:00+00:00","seen":"2026-11-20T09:59:30+00:00","model":"claude-opus-5-5","effort":"high","context":{"used":52000,"size":200000},"agents":{"running":2,"waiting":1},"background":1,"quota":{"windows":[{"name":"five_hour","percent":42,"resetsAt":"2026-11-20T12:00:00+00:00"},{"name":"seven_day","percent":17,"resetsAt":null}],"at":"2026-11-20T09:59:55+00:00"},"endHint":"no-conversation","updated":"2026-11-20T10:00:01.25+00:00","claudePid":4712,"attachedTo":"ab12cd34","frame":"framed"}""",
            File.ReadAllText(path));
        Assert.Equal(framed, CockpitStatusStore.ReadAll(dir.Root, AllAlive, deleteDead: false).Single());

        // „gelöst“ ebenso; ein Wechsel der Lage allein ist neuer Inhalt.
        var detached = framed with { Frame = CockpitFrameStates.Detached };
        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(dir.Root, detached));
        Assert.EndsWith(""","attachedTo":"ab12cd34","frame":"detached"}""", File.ReadAllText(path), StringComparison.Ordinal);

        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(dir.Root, Full()));
        Assert.EndsWith(""","claudePid":4712,"attachedTo":"ab12cd34"}""", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.DoesNotContain("frame", File.ReadAllText(path), StringComparison.Ordinal);

        // Lesen: fehlt das Feld (ältere Cockpits) oder ist es null → null (= ohne Rahmen); ein unbekannter Wert bleibt Text.
        var raw = File.ReadAllText(path);
        File.WriteAllText(path, raw[..^1] + ""","frame":null}""");
        Assert.Null(CockpitStatusStore.ReadAll(dir.Root, AllAlive, deleteDead: false).Single().Frame);
        File.WriteAllText(path, raw[..^1] + ""","frame":"neu"}""");
        Assert.Equal("neu", CockpitStatusStore.ReadAll(dir.Root, AllAlive, deleteDead: false).Single().Frame);
        Assert.Equal(["framed", "detached", "none"], new[] { CockpitFrameStates.Framed, CockpitFrameStates.Detached, CockpitFrameStates.None });
    }

    // ---- archiveRoom (zu wenig Platz am Standardort) ----

    private static readonly StatusArchiveRoom RoomC = new("C:", 6L << 30, 17L << 30);

    [Fact]
    public void Statusdatei_ohne_Raum_schreibt_kein_Feld()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Root, "4711-1795131913123.json");
        // Ohne Platzmangel fehlt das Feld ganz (nicht null): die Zeile von heute bleibt wörtlich gleich, eine ältere Zentrale
        // liest dieselbe Datei wie bisher.
        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(dir.Root, Full()));
        Assert.EndsWith(""","claudePid":4712,"attachedTo":"ab12cd34"}""", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.DoesNotContain("archiveRoom", File.ReadAllText(path), StringComparison.Ordinal);

        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(dir.Root, Full() with { Frame = CockpitFrameStates.Framed }));
        Assert.EndsWith(""","attachedTo":"ab12cd34","frame":"framed"}""", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.DoesNotContain("archiveRoom", File.ReadAllText(path), StringComparison.Ordinal);

        var bare = Bare();
        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(dir.Root, bare));
        Assert.DoesNotContain("archiveRoom", File.ReadAllText(PathOf(dir.Root, bare)), StringComparison.Ordinal);
    }

    [Fact]
    public void Statusdatei_mit_Raum_rundreise()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Root, "4711-1795131913123.json");
        // Mit Wert: "archiveRoom" ganz hinten, nach frame.
        var framed = Full() with { Frame = CockpitFrameStates.Framed, ArchiveRoom = RoomC };
        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(dir.Root, framed));
        Assert.EndsWith(""","attachedTo":"ab12cd34","frame":"framed","archiveRoom":{"drive":"C:","freeBytes":6442450944,"neededBytes":18253611008}}""",
                        File.ReadAllText(path), StringComparison.Ordinal);
        Assert.Equal(framed, CockpitStatusStore.ReadAll(dir.Root, AllAlive, deleteDead: false).Single());

        // Ohne Rahmen direkt nach attachedTo.
        var room = Full() with { ArchiveRoom = RoomC };
        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(dir.Root, room));
        Assert.EndsWith(""","attachedTo":"ab12cd34","archiveRoom":{"drive":"C:","freeBytes":6442450944,"neededBytes":18253611008}}""",
                        File.ReadAllText(path), StringComparison.Ordinal);
        Assert.Equal(room, CockpitStatusStore.ReadAll(dir.Root, AllAlive, deleteDead: false).Single());

        // Derselbe Raum mit neuer Zeit ist kein neuer Inhalt; ein anderer Raum und sein Wegfall sind es.
        Assert.Equal(StatusWriteResult.Unchanged, CockpitStatusStore.Write(dir.Root, room with
        {
            ArchiveRoom = new StatusArchiveRoom("C:", 6L << 30, 17L << 30), Updated = room.Updated.AddSeconds(3),
        }));
        var less = room with { ArchiveRoom = RoomC with { FreeBytes = 5L << 30 } };
        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(dir.Root, less));
        Assert.Equal(less, CockpitStatusStore.ReadAll(dir.Root, AllAlive, deleteDead: false).Single());
        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(dir.Root, Full()));
        Assert.DoesNotContain("archiveRoom", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.Null(CockpitStatusStore.ReadAll(dir.Root, AllAlive, deleteDead: false).Single().ArchiveRoom);
    }

    [Fact]
    public void Statusdatei_ohne_archiveRoom_ergibt_null()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Root, "4711-1795131913123.json");
        // Eine Datei im Format von heute (Format_woertlich, ein Cockpit vor dem Update): gelesen wie bisher, ArchiveRoom null.
        var today = """{"kind":"session","pid":4711,"started":1795131913123,"hwnd":132456,"cwd":"C:\\Projekte\\Cockpit","projectDir":"C:\\Users\\nutzer\\.claude\\projects\\C--Projekte-Cockpit","sessionId":"2ccd1790-c4cc-4117-b171-ba522a56c8b9","title":"Statusdatei pr\u00FCfen","state":"waiting","waitingFor":"permission","since":"2026-11-20T10:00:00+00:00","seen":"2026-11-20T09:59:30+00:00","model":"claude-opus-5-5","effort":"high","context":{"used":52000,"size":200000},"agents":{"running":2,"waiting":1},"background":1,"quota":{"windows":[{"name":"five_hour","percent":42,"resetsAt":"2026-11-20T12:00:00+00:00"},{"name":"seven_day","percent":17,"resetsAt":null}],"at":"2026-11-20T09:59:55+00:00"},"endHint":"no-conversation","updated":"2026-11-20T10:00:01.25+00:00","claudePid":4712,"attachedTo":"ab12cd34"}""";
        File.WriteAllText(path, today, new UTF8Encoding(false));
        var read = CockpitStatusStore.ReadAll(dir.Root, AllAlive, deleteDead: false).Single();
        Assert.Null(read.ArchiveRoom);
        Assert.Equal(Full(), read);

        // Ausdrücklich null ebenso; ein künftiges Feld im Raum übergeht der Leser.
        File.WriteAllText(path, today[..^1] + ""","archiveRoom":null}""", new UTF8Encoding(false));
        Assert.Null(CockpitStatusStore.ReadAll(dir.Root, AllAlive, deleteDead: false).Single().ArchiveRoom);
        File.WriteAllText(path, today[..^1] + ""","archiveRoom":{"drive":"D:","freeBytes":1,"neededBytes":2,"zukunft":true}}""", new UTF8Encoding(false));
        Assert.Equal(new StatusArchiveRoom("D:", 1, 2), CockpitStatusStore.ReadAll(dir.Root, AllAlive, deleteDead: false).Single().ArchiveRoom);

        // Eine ältere Zentrale liest neue Dateien mit denselben Optionen: unbekannte Felder werden übergangen, nie abgelehnt.
        Assert.Equal(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Skip, Json.Web.UnmappedMemberHandling);
    }

    [Fact]
    public void Write_atomar_ohne_Reste()
    {
        using var dir = new TempDir();
        var folder = dir.Combine("ClaudeCockpit", "cockpits");   // Ordner fehlt noch
        var s = Full();
        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(folder, s));
        Assert.True(File.Exists(Path.Combine(folder, "4711-1795131913123.json")));
        Assert.Empty(TmpFiles(dir));

        // Eine fremde Datei am Ort der eigenen wird ersetzt.
        File.WriteAllText(PathOf(folder, s), "kein JSON");
        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(folder, s));
        Assert.Equal(s, CockpitStatusStore.ReadAll(folder, AllAlive, deleteDead: false).Single());

        // Ziel nicht ersetzbar (ein Ordner trägt den Namen): Failed, keine Ausnahme, keine temporäre Datei.
        var blocked = Full(pid: 4712);
        Directory.CreateDirectory(PathOf(folder, blocked));
        Assert.Equal(StatusWriteResult.Failed, CockpitStatusStore.Write(folder, blocked));
        Assert.Empty(TmpFiles(dir));

        // Über MaxBytes: nichts geschrieben.
        var huge = Full(pid: 4713) with { Title = new string('x', CockpitStatusStore.MaxBytes) };
        Assert.Equal(StatusWriteResult.TooLarge, CockpitStatusStore.Write(folder, huge));
        Assert.False(File.Exists(PathOf(folder, huge)));
        Assert.Empty(TmpFiles(dir));

        // Ein einsames Ersatzzeichen im Titel: keine Ausnahme, die Datei bleibt lesbar.
        var lone = Full(pid: 4714) with { Title = "a\ud800b" };
        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(folder, lone));
        Assert.Equal("a�b", CockpitStatusStore.ReadAll(folder, AllAlive, deleteDead: false).Single(e => e.Pid == 4714).Title);

        // Ungültige Argumente werfen wie üblich.
        Assert.Throws<ArgumentNullException>(() => CockpitStatusStore.Write(folder, null!));
        Assert.Throws<ArgumentNullException>(() => CockpitStatusStore.Write(null!, s));
        Assert.Throws<ArgumentException>(() => CockpitStatusStore.Write(folder, s with { State = null! }));
        Assert.Throws<ArgumentException>(() => CockpitStatusStore.Write(folder, s with { Kind = null! }));
        Assert.Throws<ArgumentException>(() => CockpitStatusStore.Write(folder, s with { Pid = 0 }));
    }

    [Fact]
    public void Write_nur_bei_Aenderung()
    {
        using var dir = new TempDir();
        var s = Full();
        var path = PathOf(dir.Root, s);
        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(dir.Root, s));
        var old = new DateTime(2026, 11, 19, 8, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, old);
        var before = File.ReadAllBytes(path);

        // Nur updated anders (oder gar nichts): nichts geschrieben, Datei byte-genau und mit altem Zeitstempel.
        Assert.Equal(StatusWriteResult.Unchanged, CockpitStatusStore.Write(dir.Root, s with { Updated = s.Updated.AddSeconds(5) }));
        Assert.Equal(StatusWriteResult.Unchanged, CockpitStatusStore.Write(dir.Root, s));
        var quota = s.Quota!;
        Assert.Equal(StatusWriteResult.Unchanged, CockpitStatusStore.Write(dir.Root, s with { Quota = quota with { Windows = [.. quota.Windows] } }));
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal(old, File.GetLastWriteTimeUtc(path));
        Assert.Empty(TmpFiles(dir));

        // Ein anderer Wert: geschrieben, samt neuem updated.
        var changed = s with { State = CockpitStates.Working, WaitingFor = null, Updated = s.Updated.AddSeconds(7) };
        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(dir.Root, changed));
        Assert.Equal(changed, CockpitStatusStore.ReadAll(dir.Root, AllAlive, deleteDead: false).Single());
        Assert.NotEqual(old, File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public void ReadAll_uebergeht()
    {
        using var dir = new TempDir();
        var good = Full();
        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(dir.Root, good));

        void Put(string name, string text) => File.WriteAllText(dir.Combine(name), text, new UTF8Encoding(false));
        static string ToJson(CockpitStatus s) => JsonSerializer.Serialize(s, Json.Web);

        // Genau MaxBytes: gilt noch; ein Byte mehr: übergangen.
        var edge = Bare(pid: 20, started: 100);
        var edgeJson = ToJson(edge);
        Put("20-100.json", edgeJson + new string(' ', CockpitStatusStore.MaxBytes - edgeJson.Length));
        Assert.Equal(CockpitStatusStore.MaxBytes, new FileInfo(dir.Combine("20-100.json")).Length);
        var big = Bare(pid: 21, started: 100);
        var bigJson = ToJson(big);
        Put("21-100.json", bigJson + new string(' ', CockpitStatusStore.MaxBytes + 1 - bigJson.Length));

        Put("22-100.json", "kein JSON");
        Put("23-100.json", "");
        Put("24-100.json", "null");
        Put("25-100.json", "[1,2]");
        Put("26-100.json", """{"kind":"session","pid":26,"started":100}""");              // ohne state
        Put("27-100.json", """{"pid":27,"started":100,"state":"idle"}""");                 // ohne kind
        Put("28-100.json", ToJson(Bare(pid: 29, started: 100)));                           // Nummer passt nicht zum Namen
        Put("30-100.json", ToJson(Bare(pid: 30, started: 101)));                           // Startzeit passt nicht zum Namen
        Put("31-100.json", """{"kind":"session","pid":31,"started":100,"state":"idle","quota":{"windows":null,"at":"2026-11-20T10:00:00+00:00"}}""");
        Put("32-100.json", """{"kind":"session","pid":32,"started":100,"state":"idle","quota":{"windows":[null],"at":"2026-11-20T10:00:00+00:00"}}""");
        Put("33-100.json", """{"kind":"session","pid":"x33","started":100,"state":"idle"}""");
        Put("34-100.json", """{"kind":"session","pid":34,"started":100,"state":"idle","title":"\ud800"}""");
        byte[] invalidUtf8 = [.. "{\"kind\":\"session\",\"pid\":35,\"started\":100,\"state\":\"idle\",\"title\":\""u8, 0xC3, 0x28, .. "\"}"u8];
        File.WriteAllBytes(dir.Combine("35-100.json"), invalidUtf8);
        Put("central-quota.json", ToJson(Bare(pid: 40, started: 100)));                    // falscher Name
        Put("41.json", ToJson(Bare(pid: 41, started: 100)));
        Put("notes.txt", ToJson(Bare(pid: 42, started: 100)));
        Put("43-100.json.0f3a.tmp", ToJson(Bare(pid: 43, started: 100)));
        Directory.CreateDirectory(dir.Combine("44-100.json"));                             // ein Ordner mit passendem Namen

        var all = CockpitStatusStore.ReadAll(dir.Root, AllAlive, deleteDead: false);
        Assert.Equal([edge, good], all);
        // Übergangen heißt nicht gelöscht.
        Assert.True(File.Exists(dir.Combine("22-100.json")));
        Assert.True(File.Exists(dir.Combine("28-100.json")));
        Assert.True(File.Exists(dir.Combine("central-quota.json")));

        // Ordner fehlt: leer, keine Ausnahme.
        Assert.Empty(CockpitStatusStore.ReadAll(dir.Combine("fehlt"), AllAlive, deleteDead: true));
        // Eine Datei statt eines Ordners: leer, keine Ausnahme.
        Assert.Empty(CockpitStatusStore.ReadAll(dir.Combine("22-100.json"), AllAlive, deleteDead: true));
    }

    [Fact]
    public void ReadAll_unbekannte_Felder_und_Werte_bleiben()
    {
        using var dir = new TempDir();
        // BOM, unbekannte Felder (auch künftige wie frame), unbekannte Werte in state, waitingFor, model, effort, kind.
        var text = "\uFEFF" + """{"kind":"session","pid":50,"started":100,"hwnd":7,"frame":"framed","frameRect":{"left":1},"state":"thinking","waitingFor":"elicitation","model":"claude-neu-9","effort":"ultra","background":2,"updated":"2026-11-20T10:00:00+00:00","zukunft":[1,2,3]}""";
        File.WriteAllText(dir.Combine("50-100.json"), text, new UTF8Encoding(false));
        File.WriteAllText(dir.Combine("51-100.json"), """{"kind":"neu","pid":51,"started":100,"state":"idle"}""");

        var all = CockpitStatusStore.ReadAll(dir.Root, AllAlive, deleteDead: false);
        Assert.Equal(2, all.Count);
        var a = all[0];
        Assert.Equal((50, 100L, 7L), (a.Pid, a.Started, a.Hwnd));
        Assert.Equal("thinking", a.State);
        Assert.Equal("elicitation", a.WaitingFor);
        Assert.Equal("claude-neu-9", a.Model);
        Assert.Equal("ultra", a.Effort);
        Assert.Equal(2, a.Background);
        Assert.Equal(T0, a.Updated);
        Assert.Null(a.Cwd);
        Assert.Null(a.Quota);
        Assert.Null(a.ClaudePid);   // Datei ohne claudePid: null
        Assert.Null(a.AttachedTo);  // Datei ohne attachedTo: null, also nicht angehängt
        Assert.Equal("neu", all[1].Kind);
        Assert.Equal(default(DateTimeOffset), all[1].Updated);   // fehlendes updated: Standardwert, kein Grund zum Übergehen
    }

    [Fact]
    public void ReadAll_tote_entfernen()
    {
        using var dir = new TempDir();
        var alive = Full(pid: 100, started: 5000);
        var dead = Full(pid: 200, started: 4000);
        var reused = Full(pid: 300, started: 3000);   // die Nummer gehört jetzt einem anderen Prozess
        foreach (var s in new[] { alive, dead, reused }) Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(dir.Root, s));
        File.WriteAllText(dir.Combine("400-100.json"), "kein JSON");   // tot und kaputt: wird trotzdem gelöscht
        File.WriteAllText(dir.Combine("central-quota.json"), "{}");     // fremd: nie gefragt, nie gelöscht

        var running = new Dictionary<int, long> { [100] = 5000, [300] = 9999 };
        var asked = new List<(int, long)>();
        bool IsAlive(int pid, long startedMs)
        {
            asked.Add((pid, startedMs));
            return running.TryGetValue(pid, out var s) && s == startedMs;
        }

        Assert.Equal([alive], CockpitStatusStore.ReadAll(dir.Root, IsAlive, deleteDead: false));
        Assert.Equal([(100, 5000L), (200, 4000L), (300, 3000L), (400, 100L)], asked.Order());
        Assert.True(File.Exists(PathOf(dir.Root, dead)));
        Assert.True(File.Exists(PathOf(dir.Root, reused)));
        Assert.True(File.Exists(dir.Combine("400-100.json")));

        Assert.Equal([alive], CockpitStatusStore.ReadAll(dir.Root, IsAlive, deleteDead: true));
        Assert.True(File.Exists(PathOf(dir.Root, alive)));
        Assert.False(File.Exists(PathOf(dir.Root, dead)));
        Assert.False(File.Exists(PathOf(dir.Root, reused)));
        Assert.False(File.Exists(dir.Combine("400-100.json")));
        Assert.True(File.Exists(dir.Combine("central-quota.json")));

        // Ausnahmen aus isAlive gehen durch.
        Assert.Throws<InvalidOperationException>(() =>
            CockpitStatusStore.ReadAll(dir.Root, (_, _) => throw new InvalidOperationException(), deleteDead: true));
    }

    [Fact]
    public void Delete_entfernt_nur_die_eigene()
    {
        using var dir = new TempDir();
        var a = Full(pid: 100, started: 5000);
        var b = Full(pid: 100, started: 6000);   // dieselbe Nummer, anderer Prozess
        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(dir.Root, a));
        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(dir.Root, b));

        CockpitStatusStore.Delete(dir.Root, 100, 5000);
        Assert.False(File.Exists(PathOf(dir.Root, a)));
        Assert.True(File.Exists(PathOf(dir.Root, b)));
        // Fehlt die Datei oder der Ordner: nichts, keine Ausnahme.
        CockpitStatusStore.Delete(dir.Root, 100, 5000);
        CockpitStatusStore.Delete(dir.Combine("fehlt"), 100, 5000);
        Assert.True(File.Exists(PathOf(dir.Root, b)));
    }

    [Fact]
    public void IsAlive_Toleranz()
    {
        using var self = Process.GetCurrentProcess();
        var pid = self.Id;
        var ms = new DateTimeOffset(self.StartTime.ToUniversalTime(), TimeSpan.Zero).ToUnixTimeMilliseconds();

        Assert.True(CockpitStatusStore.IsAlive(pid, ms));
        Assert.True(CockpitStatusStore.IsAlive(pid, ms + 900));
        Assert.True(CockpitStatusStore.IsAlive(pid, ms - 900));
        Assert.False(CockpitStatusStore.IsAlive(pid, ms + 1500));
        Assert.False(CockpitStatusStore.IsAlive(pid, ms - 1500));

        // Unbekannte Nummer (Windows vergibt nur Vielfache von 4), ungültige Nummer, Startzeit außerhalb des Bereichs.
        Assert.False(CockpitStatusStore.IsAlive(int.MaxValue, ms));
        Assert.False(CockpitStatusStore.IsAlive(0, ms));
        Assert.False(CockpitStatusStore.IsAlive(-1, ms));
        Assert.False(CockpitStatusStore.IsAlive(pid, long.MaxValue));
        Assert.False(CockpitStatusStore.IsAlive(pid, long.MinValue));
    }

    [Fact]
    public void IsAlive_Startzeit_nicht_lesbar_gilt_als_tot()
    {
        // Anders als AgentWindowRegistry.IsAlive. Die Startzeit des eigenen Prozesses ist lesbar, eine fehlende
        // Nummer ergibt keine.
        using var self = Process.GetCurrentProcess();
        Assert.NotNull(CockpitStatusStore.ProcessStartUtc(self.Id));
        Assert.Null(CockpitStatusStore.ProcessStartUtc(int.MaxValue));
        Assert.Null(CockpitStatusStore.ProcessStartUtc(0));

        // System (Nummer 4): Ohne Adminrechte ist die Startzeit nicht lesbar (gemessen am 2026-11-20: Win32Exception,
        // Fehler 5). Mit Adminrechten ist der Fall hier nicht herstellbar (xunit 2 kennt kein Assert.Skip).
        using var system = Process.GetProcessById(4);
        bool unreadable;
        try
        {
            _ = system.StartTime;
            unreadable = false;
        }
        catch (Win32Exception)
        {
            unreadable = true;
        }
        if (!unreadable) return;
        var anyMs = T0.ToUnixTimeMilliseconds();
        Assert.Null(CockpitStatusStore.ProcessStartUtc(4));
        Assert.False(CockpitStatusStore.IsAlive(4, anyMs));
        Assert.True(AgentWindowRegistry.IsAlive(4, T0));   // die Registry bleibt bei „lebend“
    }

    [Fact]
    public void Write_Ergebnisse()
    {
        // genau diese vier Ergebnisse.
        Assert.Equal(["Written", "Unchanged", "TooLarge", "Failed"], Enum.GetNames<StatusWriteResult>());

        using var dir = new TempDir();
        var s = Full();
        var path = PathOf(dir.Root, s);
        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(dir.Root, s));
        Assert.Equal(StatusWriteResult.Unchanged, CockpitStatusStore.Write(dir.Root, s with { Updated = T0.AddHours(1) }));
        var before = File.ReadAllBytes(path);

        // Zu groß: die alte Datei bleibt mit altem Inhalt stehen.
        Assert.Equal(StatusWriteResult.TooLarge,
                     CockpitStatusStore.Write(dir.Root, s with { Title = new string('x', CockpitStatusStore.MaxBytes) }));
        Assert.Equal(before, File.ReadAllBytes(path));

        // Dateifehler: Failed; der nächste Aufruf versucht es wieder, weil Write gegen die Datei vergleicht.
        var other = Full(pid: 4800);
        var blocker = PathOf(dir.Root, other);
        Directory.CreateDirectory(blocker);
        Assert.Equal(StatusWriteResult.Failed, CockpitStatusStore.Write(dir.Root, other));
        Directory.Delete(blocker);
        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(dir.Root, other));
    }

    [Fact]
    public void ReadAll_raeumt_alte_tmp_weg()
    {
        // Stirbt ein Prozess zwischen dem Anlegen der temporären Datei und dem Ersetzen, bleibt sie liegen;
        // ReadAll mit deleteDead löscht *.tmp, die älter als 1 min sind (nach ihrer Schreibzeit).
        using var dir = new TempDir();
        var alive = Full(pid: 100, started: 5000);
        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(dir.Root, alive));
        var now = DateTime.UtcNow;
        string Put(string name, TimeSpan age)
        {
            var path = dir.Combine(name);
            File.WriteAllText(path, "{}");
            File.SetLastWriteTimeUtc(path, now - age);
            return path;
        }
        var oldStatus = Put("100-5000.json.0f3a9b7c2d4e4f60a1b2c3d4e5f60718.tmp", TimeSpan.FromMinutes(2));
        var oldQuota = Put("central-quota.json.1f3a9b7c2d4e4f60a1b2c3d4e5f60718.tmp", TimeSpan.FromHours(5));
        var oldOther = Put("rest.TMP", TimeSpan.FromDays(3));
        var fresh = Put("200-6000.json.2f3a9b7c2d4e4f60a1b2c3d4e5f60718.tmp", TimeSpan.Zero);
        var young = Put("300-7000.json.3f3a9b7c2d4e4f60a1b2c3d4e5f60718.tmp", TimeSpan.FromSeconds(30));
        var future = Put("400-8000.json.4f3a9b7c2d4e4f60a1b2c3d4e5f60718.tmp", TimeSpan.FromMinutes(-10));
        var oldText = Put("notes.txt", TimeSpan.FromDays(3));
        var oldTmpl = Put("vorlage.tmpl", TimeSpan.FromDays(3));
        var folderTmp = dir.Combine("ordner.tmp");
        Directory.CreateDirectory(folderTmp);
        Directory.SetLastWriteTimeUtc(folderTmp, now.AddDays(-3));
        File.WriteAllText(dir.Combine("central-quota.json"), "{}");
        File.SetLastWriteTimeUtc(dir.Combine("central-quota.json"), now.AddDays(-3));
        string[] all = [oldStatus, oldQuota, oldOther, fresh, young, future, oldText, oldTmpl];

        // Ohne deleteDead bleibt alles.
        Assert.Equal([alive], CockpitStatusStore.ReadAll(dir.Root, AllAlive, deleteDead: false));
        Assert.All(all, p => Assert.True(File.Exists(p), p));

        // Mit deleteDead: nur die alten *.tmp (Groß/Klein egal), keine jungen, keine aus der Zukunft, nichts anderes.
        Assert.Equal([alive], CockpitStatusStore.ReadAll(dir.Root, AllAlive, deleteDead: true));
        Assert.False(File.Exists(oldStatus));
        Assert.False(File.Exists(oldQuota));
        Assert.False(File.Exists(oldOther));
        Assert.True(File.Exists(fresh));
        Assert.True(File.Exists(young));
        Assert.True(File.Exists(future));
        Assert.True(File.Exists(oldText));
        Assert.True(File.Exists(oldTmpl));
        Assert.True(Directory.Exists(folderTmp));
        Assert.True(File.Exists(dir.Combine("central-quota.json")));
        Assert.True(File.Exists(PathOf(dir.Root, alive)));
    }

    [Fact]
    public void CentralMutexName()
    {
        Assert.Equal(@"Local\ClaudeCockpit.Central", CockpitStatusPaths.CentralMutexName(null));

        var a = CockpitStatusPaths.CentralMutexName(@"C:\Temp\Cockpit Prüfung\cockpits");
        Assert.Matches(new Regex(@"^Local\\ClaudeCockpit\.Central\.[0-9a-f]{16}$"), a);
        Assert.Equal(a, CockpitStatusPaths.CentralMutexName(@"c:\temp\COCKPIT PRÜFUNG\Cockpits"));
        Assert.Equal(a, CockpitStatusPaths.CentralMutexName(@"C:\Temp\Cockpit Prüfung\cockpits\"));
        Assert.Equal(a, CockpitStatusPaths.CentralMutexName(@"C:\Temp\Cockpit Prüfung\x\..\cockpits"));
        Assert.NotEqual(a, CockpitStatusPaths.CentralMutexName(@"C:\Temp\Cockpit Prüfung\cockpits2"));
        Assert.NotEqual(a, CockpitStatusPaths.CentralMutexName(@"D:\Temp\Cockpit Prüfung\cockpits"));

        Assert.Throws<ArgumentException>(() => CockpitStatusPaths.CentralMutexName(@"relativ\cockpits"));
        Assert.Throws<ArgumentException>(() => CockpitStatusPaths.CentralMutexName(""));
    }
}
