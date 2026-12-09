// CentralLinks.cs – Links in der Zentrale: Datei-Links verwirft der Host der Zentrale
// Stand: 2026-11-24
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Central;

/// <summary>Links in der Zentrale (Regeln im Kopf der Datei).</summary>
public static class CentralLinks
{
    /// <summary>true = <c>open-link</c> der Zentrale verwirft diesen Link, weil UrlPolicy ihn als Datei einordnet: Die Zentrale zeigt Ergebnisse unbeaufsichtigter Läufe wie das Fenster „Aufgaben“,
    /// und dessen Host sperrt Datei-Links auch, wenn die Seite sie schickte. Dateien der Vorschau gehen über
    /// <c>open-file</c>; <c>mailto:</c> bleibt erlaubt.</summary>
    public static bool BlocksFileLink(string? uri) => UrlPolicy.Classify(uri).Kind == LinkKind.File;
}
