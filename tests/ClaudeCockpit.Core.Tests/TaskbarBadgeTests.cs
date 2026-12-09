// TaskbarBadgeTests.cs – Abzeichen der Taskleiste (TaskbarBadge): Farbe aus dem Zustand der Hauptsitzung, Zahl der
//                        laufenden Agenten, Text für Bildschirmleser
// Zweck: grau ohne
//        Arbeit, grün mit Zahl, orange vor grün, „9+“ ab zehn, Beschreibung mit Einzahl „1 Agent“; die Farbe kommt nur aus
//        MainStatus.State, die Zahl nur aus activeAgents, eine negative Zahl gilt wie 0.
// Stand: 2026-12-05
using ClaudeCockpit.Core.Notifications;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Tests;

public sealed class TaskbarBadgeTests
{
    // MainState ausgeschrieben: using static kollidierte mit SnapshotBuilder.Waiting.
    private static MainStatus Status(MainState state, int? progress = null) =>
        new(state, progress, ProgramStatusActive: false, MainWorking: state == MainState.Working);

    [Fact]
    public void Grau_ohne_Arbeit()
    {
        var badge = TaskbarBadge.From(Status(MainState.Idle), 0);

        Assert.Equal(new BadgeModel(BadgeColor.Gray, null, "Claude ruht"), badge);
        Assert.Equal(badge, TaskbarBadge.From(Status(MainState.Idle), -3)); // negative Zahl wie 0
    }

    [Fact]
    public void Grün_mit_Zahl()
    {
        Assert.Equal(new BadgeModel(BadgeColor.Green, null, "Claude arbeitet"), TaskbarBadge.From(Status(MainState.Working), 0));
        Assert.Equal(new BadgeModel(BadgeColor.Green, null, "Claude arbeitet"), TaskbarBadge.From(Status(MainState.Working), -1));
        Assert.Equal(BadgeColor.Green, TaskbarBadge.From(Status(MainState.Working, progress: 40), 3).Color);
        Assert.Equal("1", TaskbarBadge.From(Status(MainState.Working), 1).Text);
        Assert.Equal("3", TaskbarBadge.From(Status(MainState.Working), 3).Text);
        Assert.Equal("9", TaskbarBadge.From(Status(MainState.Working), 9).Text);
    }

    [Fact]
    public void Gelb_vor_Grün()
    {
        // Wartet ein Agent, während andere laufen, liefert Compute Waiting: orange, die Zahl der laufenden bleibt.
        var badge = TaskbarBadge.From(Status(MainState.Waiting), 2);

        Assert.Equal(new BadgeModel(BadgeColor.Yellow, "2", "Claude wartet auf dich"), badge);
        Assert.Equal(new BadgeModel(BadgeColor.Yellow, null, "Claude wartet auf dich"), TaskbarBadge.From(Status(MainState.Waiting), 0));
        // Farbe nur aus dem Zustand: Idle mit Zahl (kommt aus Compute nicht vor) bleibt grau, zeigt aber die Zahl.
        Assert.Equal(new BadgeModel(BadgeColor.Gray, "2", "Claude ruht"), TaskbarBadge.From(Status(MainState.Idle), 2));
    }

    [Fact]
    public void Neun_plus_ab_zehn()
    {
        Assert.Equal("9+", TaskbarBadge.From(Status(MainState.Working), 10).Text);
        Assert.Equal("9+", TaskbarBadge.From(Status(MainState.Working), 250).Text);
        Assert.Equal("9+", TaskbarBadge.From(Status(MainState.Waiting), int.MaxValue).Text);
    }

    [Fact]
    public void Beschreibung_für_Bildschirmleser()
    {
        Assert.Equal("Claude ruht", TaskbarBadge.From(Status(MainState.Idle), 0).Description);
        Assert.Equal("Claude arbeitet", TaskbarBadge.From(Status(MainState.Working), 0).Description);
        Assert.Equal("Claude arbeitet, 1 Agent", TaskbarBadge.From(Status(MainState.Working), 1).Description);
        Assert.Equal("Claude arbeitet, 2 Agenten", TaskbarBadge.From(Status(MainState.Working), 2).Description);
        // Der Bildschirmleser bekommt die genaue Zahl, nicht „9+“.
        Assert.Equal("Claude arbeitet, 12 Agenten", TaskbarBadge.From(Status(MainState.Working), 12).Description);
        Assert.Equal("Claude wartet auf dich", TaskbarBadge.From(Status(MainState.Waiting), 3).Description);
    }

    [Fact]
    public void Abzeichen_englisch()
    {
        using var _ = UiText.Use(UiLanguage.En);
        Assert.Equal("Claude is idle", TaskbarBadge.From(Status(MainState.Idle), 0).Description);
        Assert.Equal("Claude is waiting for you", TaskbarBadge.From(Status(MainState.Waiting), 3).Description);
        Assert.Equal("Claude is working", TaskbarBadge.From(Status(MainState.Working), 0).Description);
        Assert.Equal("Claude is working, 1 agent", TaskbarBadge.From(Status(MainState.Working), 1).Description);
        Assert.Equal("Claude is working, 3 agents", TaskbarBadge.From(Status(MainState.Working), 3).Description);
        Assert.Equal("Claude is working, 12 agents", TaskbarBadge.From(Status(MainState.Working), 12).Description);
    }
}
