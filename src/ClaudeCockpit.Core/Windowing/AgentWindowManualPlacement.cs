// AgentWindowManualPlacement.cs
// Stand: 2026-12-06
namespace ClaudeCockpit.Core.Windowing;

/// <summary>Regel, nach der das Fenster von Hand geöffnet wird (Kopf der Datei).</summary>
public enum ManualPlacementRule
{
    /// <summary>Eigene Lage dieser Sitzung (Regel 1).</summary>
    Session,
    /// <summary>Freier oder fester Bildschirm wie die Automatik (Regel 2).</summary>
    FreeScreen,
    /// <summary>Neben dem Cockpit wie die Automatik (Regel 2); das Cockpit wird schmaler.</summary>
    Beside,
    Fallback,
}

/// <summary>Eingang der Platzwahl von Hand: <paramref name="Session"/> = eigene Lage dieser Sitzung (null = keine),
/// <paramref name="Saved"/> = agent-window.json (null = keine), <paramref name="Layout"/> = Eingang der Automatik.</summary>
public sealed record ManualPlacementInput(WindowPlacement? Session, WindowPlacement? Saved, AutoLayoutInput Layout);

/// <summary>Ergebnis der Platzwahl von Hand. <paramref name="VisibleFrame"/> = true: <paramref name="Placement"/> ist der
/// sichtbare Rahmen in Bildschirm-Pixeln (SetWindowPos plus Randausgleich, nie maximiert); false: <paramref name="Placement"/>
/// geht über SetWindowPlacement (WindowPlacementStore.Apply). <paramref name="MainRect"/> nur bei
/// <see cref="ManualPlacementRule.Beside"/> (neues Rechteck des Cockpits im Normalzustand). <paramref name="Text"/> = Regel
/// fürs Protokoll.</summary>
public sealed record ManualPlacement(ManualPlacementRule Rule, WindowPlacement Placement, bool VisibleFrame, PixelRect? MainRect, string Text);

/// <summary>Platz beim Öffnen des Agentenfensters von Hand (Kopf der Datei).</summary>
public static class AgentWindowManualPlacement
{
    private const string SessionText = "eigene Lage dieser Sitzung"; // de: Protokoll

    /// <summary>Wählt den Platz nach den Regeln 1–3 im Kopf der Datei.</summary>
    public static ManualPlacement Choose(ManualPlacementInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Layout);
        var screens = input.Layout.Screens;
        ArgumentNullException.ThrowIfNull(screens);

        if (AgentWindowPlacement.Saved(input.Session, screens) is { } own)
            return new ManualPlacement(ManualPlacementRule.Session, own, false, null, SessionText);

        var layout = AgentWindowLayout.Choose(input.Layout);
        if (layout.Kind == AutoLayoutKind.Beside)
            return new ManualPlacement(ManualPlacementRule.Beside, FromRect(layout.AgentRect, false), true, layout.MainRect,
                                       layout.Rule);
        if (layout.Kind == AutoLayoutKind.FreeScreen && layout.AgentMaximized)
        {
            // maximiert wie die Automatik, „Wiederherstellen“ auf die Standardgröße mittig (AgentRect ist der
            // Arbeitsbereich; ohne Bildschirm dazu – nur bei leerem Arbeitsbereich – bleibt er das Rechteck).
            var screen = AgentWindowLayout.ScreenOf(screens, layout.AgentRect);
            var restore = screen is null ? layout.AgentRect : AgentWindowLayout.Centered(screen);
            return new ManualPlacement(ManualPlacementRule.FreeScreen, FromRect(restore, true), false, null, layout.Rule);
        }
        if (layout.Kind == AutoLayoutKind.FreeScreen)
            return new ManualPlacement(ManualPlacementRule.FreeScreen, FromRect(layout.AgentRect, false), true, null, layout.Rule);

        return Fallback(input, layout.Rule);   // Background oder None (Regel 3)
    }

    public static ManualPlacement Fallback(ManualPlacementInput input, string reason)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Layout);
        ArgumentNullException.ThrowIfNull(reason);
        var (placement, rule) = AgentWindowPlacement.Choose(input.Saved, input.Layout.Screens, input.Layout.MainRect);
        return new ManualPlacement(ManualPlacementRule.Fallback, placement, false, null, $"{rule} ({reason})");
    }

    private static WindowPlacement FromRect(PixelRect rect, bool maximized) =>
        new(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top, maximized);
}
