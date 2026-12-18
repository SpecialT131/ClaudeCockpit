// UpdateViewTests.cs – Ansicht des Update-Stands für die Seite (UpdateView.Build) und die Nachricht „update“
// Zweck: je Phase und je Deaktivierung ein Fall, Codes in camelCase, Excerpt nur bei
//        ready/downloading, HasReleasePage nur bei ready, gesetzter und erlaubter Seite (nie beim Test-Feed), LastCheckAt in
//        Unix-Millisekunden; HostMessages.Update (Felder: UpdateMessagesTests.Update_hat_alle_Felder).
// Stand: 2026-12-17
using System.Text.Json;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateViewTests
{
    private static readonly UpdateVersion Installed = new(1, 5, 0);
    private static readonly UpdateVersion Offered = new(1, 5, 1);
    private static readonly DateTimeOffset At = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
    private static readonly Uri Page = new("https://github.com/SpecialT131/ClaudeCockpit/releases/tag/v1.5.1");

    private static UpdateSetup On(UpdateUrlPolicy? policy = null) =>
        new(UpdateDisabledReason.None, policy ?? UpdateUrlPolicy.GitHub, [], null);

    private static UpdateOfferInfo Offer(Uri? page) =>
        new(new UpdateManifest(Offered, UpdateManifest.ExpectedFileName(Offered), 1234, new string('a', 64)), "k1", "c2ln", "Neues", page);

    [Fact]
    public void Aus_wegen_Pruef_Optionen_hat_keine_Phase_und_keine_Version()
    {
        var off = new UpdateSetup(UpdateDisabledReason.TestOptions, null, [], null);
        var state = new UpdateState(UpdatePhase.Ready, Offer: Offer(Page));   // auch ein übrig gebliebener Stand zählt nicht
        var v = UpdateView.Build(off, Installed, state, checking: false, autoCheck: true, canCheckNow: false);
        Assert.False(v.Enabled);
        Assert.Equal("testOptions", v.Disabled);
        Assert.Equal("none", v.Phase);
        Assert.Null(v.Version);
        Assert.Equal("", v.Excerpt);
        Assert.False(v.HasReleasePage);
        Assert.Equal("1.5.0", v.Installed);
        Assert.True(v.AutoCheck);
        Assert.False(v.CanCheckNow);
    }

    [Fact]
    public void Aus_wegen_fehlender_Installation()
    {
        var off = new UpdateSetup(UpdateDisabledReason.NotInstalled, null, [], null);
        var v = UpdateView.Build(off, Installed, UpdateState.Empty, false, false, false);
        Assert.False(v.Enabled);
        Assert.Equal("notInstalled", v.Disabled);
        Assert.Equal("none", v.Phase);
        Assert.False(v.AutoCheck);
    }

    [Fact]
    public void Phase_none_ohne_Angebot()
    {
        var v = UpdateView.Build(On(), Installed, UpdateState.Empty, false, true, true);
        Assert.True(v.Enabled);
        Assert.Null(v.Disabled);
        Assert.Equal("none", v.Phase);
        Assert.Null(v.Version);
        Assert.Equal("", v.Excerpt);
        Assert.False(v.HasReleasePage);
        Assert.Null(v.Reason);
        Assert.Null(v.LastCheckAt);
        Assert.Null(v.LastCheckOutcome);
        Assert.Null(v.LastCheckHttpStatus);
        Assert.True(v.CanCheckNow);
    }

    [Fact]
    public void Phase_downloading_zeigt_Version_und_Auszug_aber_keine_Seite()
    {
        var state = new UpdateState(UpdatePhase.Downloading, Offer: Offer(Page));
        var v = UpdateView.Build(On(), Installed, state, checking: true, autoCheck: true, canCheckNow: false);
        Assert.Equal("downloading", v.Phase);
        Assert.Equal("1.5.1", v.Version);
        Assert.Equal("Neues", v.Excerpt);
        Assert.False(v.HasReleasePage);
        Assert.True(v.Checking);
    }

    [Fact]
    public void Phase_ready_mit_erlaubter_Seite()
    {
        var state = new UpdateState(UpdatePhase.Ready, new UpdateCheckInfo(At, UpdateCheckOutcome.Ready), Offer(Page));
        var v = UpdateView.Build(On(), Installed, state, false, true, true);
        Assert.Equal("ready", v.Phase);
        Assert.Equal("1.5.1", v.Version);
        Assert.Equal("Neues", v.Excerpt);
        Assert.True(v.HasReleasePage);
        Assert.Equal(At.ToUnixTimeMilliseconds(), v.LastCheckAt);
        Assert.Equal("ready", v.LastCheckOutcome);
        Assert.Null(v.LastCheckHttpStatus);
    }

    [Fact]
    public void Phase_ready_ohne_Seite_oder_mit_fremder_Seite_hat_keine_Seite()
    {
        var none = new UpdateState(UpdatePhase.Ready, Offer: Offer(null));
        Assert.False(UpdateView.Build(On(), Installed, none, false, true, true).HasReleasePage);
        var foreign = new UpdateState(UpdatePhase.Ready, Offer: Offer(new Uri("https://example.com/SpecialT131/ClaudeCockpit/releases/tag/v1.5.1")));
        Assert.False(UpdateView.Build(On(), Installed, foreign, false, true, true).HasReleasePage);
    }

    [Fact]
    public void Phase_ready_mit_Test_Feed_hat_nie_eine_Seite()
    {
        Assert.True(UpdateUrlPolicy.TryCreateTestFeed("http://127.0.0.1:5555/", out var feed));
        var state = new UpdateState(UpdatePhase.Ready, Offer: Offer(Page));
        var v = UpdateView.Build(On(feed), Installed, state, false, true, true);
        Assert.Equal("ready", v.Phase);
        Assert.False(v.HasReleasePage);
    }

    [Fact]
    public void Phase_untrusted_zeigt_Version_und_Grund_aber_keinen_Auszug()
    {
        var state = new UpdateState(UpdatePhase.Untrusted,
            new UpdateCheckInfo(At, UpdateCheckOutcome.Untrusted), Offer: Offer(Page),
            Untrusted: new UpdateUntrusted(Offered, UpdateOfferReason.BadSignature));
        var v = UpdateView.Build(On(), Installed, state, false, true, true);
        Assert.Equal("untrusted", v.Phase);
        Assert.Equal("1.5.1", v.Version);
        Assert.Equal("badSignature", v.Reason);
        Assert.Equal("", v.Excerpt);
        Assert.False(v.HasReleasePage);
        Assert.Equal("untrusted", v.LastCheckOutcome);
    }

    [Fact]
    public void Letzte_Pruefung_mit_HTTP_Status_und_Ergebnis_in_camelCase()
    {
        var state = new UpdateState(UpdatePhase.None, new UpdateCheckInfo(At, UpdateCheckOutcome.HttpError, 403));
        var v = UpdateView.Build(On(), Installed, state, false, true, true);
        Assert.Equal("httpError", v.LastCheckOutcome);
        Assert.Equal(403, v.LastCheckHttpStatus);
        var dl = new UpdateState(UpdatePhase.None, new UpdateCheckInfo(At, UpdateCheckOutcome.DownloadFailed));
        Assert.Equal("downloadFailed", UpdateView.Build(On(), Installed, dl, false, true, true).LastCheckOutcome);
    }

    [Fact]
    public void Nachricht_update_show_dialog()
    {
        using var doc = JsonDocument.Parse(HostMessages.UpdateShowDialog());
        Assert.Equal("update-show-dialog", doc.RootElement.GetProperty("type").GetString());
        Assert.Single(doc.RootElement.EnumerateObject());
    }

    [Theory]
    [InlineData(UpdatePhase.WaitingIdle, "waitingIdle")]
    [InlineData(UpdatePhase.Installing, "installing")]
    public void Jetzt_pruefen_gesperrt_bei_waitingIdle_und_installing(UpdatePhase phase, string code)
    {
        var state = new UpdateState(phase, Offer: Offer(Page), Installer: phase == UpdatePhase.Installing ? new UpdateProcessRef(1, 2) : null);
        var v = UpdateView.Build(On(), Installed, state, false, true, canCheckNow: true);
        Assert.False(v.CanCheckNow);
        Assert.Equal(code, v.Phase);
        Assert.Equal("1.5.1", v.Version);
        Assert.Equal("Neues", v.Excerpt);
    }

    private static UpdateInstallResult Failure(UpdateVersion version, UpdateInstallReason reason = UpdateInstallReason.SetupFailed,
        string? detail = null) => new(version, UpdateInstallOutcome.Failed, reason, 2, At, detail);

    [Fact]
    public void Liste_nur_mit_Fakten()
    {
        var without = UpdateView.Build(On(), Installed, UpdateState.Empty, false, true, true);
        Assert.Empty(without.Windows);
        Assert.Equal(0, without.BackgroundSessions);
        Assert.Equal(0, without.TaskRuns);
        var rows = new[] { new UpdateWindowRow("session", "Alpha", "idle", true, false, false) };
        var with = UpdateView.Build(On(), Installed, UpdateState.Empty, false, true, true, new UpdateDialogFacts(rows, 3, 2));
        Assert.Equal(rows, with.Windows);
        Assert.Equal(3, with.BackgroundSessions);
        Assert.Equal(2, with.TaskRuns);
        var off = UpdateView.Build(new UpdateSetup(UpdateDisabledReason.NotInstalled, null, [], null), Installed, UpdateState.Empty,
            false, true, false, new UpdateDialogFacts(rows, 1, 1));
        Assert.Equal(rows, off.Windows);   // die Liste gehört den Fakten, nicht der Einrichtung
    }

    [Fact]
    public void Fehlschlag_nur_fuer_angebotene_Version()
    {
        var offer = Offer(Page);
        // Fehlschlag für die angebotene Version in ready und waitingIdle: sichtbar, Detail nur als Ordnername.
        foreach (var phase in new[] { UpdatePhase.Ready, UpdatePhase.WaitingIdle })
        {
            var state = new UpdateState(phase, Offer: offer, LastInstall: Failure(Offered, UpdateInstallReason.WindowsDidNotClose, @"C:\Work\Alpha"));
            var v = UpdateView.Build(On(), Installed, state, false, true, true);
            Assert.Equal("windowsDidNotClose", v.LastInstallReason);
            Assert.Equal("1.5.1", v.LastInstallVersion);
            Assert.Equal("Alpha", v.LastInstallDetail);
        }
        // Fehlschlag einer anderen (älteren) Version: nichts.
        var other = new UpdateState(UpdatePhase.Ready, Offer: offer, LastInstall: Failure(new UpdateVersion(1, 4, 9)));
        Assert.Null(UpdateView.Build(On(), Installed, other, false, true, true).LastInstallReason);
        // Erfolg: nichts. Andere Phasen: nichts.
        var ok = new UpdateState(UpdatePhase.Ready, Offer: offer,
            LastInstall: new UpdateInstallResult(Offered, UpdateInstallOutcome.Succeeded, UpdateInstallReason.None, 0, At));
        Assert.Null(UpdateView.Build(On(), Installed, ok, false, true, true).LastInstallReason);
        var installing = new UpdateState(UpdatePhase.Installing, Offer: offer, Installer: new UpdateProcessRef(1, 2), LastInstall: Failure(Offered));
        Assert.Null(UpdateView.Build(On(), Installed, installing, false, true, true).LastInstallReason);
        var none = new UpdateState(UpdatePhase.None, LastInstall: Failure(Offered));
        Assert.Null(UpdateView.Build(On(), Installed, none, false, true, true).LastInstallReason);
    }

    [Fact]
    public void Neue_Phasen_als_Text()
    {
        var offer = Offer(Page);
        Assert.Equal("waitingIdle", UpdateView.Build(On(), Installed, new UpdateState(UpdatePhase.WaitingIdle, Offer: offer), false, true, true).Phase);
        Assert.Equal("installing", UpdateView.Build(On(), Installed,
            new UpdateState(UpdatePhase.Installing, Offer: offer, Installer: new UpdateProcessRef(1, 2)), false, true, true).Phase);
    }
}
