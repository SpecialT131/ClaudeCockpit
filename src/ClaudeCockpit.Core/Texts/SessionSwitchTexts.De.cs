// SessionSwitchTexts.De.cs – deutsche Texte des Sitzungswechsels
// Stand: 2026-12-10
namespace ClaudeCockpit.Core.Texts;

internal sealed class SessionSwitchTextsDe : SessionSwitchTexts
{
    public override string DefaultPrompt => "weiter";

    public override string Title => "Sitzungswechsel";

    public override string Switched(int count, int max) => $"Sitzung gewechselt ({count} von {max} in Folge)";

    public override string SwitchedNow => "Sitzung gewechselt";

    public override string PausedMaxInRow(int count) => $"{count} Wechsel in Folge ohne deine Eingabe";

    public override string PausedLoop(int percent) => $"Neue Sitzung schon bei {percent} % – möglicher Kreislauf";

    public override string PausedFailed(int step) => $"Schritt {step} ohne Ergebnis – bitte im Terminal prüfen";

    public override string PausedCancelled => "Sitzungswechsel abgebrochen";

    public override string PausedInput => "Sitzungswechsel angehalten – Eingabe im Terminal";
}
