// UsageWindowRulesTests.cs – Entscheidungen des Hauptfensters über das Nutzungsfenster (UsageWindowRules): Abdocken bei
//                            offenem Fenster, Fenster zu mit der Nachricht an die Hauptseite, Handschlag der Hauptseite
// Stand: 2026-11-10
using System.Text.Json;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.Core.Tests;

public class UsageWindowRulesTests
{
    private sealed class Sink : IBridgeSink
    {
        public void Send(string json) { }
    }

    [Fact]
    public void Abdocken_oeffnet_holt_nach_vorn_oder_verwirft()
    {
        Assert.Equal(UsageUndockAction.Open, UsageWindowRules.Undock(cockpitClosing: false, windowDetached: false));
        Assert.Equal(UsageUndockAction.BringToFront, UsageWindowRules.Undock(cockpitClosing: false, windowDetached: true));
        Assert.Equal(UsageUndockAction.Refuse, UsageWindowRules.Undock(cockpitClosing: true, windowDetached: true));
        Assert.Equal(UsageUndockAction.Refuse, UsageWindowRules.Undock(cockpitClosing: true, windowDetached: false));
    }

    [Fact]
    public void Abdocken_bei_offenem_Fenster_beginnt_das_Lesen_nicht_neu()
    {
        var readers = new UsageReaders();
        readers.Open(UsageReaders.MainPage, new Sink());
        readers.Transfer(UsageReaders.MainPage, UsageReaders.WindowPage);
        var window = new Sink();
        readers.Open(UsageReaders.WindowPage, window);

        // Zweites usage-undock (die Hauptseite ist „abgedockt“, Klick auf einen Balken): nach vorn, kein Neubeginn.
        Assert.Equal(UsageUndockAction.BringToFront, UsageWindowRules.Undock(false, windowDetached: true));
        Assert.Equal(UsageReadChange.None, readers.Transfer(UsageReaders.MainPage, UsageReaders.WindowPage));
        Assert.Same(window, Assert.Single(readers.Sinks));
        // Dabei springt das Fenster zum Abschnitt.
        Assert.Equal("""{"type":"usage-init","section":"context"}""", HostMessages.UsageInit("context"));
    }

    [Fact]
    public void X_am_Fenster_schliesst_das_Lesen_und_meldet_es_der_Hauptseite()
    {
        var plan = UsageWindowRules.Closed(closingCockpit: false, windowDocked: false, registered: true,
                                           failedBeforeReady: false, mainPageLoaded: true, section: "top");
        Assert.Equal(PreviewWindowClosedAction.CloseTab, plan.Action);
        Assert.True(plan.CloseReading);
        Assert.False(plan.ReturnToMainPage);
        Assert.Equal("""{"type":"usage-window-closed"}""", plan.MainPageMessage);

        var readers = new UsageReaders();
        readers.Transfer(UsageReaders.MainPage, UsageReaders.WindowPage);
        readers.Open(UsageReaders.WindowPage, new Sink());
        Assert.Equal(UsageReadChange.Stopped, readers.Close(UsageReaders.WindowPage));   // wie usage-close
    }

    [Fact]
    public void X_ohne_geladene_Hauptseite_schliesst_das_Lesen_ohne_Nachricht()
    {
        // Etwa während die Hauptseite neu aufgebaut wird: ihr Handschlag meldet dann nichts mehr als abgedockt.
        var plan = UsageWindowRules.Closed(false, false, true, failedBeforeReady: false, mainPageLoaded: false, section: "top");
        Assert.Equal(PreviewWindowClosedAction.CloseTab, plan.Action);
        Assert.True(plan.CloseReading);
        Assert.Null(plan.MainPageMessage);
    }

    [Fact]
    public void Fenster_gibt_nach_einem_Absturz_auf_wie_X()
    {
        // Neuaufbau nach einem Absturz des Browserprozesses gescheitert: Das Fenster schließt nach seinem ersten Handschlag
        // mit einem eigenen Fehler (ClosedAfterError, aber nicht FailedBeforeReady) – Reiter zu, Hauptseite benachrichtigt.
        var plan = UsageWindowRules.Closed(false, false, true, failedBeforeReady: false, mainPageLoaded: true, section: "context");
        Assert.True(plan.CloseReading);
        Assert.Equal("""{"type":"usage-window-closed"}""", plan.MainPageMessage);
    }

    [Fact]
    public void Fehler_vor_dem_ersten_Handschlag_dockt_zurueck_statt_zu_melden()
    {
        var plan = UsageWindowRules.Closed(false, false, true, failedBeforeReady: true, mainPageLoaded: true, section: "context");
        Assert.Equal(PreviewWindowClosedAction.DockBack, plan.Action);
        Assert.False(plan.CloseReading);
        Assert.True(plan.ReturnToMainPage);
        Assert.Equal("""{"type":"usage-docked-in","section":"context"}""", plan.MainPageMessage);
    }

    [Fact]
    public void Beenden_und_Angedockt_ohne_Nachricht()
    {
        // Beenden: Der Dienst hält ohnehin an, eine Nachricht an die sterbende Seite braucht es nicht.
        var closing = UsageWindowRules.Closed(closingCockpit: true, windowDocked: false, registered: true, false, mainPageLoaded: false, section: "top");
        Assert.Equal(PreviewWindowClosedAction.WithCockpit, closing.Action);
        Assert.False(closing.CloseReading);
        Assert.False(closing.ReturnToMainPage);
        Assert.Null(closing.MainPageMessage);

        // Angedockt: Die Hauptseite hat den Reiter schon (usage-docked-in kam beim Andocken).
        var docked = UsageWindowRules.Closed(false, windowDocked: true, registered: true, false, true, "top");
        Assert.Equal(PreviewWindowClosedAction.None, docked.Action);
        Assert.False(docked.CloseReading);
        Assert.Null(docked.MainPageMessage);

        // Nicht mehr das Nutzungsfenster dieses Cockpits: nichts.
        var gone = UsageWindowRules.Closed(false, false, registered: false, false, true, "top");
        Assert.Equal(PreviewWindowClosedAction.None, gone.Action);
        Assert.Null(gone.MainPageMessage);
    }

    [Fact]
    public void Handschlag_der_Hauptseite_meldet_ein_offenes_Fenster()
    {
        // Eine neu geladene Hauptseite kennt ihren Zustand „abgedockt“ nicht mehr: der Handschlag sagt es ihr.
        Assert.Equal("""{"type":"usage-docked-out"}""", UsageWindowRules.MainHandshake(windowDetached: true));
        Assert.Null(UsageWindowRules.MainHandshake(windowDetached: false));
    }

    [Fact]
    public void Ohne_Dienst_bekommt_usage_open_einen_leeren_Bericht()
    {
        // Ohne HookSession (claude.exe oder ConPTY fehlen) gibt es keinen UsageReportService;
        // sonst bliebe im Reiter „Nutzung“ (Hauptseite oder Fenster) dauerhaft „wird nachgelesen …“.
        Assert.Null(UsageWindowRules.OpenWithoutService(hasService: true));   // der Dienst antwortet selbst
        using var doc = JsonDocument.Parse(UsageWindowRules.OpenWithoutService(hasService: false)!);
        var root = doc.RootElement;
        Assert.Equal("usage-report", root.GetProperty("type").GetString());
        Assert.False(root.GetProperty("backfilling").GetBoolean());
        var report = root.GetProperty("report");
        foreach (var list in new[] { "top", "agents", "instructions", "reads" })
            Assert.Equal(0, report.GetProperty(list).GetArrayLength());
        Assert.Equal(JsonValueKind.Null, report.GetProperty("context").GetProperty("last").ValueKind);
        Assert.False(report.GetProperty("hookFallback").GetBoolean());
    }
}