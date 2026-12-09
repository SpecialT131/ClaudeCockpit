// CentralRecentMessagesTests.cs – „Letzte Nachrichten“ der Zentrale: Ende eines Protokolls lesen, Eingaben und Antworten der
//                                 Hauptsitzung, Quelle Claudes Ordner bzw. Archiv (CentralRecentMessages)
// Zweck: gemischte
//        Zeilen (Sidechain, Werkzeuge, Meta, Befehlshüllen übergangen), Antworten einer Runde zusammengefasst, Kürzung auf
//        20 000 Zeichen, höchstens 12, ältere zuerst, kaputte Zeilen, nur das Ende der Datei (Fenster wächst bis genug), leere
//        oder fehlende Datei → not-found, unlesbar → failed, Claudes Ordner unter einer eigenen Wurzel vor dem Archiv, Archiv
//        nur lesend (ArchiveSite.OpenReadOnly, auch bei gehaltener Sperre eines anderen Cockpits).
// Stand: 2026-11-20
using System.Text;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using static ClaudeCockpit.Core.Tests.ArchiveTree;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralRecentMessagesTests
{
    private const string Id = "5e1d0c2b-aaaa-4bbb-8ccc-000000000001";
    private const string ProjectDir = "C--Projekte-Demo";

    // ── Einträge ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Gemischte_Zeilen_nur_Eingaben_und_Antworten_der_Hauptsitzung()
    {
        var items = Read(
            User("Erste Frage", "2026-11-20T09:00:00Z"),
            Answer("Ich schaue nach.", "2026-11-20T09:00:01Z"),
            ToolUse("toolu_1", "Bash", new { command = "dir" }, "2026-11-20T09:00:02Z"),
            ToolResult("toolu_1", "Ausgabe des Werkzeugs", null, "2026-11-20T09:00:03Z"),
            Answer("Fertig: alles gut.", "2026-11-20T09:00:04Z"),
            Line(new { type = "user", isMeta = true, message = new { role = "user", content = "Caveat: nur Meta" }, timestamp = "2026-11-20T09:00:05Z" }),
            User("<command-name>/model</command-name>\n<command-message>model</command-message>\n<command-args></command-args>", "2026-11-20T09:00:06Z"),
            User("<local-command-stdout>Set model to Opus</local-command-stdout>", "2026-11-20T09:00:07Z"),
            Line(new { type = "system", subtype = "local_command", content = "<local-command-stdout>Ausgabe</local-command-stdout>", timestamp = "2026-11-20T09:00:08Z" }),
            User("<system-reminder>\nNicht zeigen\n</system-reminder>", "2026-11-20T09:00:09Z"),
            Line(new { type = "user", isSidechain = true, message = new { role = "user", content = "Auftrag an den Agenten" }, timestamp = "2026-11-20T09:00:10Z" }),
            Line(new { type = "assistant", isSidechain = true, message = new { role = "assistant", content = new object[] { new { type = "text", text = "Antwort des Agenten" } } }, timestamp = "2026-11-20T09:00:11Z" }),
            Notification("toolu_9", "completed", "2026-11-20T09:00:12Z"),
            User("Another Claude session sent a message: <teammate-message teammate_id=\"alpha\" summary=\"Bericht\">Hallo Lead</teammate-message>", "2026-11-20T09:00:13Z"),
            User("[Request interrupted by user]", "2026-11-20T09:00:14Z"),
            Line(new { type = "user", isCompactSummary = true, message = new { role = "user", content = "This session is being continued from a previous conversation." }, timestamp = "2026-11-20T09:00:15Z" }),
            Line(new { type = "assistant", isApiErrorMessage = true, message = new { model = "<synthetic>", role = "assistant", content = new object[] { new { type = "text", text = "API Error: überlastet" } } }, timestamp = "2026-11-20T09:00:16Z" }),
            Line(new { type = "assistant", message = new { role = "assistant", content = new object[] { new { type = "thinking", thinking = "Nur gedacht", signature = "x" } } }, timestamp = "2026-11-20T09:00:17Z" }),
            Line(new { type = "ai-title", aiTitle = "Titel der Sitzung", sessionId = Id }),
            Line(new { type = "attachment", attachment = new { type = "queued_command", prompt = "Noch eine Frage" }, timestamp = "2026-11-20T09:00:18Z" }),
            Line(new { type = "attachment", attachment = new { type = "hook_success", content = "Hinweis vom Hook" }, timestamp = "2026-11-20T09:00:19Z" }),
            Answer("Antwort auf die zweite.", "2026-11-20T09:00:20Z"));

        Assert.Equal(
            [
                ("user", "Erste Frage", At("2026-11-20T09:00:00Z")),
                ("assistant", "Ich schaue nach.\n\nFertig: alles gut.", At("2026-11-20T09:00:04Z")),
                ("user", "Noch eine Frage", At("2026-11-20T09:00:18Z")),
                ("assistant", "Antwort auf die zweite.", At("2026-11-20T09:00:20Z")),
            ],
            items.Select(i => (i.Role, i.Text, i.At)).ToList());
    }

    [Fact]
    public void Fixture_des_Archivs_mit_jeder_Ereignisart()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "archive", "main.jsonl");
        using var stream = File.OpenRead(path);

        var items = CentralRecentMessages.ReadTail(stream);

        Assert.Equal(
            [
                (CentralMessageRoles.User, @"Bitte prüfe C:\Projekte\Demo\Lader.cs und erkläre den Lader."),
                (CentralMessageRoles.Assistant, "Ich sehe mir den Lader an."),
            ],
            items.Select(i => (i.Role, i.Text)).ToList());
    }

    [Fact]
    public void Hoechstens_12_aeltere_zuerst()
    {
        var lines = new List<string>();
        for (var n = 1; n <= 20; n++)
        {
            lines.Add(User($"Frage {n}", $"2026-11-20T09:{n:00}:00Z"));
            lines.Add(Answer($"Antwort {n}", $"2026-11-20T09:{n:00}:30Z"));
        }

        var items = Read([.. lines]);

        Assert.Equal(CentralRecentMessages.MaxItems, items.Count);
        Assert.Equal(12, CentralRecentMessages.MaxItems);
        Assert.Equal("Frage 15", items[0].Text);
        Assert.Equal("Antwort 20", items[^1].Text);
        Assert.All(items.Where((_, i) => i % 2 == 0), i => Assert.Equal(CentralMessageRoles.User, i.Role));
        Assert.All(items.Where((_, i) => i % 2 == 1), i => Assert.Equal(CentralMessageRoles.Assistant, i.Role));
    }

    [Fact]
    public void Texte_hoechstens_20000_Zeichen_samt_Auslassung_Zeilenumbrueche_bleiben()
    {
        var longPrompt = string.Concat(Enumerable.Repeat("Zeile mit Text\n", 2500));   // 37 500 Zeichen
        var part = string.Concat(Enumerable.Repeat("Antwort. ", 1000));   // 9000 Zeichen (reine Base64-Zeichen zählen nicht als Text)

        var items = Read(
            User(longPrompt, "2026-11-20T09:00:00Z"),
            Answer(part, "2026-11-20T09:00:01Z"),
            Answer(part, "2026-11-20T09:00:02Z"),
            Answer(part, "2026-11-20T09:00:03Z"));

        Assert.Equal(20_000, CentralRecentMessages.MaxChars);
        Assert.Equal(2, items.Count);
        Assert.Equal(20_000, items[0].Text.Length);
        Assert.EndsWith("…", items[0].Text, StringComparison.Ordinal);
        Assert.Contains('\n', items[0].Text);
        Assert.StartsWith("Zeile mit Text\nZeile mit Text\n", items[0].Text, StringComparison.Ordinal);
        Assert.Equal(20_000, items[1].Text.Length);
        Assert.EndsWith("…", items[1].Text, StringComparison.Ordinal);
        Assert.StartsWith(part + "\n\n", items[1].Text, StringComparison.Ordinal);
        Assert.Equal(At("2026-11-20T09:00:03Z"), items[1].At);
    }

    [Fact]
    public void Kaputte_Zeilen_werden_uebergangen_auch_die_halbe_letzte()
    {
        var content = Join(
            User("Frage", "2026-11-20T09:00:00Z"),
            "{\"type\":\"user\",\"message\":kaputt",
            Answer("Antwort", "2026-11-20T09:00:01Z")) + "{\"type\":\"user\",\"message\":{\"role\":\"user\",\"content\":\"Halb gesch";

        var items = ReadBytes(Encoding.UTF8.GetBytes(content));

        Assert.Equal(["Frage", "Antwort"], items.Select(i => i.Text).ToList());
    }

    [Fact]
    public void Zeit_fehlt_oder_ist_kaputt_ergibt_null()
    {
        var items = Read(
            Line(new { type = "user", message = new { role = "user", content = "Ohne Zeit" } }),
            Line(new { type = "assistant", message = new { role = "assistant", content = "Als Zeichenkette" }, timestamp = "gestern" }));

        Assert.Equal(
            [("user", "Ohne Zeit", (DateTimeOffset?)null), ("assistant", "Als Zeichenkette", null)],
            items.Select(i => (i.Role, i.Text, i.At)).ToList());
    }

    // ── Nur das Ende der Datei ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Liest_nur_das_Ende_der_Datei()
    {
        var lines = new List<string> { User("ALT ganz vorn", "2026-11-20T08:00:00Z"), Answer("ALTE Antwort", "2026-11-20T08:00:01Z") };
        for (var n = 0; n < 300; n++)
            lines.Add(ToolResult($"toolu_{n}", new string('x', 1000), null, "2026-11-20T08:30:00Z"));
        lines.Add(User("Neue Frage", "2026-11-20T09:00:00Z"));
        lines.Add(Answer("Neue Antwort", "2026-11-20T09:00:01Z"));
        var bytes = Encoding.UTF8.GetBytes(Join([.. lines]));
        using var stream = new CountingStream(new MemoryStream(bytes));

        var items = CentralRecentMessages.ReadTail(stream, firstWindow: 512, maxWindow: 8192, CancellationToken.None);

        Assert.Equal(["Neue Frage", "Neue Antwort"], items.Select(i => i.Text).ToList());
        Assert.True(bytes.Length > 300_000);
        Assert.True(stream.BytesRead < 512 + 2048 + 8192 + 3 * 4096, $"gelesen: {stream.BytesRead}");
    }

    [Fact]
    public void Fenster_waechst_bis_genug_Eintraege()
    {
        var lines = new List<string>();
        for (var n = 1; n <= 14; n++)
        {
            lines.Add(User($"Frage {n}", "2026-11-20T09:00:00Z"));
            lines.Add(ToolResult($"toolu_{n}", new string('x', 2000), null, "2026-11-20T09:00:01Z"));
            lines.Add(Answer($"Antwort {n}", "2026-11-20T09:00:02Z"));
        }
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(Join([.. lines])));

        var items = CentralRecentMessages.ReadTail(stream, firstWindow: 1024, maxWindow: 1 << 20, CancellationToken.None);

        Assert.Equal(12, items.Count);
        Assert.Equal("Frage 9", items[0].Text);
        Assert.Equal("Antwort 14", items[^1].Text);
    }

    [Fact]
    public void Angeschnittene_erste_Antwort_laesst_das_Fenster_wachsen()
    {
        // Antwort 1 aus zwei Texten mit viel dazwischen; das erste Fenster beginnt mitten darin. Danach 5 Paare und eine
        // offene Frage: im ersten Fenster genau 12 Einträge, der erste angeschnitten – das Fenster muss trotzdem wachsen.
        var head = Join(User("Frage 1", "2026-11-20T09:00:00Z"), Answer("A1-Anfang", "2026-11-20T09:00:01Z"));
        var filler = Join(ToolResult("toolu_f", new string('x', 4000), null, "2026-11-20T09:00:02Z"));
        var lines = new List<string> { Answer("A1-Ende", "2026-11-20T09:00:03Z") };
        for (var n = 2; n <= 6; n++)
        {
            lines.Add(User($"Frage {n}", "2026-11-20T09:01:00Z"));
            lines.Add(Answer($"Antwort {n}", "2026-11-20T09:01:01Z"));
        }
        lines.Add(User("Frage 7", "2026-11-20T09:02:00Z"));
        var tail = Join([.. lines]);
        var bytes = Encoding.UTF8.GetBytes(head + filler + tail);
        var firstWindow = Encoding.UTF8.GetByteCount(tail) + Encoding.UTF8.GetByteCount(filler) / 2;
        using var stream = new MemoryStream(bytes);

        var items = CentralRecentMessages.ReadTail(stream, firstWindow, maxWindow: 1 << 20, CancellationToken.None);

        Assert.Equal(12, items.Count);
        Assert.Equal("A1-Anfang\n\nA1-Ende", items[0].Text);
        Assert.Equal("Frage 7", items[^1].Text);
    }

    [Fact]
    public void Abbruch_wirft()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(Join(User("Frage", "2026-11-20T09:00:00Z"))));

        Assert.ThrowsAny<OperationCanceledException>(() => CentralRecentMessages.ReadTail(stream, cts.Token));
    }

    // ── Quelle: Claudes Ordner, dann das Archiv ────────────────────────────────────────────────────────────

    [Fact]
    public void Claudes_Ordner_unter_eigener_Wurzel_ueber_den_Projektordner()
    {
        using var tmp = new TempDir();
        // Wie die Zentrale: ClaudeHome.ProjectsDir mit --cockpit-archive-source; das echte Profil zählt dann nicht.
        WriteTranscript(tmp.Combine("profil", ".claude", "projects"), ProjectDir, User("Echtes Profil", "2026-11-20T08:00:00Z"));
        var projects = ClaudeHome.ProjectsDir(tmp.Combine("umgelenkt", ".claude"),
                                              name => name == "USERPROFILE" ? tmp.Combine("profil") : null);
        Assert.Equal(tmp.Combine("umgelenkt", ".claude", "projects"), projects);
        WriteTranscript(projects!, ProjectDir, User("Frage", "2026-11-20T09:00:00Z"), Answer("Antwort", "2026-11-20T09:00:01Z"));

        var result = CentralRecentMessages.Load(Id, projects, ProjectDir, [], []);

        Assert.Null(result.Error);
        Assert.Equal(CentralRecentSource.Claude, result.Source);
        Assert.Equal(["Frage", "Antwort"], result.Items.Select(i => i.Text).ToList());
    }

    [Fact]
    public void Ohne_Projektordner_findet_die_Datei_nach_ihrem_Namen()
    {
        using var tmp = new TempDir();
        var projects = tmp.Combine("projects");
        Directory.CreateDirectory(Path.Combine(projects, "C--Anderes"));
        WriteTranscript(projects, ProjectDir, User("Frage", "2026-11-20T09:00:00Z"));

        var result = CentralRecentMessages.Load(Id, projects, projectDir: null, [], []);

        Assert.Equal(CentralRecentSource.Claude, result.Source);
        Assert.Equal(["Frage"], result.Items.Select(i => i.Text).ToList());
    }

    [Fact]
    public void Leere_oder_fehlende_Datei_ist_not_found()
    {
        using var tmp = new TempDir();
        var projects = tmp.Combine("projects");
        Directory.CreateDirectory(Path.Combine(projects, ProjectDir));

        var missing = CentralRecentMessages.Load(Id, projects, ProjectDir, [], []);
        File.WriteAllBytes(Path.Combine(projects, ProjectDir, Id + ".jsonl"), []);
        var empty = CentralRecentMessages.Load(Id, projects, ProjectDir, [], []);
        var noRoot = CentralRecentMessages.Load(Id, null, null, [], []);

        foreach (var result in new[] { missing, empty, noRoot })
        {
            Assert.Equal(CentralMessagesErrors.NotFound, result.Error);
            Assert.Empty(result.Items);
            Assert.Equal(CentralRecentSource.None, result.Source);
        }
    }

    [Fact]
    public void Projektordner_mit_Pfadteilen_und_gesperrte_Wurzeln_gelten_nicht()
    {
        using var tmp = new TempDir();
        var projects = tmp.Combine("projects");
        Directory.CreateDirectory(projects);
        WriteTranscript(tmp.Root, "draussen", User("Darf nicht", "2026-11-20T09:00:00Z"));

        Assert.Null(CentralRecentMessages.TranscriptIn(projects, @"..\draussen", Id));
        Assert.Null(CentralRecentMessages.TranscriptIn(projects, "a\\b", Id));
        Assert.Null(CentralRecentMessages.TranscriptIn(projects, "a/b", Id));
        Assert.Null(CentralRecentMessages.TranscriptIn(projects, "..", Id));
        Assert.Null(CentralRecentMessages.TranscriptIn(projects, "C:", Id));
        Assert.Null(CentralRecentMessages.TranscriptIn(@"\\server\freigabe\projects", ProjectDir, Id));
        Assert.Null(CentralRecentMessages.TranscriptIn(projects, ProjectDir, "keine-kennung"));
        Assert.Equal(CentralMessagesErrors.NotFound, CentralRecentMessages.Load(Id, projects, @"..\draussen", [], []).Error);
    }

    [Fact]
    public void Unlesbare_Datei_ist_failed()
    {
        using var tmp = new TempDir();
        var projects = tmp.Combine("projects");
        var path = WriteTranscript(projects, ProjectDir, User("Frage", "2026-11-20T09:00:00Z"));
        using var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var result = CentralRecentMessages.Load(Id, projects, ProjectDir, [], []);

        Assert.Equal(CentralMessagesErrors.Failed, result.Error);
        Assert.Equal(nameof(IOException), result.Failure);   // nur der Typ fürs Protokoll
        Assert.Empty(result.Items);
    }

    [Fact]
    public void Ohne_Datei_in_Claudes_Ordner_die_Kopie_im_Archiv_nur_lesend()
    {
        using var tmp = new TempDir();
        var projects = tmp.Combine("projects");
        Directory.CreateDirectory(projects);
        var empty = tmp.Combine("leerer-ort");
        var archive = tmp.Combine("archiv");
        CreateArchive(archive, User("Frage im Archiv", "2026-11-20T09:00:00Z"), Answer("Antwort im Archiv", "2026-11-20T09:00:01Z"));
        var db = Path.Combine(archive, ArchiveStore.DatabaseFileName);
        var before = File.GetLastWriteTimeUtc(db);
        using var other = ArchiveLock.TryAcquire(archive);   // ein anderes Cockpit hält die Sperre
        Assert.NotNull(other);

        var result = CentralRecentMessages.Load(Id, projects, ProjectDir, [empty, archive], []);

        Assert.Null(result.Error);
        Assert.Equal(CentralRecentSource.Archive, result.Source);
        Assert.Equal(["Frage im Archiv", "Antwort im Archiv"], result.Items.Select(i => i.Text).ToList());
        Assert.Equal(before, File.GetLastWriteTimeUtc(db));
        Assert.False(Directory.Exists(empty));   // ein Ort ohne Datenbank bekommt nichts angelegt
    }

    [Fact]
    public void Claudes_Ordner_geht_vor_dem_Archiv()
    {
        using var tmp = new TempDir();
        var projects = tmp.Combine("projects");
        WriteTranscript(projects, ProjectDir, User("Frage live", "2026-11-20T09:00:00Z"));
        var archive = tmp.Combine("archiv");
        CreateArchive(archive, User("Frage im Archiv", "2026-11-20T08:00:00Z"));

        var result = CentralRecentMessages.Load(Id, projects, ProjectDir, [archive], []);

        Assert.Equal(CentralRecentSource.Claude, result.Source);
        Assert.Equal(["Frage live"], result.Items.Select(i => i.Text).ToList());
    }

    [Fact]
    public void Unlesbar_in_Claudes_Ordner_nimmt_das_Archiv()
    {
        using var tmp = new TempDir();
        var projects = tmp.Combine("projects");
        var path = WriteTranscript(projects, ProjectDir, User("Frage live", "2026-11-20T09:00:00Z"));
        var archive = tmp.Combine("archiv");
        CreateArchive(archive, User("Frage im Archiv", "2026-11-20T08:00:00Z"));
        using var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var result = CentralRecentMessages.Load(Id, projects, ProjectDir, [archive], []);

        Assert.Null(result.Error);
        Assert.Equal(CentralRecentSource.Archive, result.Source);
    }

    // ── Hilfen ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Antwortzeile mit einem Textblock (ArchiveTree.Text; „Text“ allein träfe den Namensraum ClaudeCockpit.Core.Text).</summary>
    private static string Answer(string text, string ts) => ArchiveTree.Text(text, ts);

    private static DateTimeOffset? At(string iso) => DateTimeOffset.Parse(iso, System.Globalization.CultureInfo.InvariantCulture);

    private static string Join(params string[] lines) => string.Concat(lines.Select(l => l + "\n"));

    private static IReadOnlyList<CentralMessageItem> Read(params string[] lines) => ReadBytes(Encoding.UTF8.GetBytes(Join(lines)));

    private static IReadOnlyList<CentralMessageItem> ReadBytes(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        return CentralRecentMessages.ReadTail(stream);
    }

    private static string WriteTranscript(string projects, string projectDir, params string[] lines)
    {
        var dir = Path.Combine(projects, projectDir);
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, Id + ".jsonl");
        File.WriteAllText(path, Join(lines));
        return path;
    }

    /// <summary>Ablageort mit einer übernommenen und indizierten Sitzung (wie nach ArchiveSync und ArchiveIndex.Update).</summary>
    private static void CreateArchive(string folder, params string[] lines)
    {
        using var site = ArchiveSite.Open(folder, [], _ => null);
        Assert.Equal(ArchiveAccess.Write, site.Access);
        var rel = $@"{ProjectDir}\{Id}.jsonl";
        var path = Path.Combine(site.Store!.SessionsRoot, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, Join(lines));
        site.Index!.Update([rel], CancellationToken.None);
        Assert.NotNull(site.Index.Session(Id));
    }

    /// <summary>Zählt die gelesenen Bytes (nur das Ende der Datei).</summary>
    private sealed class CountingStream(Stream inner) : Stream
    {
        public long BytesRead { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = inner.Read(buffer, offset, count);
            BytesRead += n;
            return n;
        }
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
