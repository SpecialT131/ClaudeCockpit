// SessionSwitchDriver.cs – Testtreiber für den Automaten der Wechsel-Automatik (ohne [Fact])
// Zweck: hält Automat, Eingaben und das gesammelte Protokoll; kleine Schritte
//        (Zeit vorstellen, Tick, Meldung der Seite, Aktion) und ganze Abläufe (automatischer und manueller Wechsel).
//        Keine Uhr außer den Eingaben, kein Dateizugriff.
// Stand: 2026-12-10
using ClaudeCockpit.Core.SessionSwitch;
using static ClaudeCockpit.Core.Tests.SessionSwitchTestData;

namespace ClaudeCockpit.Core.Tests;

internal sealed class SwitchDriver
{
    public SessionSwitchMachine M { get; }
    public SessionSwitchSettings S { get; }
    public SessionSwitchInputs I { get; set; }
    public SessionSwitchEffects Fx { get; private set; } = SessionSwitchEffects.None;
    public List<string> Log { get; } = [];

    public SwitchDriver(SessionSwitchSettings? settings = null, SessionSwitchInputs? inputs = null)
    {
        S = settings ?? Settings();
        I = inputs ?? Ready();
        M = new SessionSwitchMachine(S);
    }

    public SessionSwitchView V => M.View;

    private SessionSwitchEffects Take(SessionSwitchEffects e)
    {
        Fx = e;
        Log.AddRange(e.Log);
        return e;
    }

    public SwitchDriver Advance(double ms)
    {
        I = At(I, ms);
        return this;
    }

    public SessionSwitchEffects Tick() => Take(M.Tick(I));
    public SessionSwitchEffects Report(long id, string result) => Take(M.OnReport(id, result, I));
    public SessionSwitchEffects Act(SessionSwitchAction a) => Take(M.OnAction(a, I));
    public SessionSwitchEffects Configure(SessionSwitchSettings s) => Take(M.Configure(s, I));
    public SessionSwitchRun? Run(string kind) => Fx.Runs.LastOrDefault(r => r.Kind == kind);

    /// <summary>Erster Tick sendet die Vorprüfung; „ok“ startet die Ankündigung. Liefert die Kennung der Vorprüfung.</summary>
    public long ToCountdown()
    {
        Tick();
        var id = Run("precheck")!.Id;
        Report(id, "ok");
        return id;
    }

    /// <summary>Bis zum Lauf <c>clear</c> (Ende der Ankündigung); liefert seine Kennung.</summary>
    public long ToClear()
    {
        ToCountdown();
        Advance(S.CountdownSeconds * 1000.0);
        Tick();
        return Run("clear")!.Id;
    }

    /// <summary>Ab <c>sent</c> auf <c>clear</c> bis zur Bestätigung des Folge-Prompts in der neuen Sitzung <paramref name="newId"/>.</summary>
    public void Finish(string newId, long clearId)
    {
        Advance(100);
        Report(clearId, "sent");
        Advance(300);
        I = WithSession(I, newId, I.Now);
        Tick();
        var pid = Run("prompt")!.Id;
        Advance(200);
        Report(pid, "sent");
        Advance(500);
        I = WithPrompt(I, S.Prompt, I.Now);
        Tick();
    }

    public static void AutoSwitch(SwitchDriver d, string newId) => d.Finish(newId, d.ToClear());

    public static void ManualSwitch(SwitchDriver d, string newId)
    {
        d.Act(SessionSwitchAction.Now);
        d.Finish(newId, d.Run("clear")!.Id);
    }

    /// <summary>Die neue Sitzung ist nach <paramref name="minutes"/> bereit: gültige Marke, Stop mit 0/0; der eigene Folge-Prompt bleibt
    /// der letzte Prompt.</summary>
    public void NextRound(double minutes)
    {
        var id = I.MainSessionId!;
        I = ReadyAt(id, I.Now.AddMinutes(minutes), I.Facts.LastPrompt, "clear", I.Facts.LastSessionStart?.At);
    }
}
