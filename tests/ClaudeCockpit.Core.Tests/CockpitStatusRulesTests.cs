// CockpitStatusRulesTests.cs – Zustände, Drossel und Kontingent der Statusdatei (CockpitStatusRules, StatusThrottle,
//                             CentralQuota)
// Stand: 2026-11-20
using System.Text;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.Core.Tests;

public sealed class CockpitStatusRulesTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 10, 0, 0, TimeSpan.Zero);

    private static bool AllAlive(int pid, long startedMs) => true;

    /// <summary>Eintrag einer Sitzung mit dem Kontingent <paramref name="quota"/>, sonst nur Pflichtfelder.</summary>
    private static CockpitStatus WithQuota(int pid, StatusQuota? quota) => new(
        CockpitStatusKinds.Session, pid, 1000 + pid, 0, null, null, null, null, CockpitStates.Idle, null, null, null, null,
        null, null, null, 0, quota, null, T0);

    private static StatusQuota Quota(DateTimeOffset at, int percent) =>
        new([new StatusQuotaWindow("five_hour", percent, at.AddHours(3))], at);

    private static UsageWindowDto Bar(string name, double percent, DateTimeOffset? resetsAt, DateTimeOffset at) =>
        new(name, percent, resetsAt, at, 0, at.AddHours(-1));

    private static UsageBarsDto Bars(bool forwarding, params UsageWindowDto[] windows) =>
        new(windows, new UsageContextDto(52_000, 200_000, 26, T0), forwarding, null);

    [Fact]
    public void DeriveState_Tabelle()
    {
        var since = T0;
        // Beendet geht allem anderen vor.
        foreach (var main in Enum.GetValues<MainState>())
        {
            Assert.Equal("ended", CockpitStatusRules.DeriveState(main, claudeEnded: true, since, seen: null));
            Assert.Equal("ended", CockpitStatusRules.DeriveState(main, claudeEnded: true, since, since.AddMinutes(1)));
            Assert.Equal("ended", CockpitStatusRules.DeriveState(main, claudeEnded: true, since: null, seen: null));
        }

        Assert.Equal("waiting", CockpitStatusRules.DeriveState(MainState.Waiting, false, since, null));
        Assert.Equal("waiting", CockpitStatusRules.DeriveState(MainState.Waiting, false, since, since.AddMinutes(1)));
        Assert.Equal("working", CockpitStatusRules.DeriveState(MainState.Working, false, since, null));
        Assert.Equal("working", CockpitStatusRules.DeriveState(MainState.Working, false, since, since.AddMinutes(-1)));

        // Ruhig: „fertig“, solange seit dem Wechsel kein Fenster aktiv war, sonst „ruhig“.
        Assert.Equal("done", CockpitStatusRules.DeriveState(MainState.Idle, false, since, seen: null));
        Assert.Equal("done", CockpitStatusRules.DeriveState(MainState.Idle, false, since, since.AddMilliseconds(-1)));
        Assert.Equal("idle", CockpitStatusRules.DeriveState(MainState.Idle, false, since, since));
        Assert.Equal("idle", CockpitStatusRules.DeriveState(MainState.Idle, false, since, since.AddMinutes(1)));
        // Ohne since gab es noch keinen Wechsel, also keine beendete Runde: ruhig.
        Assert.Equal("idle", CockpitStatusRules.DeriveState(MainState.Idle, false, since: null, seen: null));
        Assert.Equal("idle", CockpitStatusRules.DeriveState(MainState.Idle, false, since: null, seen: T0));

        // Die Werte sind die bekannten Konstanten.
        Assert.Equal(
            [CockpitStates.Ended, CockpitStates.Waiting, CockpitStates.Working, CockpitStates.Done, CockpitStates.Idle],
            ["ended", "waiting", "working", "done", "idle"]);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            CockpitStatusRules.DeriveState((MainState)99, false, since, null));
    }

    [Fact]
    public void DeriveState_fertig_erst_ohne_laufende_Agenten()
    {
        var since = T0;
        // Die Hauptsitzung ruht, aber der Tracker hält „fertig“ wegen laufender Agenten zurück: arbeitet, weder fertig noch ruhig.
        Assert.Equal("working", CockpitStatusRules.DeriveState(MainState.Idle, false, since, seen: null, doneHeld: true));
        Assert.Equal("working", CockpitStatusRules.DeriveState(MainState.Idle, false, since, since.AddMinutes(1), doneHeld: true));
        Assert.Equal("working", CockpitStatusRules.DeriveState(MainState.Idle, false, since: null, seen: null, doneHeld: true));
        // Warten und Ende gehen vor; arbeitet bleibt arbeitet.
        Assert.Equal("waiting", CockpitStatusRules.DeriveState(MainState.Waiting, false, since, null, doneHeld: true));
        Assert.Equal("ended", CockpitStatusRules.DeriveState(MainState.Idle, true, since, null, doneHeld: true));
        Assert.Equal("working", CockpitStatusRules.DeriveState(MainState.Working, false, since, null, doneHeld: true));
        // Ohne Zurückhalten wie bisher (Standard des Parameters).
        Assert.Equal("done", CockpitStatusRules.DeriveState(MainState.Idle, false, since, null, doneHeld: false));
        Assert.Equal("done", CockpitStatusRules.DeriveState(MainState.Idle, false, since, null));

        Assert.Equal(MainState.Working, CockpitStatusRules.EffectiveMain(MainState.Idle, doneHeld: true));
        Assert.Equal(MainState.Idle, CockpitStatusRules.EffectiveMain(MainState.Idle, doneHeld: false));
        Assert.Equal(MainState.Waiting, CockpitStatusRules.EffectiveMain(MainState.Waiting, doneHeld: true));
        Assert.Equal(MainState.Working, CockpitStatusRules.EffectiveMain(MainState.Working, doneHeld: false));
    }

    [Fact]
    public void Throttle_einmal_je_Sekunde()
    {
        var clock = new WorkerBed.StandingClock(T0);
        var throttle = new StatusThrottle(TimeSpan.FromSeconds(1), clock);
        Assert.Null(throttle.DueAt);

        Assert.True(throttle.Offer());   // erstes Angebot: sofort
        Assert.Null(throttle.DueAt);
        Assert.False(throttle.Offer());  // ein Ja zählt schon als Schreiben: kein zweites Ja im selben Augenblick
        Assert.Equal(T0.AddSeconds(1), throttle.DueAt);

        clock.Advance(TimeSpan.FromMilliseconds(300));
        Assert.False(throttle.Offer());  // zu früh: später
        Assert.Equal(T0.AddSeconds(1), throttle.DueAt);

        // Das Schreiben endet: Der Abstand zählt ab dann, das ausstehende Schreiben bleibt ausstehend.
        throttle.Written();
        Assert.Equal(T0.AddMilliseconds(1300), throttle.DueAt);
        clock.Advance(TimeSpan.FromMilliseconds(999));
        Assert.False(throttle.Offer());
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.True(throttle.Offer());   // nach Written und weiteren 1 s wieder ja
        Assert.Null(throttle.DueAt);
        throttle.Written();

        // Uhr zurückgestellt: nicht bis zum alten Zeitpunkt warten.
        clock.Advance(TimeSpan.FromMilliseconds(100));
        Assert.False(throttle.Offer());
        clock.Advance(TimeSpan.FromHours(-1));
        Assert.Equal(clock.GetUtcNow(), throttle.DueAt);
        Assert.True(throttle.Offer());

        // Abstand 0: immer ja; ungültige Argumente werfen.
        var free = new StatusThrottle(TimeSpan.Zero, clock);
        Assert.True(free.Offer());
        Assert.True(free.Offer());
        Assert.Throws<ArgumentOutOfRangeException>(() => new StatusThrottle(TimeSpan.FromSeconds(-1), clock));
        Assert.Throws<ArgumentNullException>(() => new StatusThrottle(TimeSpan.FromSeconds(1), null!));
    }

    [Fact]
    public void Quota_juengster_Stand()
    {
        using var dir = new TempDir();
        var early = WithQuota(10, Quota(T0, 10));
        var late = WithQuota(11, Quota(T0.AddMinutes(5), 20));
        var none = WithQuota(12, null);
        foreach (var s in new[] { late, early, none })
            Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(dir.Root, s));

        var all = CockpitStatusStore.ReadAll(dir.Root, AllAlive, deleteDead: false);
        Assert.Equal(3, all.Count);
        Assert.Equal(late.Quota, CentralQuota.Latest(all));
        Assert.Equal(late.Quota, CentralQuota.Latest([late, early, none]));

        Assert.Null(CentralQuota.Latest([]));
        Assert.Null(CentralQuota.Latest([none]));
        // Eine leere Fenster-Liste und null zählen nicht.
        var empty = WithQuota(13, new StatusQuota([], T0.AddHours(1)));
        Assert.Equal(early.Quota, CentralQuota.Latest([early, empty, null!]));
        Assert.Throws<ArgumentNullException>(() => CentralQuota.Latest(null!));
    }

    [Fact]
    public void Quota_Datei()
    {
        using var dir = new TempDir();
        var folder = dir.Combine("cockpits");   // Ordner fehlt noch
        Assert.Null(CentralQuota.Load(folder));

        var quota = new StatusQuota(
            [new StatusQuotaWindow("five_hour", 42, T0.AddHours(3)), new StatusQuotaWindow("seven_day", 17, null),
             new StatusQuotaWindow("neues_fenster", 3, null)],
            T0);
        CentralQuota.Save(folder, quota);
        var path = Path.Combine(folder, "central-quota.json");
        Assert.Equal(CockpitStatusPaths.QuotaFileName, Path.GetFileName(path));
        Assert.Equal(
            """{"windows":[{"name":"five_hour","percent":42,"resetsAt":"2026-11-20T13:00:00+00:00"},{"name":"seven_day","percent":17,"resetsAt":null},{"name":"neues_fenster","percent":3,"resetsAt":null}],"at":"2026-11-20T10:00:00+00:00"}""",
            File.ReadAllText(path));
        Assert.Equal((byte)'{', File.ReadAllBytes(path)[0]);   // ohne BOM
        Assert.Equal(quota, CentralQuota.Load(folder));
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
        // Die Datei ist keine Statusdatei: der Leser übergeht sie und löscht sie nie.
        Assert.Empty(CockpitStatusStore.ReadAll(folder, AllAlive, deleteDead: true));
        Assert.True(File.Exists(path));

        // Gleicher Inhalt: nichts geschrieben; anderer Inhalt: geschrieben.
        var old = new DateTime(2026, 11, 19, 8, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, old);
        CentralQuota.Save(folder, quota with { Windows = [.. quota.Windows] });
        Assert.Equal(old, File.GetLastWriteTimeUtc(path));
        var later = quota with { At = T0.AddMinutes(1) };
        CentralQuota.Save(folder, later);
        Assert.NotEqual(old, File.GetLastWriteTimeUtc(path));
        Assert.Equal(later, CentralQuota.Load(folder));

        // Eine BOM wird überlesen.
        File.WriteAllText(path, "﻿" + File.ReadAllText(path), new UTF8Encoding(false));
        Assert.Equal(later, CentralQuota.Load(folder));

        // Kaputte Dateien → null.
        string[] broken =
        [
            "kein JSON", "", "null", "[1,2]", "{}",
            """{"windows":null,"at":"2026-11-20T10:00:00+00:00"}""",
            """{"windows":[null],"at":"2026-11-20T10:00:00+00:00"}""",
            """{"windows":[{"percent":1}],"at":"2026-11-20T10:00:00+00:00"}""",
            """{"windows":[],"at":"kein Datum"}""",
            """{"windows":[{"name":"five_hour","percent":"viel"}],"at":"2026-11-20T10:00:00+00:00"}""",
        ];
        foreach (var text in broken)
        {
            File.WriteAllText(path, text, new UTF8Encoding(false));
            Assert.Null(CentralQuota.Load(folder));
        }
        var huge = """{"windows":[],"at":"2026-11-20T10:00:00+00:00"}""";
        File.WriteAllText(path, huge + new string(' ', CockpitStatusStore.MaxBytes + 1 - huge.Length), new UTF8Encoding(false));
        Assert.Null(CentralQuota.Load(folder));

        // Ziel nicht ersetzbar (ein Ordner trägt den Namen): keine Ausnahme, keine temporäre Datei.
        var blocked = dir.Combine("blockiert");
        Directory.CreateDirectory(Path.Combine(blocked, CockpitStatusPaths.QuotaFileName));
        CentralQuota.Save(blocked, quota);
        Assert.Empty(Directory.GetFiles(blocked, "*.tmp"));
        Assert.Null(CentralQuota.Load(blocked));

        // Ungültige Argumente werfen.
        Assert.Throws<ArgumentNullException>(() => CentralQuota.Save(null!, quota));
        Assert.Throws<ArgumentNullException>(() => CentralQuota.Save(folder, null!));
        Assert.Throws<ArgumentException>(() => CentralQuota.Save(folder, quota with { Windows = null! }));
        Assert.Throws<ArgumentException>(() => CentralQuota.Save(folder, quota with { Windows = [null!] }));
        Assert.Throws<ArgumentNullException>(() => CentralQuota.Load(null!));
    }

    [Fact]
    public void Quota_aus_Balken()
    {
        var bars = Bars(
            forwarding: true,
            Bar("seven_day", 17.4, T0.AddDays(3), T0.AddMinutes(-2)),
            Bar("five_hour", 42.5, T0.AddHours(2), T0.AddMinutes(-1)),
            Bar("opus_woche", 12.5, null, T0.AddMinutes(-3)),          // unbekannter Name, ohne Rücksetzzeit
            Bar("genau_jetzt", 99.6, T0, T0.AddMinutes(-4)),          // läuft genau jetzt ab: bleibt
            Bar("abgelaufen", 80, T0.AddTicks(-1), T0.AddSeconds(-1)), // abgelaufen: fällt weg, zählt nicht für At
            Bar("kaputt", double.NaN, null, T0));                      // keine Zahl: fällt weg
        var quota = CentralQuota.FromUsageBars(bars, T0);
        Assert.NotNull(quota);
        Assert.Equal(
            new StatusQuota(
                [new StatusQuotaWindow("five_hour", 43, T0.AddHours(2)),     // kaufmännisch gerundet (nicht 42)
                 new StatusQuotaWindow("genau_jetzt", 100, T0),
                 new StatusQuotaWindow("opus_woche", 13, null),
                 new StatusQuotaWindow("seven_day", 17, T0.AddDays(3))],
                T0.AddMinutes(-1)),                                          // jüngste Meldung der übernommenen Fenster
            quota);

        Assert.Equal(0, CentralQuota.FromUsageBars(Bars(true, Bar("a", 0.49, null, T0)), T0)!.Windows[0].Percent);
        Assert.Equal(1, CentralQuota.FromUsageBars(Bars(true, Bar("a", 0.5, null, T0)), T0)!.Windows[0].Percent);
        Assert.Equal(130, CentralQuota.FromUsageBars(Bars(true, Bar("a", 130.2, null, T0)), T0)!.Windows[0].Percent);

        // Ohne Balken, ohne Weiterleitung, ohne Fenster oder nur mit abgelaufenen: kein Kontingent.
        Assert.Null(CentralQuota.FromUsageBars(null, T0));
        Assert.Null(CentralQuota.FromUsageBars(Bars(false, Bar("five_hour", 42, T0.AddHours(2), T0)), T0));
        Assert.Null(CentralQuota.FromUsageBars(Bars(true), T0));
        Assert.Null(CentralQuota.FromUsageBars(Bars(true, Bar("five_hour", 42, T0.AddHours(-1), T0.AddHours(-2))), T0));
    }
}
