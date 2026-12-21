// RoutineRequestBuilderTests.cs – gemeinsamer Aufbau des Auftrags für routine.json
// Zweck: Stufen und Tage aus der Konfiguration, Routine/Auto/Ordner aus den Einstellungen, Sprache aus UiLanguage.
// Stand: 2026-12-21
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Handover;
using ClaudeCockpit.Core.SessionSwitch;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Tests;

public sealed class RoutineRequestBuilderTests
{
    private static readonly RoutineIdentity Identity = new(@"C:\S\routine.json", 12, 345L, @"C:\P", @"C:\L");

    [Fact]
    public void RoutineRequest_aus_Konfiguration()
    {
        var config = new CockpitConfig
        {
            SessionSwitchReportPercent = 25,
            SessionSwitchRemindPercent = 31,
            SessionSwitchSwitchPercents = [38, 44, 47],
            SessionSwitchOpenReportDays = 7,
            SessionSwitchProjects = [new SessionSwitchProject(@"C:\P", true, true, false, "berichte")],
        };
        var settings = SessionSwitchSettings.From(config, @"C:\P", "prompt");
        var context = new RoutineContext("s1", 33);

        var r = RoutineRequestBuilder.Build(config, settings, Identity, UiLanguage.En, context);

        Assert.Equal(new RoutineRequest(@"C:\S\routine.json", 12, 345L, "en", true, true, @"C:\P", "berichte",
            new RoutineLevels(25, 31, [38, 44, 47]), 7, context, @"C:\L"), r);
    }

    [Fact]
    public void RoutineRequest_ohne_Eintrag_Standardwerte()
    {
        var config = new CockpitConfig();
        var settings = SessionSwitchSettings.From(config, @"C:\P", "prompt");

        var r = RoutineRequestBuilder.Build(config, settings, Identity, UiLanguage.De, null);

        Assert.Equal(@"C:\P", r.ProjectRoot);
        Assert.False(r.Routine);
        Assert.False(r.Auto);
        Assert.Equal("de", r.Language);
        Assert.Equal(new RoutineLevels(30, 35, [40, 45]), r.Levels);
        Assert.Equal(14, r.OpenReportDays);
        Assert.Null(r.Context);
        Assert.Equal(settings.Folder, r.FolderSetting);
    }
}
