// CentralSessionsTests.cs – Sitzungen der Zentrale aus Statusdateien, claude agents --json und früheren Protokollen
// Zweck: eine Zeile je sessionId,
//        Vorrang Cockpit (nicht beendet) vor claude agents vor früher; das eigene claude.exe eines Cockpits erkennt die
//        Zentrale an ClaudePid, sonst an der sessionId; Hintergrund-Sitzungen mit working/blocked als „Hintergrund“,
//        sonst wie früher; Cockpit ohne Kennung als Zeile pid:‹pid›; ohne Liste (null) bleiben Cockpit- und frühere Zeilen
//        (Schwerpunkt 5); Wechsel der Kennung ohne Doppelzeile (Schwerpunkt 4); CheckOpen vor „Fortsetzen“.
//        WaitingFor aus claude agents einheitlich (permission prompt → permission, input needed →
//        question, Unbekanntes roh, Werte der Cockpits unverändert) und OpenKindOf je Zeile (Feld open von central-state).
//        die ClaudePid eines beendeten Cockpits gilt nur mit dessen Kennung.
//        ein lebendes angehängtes Cockpit (attachedTo) und seine Hintergrund-Sitzung sind
//        eine Zeile mit attached; beendet, ohne gültige Kurzkennung oder nach --continue ohne Gespräch nicht angehängt;
//        CheckOpen und AttachedCockpit finden es (nach vorn statt doppelt anhängen).
//        Die Kennung in der Statusdatei eines lebenden Cockpits ist für
//        dieses Cockpit maßgeblich – ein Eintrag mit seiner ClaudePid und anderer Kennung macht diese nicht „im Cockpit offen“
//        (veraltete Liste nach /clear); nur ohne eigene Kennung (Start vor SessionStart) zählt er.
//        frame je Zeile aus der Statusdatei des Cockpits, sonst null.
// Stand: 2026-11-30
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralSessionsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 10, 0, 0, TimeSpan.Zero);
    private static readonly long StartedMs = T0.AddHours(-1).ToUnixTimeMilliseconds();
    private static readonly StatusContext Ctx = new(1000, 200_000);

    /// <summary>Statusdatei eines Cockpits; Hwnd = 1000 + Nummer.</summary>
    private static CockpitStatus Cockpit(int pid, string? sessionId, string state = CockpitStates.Working, int? claudePid = null,
        string? title = null, string? endHint = null, string kind = CockpitStatusKinds.Session, long? hwnd = null,
        DateTimeOffset? since = null, string? waitingFor = null, string? attachedTo = null) => new(
        Kind: kind, Pid: pid, Started: StartedMs, Hwnd: hwnd ?? 1000 + pid, Cwd: @"C:\proj", ProjectDir: "C--proj",
        SessionId: sessionId, Title: title, State: state, WaitingFor: waitingFor, Since: since ?? T0.AddMinutes(-5), Seen: null,
        Model: "claude-opus-5-5", Effort: "high", Context: Ctx, Agents: null, Background: 0, Quota: null, EndHint: endHint,
        Updated: T0, ClaudePid: claudePid, AttachedTo: attachedTo);

    /// <summary>Interaktive Sitzung aus claude agents --json (Felder laut Doku agent-view).</summary>
    private static ClaudeAgentEntry Interactive(string? sessionId, int? pid, string? status = "idle", string? waitingFor = null,
        string? kind = "interactive") =>
        new(null, sessionId, kind, null, pid, Cwd: @"D:\anders", Status: status, WaitingFor: waitingFor,
            StartedAt: T0.AddMinutes(-30), Name: "anders-3f");

    /// <summary>Hintergrund-Sitzung aus claude agents --json.</summary>
    private static ClaudeAgentEntry Bg(string? id, string? sessionId, string? state, int? pid = null, string? name = "Antworte",
        string? waitingFor = null) =>
        new(id, sessionId, "background", state, pid, Cwd: @"E:\bg", Status: pid is null ? null : "waiting", WaitingFor: waitingFor,
            StartedAt: T0.AddMinutes(-20), Name: name);

    private static PastSession Past(string id, string? title = "Früher", double? lastMinutes = -60, string? cwd = @"C:\proj",
        string? projectDir = "C--proj", double? firstMinutes = -90) =>
        new(id, cwd, projectDir, title, firstMinutes is null ? null : T0.AddMinutes(firstMinutes.Value),
            lastMinutes is null ? null : T0.AddMinutes(lastMinutes.Value));

    private static CentralSessionRow CockpitRow(CockpitStatus c, string? title, DateTimeOffset last) => new(
        c.SessionId ?? "pid:" + c.Pid, CentralSource.Cockpit, c.Cwd, c.ProjectDir, title, c.State, c.WaitingFor, last, c.Pid,
        c.Hwnd == 0 ? null : c.Hwnd, c.Context, c.Model, c.Effort, null, c.EndHint,
        EndedCockpit: c.State == CockpitStates.Ended);

    private static readonly OpenCheck NotOpen = new(OpenKind.NotOpen, null, null, null);
    private static readonly OpenCheck Elsewhere = new(OpenKind.Elsewhere, null, null, null);

    [Fact]
    public void Merge_Vorrang()
    {
        // Dieselbe Sitzung in allen drei Quellen: eine Zeile, Quelle Cockpit, Zustand aus der Statusdatei.
        var cockpit = Cockpit(4711, "s-1", CockpitStates.Waiting, claudePid: 900, title: "Im Cockpit", waitingFor: "permission");
        IReadOnlyList<ClaudeAgentEntry> agents = [Interactive("s-1", 900, "busy"), Bg("ab12cd34", "S-1", "working")];
        var rows = CentralSessions.Merge([cockpit], agents, [Past("s-1", "Früher", lastMinutes: -1)]);
        Assert.Equal([CockpitRow(cockpit, "Im Cockpit", T0.AddMinutes(-5))], rows);

        // Ohne Titel im Cockpit gilt der frühere, nie der Name einer interaktiven Sitzung (Standardname wie anders-3f).
        var untitled = cockpit with { Title = null };
        rows = CentralSessions.Merge([untitled], agents, [Past("s-1", "Früher", lastMinutes: -60)]);
        Assert.Equal([CockpitRow(untitled, "Früher", T0.AddMinutes(-5))], rows);   // Since jünger als „früher“

        // Ohne ClaudePid gehört der interaktive Eintrag ebenso zum Cockpit.
        var noPid = cockpit with { ClaudePid = null };
        rows = CentralSessions.Merge([noPid], [Interactive("S-1", 901, "busy")], []);
        Assert.Equal([CockpitRow(noPid, "Im Cockpit", T0.AddMinutes(-5))], rows);

        // Ohne Since zählt die Startzeit des Cockpits.
        var fresh = cockpit with { Since = null };
        Assert.Equal(T0.AddHours(-1), Assert.Single(CentralSessions.Merge([fresh], null, [])).LastActivity);
    }

    [Fact]
    public void Merge_nur_Cockpits_der_Art_session()   // central wird nie eine Zeile, unbekannte Arten fallen weg
    {
        var central = Cockpit(8, null, CockpitStates.Idle, kind: CockpitStatusKinds.Central);
        var unknown = Cockpit(9, "s-2", kind: "neu");
        Assert.Empty(CentralSessions.Merge([central, unknown], null, []));
        var row = Assert.Single(CentralSessions.Merge([central, unknown], null, [Past("s-2")]));
        Assert.Equal(CentralSource.Past, row.Source);
        Assert.Equal(NotOpen, CentralSessions.CheckOpen("s-2", [central, unknown], null));
        // Ein interaktiver Eintrag mit dieser Kennung gehört zu keinem Cockpit: Terminal.
        Assert.Equal(CentralSource.Terminal, Assert.Single(CentralSessions.Merge([unknown], [Interactive("s-2", 9)], [])).Source);
    }

    [Fact]
    public void Merge_ended_faellt_zurueck()
    {
        // Beendetes Cockpit und dieselbe Sitzung „früher“: Quelle Past, fortsetzbar, ohne Nummer und Fenster.
        var ended = Cockpit(4711, "s-1", CockpitStates.Ended, claudePid: 900, title: "Zuletzt", endHint: "kaputt");
        var expected = new CentralSessionRow("s-1", CentralSource.Past, @"C:\proj", "C--proj", "Zuletzt", CockpitStates.Ended,
            null, T0.AddMinutes(-5), null, null, null, "claude-opus-5-5", "high", null, "kaputt", EndedCockpit: true);
        Assert.Equal([expected], CentralSessions.Merge([ended], [], [Past("s-1", "Früher")]));
        Assert.Equal(NotOpen, CentralSessions.CheckOpen("s-1", [ended], []));

        // Ohne frühere Sitzung baut die Statusdatei die Zeile; ohne Titel dort gilt der frühere.
        Assert.Equal([expected], CentralSessions.Merge([ended], null, []));
        Assert.Equal("Früher", Assert.Single(CentralSessions.Merge([ended with { Title = null }], null, [Past("s-1")])).Title);

        // Eine veraltete Liste mit dem eigenen claude.exe (ClaudePid) macht daraus kein „Terminal“ und kein „woanders“.
        IReadOnlyList<ClaudeAgentEntry> stale = [Interactive("s-1", 900, "busy")];
        Assert.Equal([expected], CentralSessions.Merge([ended], stale, []));
        Assert.Equal(NotOpen, CentralSessions.CheckOpen("s-1", [ended], stale));

        // Ein fremdes claude.exe mit derselben Kennung: läuft woanders.
        IReadOnlyList<ClaudeAgentEntry> foreign = [Interactive("s-1", 5555, "busy")];
        Assert.Equal(CentralSource.Terminal, Assert.Single(CentralSessions.Merge([ended], foreign, [Past("s-1")])).Source);
        Assert.Equal(Elsewhere, CentralSessions.CheckOpen("s-1", [ended], foreign));
    }

    [Fact]
    public void Merge_EndedCockpit()   // „beendet“ (Ende-Anzeige im Cockpit) statt „früher“
    {
        var ended = Cockpit(4711, "s-1", CockpitStates.Ended, claudePid: 900);
        // Beendetes Cockpit mit Kennung (auch mit früherer Sitzung): Quelle Past, endedCockpit.
        var withPast = Assert.Single(CentralSessions.Merge([ended], [], [Past("s-1")]));
        Assert.Equal((CentralSource.Past, true), (withPast.Source, withPast.EndedCockpit));
        Assert.True(Assert.Single(CentralSessions.Merge([ended], null, [])).EndedCockpit);
        // Früher nur aus dem Archiv: nein.
        var archive = Assert.Single(CentralSessions.Merge([], [], [Past("s-2")]));
        Assert.Equal((CentralSource.Past, false), (archive.Source, archive.EndedCockpit));
        // Lebendes Cockpit: nein.
        Assert.False(Assert.Single(CentralSessions.Merge([Cockpit(4712, "s-3", CockpitStates.Working)], null, [])).EndedCockpit);
        // Beendet ohne Kennung (pid:…): Quelle Cockpit, ja.
        var alone = Assert.Single(CentralSessions.Merge([Cockpit(4713, null, CockpitStates.Ended)], null, []));
        Assert.Equal(("pid:4713", CentralSource.Cockpit, true), (alone.SessionId, alone.Source, alone.EndedCockpit));
    }

    [Fact]
    public void Merge_Lage_im_Rahmen()   // Feld frame je Zeile aus der Statusdatei
    {
        var framed = Cockpit(4711, "s-1") with { Frame = CockpitFrameStates.Framed };
        Assert.Equal(CockpitFrameStates.Framed, Assert.Single(CentralSessions.Merge([framed], null, [Past("s-1")])).Frame);
        // Cockpit ohne Kennung (pid:…), lebend und beendet: die Lage seiner Datei.
        var alone = Cockpit(4712, null) with { Frame = CockpitFrameStates.Detached };
        Assert.Equal(CockpitFrameStates.Detached, Assert.Single(CentralSessions.Merge([alone], null, [])).Frame);
        var aloneEnded = Cockpit(4713, null, CockpitStates.Ended) with { Frame = CockpitFrameStates.Framed };
        Assert.Equal(CockpitFrameStates.Framed, Assert.Single(CentralSessions.Merge([aloneEnded], null, [])).Frame);
        // Beendetes Cockpit mit Kennung (Quelle Past, endedCockpit): sein Fenster steht noch, also auch seine Lage.
        var ended = Cockpit(4714, "s-2", CockpitStates.Ended) with { Frame = CockpitFrameStates.Framed };
        var endedRow = Assert.Single(CentralSessions.Merge([ended], [], [Past("s-2")]));
        Assert.Equal((CentralSource.Past, true, CockpitFrameStates.Framed), (endedRow.Source, endedRow.EndedCockpit, endedRow.Frame));
        // Läuft die Sitzung des beendeten, noch gerahmten Cockpits anderswo weiter (Windows Terminal,
        // Hintergrund), trägt die Zeile trotzdem seine Lage – sein Fenster mit der Ende-Anzeige steht weiter im Rahmen.
        var terminalRow = Assert.Single(CentralSessions.Merge([ended], [Interactive("s-2", 5555, "busy")], [Past("s-2")]));
        Assert.Equal((CentralSource.Terminal, CockpitFrameStates.Framed), (terminalRow.Source, terminalRow.Frame));
        var backgroundRow = Assert.Single(CentralSessions.Merge([ended], [Bg("ab12cd34", "s-2", "working")], []));
        Assert.Equal((CentralSource.Background, CockpitFrameStates.Framed), (backgroundRow.Source, backgroundRow.Frame));
        Assert.Null(Assert.Single(CentralSessions.Merge([ended with { Frame = null }], [Interactive("s-2", 5555, "busy")], [])).Frame);
        // Ein unbekannter Wert bleibt Text (Merkregel „Werte ändern sich“), Leerraum gilt wie keiner.
        Assert.Equal("neu", Assert.Single(CentralSessions.Merge([framed with { Frame = "neu" }], null, [])).Frame);
        Assert.Null(Assert.Single(CentralSessions.Merge([framed with { Frame = " " }], null, [])).Frame);

        // Ohne Cockpit keine Lage: Terminal, Hintergrund, nur früher; ebenso ein Cockpit ohne Feld.
        Assert.Null(Assert.Single(CentralSessions.Merge([], [Interactive("s-3", 5555)], [])).Frame);
        Assert.Null(Assert.Single(CentralSessions.Merge([], [Bg("ab12cd34", "s-4", "working")], [])).Frame);
        Assert.Null(Assert.Single(CentralSessions.Merge([], [], [Past("s-5")])).Frame);
        Assert.Null(Assert.Single(CentralSessions.Merge([Cockpit(4715, "s-6")], null, [])).Frame);
        // Ein lebendes Cockpit geht einem beendeten derselben Kennung vor – auch mit seiner Lage.
        var live = Cockpit(4716, "s-7");
        Assert.Null(Assert.Single(CentralSessions.Merge([ended with { SessionId = "s-7" }, live], null, [])).Frame);
    }

    [Fact]
    public void ClaudePid_eines_beendeten_Cockpits_nur_mit_seiner_Kennung()
    {
        // Das beendete Cockpit lässt claudePid 900 stehen; Windows hat die Nummer an ein claude.exe im Terminal mit
        // der Sitzung s-7 vergeben. Der Eintrag gehört nicht dem Cockpit: Zeile „Terminal“, CheckOpen „woanders“.
        var ended = Cockpit(4711, "s-1", CockpitStates.Ended, claudePid: 900, title: "Zuletzt");
        IReadOnlyList<ClaudeAgentEntry> reused = [Interactive("s-7", 900, "busy")];
        var rows = CentralSessions.Merge([ended], reused, []);
        Assert.Equal([("s-1", CentralSource.Past), ("s-7", CentralSource.Terminal)], rows.Select(r => (r.SessionId, r.Source)));
        Assert.Equal(Elsewhere, CentralSessions.CheckOpen("s-7", [ended], reused));
        Assert.Equal(NotOpen, CentralSessions.CheckOpen("s-1", [ended], reused));

        // Ein beendetes Cockpit ohne Kennung (pid:…) besitzt über die Nummer keinen Eintrag.
        var endedWithoutId = Cockpit(4712, null, CockpitStates.Ended, claudePid: 901, endHint: "no-conversation");
        IReadOnlyList<ClaudeAgentEntry> other = [Interactive("s-8", 901)];
        Assert.Equal(["pid:4712", "s-8"], CentralSessions.Merge([endedWithoutId], other, []).Select(r => r.SessionId));
        Assert.Equal(Elsewhere, CentralSessions.CheckOpen("s-8", [endedWithoutId], other));

        // Unverändert: Ein lebendes Cockpit besitzt seinen Prozess auch mit anderer Kennung (Liste hinkt nach /clear), und
        // die veraltete Liste mit dem eigenen claude.exe und derselben Kennung zählt beim beendeten nicht.
        var live = Cockpit(4713, "neu", claudePid: 902);
        Assert.Equal([CentralSource.Cockpit], CentralSessions.Merge([live], [Interactive("alt", 902)], []).Select(r => r.Source));
        Assert.Equal(NotOpen, CentralSessions.CheckOpen("s-1", [ended], [Interactive("s-1", 900)]));
        // Lebend vor beendet bei derselben Nummer.
        var liveSamePid = Cockpit(4714, "s-9", claudePid: 900);
        Assert.Equal(OpenKind.InCockpit, CentralSessions.CheckOpen("s-9", [ended, liveSamePid], [Interactive("s-9", 900)]).Kind);
    }

    public static TheoryData<string?, string?, string, string?> StatusCases() => new()
    {
        { "busy", null, CockpitStates.Working, null },
        { "waiting", "permission prompt", CockpitStates.Waiting, "permission" },   // einheitlich
        { "waiting", "input needed", CockpitStates.Waiting, "question" },
        { "idle", null, CockpitStates.Idle, null },
        { null, null, CockpitStates.Idle, null },
        { "thinking", "worker request", "thinking", "worker request" },   // unbekannt: Rohtext
    };

    [Theory]
    [MemberData(nameof(StatusCases))]
    public void Merge_Terminal(string? status, string? waitingFor, string state, string? shownWaiting)
    {
        // Interaktive Sitzung ohne passendes Cockpit: Terminal, ohne Nummer und Fenster (nie claude.exe in Pid).
        var rows = CentralSessions.Merge([Cockpit(4711, "s-1", claudePid: 900)], [Interactive("s-9", 5555, status, waitingFor)],
            [Past("s-9", "Früher")]);
        Assert.Equal(2, rows.Count);
        Assert.Equal(new CentralSessionRow("s-9", CentralSource.Terminal, @"D:\anders", "C--proj", "Früher", state, shownWaiting,
            T0.AddMinutes(-30), null, null, null, null, null, null, null), rows[1]);
        Assert.Equal(Elsewhere, CentralSessions.CheckOpen("s-9", [], [Interactive("s-9", 5555, status, waitingFor)]));
    }

    [Fact]
    public void Merge_Terminal_Sonderfaelle()
    {
        // Ohne frühere Sitzung: kein Titel (der Name interaktiver Sitzungen ist nur ein Standardname).
        var row = Assert.Single(CentralSessions.Merge([], [Interactive("s-9", 5555)], []));
        Assert.Null(row.Title);
        Assert.Null(row.ProjectDir);

        // Unbekannte Art mit Prozess: wie interaktiv (vorsichtig gegen doppelt offen); ohne Prozess: übergangen.
        row = Assert.Single(CentralSessions.Merge([], [Interactive("s-8", 6, "busy", kind: "remote")], []));
        Assert.Equal((CentralSource.Terminal, CockpitStates.Working), (row.Source, row.State));
        Assert.Equal(Elsewhere, CentralSessions.CheckOpen("s-8", [], [Interactive("s-8", 6, kind: "remote")]));
        Assert.DoesNotContain(CentralSessions.Merge([], [Interactive("s-7", null, kind: "remote"), Interactive("s-6", 7, kind: null)], []),
            r => r.SessionId == "s-7");
        Assert.Equal(NotOpen, CentralSessions.CheckOpen("s-7", [], [Interactive("s-7", null, kind: "remote")]));

        // Ohne Kennung: weder fortsetzbar noch zuzuordnen.
        Assert.Empty(CentralSessions.Merge([], [Interactive(null, 5555), Interactive("", 5556), Bg("ab12cd34", null, "working")], []));

        // Gehört der Prozess einem Cockpit (ClaudePid), gibt es keine Zeile „Terminal“, auch mit fremder Kennung.
        Assert.Equal([CentralSource.Cockpit],
            CentralSessions.Merge([Cockpit(4711, "s-1", claudePid: 900)], [Interactive("s-5", 900)], []).Select(r => r.Source));
    }

    [Fact]
    public void Merge_SessionId_Wechsel()   // Schwerpunkt 4: /clear oder /resume im Cockpit
    {
        var cockpit = Cockpit(4711, "neu", claudePid: 900);
        var oldRow = new CentralSessionRow("alt", CentralSource.Past, @"C:\proj", "C--proj", "Vorher", CockpitStates.Ended, null,
            T0.AddMinutes(-60), null, null, null, null, null, null, null);
        IReadOnlyList<CentralSessionRow> expected = [CockpitRow(cockpit, null, T0.AddMinutes(-5)), oldRow];
        Assert.Equal(expected, CentralSessions.Merge([cockpit], null, [Past("alt", "Vorher")]));

        // Eine Liste von vor dem Wechsel (bis zu central.agentsPoll alt) führt das eigene claude.exe noch mit der alten
        // Kennung: keine Doppelzeile, die alte bleibt „früher“.
        Assert.Equal(expected, CentralSessions.Merge([cockpit], [Interactive("alt", 900, "busy")], [Past("alt", "Vorher")]));
        Assert.Equal(expected, CentralSessions.Merge([cockpit], [Interactive("neu", 900, "busy")], [Past("alt", "Vorher")]));

        Assert.Equal(NotOpen, CentralSessions.CheckOpen("alt", [cockpit], [Interactive("neu", 900)]));
        Assert.Equal(new OpenCheck(OpenKind.InCockpit, 4711, 5711, null), CentralSessions.CheckOpen("neu", [cockpit], [Interactive("neu", 900)]));

        // Die Kennung in der Statusdatei eines lebenden Cockpits ist für dieses Cockpit maßgeblich.
        // Eine Liste von vor /clear
        // führt das eigene claude.exe noch mit der alten Kennung: Die alte Sitzung ist trotzdem nicht offen, „Fortsetzen“
        // startet sie, und die Zeile bietet „Fortsetzen“ statt „nach vorn“ an.
        Assert.Equal(NotOpen, CentralSessions.CheckOpen("alt", [cockpit], [Interactive("alt", 900, "busy")]));
        var old = Assert.Single(CentralSessions.Merge([cockpit], [Interactive("alt", 900, "busy")], [Past("alt", "Vorher")]),
                                r => r.SessionId == "alt");
        Assert.Equal(CentralSource.Past, old.Source);
        Assert.Equal(OpenKind.NotOpen, CentralSessions.OpenKindOf(old, [cockpit], [Interactive("alt", 900, "busy")]));
    }

    [Fact]
    public void Merge_Start_vor_SessionStart()
    {
        // Das Cockpit kennt seine Kennung noch nicht, die Liste schon (über ClaudePid): eine Zeile mit der Kennung, Quelle Cockpit.
        var starting = Cockpit(4711, null, claudePid: 900);
        var rows = CentralSessions.Merge([starting], [Interactive("s-7", 900, "busy")], [Past("s-7", "Früher", lastMinutes: -60)]);
        Assert.Equal([CockpitRow(starting with { SessionId = "s-7" }, "Früher", T0.AddMinutes(-5))], rows);
        Assert.Equal(new OpenCheck(OpenKind.InCockpit, 4711, 5711, null), CentralSessions.CheckOpen("s-7", [starting], [Interactive("s-7", 900)]));

        // Ohne Liste: Zeile pid:… und die frühere Sitzung daneben (bekannte Grenze bis zum SessionStart).
        Assert.Equal(["pid:4711", "s-7"], CentralSessions.Merge([starting], null, [Past("s-7")]).Select(r => r.SessionId));
        Assert.Equal(NotOpen, CentralSessions.CheckOpen("s-7", [starting], null));
    }

    [Fact]
    public void Merge_angehaengt()
    {
        // Angehängtes Cockpit und seine Hintergrund-Sitzung aus claude agents: eine Zeile, keine Doppelzeile. Quelle
        // Cockpit mit Zustand, Nummer und Kontext des Cockpits; Kennung und Titel (name vor früher) der Hintergrund-Sitzung;
        // attached und die Kurzkennung. open = inCockpit: „Cockpit nach vorn“ statt eines zweiten Anhängens.
        var attached = Cockpit(4711, null, CockpitStates.Waiting, claudePid: 900, hwnd: 0, attachedTo: "ab12cd34");
        IReadOnlyList<ClaudeAgentEntry> agents = [Bg("ab12cd34", "bg-1", "blocked", pid: 4444)];
        var merged = Assert.Single(CentralSessions.Merge([attached], agents, [Past("bg-1", "Früher", lastMinutes: -60)]));
        Assert.Equal(new CentralSessionRow("bg-1", CentralSource.Cockpit, @"C:\proj", "C--proj", "Antworte", CockpitStates.Waiting,
            null, T0.AddMinutes(-5), 4711, null, Ctx, "claude-opus-5-5", "high", "ab12cd34", null, Attached: true), merged);   // Hwnd 0 = keins
        Assert.Equal(OpenKind.InCockpit, CentralSessions.OpenKindOf(merged, [attached], agents));
        // Kurzkennung ohne Rücksicht auf Groß/Klein; eine fertige Hintergrund-Sitzung (attach startet sie neu) ebenso eine Zeile.
        Assert.Equal("bg-1", Assert.Single(CentralSessions.Merge([attached with { AttachedTo = "AB12CD34" }], agents, [])).SessionId);
        var done = Assert.Single(CentralSessions.Merge([attached], [Bg("ab12cd34", "bg-1", "done")], []));
        Assert.Equal(("bg-1", CentralSource.Cockpit, true, "Antworte"), (done.SessionId, done.Source, done.Attached, done.Title));

        // Ohne Liste (claude agents aus oder gescheitert) oder ohne passenden Eintrag: Zeile pid:‹pid›, trotzdem angehängt.
        var alone = Assert.Single(CentralSessions.Merge([attached], null, []));
        Assert.Equal(("pid:4711", true, "ab12cd34", OpenKind.InCockpit),
            (alone.SessionId, alone.Attached, alone.BackgroundId, CentralSessions.OpenKindOf(alone, [attached], null)));
        var other = CentralSessions.Merge([attached], [Bg("ff00ff00", "bg-2", "working")], []);
        Assert.Equal(["pid:4711", "bg-2"], other.Select(r => r.SessionId));
        Assert.Equal([true, false], other.Select(r => r.Attached));

        // Beendet (Client getrennt, Ende-Anzeige): nicht mehr angehängt; die Hintergrund-Sitzung steht wieder für sich und
        // bietet „Anhängen“ an.
        var detached = attached with { State = CockpitStates.Ended };
        var rows = CentralSessions.Merge([detached], agents, []);
        Assert.Equal(["pid:4711", "bg-1"], rows.Select(r => r.SessionId));
        Assert.Equal([false, false], rows.Select(r => r.Attached));
        Assert.Null(rows[0].BackgroundId);
        Assert.Equal(OpenKind.BackgroundRunning, CentralSessions.OpenKindOf(rows[1], [detached], agents));

        // Ungültige Kurzkennung und ohne attachedTo (älterer Schreiber, Cockpit ohne Hooks): wie bisher zwei Zeilen, keine
        // angehängt.
        foreach (var notAttached in new[] { attached with { AttachedTo = "-rf" }, attached with { AttachedTo = null } })
        {
            rows = CentralSessions.Merge([notAttached], agents, []);
            Assert.Equal(2, rows.Count);
            Assert.Equal(new CentralSessionRow("pid:4711", CentralSource.Cockpit, @"C:\proj", "C--proj", null, CockpitStates.Waiting,
                null, T0.AddMinutes(-5), 4711, null, Ctx, "claude-opus-5-5", "high", null, null), rows[0]);
            Assert.Equal((CentralSource.Background, "bg-1", false), (rows[1].Source, rows[1].SessionId, rows[1].Attached));
        }

        // Beendet ohne Kennung: Zeile pid:… mit Zustand ended und Hinweis, nicht
        // angehängt (der Builder-Check der Gestaltung, Frage 2: pid:… allein ist kein Merkmal).
        var noConversation = Cockpit(4712, null, CockpitStates.Ended, endHint: "no-conversation");
        var row = Assert.Single(CentralSessions.Merge([noConversation], null, []));
        Assert.Equal(CockpitRow(noConversation, null, T0.AddMinutes(-5)), row);
        Assert.Equal(("pid:4712", CockpitStates.Ended, "no-conversation", false, true),
            (row.SessionId, row.State, row.EndHint, row.Attached, row.EndedCockpit));
    }

    [Fact]
    public void CheckOpen_und_AttachedCockpit_angehaengt()
    {
        var attached = Cockpit(4711, null, CockpitStates.Waiting, attachedTo: "ab12cd34");
        IReadOnlyList<ClaudeAgentEntry> agents = [Bg("ab12cd34", "bg-1", "blocked", pid: 4444)];
        Assert.Equal(new OpenCheck(OpenKind.InCockpit, 4711, 5711, null), CentralSessions.CheckOpen("bg-1", [attached], agents));
        // Beendet: wieder die laufende Hintergrund-Sitzung („Anhängen“).
        Assert.Equal(new OpenCheck(OpenKind.BackgroundRunning, null, null, "ab12cd34"),
            CentralSessions.CheckOpen("bg-1", [attached with { State = CockpitStates.Ended }], agents));
        // Ohne Liste ist die Kennung der Hintergrund-Sitzung unbekannt: nur Cockpits mit Kennung zählen.
        Assert.Equal(NotOpen, CentralSessions.CheckOpen("bg-1", [attached], null));

        // AttachedCockpit (central-attach): das lebende Cockpit der Art session, das an dieser Kurzkennung hängt.
        Assert.Same(attached, CentralSessions.AttachedCockpit("ab12cd34", [Cockpit(1, "s-1"), attached]));
        Assert.Same(attached, CentralSessions.AttachedCockpit("AB12CD34", [attached]));   // Groß/Klein egal
        Assert.Null(CentralSessions.AttachedCockpit("ab12cd34", [attached with { State = CockpitStates.Ended }]));
        Assert.Null(CentralSessions.AttachedCockpit("ff00ff00", [attached]));
        Assert.Null(CentralSessions.AttachedCockpit("ab12cd34", [attached with { Kind = CockpitStatusKinds.Central }]));
        Assert.Null(CentralSessions.AttachedCockpit("-rf", [attached with { AttachedTo = "-rf" }]));
        Assert.Null(CentralSessions.AttachedCockpit(null, [attached]));
        Assert.Null(CentralSessions.AttachedCockpit("ab12cd34", [null!]));
        Assert.Throws<ArgumentNullException>(() => CentralSessions.AttachedCockpit("ab12cd34", null!));
    }

    [Fact]
    public void Merge_ohne_agents()   // Schwerpunkt 5: claude agents scheitert (null) oder liefert nichts
    {
        IReadOnlyList<CockpitStatus> cockpits = [Cockpit(4711, "s-1", claudePid: 900), Cockpit(4712, null)];
        IReadOnlyList<PastSession> past = [Past("s-2"), Past("s-1")];
        var without = CentralSessions.Merge(cockpits, null, past);
        Assert.Equal(CentralSessions.Merge(cockpits, [], past), without);
        Assert.Equal(["s-1", "pid:4712", "s-2"], without.Select(r => r.SessionId));
        Assert.Equal([CentralSource.Cockpit, CentralSource.Cockpit, CentralSource.Past], without.Select(r => r.Source));

        // Mit einer Liste voller Fremdem bleiben dieselben Zeilen vorn, unverändert.
        var with = CentralSessions.Merge(cockpits, [Interactive("s-9", 5555), Bg("ab12cd34", "s-8", "working")], past);
        Assert.Equal(["s-1", "pid:4712", "s-9", "s-8", "s-2"], with.Select(r => r.SessionId));
        Assert.Equal(without[0], with[0]);
        Assert.Equal(without[1], with[1]);
        Assert.Equal(without[2], with[4]);
    }

    [Fact]
    public void Merge_Hintergrund()
    {
        // blocked mit Prozess: Hintergrund, wartet, Titel aus name vor dem früheren, Kennung zum Anhängen.
        var rows = CentralSessions.Merge([], [Bg("ab12cd34", "s-3", "blocked", pid: 4444, waitingFor: "permission prompt")],
            [Past("s-3", "Früher", lastMinutes: -60)]);
        Assert.Equal([new CentralSessionRow("s-3", CentralSource.Background, @"E:\bg", "C--proj", "Antworte", CockpitStates.Waiting,
            "permission", T0.AddMinutes(-20), null, null, null, null, null, "ab12cd34", null)], rows);   // einheitlich

        var row = Assert.Single(CentralSessions.Merge([], [Bg("ab12cd34", "s-3", "working", name: null)], [Past("s-3", "Früher")]));
        Assert.Equal((CentralSource.Background, CockpitStates.Working, "Früher"), (row.Source, row.State, row.Title));

        // Sonst wie früher: fertig, gescheitert, gestoppt und Unbekanntes; Titel aus „früher“, sonst name.
        foreach (var state in new[] { "done", "failed", "stopped", "paused", null })
        {
            row = Assert.Single(CentralSessions.Merge([], [Bg("ab12cd34", "s-3", state)], [Past("s-3", "Früher")]));
            Assert.Equal((CentralSource.Past, CockpitStates.Ended, "Früher", null), (row.Source, row.State, row.Title, row.BackgroundId));
            Assert.Equal(NotOpen, CentralSessions.CheckOpen("s-3", [], [Bg("ab12cd34", "s-3", state)]));
        }
        row = Assert.Single(CentralSessions.Merge([], [Bg("ab12cd34", "s-3", "done")], []));
        Assert.Equal((CentralSource.Past, "Antworte", @"E:\bg"), (row.Source, row.Title, row.Cwd));

        // Ungültige Kurzkennung: Hintergrund ohne Kennung.
        row = Assert.Single(CentralSessions.Merge([], [Bg("-rf", "s-3", "working")], []));
        Assert.Equal((CentralSource.Background, null), (row.Source, row.BackgroundId));

        // Interaktiv woanders vor Hintergrund (dort ginge auch Anhängen nicht ohne doppelt offen).
        IReadOnlyList<ClaudeAgentEntry> both = [Bg("ab12cd34", "s-3", "blocked", pid: 4444), Interactive("s-3", 5555)];
        Assert.Equal(CentralSource.Terminal, Assert.Single(CentralSessions.Merge([], both, [])).Source);
        Assert.Equal(Elsewhere, CentralSessions.CheckOpen("s-3", [], both));
    }

    [Fact]
    public void Verwaiste_Hintergrund_Sitzung_ist_frueher_und_nicht_mehr_zu_oeffnen()   // Gone: blocked ohne Prozess und Protokoll
    {
        var gone = Bg("ab12cd34", "s-3", "blocked") with { Gone = true };

        var row = Assert.Single(CentralSessions.Merge([], [gone], [Past("s-3", "Früher", lastMinutes: -60)]));
        Assert.Equal((CentralSource.Past, CockpitStates.Ended, "Früher", "ab12cd34", (string?)null),
            (row.Source, row.State, row.Title, row.BackgroundId, row.WaitingFor));
        Assert.Null(CentralBadge.From([row]));
        Assert.Equal(new OpenCheck(OpenKind.Gone, null, null, "ab12cd34"), CentralSessions.CheckOpen("s-3", [], [gone]));
        Assert.Equal(OpenKind.Gone, CentralSessions.OpenKindOf(row, [], [gone]));
        Assert.False(CentralSessions.IsOpenEntry(gone));

        // Ohne Gone wartet sie wie bisher, auch ohne Prozess (mit Protokoll startet Claude sie beim Anhängen neu).
        var waiting = gone with { Gone = false };
        row = Assert.Single(CentralSessions.Merge([], [waiting], []));
        Assert.Equal((CentralSource.Background, CockpitStates.Waiting), (row.Source, row.State));
        Assert.Equal("1", CentralBadge.From([row])?.Text);
        Assert.Equal(OpenKind.BackgroundRunning, CentralSessions.CheckOpen("s-3", [], [waiting]).Kind);

        // Alles andere geht vor: interaktiv woanders, laufender Hintergrund, angehängtes Cockpit.
        Assert.Equal(OpenKind.Elsewhere, CentralSessions.CheckOpen("s-3", [], [gone, Interactive("s-3", 5555)]).Kind);
        Assert.Equal(CentralSource.Terminal, Assert.Single(CentralSessions.Merge([], [gone, Interactive("s-3", 5555)], [])).Source);
        var running = Bg("ab12cd34", "s-3", "working", pid: 4444);
        Assert.Equal(OpenKind.BackgroundRunning, CentralSessions.CheckOpen("s-3", [], [gone, running]).Kind);
        Assert.Equal(CentralSource.Background, Assert.Single(CentralSessions.Merge([], [gone, running], [])).Source);
        var attached = Cockpit(4711, null) with { AttachedTo = "ab12cd34" };
        Assert.Equal(CentralSource.Cockpit, Assert.Single(CentralSessions.Merge([attached], [gone], [])).Source);
        Assert.Equal(OpenKind.InCockpit, CentralSessions.CheckOpen("s-3", [attached], [gone]).Kind);

        // Ungültige Kurzkennung: ohne Kennung.
        Assert.Null(Assert.Single(CentralSessions.Merge([], [gone with { Id = "-rf" }], [])).BackgroundId);
    }

    [Fact]
    public void Merge_fruehere_zusammengefuehrt()   // Archiv und catalog.db können dieselbe Sitzung liefern
    {
        IReadOnlyList<PastSession> past =
        [
            Past("s-1", title: null, lastMinutes: -60, cwd: null, projectDir: null),
            Past("S-1", title: "Titel", lastMinutes: -10, cwd: @"C:\a", firstMinutes: -200),
            Past("", "leer"),
            Past("s-2", lastMinutes: null, firstMinutes: -120),
        ];
        var rows = CentralSessions.Merge([], null, past);
        Assert.Equal([
            new CentralSessionRow("s-1", CentralSource.Past, @"C:\a", "C--proj", "Titel", CockpitStates.Ended, null,
                T0.AddMinutes(-10), null, null, null, null, null, null, null),
            new CentralSessionRow("s-2", CentralSource.Past, @"C:\proj", "C--proj", "Früher", CockpitStates.Ended, null,
                T0.AddMinutes(-120), null, null, null, null, null, null, null),   // ohne Last zählt First
        ], rows);
    }

    [Fact]
    public void Merge_Reihenfolge_und_Argumente()
    {
        // Erst Cockpits (in ihrer Reihenfolge), dann die Liste, dann „früher“; je Kennung nur das erste lebende Cockpit.
        IReadOnlyList<CockpitStatus> cockpits = [Cockpit(2, "b"), Cockpit(1, "a"), Cockpit(3, "A", CockpitStates.Idle)];
        var rows = CentralSessions.Merge(cockpits, [Bg("ab12cd34", "c", "working"), Interactive("d", 5)], [Past("e"), Past("c")]);
        Assert.Equal(["b", "a", "c", "d", "e"], rows.Select(r => r.SessionId));
        Assert.Equal(1, rows[1].Pid);

        Assert.Throws<ArgumentNullException>(() => CentralSessions.Merge(null!, null, []));
        Assert.Throws<ArgumentNullException>(() => CentralSessions.Merge([], null, null!));
        Assert.Throws<ArgumentNullException>(() => CentralSessions.CheckOpen("a", null!, null));
        Assert.Empty(CentralSessions.Merge([null!], [null!], [null!]));   // Lücken in den Listen werden übergangen
    }

    [Fact]
    public void CheckOpen()
    {
        var live = Cockpit(4711, "s-1", claudePid: 900);
        var inCockpit = new OpenCheck(OpenKind.InCockpit, 4711, 5711, null);
        Assert.Equal(inCockpit, CentralSessions.CheckOpen("s-1", [live], null));
        Assert.Equal(inCockpit, CentralSessions.CheckOpen("S-1", [live], [Interactive("s-1", 900)]));
        // Auch woanders offen (fremder Prozess): das Cockpit gewinnt, die Zentrale holt es nach vorn.
        Assert.Equal(inCockpit, CentralSessions.CheckOpen("s-1", [live], [Interactive("s-1", 5555)]));
        Assert.Equal(new OpenCheck(OpenKind.InCockpit, 4711, null, null),
            CentralSessions.CheckOpen("s-1", [live with { Hwnd = 0 }], null));

        // Zwei interaktive mit derselben Kennung ohne Cockpit (X3 (4): Claude warnt nicht).
        Assert.Equal(Elsewhere, CentralSessions.CheckOpen("s-2", [live], [Interactive("s-2", 5555), Interactive("s-2", 5556)]));

        // Laufende Hintergrund-Sitzung: anhängen statt fortsetzen (X3 (2)).
        Assert.Equal(new OpenCheck(OpenKind.BackgroundRunning, null, null, "ab12cd34"),
            CentralSessions.CheckOpen("s-3", [], [Bg("ab12cd34", "s-3", "blocked", pid: 4444)]));
        Assert.Equal(new OpenCheck(OpenKind.BackgroundRunning, null, null, null),
            CentralSessions.CheckOpen("s-3", [], [Bg("a b", "s-3", "working")]));

        // Beendetes Cockpit: nicht offen, auch mit einem veralteten Eintrag seines eigenen claude.exe.
        var ended = Cockpit(4712, "s-4", CockpitStates.Ended, claudePid: 901);
        Assert.Equal(NotOpen, CentralSessions.CheckOpen("s-4", [ended], [Interactive("s-4", 901)]));
        Assert.Equal(NotOpen, CentralSessions.CheckOpen("s-4", [ended], null));

        Assert.Equal(NotOpen, CentralSessions.CheckOpen("unbekannt", [live, ended], [Interactive("s-2", 5555)]));
        Assert.Equal(NotOpen, CentralSessions.CheckOpen("", [Cockpit(1, "")], null));
        Assert.Equal(NotOpen, CentralSessions.CheckOpen(null!, [live], null));
        // agents = null sieht nur Cockpits.
        Assert.Equal(NotOpen, CentralSessions.CheckOpen("s-2", [live], null));
    }

    [Fact]
    public void CheckOpen_ClaudePid()   // das eigene claude.exe zuerst über ClaudePid
    {
        // Trägt die Statusdatei eines lebenden Cockpits eine eigene Kennung, ist sie maßgeblich. Ein
        // Eintrag mit dessen ClaudePid und einer anderen Kennung macht diese Kennung nicht „im Cockpit offen“ – weder eine
        // veraltete Liste nach /clear noch eine frische nach /resume, solange die Statusdatei nachhinkt.
        var lagging = Cockpit(4711, "alt", claudePid: 900);
        Assert.Equal(NotOpen, CentralSessions.CheckOpen("neu", [lagging], [Interactive("neu", 900, "busy")]));
        // Ohne eigene Kennung (Start vor SessionStart) gilt der Eintrag über die ClaudePid weiter, auch der zweite von zwei
        // Einträgen desselben Prozesses (vorsichtig gegen doppelt offen).
        var starting = lagging with { SessionId = null };
        Assert.Equal(new OpenCheck(OpenKind.InCockpit, 4711, 5711, null),
            CentralSessions.CheckOpen("neu", [starting], [Interactive("neu", 900, "busy")]));
        Assert.Equal(new OpenCheck(OpenKind.InCockpit, 4711, 5711, null),
            CentralSessions.CheckOpen("neu", [starting], [Interactive("erst", 900), Interactive("neu", 900)]));
        // Ohne ClaudePid ist derselbe Eintrag ein fremder Prozess.
        Assert.Equal(Elsewhere, CentralSessions.CheckOpen("neu", [lagging with { ClaudePid = null }], [Interactive("neu", 900)]));
        // Cockpits anderer Art zählen nie, auch nicht über die Nummer.
        Assert.Equal(Elsewhere, CentralSessions.CheckOpen("neu", [lagging with { Kind = "neu" }], [Interactive("neu", 900)]));
    }

    [Fact]
    public void Merge_WaitingFor_einheitlich()   // die Seite kennt nur permission und question
    {
        // Claudes Werte (Doku agent-view, Recherche Sitzungsübersicht): zwei werden übersetzt, die übrigen bleiben roh.
        foreach (var (raw, shown) in new (string?, string?)[]
                 {
                     ("permission prompt", "permission"), ("input needed", "question"), ("sandbox request", "sandbox request"),
                     ("worker request", "worker request"), ("dialog open", "dialog open"), ("Permission Prompt", "Permission Prompt"),
                     ("permission prompt ", "permission prompt "), (null, null),
                 })
        {
            Assert.Equal(shown, Assert.Single(CentralSessions.Merge([], [Interactive("s-9", 5555, "waiting", raw)], [])).WaitingFor);
            Assert.Equal(shown, Assert.Single(CentralSessions.Merge([], [Bg("ab12cd34", "s-3", "blocked", pid: 4444, waitingFor: raw)], [])).WaitingFor);
        }

        // Werte der Cockpits bleiben, wie sie in der Statusdatei stehen (permission, question; auth und Unbekanntes roh).
        foreach (var value in new[] { "permission", "question", "auth", "neu", "permission prompt" })
        {
            var cockpit = Cockpit(4711, "s-1", CockpitStates.Waiting, waitingFor: value);
            Assert.Equal(value, Assert.Single(CentralSessions.Merge([cockpit], null, [])).WaitingFor);
        }
    }

    [Fact]
    public void OpenKindOf_je_Zeile()   // Feld open von central-state: welche Taste die Seite anbietet
    {
        var live = Cockpit(4711, "s-1", claudePid: 900);
        var withoutId = Cockpit(4712, null, CockpitStates.Waiting);
        var endedWithoutId = Cockpit(4713, null, CockpitStates.Ended, endHint: "no-conversation");
        var ended = Cockpit(4714, "s-4", CockpitStates.Ended, claudePid: 901);
        IReadOnlyList<CockpitStatus> cockpits = [live, withoutId, endedWithoutId, ended];
        IReadOnlyList<ClaudeAgentEntry> agents = [Interactive("s-9", 5555, "busy"), Bg("ab12cd34", "s-3", "blocked", pid: 4444), Interactive("s-4", 901)];
        var rows = CentralSessions.Merge(cockpits, agents, [Past("s-5")]);
        Assert.Equal(["s-1", "pid:4712", "pid:4713", "s-4", "s-9", "s-3", "s-5"], rows.Select(r => r.SessionId));
        Assert.Equal(
            [OpenKind.InCockpit, OpenKind.InCockpit, OpenKind.NotOpen, OpenKind.NotOpen, OpenKind.Elsewhere, OpenKind.BackgroundRunning, OpenKind.NotOpen],
            rows.Select(r => CentralSessions.OpenKindOf(r, cockpits, agents)));

        // Die Statusdatei des lebenden Cockpits ist maßgeblich. Trägt sie „alt“, ist eine frühere
        // Zeile „neu“ nicht offen, auch wenn claude agents das claude.exe des Cockpits mit „neu“ führt (vorher InCockpit).
        var lagging = Cockpit(4711, "alt", claudePid: 900);
        var past = Assert.Single(CentralSessions.Merge([], null, [Past("neu")]));
        Assert.Equal(OpenKind.NotOpen, CentralSessions.OpenKindOf(past, [lagging], [Interactive("neu", 900)]));
        // Ohne eigene Kennung (vor SessionStart) bleibt es „im Cockpit offen“.
        Assert.Equal(OpenKind.InCockpit, CentralSessions.OpenKindOf(past, [lagging with { SessionId = null }], [Interactive("neu", 900)]));

        // Ohne Liste (agents null) zählen nur die Cockpits.
        Assert.Equal(OpenKind.NotOpen, CentralSessions.OpenKindOf(rows[4], cockpits, null));
        Assert.Equal(OpenKind.InCockpit, CentralSessions.OpenKindOf(rows[1], cockpits, null));

        Assert.Throws<ArgumentNullException>(() => CentralSessions.OpenKindOf(null!, cockpits, null));
        Assert.Throws<ArgumentNullException>(() => CentralSessions.OpenKindOf(rows[0], null!, null));
    }
}
