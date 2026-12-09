// WindowTexts.En.cs – englische Wörter der Fenstertitel (Glossar: Agents window, preview, usage, archive, tasks, Hub)
// Stand: 2026-12-05
using System.Globalization;

namespace ClaudeCockpit.Core.Texts;

internal sealed class WindowTextsEn : WindowTexts
{
    public override string Agents => "Agents";

    public override string Preview => "Preview";

    public override string Usage => "Usage";

    public override string Archive => "Archive";

    public override string Tasks => "Tasks";

    public override string Hub => "Hub";

    public override string WaitingCount(int count) => string.Create(CultureInfo.InvariantCulture, $"{count} waiting");

    public override string ArtifactTab(string shortId) => "Artifact " + shortId;
}
