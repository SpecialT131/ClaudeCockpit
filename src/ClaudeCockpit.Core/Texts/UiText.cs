// UiText.cs – die Sprache und die Formatkultur, die der laufende Code gerade benutzt
// Stand: 2026-12-05
using System.Globalization;

namespace ClaudeCockpit.Core.Texts;

/// <summary>Der Prozesswert von Sprache und Formatkultur, genau einmal setzbar (gleicher Wert noch einmal erlaubt).</summary>
internal sealed class UiLanguageSlot
{
    private readonly object _gate = new();
    private bool _set;
    private UiLanguage _language = UiLanguage.De;
    private CultureInfo _culture = CultureInfo.GetCultureInfo("de-DE");

    public bool IsSet { get { lock (_gate) return _set; } }

    /// <summary>Gesetzte Sprache, sonst Deutsch.</summary>
    public UiLanguage Language { get { lock (_gate) return _language; } }

    /// <summary>Gesetzte Formatkultur, sonst de-DE.</summary>
    public CultureInfo Culture { get { lock (_gate) return _culture; } }

    public void Set(UiLanguage language, CultureInfo formatCulture)
    {
        ArgumentNullException.ThrowIfNull(formatCulture);
        lock (_gate)
        {
            if (!_set)
            {
                _language = language;
                _culture = formatCulture;
                _set = true;
                return;
            }
            if (_language == language && string.Equals(_culture.Name, formatCulture.Name, StringComparison.Ordinal)) return;
            throw new InvalidOperationException("Die Sprache des Prozesses ist schon gesetzt und lässt sich nicht ändern.");
        }
    }
}

/// <summary>Sprache und Formatkultur des laufenden Codes (Kopf der Datei).</summary>
public static class UiText
{
    private sealed record Scope(UiLanguage Language, CultureInfo Culture);

    private static readonly UiLanguageSlot Process = new();
    private static readonly AsyncLocal<Scope?> Local = new();

    /// <summary>Sprache: <see cref="Use"/>, sonst der Prozesswert, sonst Deutsch.</summary>
    public static UiLanguage Language => Local.Value?.Language ?? Process.Language;

    /// <summary>Formatkultur für Zahlen und Daten: <see cref="Use"/>, sonst der Prozesswert, sonst de-DE.</summary>
    public static CultureInfo FormatCulture => Local.Value?.Culture ?? Process.Culture;

    /// <summary>Der Wert zur aktuellen Sprache.</summary>
    public static T Pick<T>(T de, T en) => Language == UiLanguage.En ? en : de;

    /// <summary>Setzt Sprache und Formatkultur des Prozesses (einmal; Kopf der Datei).</summary>
    public static void SetProcess(UiLanguage language, CultureInfo formatCulture) => Process.Set(language, formatCulture);

    /// <summary>Setzt Sprache (und Formatkultur) nur im eigenen Ablauf bis zum <c>Dispose</c>; <c>null</c> = die bisherige
    /// Formatkultur.</summary>
    public static IDisposable Use(UiLanguage language, CultureInfo? formatCulture = null)
    {
        var previous = Local.Value;
        Local.Value = new Scope(language, formatCulture ?? FormatCulture);
        return new Restore(previous);
    }

    private sealed class Restore(Scope? previous) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0) Local.Value = previous;
        }
    }
}
