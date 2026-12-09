// BadgeTexts.De.cs – deutsche Texte des Abzeichens
// Stand: 2026-12-07
using System.Globalization;

namespace ClaudeCockpit.Core.Texts;

internal sealed class BadgeTextsDe : BadgeTexts
{
    public override string Idle => "Claude ruht";

    public override string Waiting => "Claude wartet auf dich";

    public override string Working(int agents) => agents switch
    {
        <= 0 => "Claude arbeitet",
        1 => "Claude arbeitet, 1 Agent",
        _ => string.Create(CultureInfo.InvariantCulture, $"Claude arbeitet, {agents} Agenten"),
    };

    public override string CentralWaiting(int count) => count == 1
        ? "1 Sitzung wartet auf dich"
        : string.Create(CultureInfo.InvariantCulture, $"{count} Sitzungen warten auf dich");
}
