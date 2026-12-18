// UpdateWindowListTests.cs – Liste der Fenster für die erweiterte Ansicht (UpdateWindowList.Build)
// Zweck: Reihenfolge (Sitzungen nach Start, Zentrale zuletzt), Ordnername statt Pfad,
//        „neue Sitzung“ nur ohne GUID, nicht angehängt, nicht beendet; Hinweis „ohne Startoptionen“; beendete Fenster ohne
//        Hinweise; Hintergrund-Sitzungen summiert; die Zahl der Läufe geht durch.
// Stand: 2026-12-17
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateWindowListTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);
    private const string Guid1 = "0b9c1f0e-6f5c-4e0a-9c33-1b0a0b9c1f0e";

    private static CockpitStatus Session(long started, string? cwd = @"C:\Work\Alpha", string? sessionId = Guid1,
        string state = CockpitStates.Idle, bool? claudeArgs = null, string? attachedTo = null, int background = 0) =>
        new(CockpitStatusKinds.Session, 100 + (int)started, started, 1, cwd, null, sessionId, null, state, null, null, null,
            null, null, null, null, background, null, null, Now, AttachedTo: attachedTo, ClaudeArgs: claudeArgs);

    private static CockpitStatus Central(long started, int background = 0) =>
        new(CockpitStatusKinds.Central, 900, started, 2, null, null, null, null, CockpitStates.Idle, null, null, null,
            null, null, null, null, background, null, null, Now);

    [Fact]
    public void Reihenfolge_und_Zentrale_zuletzt()
    {
        var facts = UpdateWindowList.Build(
            [Central(1), Session(30, @"C:\Work\Gamma"), Session(10, @"C:\Work\Alpha"), Session(20, @"C:\Work\Beta")], 2);
        Assert.Equal(["Alpha", "Beta", "Gamma", ""], facts.Windows.Select(w => w.Name));
        Assert.Equal(["session", "session", "session", "central"], facts.Windows.Select(w => w.Kind));
        Assert.Equal(2, facts.TaskRuns);
        Assert.All(facts.Windows, w => Assert.DoesNotContain('\\', w.Name));   // nie ein Pfad
    }

    [Fact]
    public void Neue_Sitzung_ohne_GUID()
    {
        var facts = UpdateWindowList.Build(
            [Session(1, sessionId: Guid1), Session(2, sessionId: null), Session(3, sessionId: "kein-guid"),
             Session(4, sessionId: null, attachedTo: "ab12cd34")], 0);
        Assert.Equal([false, true, true, false], facts.Windows.Select(w => w.NewSession));
        Assert.Equal([false, false, false, true], facts.Windows.Select(w => w.Attached));
    }

    [Fact]
    public void Ohne_Startoptionen()
    {
        var facts = UpdateWindowList.Build([Session(1, claudeArgs: true), Session(2, claudeArgs: false), Session(3, claudeArgs: null)], 0);
        Assert.Equal([true, false, false], facts.Windows.Select(w => w.NoStartArgs));
    }

    [Fact]
    public void Beendet_ohne_Hinweise()
    {
        var facts = UpdateWindowList.Build([Session(1, sessionId: null, state: CockpitStates.Ended, claudeArgs: true)], 0);
        var row = Assert.Single(facts.Windows);
        Assert.Equal("ended", row.State);
        Assert.False(row.NewSession);
        Assert.False(row.NoStartArgs);
    }

    [Fact]
    public void Hintergrund_summiert()
    {
        var facts = UpdateWindowList.Build([Session(1, background: 2), Session(2, background: 0), Session(3, background: 3), Central(4, background: 1)], 0);
        Assert.Equal(6, facts.BackgroundSessions);
    }

    [Fact]
    public void Leer_ist_leer()
    {
        var facts = UpdateWindowList.Build([], 0);
        Assert.Empty(facts.Windows);
        Assert.Equal(0, facts.BackgroundSessions);
        Assert.Equal(0, facts.TaskRuns);
    }
}
