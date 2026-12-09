// TaskbarBadge.cs – Modell des Abzeichens auf dem Symbol in der Taskleiste: Farbe für den Zustand der Hauptsitzung,
//                   Zahl der laufenden Agenten und Text für Bildschirmleser
// Zweck: Der Host zeichnet daraus die Überlagerung (BadgeRenderer)
//        und setzt sie mit TaskbarState auf Haupt- und Agentenfenster. Reine Logik ohne Windows-API, testbar ohne
//        Fenster; zustandslos und damit thread-sicher.
// Stand: 2026-12-05
using System.Globalization;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Notifications;

/// <summary>Farbe des Abzeichens: grau = ruht, grün = arbeitet, gelb = wartet.</summary>
public enum BadgeColor { Gray, Green, Yellow }

/// <summary>Abzeichen der Taskleiste.</summary>
/// <param name="Color">Farbe nach dem Zustand der Hauptsitzung.</param>
/// <param name="Text">Zahl der laufenden Agenten („1“–„9“, „9+“) oder null ohne Agenten (dann ein Punkt ohne Zahl).</param>
/// <param name="Description">Text für Bildschirmleser.</param>
public sealed record BadgeModel(BadgeColor Color, string? Text, string Description);

/// <summary>Bildet aus dem Zustand der Hauptsitzung und der Zahl der laufenden Agenten das Abzeichen (Regeln im Kopf der
/// Datei).</summary>
public static class TaskbarBadge
{
    /// <summary>Abzeichen für <paramref name="status"/> mit <paramref name="activeAgents"/> laufenden Agenten (negativ
    /// wie 0).</summary>
    public static BadgeModel From(MainStatus status, int activeAgents)
    {
        ArgumentNullException.ThrowIfNull(status);
        var count = Math.Max(0, activeAgents);
        var text = count switch
        {
            0 => null,
            <= 9 => count.ToString(CultureInfo.InvariantCulture),
            _ => "9+",
        };
        return status.State switch
        {
            MainState.Waiting => new BadgeModel(BadgeColor.Yellow, text, BadgeTexts.Current.Waiting),
            MainState.Working => new BadgeModel(BadgeColor.Green, text, BadgeTexts.Current.Working(count)),
            _ => new BadgeModel(BadgeColor.Gray, text, BadgeTexts.Current.Idle),
        };
    }
}
