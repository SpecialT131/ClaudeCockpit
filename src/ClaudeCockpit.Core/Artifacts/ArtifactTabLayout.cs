// ArtifactTabLayout.cs – Sichtbarkeit, Speicherziel und Fokus der Reiter-Steuerelemente im Fenster der Anzeige der Zentrale
// Stand: 2026-11-25
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Artifacts;

/// <summary>Wohin der Fokus nach einer Änderung der Reiter geht (<see cref="ArtifactTabLayout.FocusAfterChange"/>).</summary>
public enum ArtifactTabFocusMove
{
    /// <summary>Nichts tun.</summary>
    Stay,

    /// <summary>In das Steuerelement des vorderen Reiters.</summary>
    Control,

    /// <summary>In die Kopfseite (dort auf den vorderen Reiter der Leiste).</summary>
    Head,

    /// <summary>Jetzt in die Kopfseite, nach dem Einrichten in das Steuerelement des vorderen Reiters.</summary>
    HeadUntilReady,
}

public static class ArtifactTabLayout
{
    /// <summary>Ob das Steuerelement eines Reiters sichtbar ist: nur vorn und nur beim Laden oder Anzeigen.</summary>
    public static bool Visible(bool isFront, ArtifactTabPhase phase) =>
        isFront && phase is ArtifactTabPhase.Loading or ArtifactTabPhase.Shown;

    /// <summary>Ob das Steuerelement gezeigt wird: sichtbar und kein Kontextmenü der Kopfseite offen. Das Speicherziel richtet sich weiter nach <see cref="Visible"/>.</summary>
    public static bool Shown(bool visible, bool menuOpen) => visible && !menuOpen;

    /// <summary>Ob ein Steuerelement das Speicherziel Low bekommt: verdeckt oder Fenster minimiert.</summary>
    public static bool LowMemory(bool visible, bool minimized) => !visible || minimized;

    /// <summary>Zahl der Reiter beim Laden oder Anzeigen.</summary>
    public static int LoadedCount(ArtifactTabsView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return view.Tabs.Count(t => IsLoaded(t.Phase));
    }

    /// <summary>Ob es einen verdeckten Reiter mit Steuerelement gibt (<see cref="HoldsControl"/>; der vordere zählt nie).</summary>
    public static bool HasHiddenLoaded(ArtifactTabsView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return view.Tabs.Any(t => t.Key != view.Front && HoldsControl(t.Phase, t.Reason));
    }

    /// <summary>Fokus nach einer Änderung (Kopf, „FocusAfterChange“). <paramref name="focusWasInTab"/> = vor der Änderung im
    /// Steuerelement eines Reiters; <paramref name="focusInVisibleFront"/> = jetzt im sichtbaren vorderen;
    /// <paramref name="frontVisible"/> und <paramref name="frontReady"/> = das Steuerelement des vorderen ist sichtbar bzw.
    /// eingerichtet.</summary>
    public static ArtifactTabFocusMove FocusAfterChange(bool windowActive, bool focusWasInTab, bool focusInVisibleFront,
                                                        bool frontVisible, bool frontReady)
    {
        if (!windowActive || !focusWasInTab || focusInVisibleFront) return ArtifactTabFocusMove.Stay;
        if (!frontVisible) return ArtifactTabFocusMove.Head;
        return frontReady ? ArtifactTabFocusMove.Control : ArtifactTabFocusMove.HeadUntilReady;
    }

    /// <summary>Ob der Reiter noch ein Steuerelement (WebView2) hält und deshalb entladen werden kann: Laden, Anzeigen
    /// und „Fehler“, außer nach einem Absturz – nur dort gibt der Host das Steuerelement schon frei (OnTabFailed). Ein Reiter
    /// in „Fehler“, dessen Steuerelement nie entstand, zählt auch; sein Entladen gibt nichts frei und setzt ihn nur zurück.</summary>
    public static bool HoldsControl(ArtifactTabPhase phase, string? reason) =>
        phase is ArtifactTabPhase.Loading or ArtifactTabPhase.Shown
        || (phase == ArtifactTabPhase.Failed && reason != ArtifactViewReasons.Crashed);

    private static bool IsLoaded(ArtifactTabPhase phase) => phase is ArtifactTabPhase.Loading or ArtifactTabPhase.Shown;
}
