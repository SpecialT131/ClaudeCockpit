// ArtifactWindowRules.cs – Entscheidungen des Hauptfensters über das Fenster der abgedockten Anzeige claude.ai: Abdocken,
//                          Andocken, Fenster zu, Sichtbarkeit der Anzeige im Fenster
// Stand: 2026-12-06
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Files;

namespace ClaudeCockpit.Core.Bridge;

/// <summary>Was das Hauptfenster auf „⧉ Abdocken“ tut (<see cref="ArtifactWindowRules.Undock"/>).</summary>
public enum ArtifactUndockStep
{
    /// <summary>Fenster öffnen und dort neu laden (ArtifactViewSession.Undock).</summary>
    Open,

    /// <summary>Das offene Fenster nach vorn holen.</summary>
    BringToFront,

    /// <summary>Nichts; der Grund steht in <see cref="ArtifactUndockDecision.Reason"/>.</summary>
    Refuse,
}

/// <summary>Ergebnis von <see cref="ArtifactWindowRules.Undock"/>; <paramref name="Reason"/> nur bei
/// <see cref="ArtifactUndockStep.Refuse"/>.</summary>
public readonly record struct ArtifactUndockDecision(ArtifactUndockStep Step, string? Reason);

public static class ArtifactWindowRules
{
    /// <summary>„Abmelden und Daten löschen“ läuft (Abdocken und Andocken).</summary>
    public const string SigningOut = "Abmelden läuft"; // de: Protokoll
    /// <summary>Weder Laden noch Anzeigen noch Fehler (Abdocken).</summary>
    public const string NothingShown = "nichts angezeigt";
    /// <summary>Die Anzeige ist nicht abgedockt (Andocken).</summary>
    public const string NotDetached = "nicht abgedockt"; // de: Protokoll

    /// <summary>Abdocken nach dem Warten (Kopf, „Undock“); <paramref name="windowOpen"/> = das Fenster der Anzeige ist offen.</summary>
    public static ArtifactUndockDecision Undock(bool cockpitClosing, bool signingOut, ArtifactViewStatus status, bool windowOpen)
    {
        ArgumentNullException.ThrowIfNull(status);
        if (cockpitClosing) return Refuse(PreviewWindowRules.CockpitClosing);
        if (signingOut) return Refuse(SigningOut);
        if (status.Detached)
            return windowOpen ? new(ArtifactUndockStep.BringToFront, null) : Refuse(PreviewWindowRules.AlreadyDetached);
        return status.Phase is ArtifactViewPhase.Loading or ArtifactViewPhase.Shown or ArtifactViewPhase.Failed
            ? new(ArtifactUndockStep.Open, null)
            : Refuse(NothingShown);
    }

    /// <summary>Andocken nach dem Warten (Kopf, „DockRefusal“): null = andocken, sonst der Grund.
    /// <paramref name="mainPageLoaded"/> = die Hauptseite steht und kann die Anzeige in der Schublade zeigen.</summary>
    public static string? DockRefusal(bool cockpitClosing, bool signingOut, bool detached, bool mainPageLoaded)
    {
        if (cockpitClosing) return PreviewWindowRules.CockpitClosing;
        if (signingOut) return SigningOut;
        if (!detached) return NotDetached;
        return mainPageLoaded ? null : PreviewWindowRules.MainPageNotLoaded;
    }

    /// <summary>Das Fenster ist zu (Kopf, „Closed“). <paramref name="listed"/> = es war noch das Fenster dieses Cockpits;
    /// <paramref name="detached"/> = die Anzeige ist noch abgedockt; <paramref name="failedBeforeReady"/> = eigener Fehler
    /// vor dem ersten Handschlag der Kopfseite.</summary>
    public static PreviewWindowClosedAction Closed(bool closingCockpit, bool listed, bool detached, bool failedBeforeReady,
                                                   bool mainPageLoaded) =>
        PreviewWindowRules.Closed(closingCockpit, windowDocked: !detached, registered: listed, failedBeforeReady, mainPageLoaded);

    /// <summary>Ist die Anzeige im Fenster sichtbar (Kopf, „ShowInWindow“)?</summary>
    public static bool ShowInWindow(ArtifactViewStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        return status.Detached && status.Phase is ArtifactViewPhase.Loading or ArtifactViewPhase.Shown;
    }

    /// <summary>Hinweis an die Kopfseite des Fensters zu einem verworfenen Andocken (Kopf, „DockRefusalNotice“); null = keiner.</summary>
    public static string? DockRefusalNotice(string? refusal) =>
        refusal == PreviewWindowRules.MainPageNotLoaded ? HostTexts.PreviewDockUnavailable : null;

    private static ArtifactUndockDecision Refuse(string reason) => new(ArtifactUndockStep.Refuse, reason);
}
