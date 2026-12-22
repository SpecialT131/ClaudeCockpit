// CentralStateThrottle.cs – wie oft die Zentrale ihren Stand an die Seite schickt und central-quota.json schreibt
// Stand: 2026-12-22
using System.Text;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.StartPage;

namespace ClaudeCockpit.Core.Central;

/// <summary>Was der Aufrufer tun soll: jetzt senden, nach <see cref="Delay"/> senden oder nichts.</summary>
public enum CentralSend { Now, Later, Hold }

/// <summary>Ein Schritt der Drossel (Kopf).</summary>
public readonly record struct CentralSendStep(CentralSend Kind, TimeSpan Delay)
{
    public static CentralSendStep Now { get; } = new(CentralSend.Now, TimeSpan.Zero);

    public static CentralSendStep Hold { get; } = new(CentralSend.Hold, TimeSpan.Zero);

    public static CentralSendStep Later(TimeSpan delay) => new(CentralSend.Later, delay < TimeSpan.Zero ? TimeSpan.Zero : delay);
}

/// <summary>Drossel für central-state und central-reading (Kopf); nur UI-Thread.</summary>
public sealed class CentralStateThrottle
{
    public static readonly TimeSpan StateInterval = TimeSpan.FromSeconds(1);

    /// <summary>Mindestabstand zweier Stände, wenn sich ein Zustand ändert.</summary>
    public static readonly TimeSpan UrgentInterval = TimeSpan.FromMilliseconds(250);
    public static readonly TimeSpan ReadingInterval = TimeSpan.FromSeconds(1);
    public const int ReadingJump = 5;

    private TimeSpan? _stateSentAt;
    private string? _stateKeySent;   // StateKey des zuletzt gesendeten Stands (null = keiner bekannt)
    private TimeSpan? _readingSentAt;
    private CentralReading? _readingSent;
    private bool _readingKnown;

    /// <summary>Der Stand hat sich geändert, während die Zentrale minimiert war; beim Wiederherstellen einmal senden.</summary>
    public bool Stale { get; private set; }

    /// <summary>Neue Seite: der nächste Stand geht sofort, nichts gilt als gesendet.</summary>
    public void Reset()
    {
        _stateSentAt = null;
        _stateKeySent = null;
        _readingSentAt = null;
        _readingSent = null;
        _readingKnown = false;
        Stale = false;
    }

    /// <summary>Der ganze Stand hat sich geändert (Kopf); <paramref name="stateKey"/> = <see cref="StateKey"/> der Zeilen von
    /// jetzt (null = ohne Zustandsvergleich, nur die Sekunde).</summary>
    public CentralSendStep OfferState(TimeSpan now, bool minimized, string? stateKey = null)
    {
        if (minimized)
        {
            Stale = true;
            return CentralSendStep.Hold;
        }
        if (_stateSentAt is not { } sent || now < sent || now - sent >= StateInterval) return CentralSendStep.Now;
        var elapsed = now - sent;
        if (stateKey is not null && !string.Equals(stateKey, _stateKeySent, StringComparison.Ordinal))
            return elapsed >= UrgentInterval ? CentralSendStep.Now : CentralSendStep.Later(UrgentInterval - elapsed);
        return CentralSendStep.Later(StateInterval - elapsed);
    }

    /// <summary>Der ganze Stand mit dem Lesestand <paramref name="reading"/> und dem Schlüssel <paramref name="stateKey"/> ist
    /// gesendet.</summary>
    public void StateSent(TimeSpan now, CentralReading? reading, string? stateKey = null)
    {
        _stateSentAt = now;
        _stateKeySent = stateKey;
        Stale = false;
        ReadingSent(now, reading);
    }

    public static string StateKey(IReadOnlyList<CentralRowView> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var parts = new string[rows.Count];
        for (var i = 0; i < rows.Count; i++)
        {
            var view = rows[i];
            var r = view?.Row;
            parts[i] = r is null
                ? ""
                : Field(r.SessionId) + Field(r.State) + Field(r.WaitingFor) + Field(r.Frame) + (view!.Front ? "F;" : "-;")
                  + Field(view.Column?.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        Array.Sort(parts, StringComparer.Ordinal);
        var sb = new StringBuilder(rows.Count * 64);
        foreach (var part in parts) sb.Append(part).Append('\n');
        return sb.ToString();
    }

    /// <summary>Schlüssel der Zustände samt Ordner der Auswahl im Host: Ein
    /// anderer Ordner ist ein Zustandswechsel – central-state geht dann höchstens alle 250 ms an der Sekunde vorbei, weil
    /// central-files lost, ready und git des neuen Ordners schon sofort hinausgehen. null = kein Ordner. Wirft nie außer bei
    /// null für <paramref name="stateKey"/>.</summary>
    public static string WithFolder(string stateKey, string? folder)
    {
        ArgumentNullException.ThrowIfNull(stateKey);
        return stateKey + "folder\n" + Field(folder);   // eine Zeile beginnt nie mit „folder“ (Längen bzw. „-;“ vorweg)
    }

    /// <summary>Schlüssel samt ausgeblendeten Projekten: Aus- und Einblenden ist ein
    /// Zustandswechsel, die Liste soll dem Klick binnen 250 ms folgen.</summary>
    public static string WithHidden(string stateKey, IReadOnlyList<HiddenProject> hidden)
    {
        ArgumentNullException.ThrowIfNull(stateKey);
        ArgumentNullException.ThrowIfNull(hidden);
        var sb = new StringBuilder(stateKey).Append("hidden\n");
        foreach (var project in hidden)
            sb.Append(Field(project.Path)).Append(project.HiddenAt.UtcTicks).Append('\n');
        return sb.ToString();
    }

    private static string Field(string? value) =>
        value is null ? "-;" : value.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + value + ";";

    /// <summary>Der Lesestand ist jetzt <paramref name="reading"/> (null = liest nicht nach; Kopf).</summary>
    public CentralSendStep OfferReading(TimeSpan now, CentralReading? reading, bool minimized)
    {
        if (minimized)
        {
            Stale = true;
            return CentralSendStep.Hold;
        }
        if (!_readingKnown) return CentralSendStep.Now;
        if (reading == _readingSent) return CentralSendStep.Hold;
        if (reading is null || _readingSent is null) return CentralSendStep.Now;   // Anfang oder Ende
        if (reading.Percent is not { } part || _readingSent.Percent is not { } before || Math.Abs(part - before) >= ReadingJump)
            return CentralSendStep.Now;
        if (_readingSentAt is not { } sent || now < sent || now - sent >= ReadingInterval) return CentralSendStep.Now;
        return CentralSendStep.Later(ReadingInterval - (now - sent));
    }

    /// <summary>Der Lesestand <paramref name="reading"/> ist gesendet (eigene Nachricht oder im ganzen Stand).</summary>
    public void ReadingSent(TimeSpan now, CentralReading? reading)
    {
        _readingSentAt = now;
        _readingSent = reading;
        _readingKnown = true;
    }
}

/// <summary>Wann die Zentrale central-quota.json schreibt (Kopf); nur UI-Thread.</summary>
public sealed class CentralQuotaSaver
{
    /// <summary>Ändert sich nur die Zeit der Meldung, höchstens so oft.</summary>
    public static readonly TimeSpan AtOnlyInterval = TimeSpan.FromMinutes(1);

    private StatusQuota? _saved;
    private TimeSpan? _savedAt;

    /// <summary>Neuester, noch nicht geschriebener Stand (für das Schreiben beim Schließen); null = nichts offen.</summary>
    public StatusQuota? Unsaved { get; private set; }

    /// <summary>true = <paramref name="quota"/> jetzt schreiben (danach <see cref="Saved"/>).</summary>
    public bool Offer(StatusQuota quota, TimeSpan now)
    {
        ArgumentNullException.ThrowIfNull(quota);
        if (_saved is null || !quota.SameWindows(_saved)) return true;
        if (quota.Equals(_saved)) return false;
        if (_savedAt is not { } at || now < at || now - at >= AtOnlyInterval) return true;
        Unsaved = quota;
        return false;
    }

    /// <summary><paramref name="quota"/> ist geschrieben.</summary>
    public void Saved(StatusQuota quota, TimeSpan now)
    {
        ArgumentNullException.ThrowIfNull(quota);
        _saved = quota;
        _savedAt = now;
        if (Unsaved is { } pending && pending.At <= quota.At) Unsaved = null;
    }
}
