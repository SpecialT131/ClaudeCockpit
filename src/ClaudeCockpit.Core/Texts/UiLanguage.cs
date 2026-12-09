// UiLanguage.cs – Sprache der Oberfläche (Deutsch, Englisch) und die Regeln, sie zu bestimmen
// Stand: 2026-12-05
using System.Globalization;

namespace ClaudeCockpit.Core.Texts;

/// <summary>Sprache der Oberfläche.</summary>
public enum UiLanguage
{
    De,
    En,
}

/// <summary>Regeln zur Wahl der Sprache und der Formatkultur (Kopf der Datei).</summary>
public static class UiLanguageRules
{
    public static bool AutoFollowsWindows => false;

    /// <summary>Sprache aus Option und config.json mit dem heutigen Freischalter (<see cref="AutoFollowsWindows"/>).</summary>
    public static UiLanguage Resolve(UiLanguage? option, string? configValue, CultureInfo uiCulture) =>
        Resolve(option, configValue, uiCulture, AutoFollowsWindows);

    /// <summary>Wie oben, mit dem Freischalter als Parameter.</summary>
    public static UiLanguage Resolve(UiLanguage? option, string? configValue, CultureInfo uiCulture, bool autoFollowsWindows)
    {
        ArgumentNullException.ThrowIfNull(uiCulture);
        if (option is { } given) return given;
        if (TryParse(configValue, out var configured)) return configured;
        if (!autoFollowsWindows) return UiLanguage.De;
        return string.Equals(uiCulture.TwoLetterISOLanguageName, "de", StringComparison.OrdinalIgnoreCase)
            ? UiLanguage.De
            : UiLanguage.En;
    }

    /// <summary>Kennung der Sprache: <c>de</c> oder <c>en</c>.</summary>
    public static string Code(UiLanguage language) => language == UiLanguage.En ? "en" : "de";

    /// <summary>Nur <c>de</c> und <c>en</c>, klein und ordinal; alles andere (auch <c>auto</c>, null) ist false.</summary>
    public static bool TryParse(string? code, out UiLanguage language)
    {
        switch (code)
        {
            case "de": language = UiLanguage.De; return true;
            case "en": language = UiLanguage.En; return true;
            default: language = UiLanguage.De; return false;
        }
    }

    /// <summary>Formatkultur mit dem heutigen Freischalter.</summary>
    public static CultureInfo FormatCulture(UiLanguage language, CultureInfo current) =>
        FormatCulture(language, current, AutoFollowsWindows);

    /// <summary>Freischalter an: <paramref name="current"/>; aus: Englisch → <paramref name="current"/>, Deutsch → de-DE.</summary>
    public static CultureInfo FormatCulture(UiLanguage language, CultureInfo current, bool autoFollowsWindows)
    {
        ArgumentNullException.ThrowIfNull(current);
        return autoFollowsWindows || language == UiLanguage.En ? current : CultureInfo.GetCultureInfo("de-DE");
    }
}
