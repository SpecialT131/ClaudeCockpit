// RoutineRequestBuilder.cs – gemeinsamer Aufbau des Auftrags für routine.json
// Zweck: HookSession.Start und der Host-Takt bauen den Auftrag gleich: Stufen und Tage aus der Konfiguration,
//        Routine, Auto und Ordner aus den Einstellungen des Projekts, Sprache des Prozesses als Kennung (nie aus der Konfiguration).
// Stand: 2026-12-21
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.SessionSwitch;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Handover;

/// <summary>Wer schreibt wohin: Ziel der Datei, Cockpit-Prozess, Projektordner, Protokollordner.</summary>
public sealed record RoutineIdentity(string Path, int CockpitPid, long CockpitStartedMs, string ProjectRoot, string LogFolder);

public static class RoutineRequestBuilder
{
    public static RoutineRequest Build(CockpitConfig config, SessionSwitchSettings settings, RoutineIdentity identity,
        UiLanguage language, RoutineContext? context)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(identity);
        return new RoutineRequest(identity.Path, identity.CockpitPid, identity.CockpitStartedMs, UiLanguageRules.Code(language),
            settings.Routine, settings.Auto, identity.ProjectRoot, settings.Folder,
            new RoutineLevels(config.SessionSwitchReportPercent, config.SessionSwitchRemindPercent, config.SessionSwitchSwitchPercents.ToArray()),
            config.SessionSwitchOpenReportDays, context, identity.LogFolder);
    }
}
