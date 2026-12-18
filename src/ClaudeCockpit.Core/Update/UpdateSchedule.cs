// UpdateSchedule.cs – Takt der Update-Prüfung (wann ist eine Prüfung fällig)
// Zweck: reine Entscheidung ohne Uhr und Dateizugriff; der Prüfgang und der Dienst der App
//        übergeben die Zeit. Antworten (auch ein misslungener Download oder ein beschädigtes Setup, Regel „höchstens einmal je 24 Stunden“) zählen 24 h, nur
//        „keine Antwort“ 1 h; eine Prüfzeit in der Zukunft
//        (Uhr wurde zurückgestellt) hält die Prüfung nicht auf.
// Stand: 2026-12-17
namespace ClaudeCockpit.Core.Update;

public static class UpdateSchedule
{
    public static readonly TimeSpan FirstDelay = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan AnswerInterval = TimeSpan.FromHours(24);
    public static readonly TimeSpan RetryInterval = TimeSpan.FromHours(1);
    public static readonly TimeSpan ManualGap = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan FutureTolerance = TimeSpan.FromMinutes(5);

    /// <summary>Hat GitHub (oder der Prüfserver) geantwortet oder war der Download am Zug? Dann gilt der Abstand von 24 Stunden, sonst eine Stunde (nur ohne Antwort).</summary>
    public static bool CountsAsAnswer(UpdateCheckOutcome outcome) => outcome switch
    {
        UpdateCheckOutcome.Current or UpdateCheckOutcome.Ignored or UpdateCheckOutcome.Ready
            or UpdateCheckOutcome.Untrusted or UpdateCheckOutcome.HttpError
            or UpdateCheckOutcome.DownloadFailed or UpdateCheckOutcome.Corrupt => true,
        _ => false,
    };

    public static bool IsDue(DateTimeOffset now, DateTimeOffset processStart, UpdateCheckInfo? last, bool autoCheck)
    {
        if (!autoCheck || now < processStart + FirstDelay) return false;
        if (last is null || last.At > now + FutureTolerance) return true;
        return now - last.At >= (CountsAsAnswer(last.Outcome) ? AnswerInterval : RetryInterval);
    }

    /// <summary>Prüfung von Hand: höchstens einmal je Minute; ein Zeitpunkt in der Zukunft sperrt nicht.</summary>
    public static bool CanCheckNow(DateTimeOffset now, DateTimeOffset? lastManual)
        => lastManual is null || lastManual.Value > now + FutureTolerance || now - lastManual.Value >= ManualGap;
}
