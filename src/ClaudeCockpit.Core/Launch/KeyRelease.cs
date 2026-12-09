// KeyRelease.cs – Warten auf das Loslassen der Eingabetaste, bevor das Cockpit ein fremdes Programm startet
// Stand: 2026-12-01
namespace ClaudeCockpit.Core.Launch;

/// <summary>Ergebnis von <see cref="KeyRelease.Wait"/>.</summary>
/// <param name="WasHeld">Die Taste war bei der ersten Abfrage gedrückt.</param>
/// <param name="TimedOut">Sie war nach <c>limit</c> noch gedrückt.</param>
/// <param name="Waited">Summe der Pausen.</param>
public readonly record struct KeyReleaseResult(bool WasHeld, bool TimedOut, TimeSpan Waited);

/// <summary>Tastennamen für <see cref="KeyRelease.Describe(string, KeyReleaseResult, HeldKeyNames)"/>.</summary>
/// <param name="Held">Wer gedrückt blieb (Satzanfang: „‹Held› nach 5 s noch gedrückt“).</param>
/// <param name="Released">Wessen Loslassen abgewartet wurde („nach dem Loslassen ‹Released›“).</param>
public readonly record struct HeldKeyNames(string Held, string Released);

public static class KeyRelease
{
    /// <summary>Höchstens so lange wartet der Host auf das Loslassen.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    /// <summary>Abstand der Abfragen.</summary>
    public static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(20);

    /// <summary>Wartet, solange <paramref name="isHeld"/> <c>true</c> liefert, höchstens <paramref name="limit"/>.
    /// <paramref name="onHeld"/> läuft einmal, unmittelbar vor der ersten Pause (nur, wenn wirklich gewartet wird; Mehrfachklick,
    /// 2026-12-01) – auf dem wartenden Thread, darf nicht werfen und nicht blockieren.</summary>
    public static KeyReleaseResult Wait(Func<bool> isHeld, Action<TimeSpan> sleep, TimeSpan poll, TimeSpan limit, Action? onHeld = null)
    {
        ArgumentNullException.ThrowIfNull(isHeld);
        ArgumentNullException.ThrowIfNull(sleep);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(poll, TimeSpan.Zero);
        var waited = TimeSpan.Zero;
        var wasHeld = false;
        while (isHeld())
        {
            if (!wasHeld) onHeld?.Invoke();
            wasHeld = true;
            if (waited >= limit) return new KeyReleaseResult(true, true, waited);
            sleep(poll);
            waited += poll;
        }
        return new KeyReleaseResult(wasHeld, false, waited);
    }

    /// <summary>Nur die Eingabetaste (Knöpfe, Zeilen und Links der Seiten, „Öffnen mit …“).</summary>
    public static readonly HeldKeyNames Enter = new("Eingabetaste", "der Eingabetaste");

    /// <summary>Eingabe- und Leertaste (Klick auf einen Toast).</summary>
    public static readonly HeldKeyNames EnterAndSpace = new("Eingabe- oder Leertaste", "von Eingabe- und Leertaste");

    /// <summary>F6.</summary>
    public static readonly HeldKeyNames F6 = new("F6", "von F6");

    /// <summary>Strg.</summary>
    public static readonly HeldKeyNames Ctrl = new("Strg", "von Strg");

    /// <summary>Leertaste allein.</summary>
    public static readonly HeldKeyNames Space = new("Leertaste", "der Leertaste");

    /// <summary>Protokollzeile für <paramref name="what"/> (fester Name, nie ein Pfad) und die Eingabetaste; <c>null</c>,
    /// wenn nicht gewartet wurde.</summary>
    public static string? Describe(string what, KeyReleaseResult result) => Describe(what, result, Enter);

    /// <summary>Protokollzeile für <paramref name="what"/> (fester Name, nie ein Pfad) und die Tasten
    /// <paramref name="keys"/>; <c>null</c>, wenn nicht gewartet wurde.</summary>
    public static string? Describe(string what, KeyReleaseResult result, HeldKeyNames keys) => result switch
    {
        { WasHeld: false } => null,
        { TimedOut: true } => $"{what}: {keys.Held} nach {result.Waited.TotalSeconds:0} s noch gedrückt; trotzdem gestartet.",
        _ => $"{what}: Start nach dem Loslassen {keys.Released} ({result.Waited.TotalMilliseconds:0} ms gewartet).",
    };
}
