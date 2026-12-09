// LocaleQuery.cs – Sprache und Formatprofil als Query an der Adresse einer Seite
// Stand: 2026-12-05
using System.Text;

namespace ClaudeCockpit.Core.Texts;

public static class LocaleQuery
{
    /// <summary>Die Query mit führendem „?“, zum Beispiel <c>?lang=de&amp;dec=%2C&amp;grp=.&amp;…</c> (Kopf der Datei).</summary>
    public static string Build(UiLanguage language, FormatProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var sb = new StringBuilder("?lang=").Append(UiLanguageRules.Code(language));
        sb.Append("&dec=").Append(Uri.EscapeDataString(profile.Decimal));
        sb.Append("&grp=").Append(Uri.EscapeDataString(profile.Group));
        sb.Append("&dord=").Append(profile.Order switch
        {
            DateOrder.MonthDayYear => "mdy",
            DateOrder.YearMonthDay => "ymd",
            _ => "dmy",
        });
        sb.Append("&dsep=").Append(Uri.EscapeDataString(profile.DateSeparator));
        sb.Append("&dpad=").Append(Flag(profile.DayPadded));
        sb.Append("&mpad=").Append(Flag(profile.MonthPadded));
        sb.Append("&y4=").Append(Flag(profile.FourDigitYear));
        sb.Append("&clock=").Append(profile.Clock12 ? "12" : "24");
        sb.Append("&hpad=").Append(Flag(profile.HourPadded));
        sb.Append("&am=").Append(Uri.EscapeDataString(profile.Am));
        sb.Append("&pm=").Append(Uri.EscapeDataString(profile.Pm));
        return sb.ToString();
    }

    private static string Flag(bool value) => value ? "1" : "0";
}
