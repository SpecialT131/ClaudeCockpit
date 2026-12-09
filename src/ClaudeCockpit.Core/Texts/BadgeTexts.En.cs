// BadgeTexts.En.cs – englische Texte des Abzeichens
// Stand: 2026-12-07
using System.Globalization;

namespace ClaudeCockpit.Core.Texts;

internal sealed class BadgeTextsEn : BadgeTexts
{
    public override string Idle => "Claude is idle";

    public override string Waiting => "Claude is waiting for you";

    public override string Working(int agents) => agents switch
    {
        <= 0 => "Claude is working",
        1 => "Claude is working, 1 agent",
        _ => string.Create(CultureInfo.InvariantCulture, $"Claude is working, {agents} agents"),
    };

    public override string CentralWaiting(int count) => count == 1
        ? "1 session is waiting for you"
        : string.Create(CultureInfo.InvariantCulture, $"{count} sessions are waiting for you");
}
