// UsageWindowRules.cs – Entscheidungen des Hauptfensters über das Nutzungsfenster: Abdocken, Fenster zu (mit der Nachricht
//                       an die Hauptseite), Handschlag der Hauptseite
// Stand: 2026-11-10
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.Core.Bridge;

/// <summary>Was ein usage-undock bewirkt (<see cref="UsageWindowRules.Undock"/>).</summary>
public enum UsageUndockAction
{
    /// <summary>Nichts: Das Cockpit schließt.</summary>
    Refuse,

    /// <summary>Das offene Nutzungsfenster nach vorn, mit dem Abschnitt; das Lesen geht ohne Neubeginn weiter.</summary>
    BringToFront,

    /// <summary>Ein neues Nutzungsfenster öffnen.</summary>
    Open,
}

/// <summary>Was nach dem Schließen des Nutzungsfensters geschieht: <c>Action</c> aus <see cref="PreviewWindowRules.Closed"/>,
/// <c>CloseReading</c> = UsageReportService.Close(window), <c>ReturnToMainPage</c> = UsageReportService.Transfer(window →
/// main), <c>MainPageMessage</c> = Nachricht an die Hauptseite (null = keine).</summary>
public sealed record UsageWindowClosedPlan(PreviewWindowClosedAction Action, bool CloseReading, bool ReturnToMainPage,
                                           string? MainPageMessage);

public static class UsageWindowRules
{
    /// <summary>usage-undock (Kopf): verwerfen, das offene Fenster nach vorn oder ein neues öffnen.</summary>
    public static UsageUndockAction Undock(bool cockpitClosing, bool windowDetached) =>
        cockpitClosing ? UsageUndockAction.Refuse : windowDetached ? UsageUndockAction.BringToFront : UsageUndockAction.Open;

    /// <summary>Das Nutzungsfenster ist zu (Kopf). Die Werte wie bei <see cref="PreviewWindowRules.Closed"/>;
    /// <paramref name="registered"/> = es war das Nutzungsfenster dieses Cockpits, <paramref name="section"/> = der
    /// Abschnitt, den es zeigte (für usage-docked-in).</summary>
    public static UsageWindowClosedPlan Closed(bool closingCockpit, bool windowDocked, bool registered, bool failedBeforeReady,
                                               bool mainPageLoaded, string? section)
    {
        var action = PreviewWindowRules.Closed(closingCockpit, windowDocked, registered, failedBeforeReady, mainPageLoaded);
        return action switch
        {
            PreviewWindowClosedAction.CloseTab =>
                new(action, CloseReading: true, ReturnToMainPage: false, mainPageLoaded ? HostMessages.UsageWindowClosed() : null),
            PreviewWindowClosedAction.DockBack =>
                new(action, CloseReading: false, ReturnToMainPage: true, HostMessages.UsageDockedIn(section)),
            _ => new(action, CloseReading: false, ReturnToMainPage: false, null),
        };
    }

    /// <summary>Nachricht im Handschlag der Hauptseite (Kopf): usage-docked-out bei offenem, nicht angedocktem Fenster.</summary>
    public static string? MainHandshake(bool windowDetached) => windowDetached ? HostMessages.UsageDockedOut() : null;

    /// <summary>Antwort auf usage-open ohne Dienst (Kopf): ein leerer Bericht (wie ein neuer UsageLedger), backfilling false;
    /// mit Dienst null.</summary>
    public static string? OpenWithoutService(bool hasService) =>
        hasService ? null : HostMessages.UsageReport(new UsageLedger().Report(), backfilling: false);
}