// TeamReaderTests.cs – Zerleger für Claudes Team-Config, Aufgabendateien und .session-list (TeamReader), der Leser
//                      TeamFiles mit echten Dateien unter TempDir und der Schein FakeTeamFiles
// Stand: 2026-10-28
using System.Text;
using System.Text.Json.Nodes;
using ClaudeCockpit.Core.Teams;

namespace ClaudeCockpit.Core.Tests;

public sealed class TeamReaderTests
{
    private const long AlphaJoined = 1793094445838;

    [Fact]
    public void Config_mit_Lead_und_zwei_Teammates()
    {
        var c = TeamReader.ParseConfig(T.TeamConfig(46004, ("alpha", "blue", 1793094445838), ("beta", "green", 1793094448479)))!;
        Assert.Equal(("session-2ccd1790", (int?)46004, "2ccd1790-c4cc-4117-b171-ba522a56c8b9"), (c.Name, c.LeadPid, c.LeadSessionId));
        Assert.Equal(new[]
        {
            new TeamConfigMember("team-lead", "team-lead@session-2ccd1790", null, DateTimeOffset.FromUnixTimeMilliseconds(1793094427848), true),
            new TeamConfigMember("alpha", "alpha@session-2ccd1790", "blue", DateTimeOffset.FromUnixTimeMilliseconds(1793094445838), false),
            new TeamConfigMember("beta", "beta@session-2ccd1790", "green", DateTimeOffset.FromUnixTimeMilliseconds(1793094448479), false),
        }, c.Members);
    }

    [Fact]
    public void Config_beim_Sitzungsstart_nur_Lead()   // config.json steht ≤ 0,2 s nach SessionStart, nur team-lead
    {
        var c = TeamReader.ParseConfig(T.TeamConfig(46004))!;
        Assert.Equal(new TeamConfigMember("team-lead", "team-lead@session-2ccd1790", null,
                                          DateTimeOffset.FromUnixTimeMilliseconds(T.TeamLeadJoinedMs), true),
                     Assert.Single(c.Members));

        // IsLead aus jedem Merkmal allein: name, agentType, agentId = leadAgentId; Vergleiche ordinal
        Assert.True(OnlyMember("""{"name":"chef","agentType":"team-lead"}""").IsLead);
        Assert.True(OnlyMember("""{"name":"chef","agentId":"team-lead@session-2ccd1790"}""").IsLead);
        Assert.False(OnlyMember("""{"name":"alpha","agentId":"alpha@session-2ccd1790","agentType":"general-purpose"}""").IsLead);
        Assert.False(OnlyMember("""{"name":"Team-Lead","agentType":"Team-Lead"}""").IsLead);

        // zweites oder fremdes Team: eigener Name, eigene Sitzung; ohne pid fehlt die Prozessnummer
        var other = TeamReader.ParseConfig(T.TeamConfigFor("session-11111111", "11111111-aaaa-4bbb-8ccc-000000000001", null,
                                                           ("gamma", null, 1793094500000)))!;
        Assert.Equal(("session-11111111", (int?)null, "11111111-aaaa-4bbb-8ccc-000000000001"), (other.Name, other.LeadPid, other.LeadSessionId));
        Assert.Equal(new TeamConfigMember("gamma", "gamma@session-11111111", null, DateTimeOffset.FromUnixTimeMilliseconds(1793094500000), false),
                     other.Members[1]);
    }

    [Fact]
    public void Config_tolerant()
    {
        // leadProcess fehlt oder kein Objekt; pid als Text, 0, −1, zu groß, gebrochen, null, Objekt → LeadPid null
        Assert.Null(Config(o => o.Remove("leadProcess")).LeadPid);
        Assert.Null(Config(o => o["leadProcess"] = 46004).LeadPid);
        foreach (var pid in new[] { "\"46004\"", "0", "-1", "1e20", "3.5", "2147483648", "null", "{}", "true" })
            Assert.Null(Config(o => o["leadProcess"]!["pid"] = JsonNode.Parse(pid)).LeadPid);
        Assert.Equal(int.MaxValue, Config(o => o["leadProcess"]!["pid"] = int.MaxValue).LeadPid);
        Assert.Equal(1, Config(o => o["leadProcess"]!["pid"] = 1).LeadPid);

        // members fehlt oder kein Array → leer
        Assert.Empty(Config(o => o.Remove("members")).Members);
        Assert.Empty(Config(o => o["members"] = "team-lead").Members);
        Assert.Empty(Config(o => o["members"] = new JsonObject { ["name"] = "alpha" }).Members);

        // Eintrag kein Objekt, ohne name, name leer, nur Leerraum oder kein Text → übergangen
        var members = Config(o =>
        {
            var m = o["members"]!.AsArray();
            m.Insert(0, "alpha");
            m.Insert(0, 5);
            m.Add(new JsonObject { ["agentId"] = "x@session-2ccd1790" });
            m.Add(new JsonObject { ["name"] = "" });
            m.Add(new JsonObject { ["name"] = "  " });
            m.Add(new JsonObject { ["name"] = 7 });
            m.Add(new JsonArray());
            m.Add(null);
        }).Members;
        Assert.Equal(new[] { "team-lead", "alpha" }, members.Select(m => m.Name));

        // joinedAt fehlt, als Text, gebrochen, null, außerhalb von DateTimeOffset → Joined null; die Grenzen gelten noch
        foreach (var joined in new[] { "\"1793094445838\"", "1793094445838.5", "null", "253402300800000", "-62135596800001", "1e30" })
            Assert.Null(Alpha(m => m["joinedAt"] = JsonNode.Parse(joined)).Joined);
        Assert.Null(Alpha(m => m.Remove("joinedAt")).Joined);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(253402300799999), Alpha(m => m["joinedAt"] = 253402300799999L).Joined);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(-62135596800000), Alpha(m => m["joinedAt"] = -62135596800000L).Joined);

        // color "", Leerraum oder kein Text → null; agentId fehlt → null; Name der Config fehlt oder kein Text → ""
        Assert.Null(Alpha(m => m["color"] = "").Color);
        Assert.Null(Alpha(m => m["color"] = " ").Color);
        Assert.Null(Alpha(m => m["color"] = 3).Color);
        Assert.Null(Alpha(m => m.Remove("agentId")).AgentId);
        Assert.Equal("", Config(o => o.Remove("name")).Name);
        Assert.Equal("", Config(o => o["name"] = 5).Name);
        Assert.Null(Config(o => o["leadSessionId"] = "").LeadSessionId);

        // unbekannte Felder und BOM am Anfang stören nicht
        var withBom = TeamReader.ParseConfig("\uFEFF" + ConfigJson(o =>
        {
            o["neu"] = new JsonObject { ["x"] = 1 };
            o["members"]![1]!["zukunft"] = new JsonArray(1, 2);
        }))!;
        Assert.Equal(("session-2ccd1790", (int?)46004, 2), (withBom.Name, withBom.LeadPid, withBom.Members.Count));

        // Kennungen streng (einsames Ersatzzeichen → fehlt), Anzeigetexte ersetzend (→ U+FFFD); Name ungekürzt
        var lone = Config(o =>
        {
            o["leadSessionId"] = "2ccdLONE";
            o["leadAgentId"] = "team-lead@LONE";
            o["name"] = "session-LONE";
            var a = o["members"]![1]!;
            a["name"] = "alLONE";
            a["agentId"] = "alpha@LONE";
            a["color"] = "blLONE";
            a["agentType"] = "team-leadLONE";
        });
        Assert.Equal(("session-\uFFFD", (string?)null), (lone.Name, lone.LeadSessionId));
        Assert.Equal(new TeamConfigMember("al\uFFFD", null, "bl\uFFFD", DateTimeOffset.FromUnixTimeMilliseconds(AlphaJoined), false), lone.Members[1]);
        Assert.True(lone.Members[0].IsLead);   // über name, auch wenn leadAgentId ungültig ist
        var longName = new string('n', 5000);
        Assert.Equal(longName, Alpha(m => m["name"] = longName).Name);
    }

    [Fact]
    public void Halbe_oder_kaputte_Config_ergibt_null()   // Claude ersetzt Dateien, halb gelesen
    {
        foreach (var json in new[]
                 {
                     "", "  ", "\uFEFF", "{", """{"name":"session-1","members":[{"name":"al""", "[]", "null", "\"session-1\"", "5",
                     "{\"name\":\"a\ud800\"}",   // rohes einsames Ersatzzeichen (kein Escape)
                     null!,
                 })
            Assert.Null(TeamReader.ParseConfig(json));
    }

    [Fact]
    public void Aufgabe_mit_Besitzer_und_Blockaden()
    {
        var t1 = TeamReader.ParseTask(T.TaskJson("1", "alpha.txt schreiben", "completed", "alpha", blocks: ["3"]))!;
        Assert.Equal(("1", "alpha.txt schreiben", "completed", "alpha"), (t1.Id, t1.Subject, t1.Status, t1.Owner));
        Assert.True(t1.Blocks.SequenceEqual(["3"]));
        Assert.Empty(t1.BlockedBy);

        var t3 = TeamReader.ParseTask(T.TaskJson("3", "Abschluss pruefen", "pending", blockedBy: ["1", "2"]))!;
        Assert.Equal(("3", "Abschluss pruefen", "pending", (string?)null), (t3.Id, t3.Subject, t3.Status, t3.Owner));
        Assert.Empty(t3.Blocks);
        Assert.True(t3.BlockedBy.SequenceEqual(["1", "2"]));

        Assert.Equal("in_progress", TeamReader.ParseTask(T.TaskJson("2", "beta.txt schreiben", "in_progress", "beta"))!.Status);   // A

        // gemessene Form (T, 1.json.104733.072): eingerückt, owner vor status
        const string measured = "{\n  \"id\": \"1\",\n  \"subject\": \"alpha.txt schreiben\",\n  \"description\": \"…\",\n" +
                                "  \"owner\": \"alpha\",\n  \"status\": \"completed\",\n  \"blocks\": [],\n  \"blockedBy\": []\n}";
        var m = TeamReader.ParseTask(measured)!;
        Assert.Equal(("1", "alpha.txt schreiben", "completed", "alpha", 0, 0),
                     (m.Id, m.Subject, m.Status, m.Owner, m.Blocks.Count, m.BlockedBy.Count));
    }

    [Fact]
    public void Aufgabe_tolerant()
    {
        // id als ganze Zahl → Text; fehlt, leer, gebrochen, kein Text, ungültiger Text → ganze Datei null
        Assert.Equal("3", ParsedTask(o => o["id"] = 3)!.Id);
        Assert.Null(ParsedTask(o => o.Remove("id")));
        foreach (var id in new[] { "\"\"", "\"  \"", "3.5", "true", "null", "{}", "[\"1\"]", "1e30", "\"1LONE\"" })
            Assert.Null(ParsedTask(o => o["id"] = JsonNode.Parse(id)));

        // subject fehlt oder kein Text → ""; ersetzend; einzeilig und höchstens 200 Zeichen
        Assert.Equal("", ParsedTask(o => o.Remove("subject"))!.Subject);
        Assert.Equal("", ParsedTask(o => o["subject"] = 5)!.Subject);
        Assert.Equal("a\uFFFD", ParsedTask(o => o["subject"] = "aLONE")!.Subject);
        Assert.Equal("Zeile1 Zeile2 mit Leerraum", ParsedTask(o => o["subject"] = "Zeile1\nZeile2\t  mit Leerraum ")!.Subject);
        var clipped = ParsedTask(o => o["subject"] = new string('x', 1_000_000))!.Subject;
        Assert.Equal((200, '…'), (clipped.Length, clipped[^1]));
        Assert.Equal(string.Concat(Enumerable.Repeat("ab ", 66)) + "a…",
                     ParsedTask(o => o["subject"] = string.Concat(Enumerable.Repeat("ab\n", 100_000)))!.Subject);

        // geglättet werden nur die ersten 4096 Zeichen: ein Betreff erst
        // hinter so viel Leerraum fällt weg
        Assert.Equal("Betreff", ParsedTask(o => o["subject"] = new string(' ', 4089) + "Betreff")!.Subject);
        Assert.Equal("", ParsedTask(o => o["subject"] = new string(' ', 4096) + "Betreff")!.Subject);

        // status fehlt, unbekannt, andere Schreibweise, kein Text, ungültig → null
        Assert.Null(ParsedTask(o => o.Remove("status")));
        foreach (var status in new[] { "\"deleted\"", "\"Pending\"", "\"\"", "1", "null", "\"pendingLONE\"" })
            Assert.Null(ParsedTask(o => o["status"] = JsonNode.Parse(status)));

        // owner "", Leerraum, kein Text oder ungültig → null
        foreach (var owner in new[] { "\"\"", "\"  \"", "5", "null", "\"alLONE\"" })
            Assert.Null(ParsedTask(o => o["owner"] = JsonNode.Parse(owner))!.Owner);

        // blocks/blockedBy: Text oder ganze Zahl → Text; anderes übergangen; kein Array oder fehlt → leer
        var mixed = ParsedTask(o => o["blocks"] = JsonNode.Parse("""["4", 5, {}, [], true, null, "", "  ", "6LONE", 7.5, "8"]"""))!;
        Assert.Equal(new[] { "4", "5", "8" }, mixed.Blocks);
        Assert.Empty(ParsedTask(o => o["blockedBy"] = "1")!.BlockedBy);
        Assert.Empty(ParsedTask(o => o["blockedBy"] = new JsonObject())!.BlockedBy);
        Assert.Empty(ParsedTask(o => o.Remove("blocks"))!.Blocks);

        // BOM und unbekannte Felder (activeForm, Notiz vom 2026-10-19) stören nicht
        Assert.Equal("1", TeamReader.ParseTask("\uFEFF" + TaskJson(o => o["activeForm"] = "Schreibt alpha.txt"))!.Id);

        // halbe Datei, kaputt, Wurzel kein Objekt, rohes einsames Ersatzzeichen → null, kein Wurf
        foreach (var json in new[]
                 {
                     "", " ", "{", "{\"id\":\"1\",\"subject\":\"al", "[]", "null", "\"1\"",
                     "{\"id\":\"1\",\"subject\":\"a\ud800\",\"status\":\"pending\"}",
                     null!,
                 })
            Assert.Null(TeamReader.ParseTask(json));
    }

    [Fact]
    public void Dateinamen_der_Aufgaben()   // .lock, .highwatermark, *.tmp.*
    {
        foreach (var name in new[] { "1.json", "12.json", "500.json", "3.JSON", "3.Json", "999999999.json", "0.json" })
            Assert.True(TeamReader.IsTaskFileName(name), name);
        foreach (var name in new[]
                 {
                     ".lock", ".highwatermark", ".session-list", "3.json.tmp.0e8fbba9", "team-lead.json.tmp.0e8fbba9",
                     "config.json", "a.json", "1.json.bak", ".json", "-1.json", "1 .json", " 1.json", "1.json ", "\u0661.json",
                     "1234567890.json", "", "1.jso", "1json", "1.jſon", "1.json\0", null!,
                 })
            Assert.False(TeamReader.IsTaskFileName(name), name);
    }

    [Fact]
    public void Liste_nach_clear()   // .session-list = „session-bfd0ed3e“
    {
        Assert.Equal("session-bfd0ed3e", TeamReader.ParseSessionList("session-bfd0ed3e"));   // gemessen ohne Zeilenumbruch
        Assert.Equal("session-bfd0ed3e", TeamReader.ParseSessionList("\uFEFFsession-bfd0ed3e\r\n"));
        Assert.Equal("session-1", TeamReader.ParseSessionList("session-1\nsession-2"));
        Assert.Equal("session-1", TeamReader.ParseSessionList("\r\n  \n  session-1  \r\n"));
        Assert.Equal("Meine_Liste.v2", TeamReader.ParseSessionList("Meine_Liste.v2"));   // benannte Liste (nicht gemessen)
        Assert.Equal(new string('a', 100), TeamReader.ParseSessionList(new string('a', 100)));
        foreach (var text in new[]
                 {
                     "", "  ", "\uFEFF", "..", ".", "...", "a.", "a\\b", "a/b", "C:x", new string('a', 101), "a b", "ä",
                     "a\ud800", "session-1 x", "\t\r\n", null!,
                 })
            Assert.Null(TeamReader.ParseSessionList(text));
    }

    [Fact]
    public void TeamFiles_liest_nur_lesend()   // Abnahme 8: nie schreiben, umbenennen oder löschen
    {
        using var tmp = new TempDir();
        var path = tmp.Combine("config.json");
        var text = T.TeamConfig(46004, ("alpha", "blue", AlphaJoined));
        File.WriteAllText(path, text, new UTF8Encoding(false));
        var written = File.GetLastWriteTimeUtc(path);
        var files = new TeamFiles();

        // ein Halter mit FileShare.Read verweigert jedem anderen das Schreiben: Lesen geht nur, wenn wir nur lesen
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Equal(text, files.ReadSmall(path));

        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            Assert.Equal(text, files.ReadSmall(path));
            Assert.Equal(new[] { "config.json" }, files.ListFiles(tmp.Root));
            Assert.Equal("config.json", Assert.Single(files.ListEntries(tmp.Root)!).Name);
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);   // sonst scheitert das Aufräumen von TempDir
        }

        Assert.Equal(written, File.GetLastWriteTimeUtc(path));
        Assert.Equal(text, File.ReadAllText(path));
        Assert.Equal(new[] { path }, Directory.GetFileSystemEntries(tmp.Root));   // nichts angelegt
    }

    [Fact]
    public void TeamFiles_Ergebnisse()
    {
        using var tmp = new TempDir();
        var files = new TeamFiles();
        var path = tmp.Combine("1.json");
        File.WriteAllText(path, "{}");

        // Schreiber, der Lesen, Schreiben und Löschen teilt (wie Claude) → Text; exklusiv gesperrt → null
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
            Assert.Equal("{}", files.ReadSmall(path));
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Null(files.ReadSmall(path));

        // fehlt, Ordner fehlt, ein Ordner → null
        Assert.Null(files.ReadSmall(tmp.Combine("2.json")));
        Assert.Null(files.ReadSmall(tmp.Combine("fehlt", "1.json")));
        Directory.CreateDirectory(tmp.Combine("ordner.json"));
        Assert.Null(files.ReadSmall(tmp.Combine("ordner.json")));

        // Grenze 256 KiB
        Assert.Equal((262_144, 1000), (TeamFiles.MaxBytes, TeamFiles.MaxListed));
        File.WriteAllBytes(path, Enumerable.Repeat((byte)'x', TeamFiles.MaxBytes).ToArray());
        Assert.Equal(TeamFiles.MaxBytes, files.ReadSmall(path)!.Length);
        File.WriteAllBytes(path, Enumerable.Repeat((byte)'x', TeamFiles.MaxBytes + 1).ToArray());
        Assert.Null(files.ReadSmall(path));

        // BOM bleibt als U+FEFF (die Zerleger übergehen es)
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, (byte)'{', (byte)'}']);
        Assert.Equal("\uFEFF{}", files.ReadSmall(path));
        Assert.NotNull(TeamReader.ParseTask("\uFEFF" + T.TaskJson("1", "a", "pending")));

        Assert.Throws<ArgumentNullException>(() => files.ReadSmall(null!));
    }

    [Fact]
    public void TeamFiles_ListFiles()
    {
        using var tmp = new TempDir();
        var dir = tmp.Combine("tasks", "session-2ccd1790");
        Directory.CreateDirectory(Path.Combine(dir, "inboxes"));
        File.WriteAllText(Path.Combine(dir, "inboxes", "alpha.json"), "[]");
        foreach (var name in new[] { "1.json", ".lock", "3.json.tmp.ab" }) File.WriteAllText(Path.Combine(dir, name), "");
        File.SetAttributes(Path.Combine(dir, ".lock"), FileAttributes.Hidden);   // versteckte Dateien zählen mit
        var files = new TeamFiles();

        Assert.Equal(new[] { ".lock", "1.json", "3.json.tmp.ab" }, files.ListFiles(dir)!.Order(StringComparer.Ordinal));
        Assert.Equal(new[] { ".lock", "1.json", "3.json.tmp.ab" }, files.ListFiles(dir + "\\")!.Order(StringComparer.Ordinal));

        // Ordner fehlt (auch unter einer Datei) oder ist leer → leer; Fehler beim Auflisten → null, damit der Aufrufer den
        // letzten Stand behält
        Directory.CreateDirectory(tmp.Combine("leer"));
        Assert.Equal(Array.Empty<string>(), files.ListFiles(tmp.Combine("fehlt")));
        Assert.Equal(Array.Empty<string>(), files.ListFiles(Path.Combine(dir, "1.json", "unter")));
        Assert.Equal(Array.Empty<string>(), files.ListFiles(tmp.Combine("leer")));
        Assert.Null(files.ListFiles(Path.Combine(dir, "1.json")));   // eine Datei statt eines Ordners: IOException
        if (ListingDenied(DeniedDirectory)) Assert.Null(files.ListFiles(DeniedDirectory));   // kein Zugriff

        var many = tmp.Combine("viele");
        Directory.CreateDirectory(many);
        for (var i = 1; i <= 1005; i++) File.WriteAllText(Path.Combine(many, $"{i}.json"), "");
        Assert.Equal(1000, files.ListFiles(many)!.Count);

        Assert.Throws<ArgumentNullException>(() => files.ListFiles(null!));
    }

    [Fact]
    public void TeamFiles_ListEntries_mit_Länge_und_Zeit()   // nur geänderte Dateien öffnen
    {
        using var tmp = new TempDir();
        var dir = tmp.Combine("tasks", "s");
        Directory.CreateDirectory(Path.Combine(dir, "inboxes"));
        var task = Path.Combine(dir, "1.json");
        File.WriteAllText(task, "{\"id\":\"1\"}", new UTF8Encoding(false));   // 10 Bytes
        File.WriteAllText(Path.Combine(dir, ".lock"), "");
        var when = new DateTime(2026, 10, 27, 9, 47, 22, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(task, when);
        var files = new TeamFiles();

        Assert.Equal(new[]
                     {
                         new TeamFileInfo(".lock", 0, File.GetLastWriteTimeUtc(Path.Combine(dir, ".lock"))),
                         new TeamFileInfo("1.json", 10, when),
                     },
                     files.ListEntries(dir)!.OrderBy(e => e.Name, StringComparer.Ordinal));
        Assert.Equal(DateTimeKind.Utc, files.ListEntries(dir)![0].LastWriteUtc.Kind);

        // fehlt oder leer → leer; Fehler beim Auflisten → null
        Directory.CreateDirectory(tmp.Combine("leer"));
        Assert.Equal(Array.Empty<TeamFileInfo>(), files.ListEntries(tmp.Combine("fehlt")));
        Assert.Equal(Array.Empty<TeamFileInfo>(), files.ListEntries(Path.Combine(task, "unter")));
        Assert.Equal(Array.Empty<TeamFileInfo>(), files.ListEntries(tmp.Combine("leer")));
        Assert.Null(files.ListEntries(task));   // eine Datei statt eines Ordners
        if (ListingDenied(DeniedDirectory)) Assert.Null(files.ListEntries(DeniedDirectory));

        var many = tmp.Combine("viele");
        Directory.CreateDirectory(many);
        for (var i = 1; i <= 1005; i++) File.WriteAllText(Path.Combine(many, $"{i}.json"), "");
        Assert.Equal(1000, files.ListEntries(many)!.Count);

        Assert.Throws<ArgumentNullException>(() => files.ListEntries(null!));
    }

    [Fact]
    public void FakeTeamFiles_wie_TeamFiles()
    {
        const string dir = @"C:\c\tasks\s";
        var fake = new FakeTeamFiles();
        fake.Put(@"C:\c\tasks\s\1.json", "{…}");
        fake.Put(@"C:\c\tasks\s\.lock", "");
        fake.Put(@"C:\c\tasks\s\2.json", null);   // vorhanden, nicht lesbar
        fake.Put(@"C:\c\tasks\s\inboxes\team-lead.json", "[]");
        fake.Put(@"C:\c\tasks\s2\1.json", "{}");
        fake.Put(@"C:\c\teams\s\config.json", "{}");

        // ordinal sortiert, ohne Unterordner; Groß-/Kleinschreibung und abschließendes „\“ egal
        Assert.Equal(new[] { ".lock", "1.json", "2.json" }, fake.ListFiles(dir));
        Assert.Equal(new[] { ".lock", "1.json", "2.json" }, fake.ListFiles(@"c:\C\TASKS\S\"));
        Assert.Equal(Array.Empty<string>(), fake.ListFiles(@"C:\c\tasks\fehlt"));   // fehlt → leer, nicht null

        // Text, nicht lesbar, fehlt, ein Ordner
        Assert.Equal("{…}", fake.ReadSmall(@"C:\c\tasks\s\1.json"));
        Assert.Equal("{…}", fake.ReadSmall(@"c:\C\tasks\S\1.JSON"));
        Assert.Null(fake.ReadSmall(@"C:\c\tasks\s\2.json"));
        Assert.Null(fake.ReadSmall(@"C:\c\tasks\s\9.json"));
        Assert.Null(fake.ReadSmall(dir));
        Assert.Equal(new[] { @"C:\c\tasks\s\1.json", @"c:\C\tasks\S\1.JSON", @"C:\c\tasks\s\2.json", @"C:\c\tasks\s\9.json", dir },
                     fake.ReadPaths);
        Assert.Equal(5, fake.Reads);

        // ListEntries: Länge in UTF-8-Bytes, Zeit = Zähler je Put (gleicher Inhalt, neue Zeit)
        var before = fake.ListEntries(dir)!.Single(e => e.Name == "1.json");
        Assert.Equal(Encoding.UTF8.GetByteCount("{…}"), before.Length);
        fake.Put(@"C:\c\tasks\s\1.json", "{…}");
        var after = fake.ListEntries(dir)!.Single(e => e.Name == "1.json");
        Assert.Equal(before.Length, after.Length);
        Assert.True(after.LastWriteUtc > before.LastWriteUtc);
        Assert.Equal(new[] { ".lock", "1.json", "2.json" }, fake.ListEntries(dir)!.Select(e => e.Name));

        // Remove, RemoveDirectory (nur darunter, nicht „s2“ und nicht der Team-Ordner); entfernter Ordner → leer
        fake.Remove(@"C:\c\tasks\s\1.json");
        Assert.Null(fake.ReadSmall(@"C:\c\tasks\s\1.json"));
        Assert.Equal(new[] { ".lock", "2.json" }, fake.ListFiles(dir));
        fake.RemoveDirectory(dir);
        Assert.Equal(Array.Empty<string>(), fake.ListFiles(dir));
        Assert.Equal(Array.Empty<TeamFileInfo>(), fake.ListEntries(dir));
        Assert.Equal(Array.Empty<string>(), fake.ListFiles(@"C:\c\tasks\s\inboxes"));
        Assert.Equal(new[] { "1.json" }, fake.ListFiles(@"C:\c\tasks\s2"));
        Assert.Equal("{}", fake.ReadSmall(@"C:\c\teams\s\config.json"));

        // FailList: Auflisten scheitert, Lesen geht weiter
        fake.FailList.Add(@"C:\c\tasks\s2\");
        Assert.Null(fake.ListFiles(@"C:\c\tasks\s2"));
        Assert.Null(fake.ListEntries(@"c:\c\tasks\S2"));
        Assert.Equal("{}", fake.ReadSmall(@"C:\c\tasks\s2\1.json"));

        // Zähler: jedes ListFiles und ListEntries zählt in Lists, jedes ReadSmall in Reads
        Assert.Equal((13, 8), (fake.Lists, fake.Reads));
    }

    // ------------------------------------------------------------------ Helfer

    /// <summary>Ordner ohne Leserecht für Nutzer und Administratoren (nur SYSTEM). Unter <see cref="TempDir"/> entstünde
    /// einer nur mit einer Rechteänderung; geprüft wird deshalb nur, wo es ihn gibt (<see cref="ListingDenied"/>).</summary>
    private const string DeniedDirectory = @"C:\System Volume Information";

    /// <summary>true, wenn das Auflisten des Ordners mit <see cref="UnauthorizedAccessException"/> scheitert (Vorbedingung,
    /// im Test selbst gemessen).</summary>
    private static bool ListingDenied(string directory)
    {
        try
        {
            _ = Directory.EnumerateFiles(directory, "*", new EnumerationOptions { IgnoreInaccessible = false }).Any();
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static TeamConfigMember OnlyMember(string memberJson) =>
        Assert.Single(TeamReader.ParseConfig(
            $$"""{"name":"session-2ccd1790","leadAgentId":"team-lead@session-2ccd1790","members":[{{memberJson}}]}""")!.Members);

    private static string ConfigJson(Action<JsonObject> change)
    {
        var o = JsonNode.Parse(T.TeamConfig(46004, ("alpha", "blue", AlphaJoined)))!.AsObject();
        change(o);
        return o.ToJsonString().Replace("LONE", @"\ud800");
    }

    private static TeamConfig Config(Action<JsonObject> change) => TeamReader.ParseConfig(ConfigJson(change))!;

    private static TeamConfigMember Alpha(Action<JsonObject> change) =>
        Config(o => change(o["members"]![1]!.AsObject())).Members.Single(m => !m.IsLead);

    /// <summary>Aufgabe 1 mit Besitzer und je einer Blockade, geändert; „LONE“ wie bei <see cref="ConfigJson"/>.</summary>
    private static string TaskJson(Action<JsonObject> change)
    {
        var o = JsonNode.Parse(T.TaskJson("1", "A", "pending", "alpha", blocks: ["3"], blockedBy: ["2"]))!.AsObject();
        change(o);
        return o.ToJsonString().Replace("LONE", @"\ud800");
    }

    private static TaskFile? ParsedTask(Action<JsonObject> change) => TeamReader.ParseTask(TaskJson(change));
}
