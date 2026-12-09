// WindowTexts.De.cs – deutsche Wörter der Fenstertitel (wörtlich aus HostTexts)
// Stand: 2026-12-05
using System.Globalization;

namespace ClaudeCockpit.Core.Texts;

internal sealed class WindowTextsDe : WindowTexts
{
    public override string Agents => "Agenten";

    public override string Preview => "Vorschau";

    public override string Usage => "Nutzung";

    public override string Archive => "Archiv";

    public override string Tasks => "Aufgaben";

    public override string Hub => "Zentrale";

    public override string WaitingCount(int count) =>
        string.Create(CultureInfo.InvariantCulture, $"{count} {(count == 1 ? "wartet" : "warten")}");

    public override string ArtifactTab(string shortId) => "Artefakt " + shortId;
}
