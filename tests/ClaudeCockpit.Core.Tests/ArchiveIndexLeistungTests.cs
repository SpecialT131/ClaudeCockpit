// ArchiveIndexLeistungTests.cs – Leistungs-Gate des Archiv-Index
// Stand: 2026-11-06
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using ClaudeCockpit.Core.Archive;
using Microsoft.Data.Sqlite;
using Xunit.Abstractions;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArchiveIndexLeistungTests(ITestOutputHelper output)
{
    public const string Variable = "COCKPIT_ARCHIV_LEISTUNG";
    private const long TargetBytes = 4_400_000_000;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(1);
    private static readonly ArchiveFilter All = new(null, null, null);

    [LeistungFact]
    public void Suche_und_Strang_bleiben_unter_einer_Sekunde()
    {
        var root = Environment.GetEnvironmentVariable(Variable)!;
        var run = Path.Combine(root, "lauf-" + Guid.NewGuid().ToString("N")[..8]);
        var resultFile = Path.Combine(root, "leistung-ergebnis.txt");
        var log = new StringBuilder();
        void Say(string line)
        {
            log.AppendLine(line);
            output.WriteLine(line);
            File.WriteAllText(resultFile, log.ToString());
        }
        try
        {
            var ort = Path.Combine(run, "ort");
            var watch = Stopwatch.StartNew();
            var gen = new SyntheticArchive(Path.Combine(ort, ArchiveStore.SessionsFolderName), 42);
            // Nur für einen Probelauf: COCKPIT_ARCHIV_LEISTUNG_BYTES verkleinert den Bestand.
            gen.Write(long.TryParse(Environment.GetEnvironmentVariable(Variable + "_BYTES"), out var bytes) ? bytes : TargetBytes);
            Say($"Bestand: {gen.Bytes / 1e9:F2} GB, {gen.Files} Dateien, {gen.Sessions} Sitzungen, {gen.Lines} Zeilen, erzeugt in {watch.Elapsed.TotalSeconds:F0} s");
            Say($"Gepflanzt: selten {gen.Planted["selten"]}, häufig11 {gen.Planted["haeufig11"]}, häufig20 {gen.Planted["haeufig20"]}, Teilwort {gen.Planted["teilwort"]}, mittelA {gen.Planted["mittelA"]}, mittelB {gen.Planted["mittelB"]}, Phrase {gen.Planted["phrase"]}, nur Standard-Anhang in jedem der {gen.Protocols} Protokolle");

            watch.Restart();
            using (var store = ArchiveStore.Open(ort))
            using (var index = new ArchiveIndex(store, new DirectorySource(store.SessionsRoot)))
            {
                var last = Stopwatch.StartNew();
                index.Rebuild(CancellationToken.None, new SyncProgress(p =>
                {
                    if (last.Elapsed < TimeSpan.FromSeconds(60)) return;
                    last.Restart();
                    Say($"  Index: {p.Done}/{p.Total} Sitzungen nach {watch.Elapsed.TotalSeconds:F0} s");
                }));
                Exec(store.Connection, "PRAGMA wal_checkpoint(TRUNCATE);");
                Say($"Index gebaut (Rebuild samt optimize) in {watch.Elapsed.TotalSeconds:F0} s; archive.db {store.DatabaseBytes / 1e9:F2} GB ({(double)store.DatabaseBytes / gen.Bytes:F2} × Rohdaten); ev {Count(store.Connection, "ev")} Zeilen");
                Say("Plan der Suche: " + Plan(store.Connection));
            }

            var queries = new (string Name, string Query)[]
            {
                ("selten (30 Zeichen)", SyntheticArchive.Rare),
                ("häufig (11 %)", SyntheticArchive.Frequent11),
                ("häufig (20 %)", SyntheticArchive.Frequent20),
                ("Teilwort mitten im Wort", SyntheticArchive.SubWordQuery),
                ("UND selten + häufig", SyntheticArchive.Rare + " " + SyntheticArchive.Frequent11),
                ("UND mittel + mittel", SyntheticArchive.MediumA + " " + SyntheticArchive.MediumB),
                ("Phrase", "\"" + SyntheticArchive.Phrase + "\""),
                ("nur Standard-Anhang (CLAUDE.md)", SyntheticArchive.StandardTerm),
            };
            var probe = gen.ProbeFile;
            var worst = TimeSpan.Zero;       // warm: geprüft gegen 1 s
            var coldWorst = TimeSpan.Zero;   // kalt: nur ausgegeben
            Say("| Messung | Agenten | Zeilen im gelesenen Bereich | nur Standard-Anhang | weitere | kalt ms | warm ms |");
            foreach (var (name, text) in queries)
            {
                var q = ArchiveQuery.Parse(text);
                var (cold, page) = Cold(ort, probe, Say, index => index.Search(q, All, null));
                var warm = Warm(ort, index => index.Search(q, All, null));
                worst = Max(worst, warm, warm);
                coldWorst = Max(coldWorst, cold, cold);
                Say($"| {name} | {page.Hits.Count} | {page.Hits.Sum(h => h.Events)} | {page.StandardOnlyAgents} | {(page.Next is null ? "nein" : "ja")} | {cold.TotalMilliseconds:F0} | {warm.TotalMilliseconds:F0} |");
            }

            var standard = ArchiveQuery.Parse(SyntheticArchive.StandardTerm);
            var (coldStd, list) = Cold(ort, probe, Say, index => index.StandardOnly(standard, All, null));
            var warmStd = Warm(ort, index => index.StandardOnly(standard, All, null));
            worst = Max(worst, warmStd, warmStd);
            coldWorst = Max(coldWorst, coldStd, coldStd);
            Say($"| StandardOnly, erste Seite (CLAUDE.md) | {list.Count} | {list.Sum(h => h.Events)} | – | – | {coldStd.TotalMilliseconds:F0} | {warmStd.TotalMilliseconds:F0} |");

            var frequent = ArchiveQuery.Parse(SyntheticArchive.Frequent11);
            string? next;
            IReadOnlyList<string> keys;
            using (var store = ArchiveStore.Open(ort))
            using (var index = new ArchiveIndex(store, new DirectorySource(store.SessionsRoot)))
            {
                var first = index.Search(frequent, All, null);
                next = first.Next;
                keys = first.Hits.Take(20).Select(h => h.AgentKey).ToList();
            }
            var (coldNext, second) = Cold(ort, probe, Say, index => index.Search(frequent, All, next));
            var warmNext = Warm(ort, index => index.Search(frequent, All, next));
            worst = Max(worst, warmNext, warmNext);
            coldWorst = Max(coldWorst, coldNext, coldNext);
            Say($"| häufig (11 %), Seite 2 über den Cursor | {second.Hits.Count} | {second.Hits.Sum(h => h.Events)} | {second.StandardOnlyAgents} | {(second.Next is null ? "nein" : "ja")} | {coldNext.TotalMilliseconds:F0} | {warmNext.TotalMilliseconds:F0} |");

            var (coldSnip, snippets) = Cold(ort, probe, Say, index => index.Snippets(keys, frequent));
            var warmSnip = Warm(ort, index => index.Snippets(keys, frequent));
            worst = Max(worst, warmSnip, warmSnip);
            coldWorst = Max(coldWorst, coldSnip, coldSnip);
            Say($"| Snippets für {keys.Count} Agenten ({snippets.Count} Ausschnitte) | – | – | – | – | {coldSnip.TotalMilliseconds:F0} | {warmSnip.TotalMilliseconds:F0} |");

            var big = gen.BigAgentKey;
            var (coldOpen, view) = Cold(ort, probe, Say, index => index.OpenAgent(big, frequent)!);
            var warmOpen = Warm(ort, index => index.OpenAgent(big, frequent));
            worst = Max(worst, warmOpen, warmOpen);
            coldWorst = Max(coldWorst, coldOpen, coldOpen);
            Say($"| OpenAgent 15-MB-Protokoll ({gen.BigAgentBytes / 1e6:F1} MB, {view.Items.Count} Einträge, {view.Occurrences.Count} Fundstellen) | – | – | – | – | {coldOpen.TotalMilliseconds:F0} | {warmOpen.TotalMilliseconds:F0} |");
            var (coldCount, count) = Cold(ort, probe, Say, index => index.CountOccurrences(big, frequent));
            var warmCount = Warm(ort, index => index.CountOccurrences(big, frequent));
            worst = Max(worst, warmCount, warmCount);
            coldWorst = Max(coldWorst, coldCount, coldCount);
            Say($"| CountOccurrences 15-MB-Protokoll ({count}) | – | – | – | – | {coldCount.TotalMilliseconds:F0} | {warmCount.TotalMilliseconds:F0} |");
            Say($"Längste warme Messung: {worst.TotalMilliseconds:F0} ms (Grenze {Limit.TotalMilliseconds:F0} ms); längste kalte: {coldWorst.TotalMilliseconds:F0} ms (ohne Grenze)");
            Assert.True(worst <= Limit, $"AR20 (warm) verletzt: {worst.TotalMilliseconds:F0} ms");
        }
        finally
        {
            try
            {
                SqliteConnection.ClearAllPools();
                if (Directory.Exists(run)) Directory.Delete(run, recursive: true);
                Say($"Bestand gelöscht: {!Directory.Exists(run)}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Say($"Bestand NICHT gelöscht ({e.GetType().Name}): {run}");
            }
        }
    }

    /// <summary>Kalte Messung: Dateicache verdrängen, Probe lesen (zeigt, ob es kalt war), neue Verbindung, einmal messen.</summary>
    private static (TimeSpan Elapsed, T Result) Cold<T>(string ort, string probe, Action<string> say, Func<ArchiveIndex, T> f)
    {
        var (evicted, ms) = EvictFileCache();
        var probeTime = ReadProbe(probe);
        say($"    (kalt: {evicted / 1e9:F1} GB belegt in {ms / 1000.0:F0} s; Probe: frühe Rohkopie ({new FileInfo(probe).Length / 1e6:F1} MB) gelesen in {probeTime.TotalMilliseconds:F1} ms)");
        using var store = ArchiveStore.Open(ort);
        using var index = new ArchiveIndex(store, new DirectorySource(store.SessionsRoot));
        return Time(() => f(index));
    }

    /// <summary>Warme Messung: bester von drei Läufen nach einem Lauf zum Aufwärmen, auf einer Verbindung.</summary>
    private static TimeSpan Warm<T>(string ort, Func<ArchiveIndex, T> f)
    {
        using var store = ArchiveStore.Open(ort);
        using var index = new ArchiveIndex(store, new DirectorySource(store.SessionsRoot));
        f(index);
        return Enumerable.Range(0, 3).Select(_ => Time(() => f(index)).Elapsed).Min();
    }

    /// <summary>Belegt und beschreibt Arbeitsspeicher, bis Windows nur noch ≈ 400 MB als verfügbar (frei + Standby)
    /// meldet, und gibt ihn wieder frei: Dafür räumt Windows die Standby-Liste, also den Dateicache. Braucht keine
    /// Adminrechte; hört auf, sobald eine Belegung scheitert (Grenze der Zusagen).</summary>
    private static (long Bytes, long Milliseconds) EvictFileCache()
    {
        var watch = Stopwatch.StartNew();
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!OperatingSystem.IsWindows() || !GlobalMemoryStatusEx(ref status)) return (0, 0);
        const long chunk = 128L * 1024 * 1024;
        const ulong reserve = 400UL * 1024 * 1024;
        var blocks = new List<nint>();
        long total = 0;
        try
        {
            while (GlobalMemoryStatusEx(ref status) && status.AvailPhys > reserve + (ulong)chunk && total < (long)status.TotalPhys)
            {
                var p = VirtualAlloc(0, (nuint)chunk, MemCommit | MemReserve, PageReadWrite);
                if (p == 0) break;
                blocks.Add(p);
                for (long o = 0; o < chunk; o += 4096) Marshal.WriteByte(p, (int)o, 1);
                total += chunk;
            }
        }
        finally
        {
            foreach (var p in blocks) VirtualFree(p, 0, MemRelease);
        }
        return (total, watch.ElapsedMilliseconds);
    }

    private static TimeSpan ReadProbe(string path)
    {
        var watch = Stopwatch.StartNew();
        using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20);
        var buffer = new byte[1 << 20];
        long read = 0;
        int n;
        while (read < 64L * 1024 * 1024 && (n = s.Read(buffer, 0, buffer.Length)) > 0) read += n;
        return watch.Elapsed;
    }

    private const uint MemCommit = 0x1000, MemReserve = 0x2000, MemRelease = 0x8000, PageReadWrite = 0x04;

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint VirtualAlloc(nint address, nuint size, uint allocationType, uint protect);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool VirtualFree(nint address, nuint size, uint freeType);

    private static TimeSpan Max(TimeSpan a, TimeSpan b, TimeSpan c) => new[] { a, b, c }.Max();

    private static (TimeSpan Elapsed, T Result) Time<T>(Func<T> f)
    {
        var w = Stopwatch.StartNew();
        var r = f();
        return (w.Elapsed, r);
    }

    private static void Exec(SqliteConnection db, string sql)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static long Count(SqliteConnection db, string table)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = $"SELECT count(*) FROM {table};";
        return (long)cmd.ExecuteScalar()!;
    }

    private static string Plan(SqliteConnection db)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            EXPLAIN QUERY PLAN SELECT ev.id FROM fts CROSS JOIN ev ON ev.id = fts.rowid CROSS JOIN agents a ON a.key = ev.agent
            WHERE fts MATCH 'abc' AND fts.rowid > 0 AND fts.rowid < 99 ORDER BY fts.rowid DESC LIMIT 5000;
            """;
        using var r = cmd.ExecuteReader();
        var parts = new List<string>();
        while (r.Read()) parts.Add(r.GetString(3));
        return string.Join(" | ", parts);
    }

    private sealed class SyncProgress(Action<ArchiveProgress> report) : IProgress<ArchiveProgress>
    {
        public void Report(ArchiveProgress value) => report(value);
    }
}

/// <summary>Übersprungen ohne <c>COCKPIT_ARCHIV_LEISTUNG</c> (xunit 2 kennt kein Assert.Skip; wie SymbolicLinkFact).</summary>
public sealed class LeistungFactAttribute : FactAttribute
{
    public LeistungFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ArchiveIndexLeistungTests.Variable)))
            Skip = $"Leistungsmessung nur mit {ArchiveIndexLeistungTests.Variable}=<ordner> (Plan P13).";
    }
}

/// <summary>Synthetischer Bestand wie Claudes projects\: Sitzungen mit Hauptprotokoll und Agenten, Mischung der Zeilen
/// nach Recherche 3 (je 100 Zeilen ≈ 20 api-request, 19 user mit Werkzeugergebnis, 21 attachment, 33 assistant, 1
/// queue-operation, 6 system), Standard-Anhang instructions (57 KB, gleich in jedem Protokoll), ausgelagerte Ausgaben
/// (46 KB), gepflanzte Begriffe in festen Anteilen der Ereignisse mit Text. Normale Wörter enthalten nie q, x oder j;
/// gepflanzte Begriffe immer – so treffen sie nur, wo sie gepflanzt sind.</summary>
internal sealed class SyntheticArchive
{
    public const string Rare = "qzyxwvutsrponmlkihgfedcbaqzyxw";      // 30 Zeichen
    public const string Frequent11 = "qhaefi";
    public const string Frequent20 = "qzwanz";
    public const string SubWord = "QjAgentWindowPlacementStoreQj";
    public const string SubWordQuery = "owPlac";
    public const string MediumA = "qmitta";
    public const string MediumB = "qmittb";
    public const string Phrase = "jaxo jubu";

    /// <summary>Steht nur im Standard-Anhang instructions jedes Protokolls.</summary>
    public const string StandardTerm = "qclaudemdx";
    private const string Project = "F--Leistung-Projekt";
    private const string Letters = "abcdefghiklmnoprstuvwyzäöüß";

    private readonly string _root;
    private readonly Random _rng;
    private readonly string[] _words;
    private readonly string _instructions;
    private DateTimeOffset _time = new(2025, 11, 1, 8, 0, 0, TimeSpan.Zero);
    private int _uuid;

    public SyntheticArchive(string root, int seed)
    {
        _root = root;
        _rng = new Random(seed);
        _words = new string[60_000];
        for (var i = 0; i < _words.Length; i++)
        {
            var len = 3 + _rng.Next(9);
            var sb = new StringBuilder(len);
            for (var k = 0; k < len; k++) sb.Append(Letters[_rng.Next(Letters.Length)]);
            if (_rng.Next(5) == 0) sb[0] = char.ToUpperInvariant(sb[0]);
            _words[i] = sb.ToString();
        }
        _instructions = Words(28_000, plant: false) + StandardTerm + " " + Words(29_000, plant: false);
    }

    public long Bytes { get; private set; }
    public int Files { get; private set; }
    public int Sessions { get; private set; }
    public long Lines { get; private set; }
    public string BigAgentKey { get; private set; } = "";
    public long BigAgentBytes { get; private set; }
    public int Protocols { get; private set; }

    /// <summary>Hauptprotokoll der ersten Sitzung (früh geschrieben und gelesen, also zuerst aus dem Cache verdrängt); die
    /// kalte Messung liest es zur Probe.</summary>
    public string ProbeFile { get; private set; } = "";
    public Dictionary<string, int> Planted { get; } = new() { ["selten"] = 0, ["haeufig11"] = 0, ["haeufig20"] = 0, ["teilwort"] = 0, ["mittelA"] = 0, ["mittelB"] = 0, ["phrase"] = 0 };

    public void Write(long targetBytes)
    {
        var dir = Path.Combine(_root, Project);
        Directory.CreateDirectory(dir);
        for (var s = 0; Bytes < targetBytes; s++)
        {
            var sid = $"00000000-0000-4000-8000-{s:D12}";
            var sessionDir = Path.Combine(dir, sid);
            var txt = 0;
            WriteProtocol(Path.Combine(dir, sid + ".jsonl"), sid, 380_000 + _rng.Next(140_000), isAgent: false, sessionDir, ref txt);
            if (s == 0) ProbeFile = Path.Combine(dir, sid + ".jsonl");
            var agents = 1 + _rng.Next(3);
            for (var a = 0; a < agents; a++)
            {
                var id = $"a{s:D5}{a}";
                var size = 600_000 + _rng.Next(1_200_000);
                if (s == 10 && a == 0)
                {
                    size = 15_000_000;
                    BigAgentKey = $"{sid}/{id}";
                }
                var path = Path.Combine(sessionDir, "subagents", $"agent-{id}.jsonl");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var before = Bytes;
                WriteProtocol(path, sid, size, isAgent: true, sessionDir, ref txt);
                File.WriteAllText(Path.ChangeExtension(path, ".meta.json"), $$"""{"agentType":"helfer","description":"Agent {{a}} der Sitzung {{s}}"}""");
                Files++;
                if (BigAgentKey == $"{sid}/{id}") BigAgentBytes = Bytes - before;
            }
            Sessions++;
        }
    }

    private void WriteProtocol(string path, string sid, long target, bool isAgent, string sessionDir, ref int txt)
    {
        Protocols++;
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
        using var w = new StreamWriter(stream, new UTF8Encoding(false), 1 << 20);
        long written = 0;
        void Line(string json)
        {
            w.Write(json);
            w.Write('\n');
            written += Encoding.UTF8.GetByteCount(json) + 1;
            Lines++;
        }
        Line(Envelope(sid, "user", $$"""{"role":"user","content":"{{(isAgent ? "Auftrag: " : "")}}{{Words(300, true)}}"}"""));
        Line($$"""{"type":"attachment","attachment":{"type":"instructions","content":"{{_instructions}}"},{{Tail(sid)}}}""");
        while (written < target)
        {
            var r = _rng.Next(100);
            if (r < 20) Line($$"""{"type":"api-request","body":"{{Words(5000, false)}}",{{Tail(sid)}}}""");
            else if (r < 39)
            {
                var text = Words(Exp(4200), true);
                var call = "toolu_" + (++_uuid).ToString("D10");
                if (!isAgent && txt < 1 && _rng.Next(3) == 0)
                {
                    txt++;
                    var name = $"t{_uuid:D8}.txt";
                    var outputPath = Path.Combine(sessionDir, "tool-results", name);
                    Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                    var outputText = Words(46_000, true);
                    File.WriteAllText(outputPath, outputText.Replace("\\\\", "\\"));
                    Bytes += Encoding.UTF8.GetByteCount(outputText);
                    Files++;
                    text = $"<persisted-output>\\nOutput too large (46KB). Full output saved to: C:\\\\Users\\\\demo\\\\.claude\\\\projects\\\\{Project}\\\\{sid}\\\\tool-results\\\\{name}\\n\\nPreview (first 2KB):\\n{text[..Math.Min(text.Length, 1500)]}\\n</persisted-output>";
                }
                Line(Envelope(sid, "user", $$"""{"role":"user","content":[{"tool_use_id":"{{call}}","type":"tool_result","content":"{{text}}","is_error":false}]}""",
                    $$""","toolUseResult":{"stdout":"{{text}}","stderr":"","interrupted":false,"originalFile":"{{Words(6000, false)}}"}"""));
            }
            else if (r < 60)
                Line($$"""{"type":"attachment","attachment":{"type":"hook_success","hookName":"PostToolUse","content":"{{Words(Exp(2900), true)}}"},{{Tail(sid)}}}""");
            else if (r < 80)
                Line(Envelope(sid, "assistant", $$"""{"model":"claude-test","id":"msg_{{++_uuid}}","type":"message","role":"assistant","content":[{"type":"text","text":"{{Words(Exp(600), true)}}"}],"stop_reason":"end_turn","usage":{"input_tokens":3,"cache_read_input_tokens":41234,"output_tokens":120,"service_tier":"standard"}""" + "}"));
            else if (r < 93)
                Line(Envelope(sid, "assistant", $$$"""{"model":"claude-test","id":"msg_{{{++_uuid}}}","type":"message","role":"assistant","content":[{"type":"tool_use","id":"toolu_{{{++_uuid:D10}}}","name":"Bash","input":{"command":"{{{Words(Exp(200), true)}}}","description":"{{{Words(40, false)}}}"}}],"stop_reason":"tool_use","usage":{"input_tokens":3,"output_tokens":80}}"""));
            else if (r < 94)
                Line($$"""{"type":"queue-operation","operation":"enqueue","content":"{{Words(Exp(6600), true)}}",{{Tail(sid)}}}""");
            else
                Line($$"""{"type":"system","subtype":"turn_duration","durationMs":{{_rng.Next(90000)}},{{Tail(sid)}}}""");
        }
        Bytes += written;
        Files++;
    }

    private string Envelope(string sid, string type, string message, string extra = "") =>
        $$"""{"parentUuid":"{{Guid()}}","isSidechain":false,"userType":"external","cwd":"C:\\Projekte\\Leistung","sessionId":"{{sid}}","version":"2.1.318","gitBranch":"main","type":"{{type}}","message":{{message}}{{extra}},"uuid":"{{Guid()}}","timestamp":"{{Stamp()}}"}""";

    private string Tail(string sid) => $"\"uuid\":\"{Guid()}\",\"sessionId\":\"{sid}\",\"timestamp\":\"{Stamp()}\"";

    private string Guid() => $"{_rng.Next():x8}-{_rng.Next(65536):x4}-4{_rng.Next(4096):x3}-8{_rng.Next(4096):x3}-{_rng.NextInt64(1L << 48):x12}";

    private string Stamp()
    {
        _time = _time.AddMilliseconds(400 + _rng.Next(2000));
        return _time.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
    }

    private int Exp(int mean) => (int)Math.Min(mean * 8, -mean * Math.Log(1 - _rng.NextDouble()) + 20);

    /// <summary>Text aus Wörtern (Zipf-ähnlich), Bezeichnern und Pfaden, JSON-maskiert; mit plant die gepflanzten Begriffe.</summary>
    private string Words(int chars, bool plant)
    {
        var sb = new StringBuilder(chars + 64);
        if (plant)
        {
            if (_rng.NextDouble() < 0.11) Plant(sb, Frequent11, "haeufig11");
            if (_rng.NextDouble() < 0.20) Plant(sb, Frequent20, "haeufig20");
            if (_rng.NextDouble() < 0.46) Plant(sb, SubWord, "teilwort");
            if (_rng.NextDouble() < 0.022) Plant(sb, MediumA, "mittelA");
            if (_rng.NextDouble() < 0.022) Plant(sb, MediumB, "mittelB");
            if (_rng.NextDouble() < 0.013) Plant(sb, Phrase, "phrase");
            if (_rng.NextDouble() < 0.1) Plant(sb, "jubu", null);   // Einzelwörter der Phrase, nie als Folge „jaxo jubu“
            if (_rng.NextDouble() < 0.1) Plant(sb, "jaxo", null);
            if (Planted["selten"] < 20 && _rng.NextDouble() < 20.0 / 700_000) Plant(sb, Rare, "selten");
        }
        while (sb.Length < chars)
        {
            var k = _rng.Next(40);
            if (k == 0) sb.Append("C:\\\\Projekte\\\\").Append(Word()).Append("\\\\").Append(Word()).Append(".cs");
            else if (k == 1) sb.Append(Cap(Word())).Append(Cap(Word())).Append(Cap(Word()));
            else if (k == 2) sb.Append(_rng.Next(100000));
            else sb.Append(Word());
            sb.Append(k % 7 == 0 ? ". " : " ");
        }
        return sb.ToString();
    }

    private void Plant(StringBuilder sb, string term, string? name)
    {
        sb.Append(term).Append(' ');
        if (name is not null) Planted[name]++;
    }

    private string Word()
    {
        var r = _rng.NextDouble();
        return _words[(int)(_words.Length * r * r * r)];
    }

    private static string Cap(string s) => char.ToUpperInvariant(s[0]) + s[1..];
}
