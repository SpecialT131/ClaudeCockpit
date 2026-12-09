// HookPeerResolveTests.cs
// Stand: 2026-11-10
using System.Net;
using ClaudeCockpit.Core.Hooks;

namespace ClaudeCockpit.Core.Tests;

public sealed class HookPeerResolveTests
{
    private const int ServerPort = 5000;
    private const int Cockpit = 100;
    private const int Cmd = 200;           // Rückfall über cmd.exe: Wurzel ist cmd.exe
    private const int ClaudeUnderCmd = 300;
    private const int MainClaude = 45136;  // Hauptsitzung (Wurzel ohne Rückfall)
    private const int MainCurl = 900;
    private const int Supervisor = 36048;
    private const int BgClaude = 44396;    // Hintergrund-Sitzung
    private const int BgCurl = 901;
    private const int OrphanCurl = 902;    // Elternprozess fehlt in der Liste

    private static readonly IReadOnlyList<TcpRow> Rows =
    [
        Server(51000), Client(51000, MainClaude),
        Server(51001), Client(51001, MainCurl),
        Server(51002), Client(51002, BgClaude),
        Server(51003), Client(51003, BgCurl),
        Server(51004), Client(51004, ClaudeUnderCmd),
        Server(51005), Client(51005, OrphanCurl),
    ];

    private static readonly Dictionary<int, int> Parents = new()
    {
        [Cockpit] = 50,
        [MainClaude] = Cockpit,
        [MainCurl] = MainClaude,
        [Cmd] = Cockpit,
        [ClaudeUnderCmd] = Cmd,
        [Supervisor] = 7000,
        [BgClaude] = Supervisor,
        [BgCurl] = BgClaude,
        [OrphanCurl] = 999,   // 999 läuft nicht mehr (Claude beendet, während sein curl noch sendet)
    };

    private int _parentReads;

    private IReadOnlyDictionary<int, int> ReadParents()
    {
        _parentReads++;
        return Parents;
    }

    // Startzeiten in Startreihenfolge (Eltern vor Kindern), damit die Altersprüfung von IsInTree nie greift.
    private static long? Created(int pid) => pid switch
    {
        50 => 1, Cockpit => 2, Cmd => 3, ClaudeUnderCmd => 4, MainClaude => 5, MainCurl => 6,
        7000 => 7, Supervisor => 8, BgClaude => 9, BgCurl => 10, OrphanCurl => 11,
        _ => null,
    };

    private HookPeer Resolve(int clientPort, int root, string route = "PreToolUse") =>
        HookPeerRules.Resolve(Rows, new HookConnection(clientPort, ServerPort, route), root, ReadParents, Created);

    [Fact]
    public void Http_Hook_der_Hauptsitzung_ohne_Prozessliste()
    {
        Assert.Equal(new HookPeer(MainClaude, true), Resolve(51000, MainClaude));
        Assert.Equal(0, _parentReads);
    }

    [Fact]
    public void SessionStart_der_Hauptsitzung_nimmt_den_Elternprozess_von_curl()
    {
        Assert.Equal(new HookPeer(MainClaude, true), Resolve(51001, MainClaude, "SessionStart"));
        Assert.Equal(1, _parentReads);
    }

    [Fact]
    public void InstructionsLoaded_nimmt_den_Elternprozess_von_curl()
    {
        // Wie SessionStart: Der Hook läuft über curl.exe.
        Assert.Equal(new HookPeer(MainClaude, true), Resolve(51001, MainClaude, "InstructionsLoaded"));
        Assert.Equal(new HookPeer(BgClaude, false), Resolve(51003, MainClaude, "InstructionsLoaded"));
        Assert.Equal(2, _parentReads);
    }

    [Fact]
    public void Ohne_SessionStart_zaehlt_curl_selbst()
    {
        // Ein HTTP-Hook aus einem Kind der Wurzel (Route nicht SessionStart): Absender ist der Besitzer selbst, im Baum.
        Assert.Equal(new HookPeer(MainCurl, true), Resolve(51001, MainClaude));
        Assert.Equal(1, _parentReads);
    }

    [Fact]
    public void Hintergrund_Sitzung_ist_fremd()
    {
        Assert.Equal(new HookPeer(BgClaude, false), Resolve(51002, MainClaude));
        Assert.Equal(new HookPeer(BgClaude, false), Resolve(51003, MainClaude, "SessionStart"));
        Assert.Equal(2, _parentReads);   // je Aufruf höchstens einmal
    }

    [Fact]
    public void Rueckfall_ueber_cmd_exe_liegt_im_Baum()
    {
        Assert.Equal(new HookPeer(ClaudeUnderCmd, true), Resolve(51004, Cmd));
        Assert.Equal(new HookPeer(MainClaude, false), Resolve(51000, Cmd));
    }

    [Fact]
    public void Unbekannte_Verbindung_ist_unbekannt()
    {
        Assert.Same(HookPeer.Unknown, Resolve(59999, MainClaude));
        Assert.Same(HookPeer.Unknown, Resolve(59999, 0, "SessionStart"));
        Assert.Equal(0, _parentReads);
    }

    [Fact]
    public void Ohne_Wurzel_nur_der_Absender()
    {
        Assert.Equal(new HookPeer(MainClaude, null), Resolve(51000, 0));
        Assert.Equal(0, _parentReads);   // ohne SessionStart braucht der Absender keine Liste
        Assert.Equal(new HookPeer(MainClaude, null), Resolve(51001, 0, "SessionStart"));
        Assert.Equal(1, _parentReads);
        Assert.Equal(new HookPeer(BgClaude, null), Resolve(51002, -1));
    }

    [Fact]
    public void SessionStart_mit_beendetem_oder_fehlendem_Elternprozess()
    {
        // Eltern 999 läuft nicht mehr (steht nicht in der Liste): Absender ist 999, die Kette bricht dort ab (fremd).
        Assert.Equal(new HookPeer(999, false), Resolve(51005, MainClaude, "SessionStart"));
        Assert.Equal(new HookPeer(OrphanCurl, false), Resolve(51005, MainClaude));
        // curl fehlt ganz in der Liste: Absender ist der Besitzer
        var rows = new List<TcpRow>(Rows) { Server(51006), Client(51006, 4242) };
        var peer = HookPeerRules.Resolve(rows, new HookConnection(51006, ServerPort, "SessionStart"), MainClaude, ReadParents, Created);
        Assert.Equal(new HookPeer(4242, false), peer);
    }

    [Fact]
    public void Route_SessionStart_genau()
    {
        Assert.Equal(new HookPeer(MainCurl, true), Resolve(51001, MainClaude, "sessionstart"));
        Assert.Equal(new HookPeer(MainClaude, true), Resolve(51001, MainClaude, "SessionStart"));
    }

    [Fact]   // eine gescheiterte Prozessliste macht nie „fremd“
    public void Gescheiterte_Prozessliste_ist_unbekannt()
    {
        IReadOnlyDictionary<int, int> Failed()
        {
            _parentReads++;
            return new Dictionary<int, int>();
        }
        HookPeer R(int clientPort, int root, string route = "PreToolUse") =>
            HookPeerRules.Resolve(Rows, new HookConnection(clientPort, ServerPort, route), root, Failed, Created);

        Assert.Equal(new HookPeer(ClaudeUnderCmd, null), R(51004, Cmd));                 // Rückfall über cmd.exe
        Assert.Equal(new HookPeer(MainCurl, null), R(51001, MainClaude, "SessionStart"));  // Eltern von curl unbekannt
        Assert.Equal(new HookPeer(BgClaude, null), R(51002, MainClaude));
        Assert.Equal(3, _parentReads);
        Assert.Equal(new HookPeer(MainClaude, true), R(51000, MainClaude));              // schneller Weg ohne Liste
        Assert.Equal(3, _parentReads);
        Assert.Null(HookPeerRules.IsInTree(ClaudeUnderCmd, Cmd, new Dictionary<int, int>(), Created));
        Assert.True(HookPeerRules.IsInTree(Cmd, Cmd, new Dictionary<int, int>(), Created));
    }

    [Fact]   // ein Elternteil, der jünger ist als das Kind, zählt nie
    public void Elternteil_juenger_als_das_Kind_zaehlt_nie()
    {
        // Die Nummer der Wurzel (gestartet bei 50) trug früher einen anderen Prozess; 700 (HTTP) und 905 (curl) sind
        // dessen Kinder und älter als die heutige Wurzel. 710 ist ein echtes Kind der Wurzel.
        var parents = new Dictionary<int, int> { [Cockpit] = 1, [MainClaude] = Cockpit, [700] = MainClaude, [905] = MainClaude, [710] = MainClaude };
        static long? Ticks(int pid) => pid switch { Cockpit => 10, MainClaude => 50, 700 => 20, 905 => 30, 710 => 60, _ => null };
        var rows = new List<TcpRow> { Client(52000, 700), Client(52001, 905), Client(52002, 710) };
        HookPeer R(int clientPort, string route = "PreToolUse") =>
            HookPeerRules.Resolve(rows, new HookConnection(clientPort, ServerPort, route), MainClaude, () => parents, Ticks);

        Assert.Equal(new HookPeer(700, false), R(52000));                   // Schritt auf die Wurzel: Wurzel jünger als das Kind
        Assert.Equal(new HookPeer(905, false), R(52001, "SessionStart"));   // Eltern von curl jünger als curl: Absender bleibt curl
        Assert.Equal(new HookPeer(710, true), R(52002));                    // echtes Kind
        Assert.Equal(new HookPeer(MainClaude, true), Resolve(51001, MainClaude, "SessionStart"));   // Normalfall unverändert
    }

    [Fact]
    public void Beendete_Wurzel_liefert_ihre_Startzeit_ueber_die_Nummer()
    {
        // Nach ihrem Ende steht die Wurzel nicht mehr in der Liste; ihre Startzeit kommt trotzdem über die Nummer (der
        // Griff der Probe hält das Prozessobjekt, ProcessNetworkTests.OpenForQuery_haelt_die_Nummer_ueber_das_Ende_hinaus).
        var parents = new Dictionary<int, int> { [Cockpit] = 1, [700] = MainClaude, [710] = MainClaude };
        static long? Ticks(int pid) => pid switch { Cockpit => 10, MainClaude => 50, 700 => 20, 710 => 60, _ => null };

        Assert.False(HookPeerRules.IsInTree(700, MainClaude, parents, Ticks));
        Assert.True(HookPeerRules.IsInTree(710, MainClaude, parents, Ticks));
        Assert.Null(HookPeerRules.IsInTree(710, 0, parents, Ticks));
    }

    [Fact]
    public void Argumente_werden_geprueft()
    {
        var c = new HookConnection(51000, ServerPort, "Stop");
        Assert.Throws<ArgumentNullException>(() => HookPeerRules.Resolve(null!, c, MainClaude, ReadParents, Created));
        Assert.Throws<ArgumentNullException>(() => HookPeerRules.Resolve(Rows, c, MainClaude, null!, Created));
        Assert.Throws<ArgumentNullException>(() => HookPeerRules.Resolve(Rows, c, MainClaude, ReadParents, null!));
    }

    [Theory]
    [InlineData("statusline", true)]
    [InlineData("PreToolUse", false)]
    public void Kette_von_5_Schritten_zaehlt_nur_fuer_statusline(string route, bool inTree)
    {
        // Besitzer 1005 → 1004 → 1003 → 1002 → 1001 → Wurzel 1000: fünf Schritte.
        IReadOnlyList<TcpRow> rows = [Server(52000), Client(52000, 1005)];
        var parents = new Dictionary<int, int> { [1005] = 1004, [1004] = 1003, [1003] = 1002, [1002] = 1001, [1001] = 1000, [1000] = 50 };
        var peer = HookPeerRules.Resolve(rows, new HookConnection(52000, ServerPort, route), 1000, () => parents, _ => null);
        Assert.Equal(inTree, peer.InOwnTree);
    }

    private static TcpRow Client(int clientPort, int pid) =>
        new(IPAddress.Loopback, clientPort, IPAddress.Loopback, ServerPort, pid);

    private static TcpRow Server(int clientPort) =>
        new(IPAddress.Loopback, ServerPort, IPAddress.Loopback, clientPort, Cockpit);
}
