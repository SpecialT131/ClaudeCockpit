// CentralBadge.cs
// Stand: 2026-12-07
using System.Globalization;
using ClaudeCockpit.Core.Notifications;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Central;

/// <summary>Abzeichen der Zentrale aus ihren Zeilen (Regeln im Kopf der Datei).</summary>
public static class CentralBadge
{
    /// <summary>Abzeichen für die Zeilen <paramref name="rows"/>: gelb mit der Zahl der wartenden Sitzungen; ohne
    /// Wartende null.</summary>
    public static BadgeModel? From(IReadOnlyList<CentralSessionRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var count = 0;
        foreach (var row in rows)
            if (string.Equals(row.State, CockpitStates.Waiting, StringComparison.Ordinal)) count++;
        if (count == 0) return null;
        var text = count <= 9 ? count.ToString(CultureInfo.InvariantCulture) : "9+";
        var description = BadgeTexts.Current.CentralWaiting(count);
        return new BadgeModel(BadgeColor.Yellow, text, description);
    }
}
