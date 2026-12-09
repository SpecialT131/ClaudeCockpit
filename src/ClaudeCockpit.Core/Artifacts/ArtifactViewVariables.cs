// ArtifactViewVariables.cs – Welche Umgebungsvariablen leert die Anzeige claude.ai beim Anlegen ihrer WebView2-Umgebung?
// Zweck: Der WebView2-Lader liest Variablen mit dem Präfix WEBVIEW2_ (Browser-Argumente mit dem Debug-Port
//        des Rauchtests, Datenordner, Skript-Debugger) für jede Umgebung, die der Prozess anlegt. Die App leert deshalb
//        jede Variable, deren Name so beginnt, unmittelbar um das Anlegen der Umgebung der Anzeige (ArtifactViewEnvironment).
//        Jede Schreibweise des Präfixes zählt (Vorgabe des Plans: Namen ohne Rücksicht auf Groß-/Kleinschreibung, wie
//        Windows sie vergleicht); ähnliche Namen ohne den Unterstrich oder mit Vorsatz zählen nicht.
// Stand: 2026-11-12
namespace ClaudeCockpit.Core.Artifacts;

public static class ArtifactViewVariables
{
    /// <summary>Präfix der Variablen des WebView2-Laders.</summary>
    public const string Prefix = "WEBVIEW2_";

    /// <summary>true, wenn <paramref name="name"/> mit <see cref="Prefix"/> beginnt (ohne Rücksicht auf
    /// Groß-/Kleinschreibung); false für null und leere Namen.</summary>
    public static bool IsLoaderVariable(string? name)
        => !string.IsNullOrEmpty(name) && name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);
}
