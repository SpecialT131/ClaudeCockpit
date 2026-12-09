// HookOriginTests.cs – Absender je Hook: Absenderregel aus Kopfzeile X-Cockpit-Job und Prozess der
//                      Verbindung (HookOrigin.From), Kurzkennung aus CLAUDE_JOB_DIR (JobIdOf, IsValidJobId), Besitzer
//                      der Verbindung aus der TCP-Tabelle (HookPeerRules.FindOwner) und Elternkette (IsInTree)
// Stand: 2026-11-07
using System.Net;
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.Hooks;

namespace ClaudeCockpit.Core.Tests;

public sealed class HookOriginTests
{
    private const string JobDir = @"C:\Users\x\.claude\jobs\e111df78";

    private static HookPeer Peer(string kind) => kind switch
    {
        "eigen" => new HookPeer(45136, true),
        "fremd" => new HookPeer(44396, false),
        "unbekannt" => HookPeer.Unknown,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    // ------------------------------------------------------------------ Kurzkennung

    [Theory]
    [InlineData(@"C:\Users\x\.claude\jobs\e111df78", "e111df78")]
    [InlineData(@"C:\Users\x\.claude\jobs\e111df78\", "e111df78")]
    [InlineData(@"C:\Users\x\.claude\jobs\e111df78\/", "e111df78")]
    [InlineData("/home/x/.claude/jobs/ab12cd34", "ab12cd34")]
    [InlineData("/home/x/.claude/jobs/ab12cd34/", "ab12cd34")]
    [InlineData("e111df78", "e111df78")]
    [InlineData("", null)]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    [InlineData(@"\", null)]
    public void JobIdOf_nimmt_den_letzten_Teil_des_Pfads(string? jobDir, string? expected)
    {
        Assert.Equal(expected, HookOrigin.JobIdOf(jobDir));
    }

    [Theory]
    [InlineData(@"C:\Users\x\.claude\jobs\-rf")]
    [InlineData("..")]
    [InlineData(@"C:\Users\x\.claude\jobs\..")]
    [InlineData("a b")]
    [InlineData("e111df7ä")]
    [InlineData("e1;rm")]
    [InlineData("_e111df78")]
    [InlineData("e111df78\n")]
    public void JobIdOf_lehnt_unsichere_Kennungen_ab(string jobDir)
    {
        Assert.Null(HookOrigin.JobIdOf(jobDir));
        Assert.Null(HookOrigin.JobIdOf(new string('a', 65)));
        Assert.Equal(new string('a', 64), HookOrigin.JobIdOf(@"C:\jobs\" + new string('a', 64)));
    }

    [Fact]
    public void IsValidJobId_nach_der_Regel()
    {
        Assert.True(HookOrigin.IsValidJobId("e111df78"));
        Assert.True(HookOrigin.IsValidJobId("a"));
        Assert.True(HookOrigin.IsValidJobId("A9_-x"));
        Assert.True(HookOrigin.IsValidJobId(new string('a', 64)));
        Assert.False(HookOrigin.IsValidJobId(new string('a', 65)));
        Assert.False(HookOrigin.IsValidJobId("-rf"));
        Assert.False(HookOrigin.IsValidJobId("_a"));
        Assert.False(HookOrigin.IsValidJobId("e1/x"));
        Assert.False(HookOrigin.IsValidJobId("e1\n"));
        Assert.False(HookOrigin.IsValidJobId(""));
        Assert.False(HookOrigin.IsValidJobId(null));
    }

    // ------------------------------------------------------------------ Absenderregel

    /// <summary>Die neun Fälle der Tabelle „Absenderregel“: Kopfzeile null = fehlt ganz, "" = leer, sonst gesetzt.</summary>
    public static TheoryData<string?, string, HookOriginKind, string?, bool> Table => new()
    {
        { null, "eigen", HookOriginKind.Own, null, false },          // fehlt ganz (alte Form, Send-RtHook): egal
        { null, "fremd", HookOriginKind.Own, null, false },
        { null, "unbekannt", HookOriginKind.Own, null, false },
        { "", "eigen", HookOriginKind.Own, null, false },            // leer: eigen oder unbekannt → eigen
        { "", "unbekannt", HookOriginKind.Own, null, false },
        { "", "fremd", HookOriginKind.Foreign, null, true },         // leer, Prozess fremd → fremd mit Warnung
        { JobDir, "fremd", HookOriginKind.Foreign, "e111df78", false },
        { JobDir, "unbekannt", HookOriginKind.Foreign, "e111df78", false },
        { JobDir, "eigen", HookOriginKind.Foreign, "e111df78", true }, // gesetzt, Prozess eigen → fremd mit Warnung
    };

    [Theory]
    [MemberData(nameof(Table))]
    public void From_nach_Tabelle(string? header, string peer, HookOriginKind kind, string? jobId, bool conflict)
    {
        var p = Peer(peer);
        var origin = HookOrigin.From(header, p);
        Assert.Equal(new HookOrigin(kind, jobId, p.ProcessId, conflict), origin);
        Assert.Equal(kind == HookOriginKind.Foreign, origin.IsForeign);
    }

    [Theory]
    [InlineData("${CLAUDE_JOB_DIR}")]
    [InlineData("$CLAUDE_JOB_DIR")]
    [InlineData("{{CLAUDE_JOB_DIR}}")]
    [InlineData("  ")]
    public void From_nicht_eingesetzte_Kopfzeile_gilt_als_leer(string header)
    {
        Assert.Equal(new HookOrigin(HookOriginKind.Own, null, 45136, false), HookOrigin.From(header, Peer("eigen")));
        Assert.Equal(HookOrigin.Own, HookOrigin.From(header, Peer("unbekannt")));
        Assert.Equal(new HookOrigin(HookOriginKind.Foreign, null, 44396, true), HookOrigin.From(header, Peer("fremd")));
    }

    [Theory]   // Windows erlaubt „{“ und „$“ in Nutzernamen, CLAUDE_CONFIG_DIR ist frei
    [InlineData(@"C:\Users\a{{b\.claude\jobs\e111df78")]
    [InlineData(@"C:\Users\a$b\.claude\jobs\e111df78")]
    [InlineData(@"C:\Users\x\.claude\jobs\e111df78 {{")]
    public void From_Platzhalter_nur_am_Anfang_des_Werts(string header)
    {
        var expectedId = HookOrigin.JobIdOf(header);
        Assert.Equal(new HookOrigin(HookOriginKind.Foreign, expectedId, null, false), HookOrigin.From(header, HookPeer.Unknown));
        Assert.Equal(new HookOrigin(HookOriginKind.Foreign, expectedId, 45136, true), HookOrigin.From(header, Peer("eigen")));
        Assert.Equal("e111df78", HookOrigin.JobIdOf(@"C:\Users\a{{b\.claude\jobs\e111df78"));
    }

    [Fact]
    public void From_ungueltige_Kennung_bleibt_fremd()
    {
        Assert.Equal(new HookOrigin(HookOriginKind.Foreign, null, null, false), HookOrigin.From(@"C:\x\jobs\-rf", HookPeer.Unknown));
        Assert.Equal(new HookOrigin(HookOriginKind.Foreign, null, 44396, false), HookOrigin.From("a b", Peer("fremd")));
    }

    [Fact]
    public void Own_und_Unknown_sind_leer()
    {
        Assert.Equal(new HookOrigin(HookOriginKind.Own, null, null, false), HookOrigin.Own);
        Assert.False(HookOrigin.Own.IsForeign);
        Assert.Equal(new HookPeer(null, null), HookPeer.Unknown);
    }

    [Fact]
    public void HookEvent_traegt_den_Absender()
    {
        var body = Encoding.UTF8.GetBytes("""{"session_id":"s1"}""");
        var foreign = new HookOrigin(HookOriginKind.Foreign, "e111df78", 44396, false);
        Assert.Same(foreign, HookEvent.TryParse("Stop", body, DateTimeOffset.Now, foreign)!.Origin);
        Assert.Same(HookOrigin.Own, HookEvent.TryParse("Stop", body, DateTimeOffset.Now)!.Origin);
        Assert.Same(HookOrigin.Own, new HookEvent("Stop", JsonDocument.Parse("{}").RootElement, DateTimeOffset.Now).Origin);
    }

    // ------------------------------------------------------------------ Besitzer der Verbindung

    private static TcpRow Row(string local, int localPort, int remotePort, int pid) =>
        new(IPAddress.Parse(local), localPort, IPAddress.Loopback, remotePort, pid);

    [Fact]
    public void FindOwner_waehlt_die_Zeile_des_Clients()
    {
        var client = Row("127.0.0.1", 51000, 5000, 4711);
        var server = Row("127.0.0.1", 5000, 51000, 99);   // die Zeile des Servers selbst (Ports vertauscht)
        Assert.Equal(4711, HookPeerRules.FindOwner([client, server], 51000, 5000));
        Assert.Equal(4711, HookPeerRules.FindOwner([server, client], 51000, 5000));
        Assert.Null(HookPeerRules.FindOwner([server], 51000, 5000));
        Assert.Null(HookPeerRules.FindOwner([client, server], 51001, 5000));
        Assert.Null(HookPeerRules.FindOwner([client, server], 51000, 5001));
        Assert.Null(HookPeerRules.FindOwner([Row("10.0.0.1", 51000, 5000, 4711), server], 51000, 5000));
        Assert.Null(HookPeerRules.FindOwner([Row("127.0.0.1", 51000, 5000, 0), server], 51000, 5000));
        Assert.Null(HookPeerRules.FindOwner([], 51000, 5000));
        Assert.Equal(4712, HookPeerRules.FindOwner([Row("127.0.0.2", 51000, 5000, 4712)], 51000, 5000));   // ganz 127/8 ist Loopback
    }

    // ------------------------------------------------------------------ Elternkette

    private const int Root = 100;

    private static readonly Dictionary<int, ProcessNode> Nodes = new()
    {
        [Root] = new(10, 100),                 // Kind der ConPTY (claude.exe oder beim Rückfall cmd.exe); Eltern = Cockpit
        [10] = new(1, 50),                      // ClaudeCockpit.exe
        [200] = new(Root, 200),                 // claude.exe, Eltern cmd.exe = Wurzel
        [300] = new(200, 300),                  // curl.exe des SessionStart → claude → Wurzel
        [44396] = new(501, 600),                // Claude einer Hintergrund-Sitzung
        [501] = new(502, 590),                  // claude.exe --bg-pty-host
        [502] = new(503, 580),                  // claude.exe daemon (Supervisor)
        [503] = new(504, 20),                   // WmiPrvSE.exe
        [504] = new(4, 5),                      // svchost.exe
        [601] = new(602, 700), [602] = new(603, 690), [603] = new(604, 680), [604] = new(605, 670), [605] = new(Root, 660),
        [701] = new(702, 700), [702] = new(703, 690), [703] = new(704, 680), [704] = new(Root, 670),
        [800] = new(801, 80),                   // Eltern jünger als das Kind: Nummer neu vergeben
        [801] = new(Root, 900),
        [810] = new(811, null),                 // Startzeit unbekannt: Kette gilt weiter
        [811] = new(Root, 900),
        [820] = new(Root, 50),                  // Wurzel jünger als das Kind: Nummer der Wurzel neu vergeben
        [910] = new(911, 910),                  // Eltern fehlt in der Tabelle
        [950] = new(950, 950),                  // Eltern = sich selbst
        [960] = new(0, 960),                    // keine Eltern
    };

    private static ProcessNode? Node(int pid) => Nodes.TryGetValue(pid, out var n) ? n : null;

    [Theory]
    [InlineData(Root, true)]       // Wurzel selbst
    [InlineData(200, true)]        // claude (Eltern cmd = Wurzel)
    [InlineData(300, true)]        // curl → claude → Wurzel
    [InlineData(44396, false)]     // Hintergrund: claude → --bg-pty-host → daemon → WmiPrvSE → svchost
    [InlineData(704, true)]        // Wurzel als Eltern im ersten Schritt
    [InlineData(701, true)]        // Wurzel im vierten Schritt: noch in der Tiefe
    [InlineData(601, false)]       // Kette tiefer als 4
    [InlineData(800, false)]       // Eltern jünger als das Kind
    [InlineData(820, false)]       // Wurzel als Eltern, aber jünger als das Kind
    [InlineData(810, true)]        // Startzeit unbekannt
    [InlineData(999, false)]       // fehlender Knoten
    [InlineData(910, false)]       // Eltern fehlt
    [InlineData(950, false)]       // Eltern = sich selbst
    [InlineData(960, false)]       // keine Eltern
    [InlineData(10, false)]        // das Cockpit selbst ist kein Nachkomme der Wurzel
    public void IsInTree_Faelle(int start, bool expected)
    {
        Assert.Equal(expected, HookPeerRules.IsInTree(start, Root, Node));
    }

    [Fact]
    public void IsInTree_ohne_Wurzel_und_mit_kleiner_Tiefe()
    {
        Assert.Null(HookPeerRules.IsInTree(200, 0, Node));
        Assert.Null(HookPeerRules.IsInTree(200, -1, Node));
        Assert.Equal(4, HookPeerRules.MaxDepth);
        Assert.True(HookPeerRules.IsInTree(300, Root, Node, maxDepth: 2));
        Assert.False(HookPeerRules.IsInTree(300, Root, Node, maxDepth: 1));
        Assert.True(HookPeerRules.IsInTree(601, Root, Node, maxDepth: 5));
    }
}
