// UpdateMessagesTests.cs – Einstellung updates.autoCheck, drei Nachrichten der Seite und das Toast-Ziel „update“
// Zweck: Config (Standard true, false, falscher Typ → Standard mit Warnung), Parser
//        (update-check-now, update-auto-check mit Pflichtfeld on, update-open-notes ohne Adresse), TypeName, Zentrale nimmt an,
//        Nebenfenster nicht; ToastTarget("update", null) gültig nur ohne Schlüssel, launch hin und zurück.
// Stand: 2026-12-17
using System.Text.Json;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Notifications;
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateMessagesTests
{
    private static WebMessage? P(string json) => WebMessageParser.Parse(json);

    private static ConfigLoadResult Load(TempDir dir, string json)
    {
        var path = dir.Combine("config.json");
        File.WriteAllText(path, json, new System.Text.UTF8Encoding(false));
        return ConfigStore.Load(path);
    }

    [Fact]
    public void Config_updates_autoCheck()
    {
        using var dir = new TempDir();
        Assert.True(CockpitConfig.Default.UpdatesAutoCheck);
        var def = Load(dir, "{}");
        Assert.True(def.Config.UpdatesAutoCheck);
        Assert.Empty(def.Warnings);
        var off = Load(dir, """{"updates":{"autoCheck":false}}""");
        Assert.False(off.Config.UpdatesAutoCheck);
        Assert.Empty(off.Warnings);
        var bad = Load(dir, """{"updates":{"autoCheck":"nein"}}""");
        Assert.True(bad.Config.UpdatesAutoCheck);
        Assert.Single(bad.Warnings, w => w.Contains("„updates.autoCheck“", StringComparison.Ordinal));
    }

    [Fact]
    public void Parser_update_check_now_und_open_notes_ohne_Felder()
    {
        Assert.Equal(new UpdateCheckNowMessage(), P("""{"type":"update-check-now"}"""));
        Assert.Equal(new UpdateOpenNotesMessage(), P("""{"type":"update-open-notes"}"""));
        // Keine Adresse von der Seite: zusätzliche Felder werden nicht übernommen.
        Assert.Equal(new UpdateOpenNotesMessage(), P("""{"type":"update-open-notes","url":"https://example.com/"}"""));
        Assert.Equal(new UpdateCheckNowMessage(), P("""{"type":"update-check-now","x":1}"""));
    }

    [Fact]
    public void Parser_update_auto_check()
    {
        Assert.Equal(new UpdateAutoCheckMessage(true), P("""{"type":"update-auto-check","on":true}"""));
        Assert.Equal(new UpdateAutoCheckMessage(false), P("""{"type":"update-auto-check","on":false}"""));
        foreach (var bad in new[] { "", ",\"on\":null", ",\"on\":\"true\"", ",\"on\":1", ",\"on\":0" })
            Assert.Null(P("{\"type\":\"update-auto-check\"" + bad + "}"));
    }

    [Fact]
    public void Parser_update_install_wait_und_wait_cancel_ohne_Felder()
    {
        Assert.Equal(new UpdateInstallMessage(), P("""{"type":"update-install"}"""));
        Assert.Equal(new UpdateInstallMessage(), P("""{"type":"update-install","path":"C:\\x.exe"}"""));
        Assert.Equal(new UpdateWaitMessage(), P("""{"type":"update-wait"}"""));
        Assert.Equal(new UpdateWaitCancelMessage(), P("""{"type":"update-wait-cancel"}"""));
    }

    [Fact]
    public void Parser_update_dialog_mit_Pflichtfeld_open()
    {
        Assert.Equal(new UpdateDialogMessage(true), P("""{"type":"update-dialog","open":true}"""));
        Assert.Equal(new UpdateDialogMessage(false), P("""{"type":"update-dialog","open":false}"""));
        foreach (var bad in new[] { "", ",\"open\":null", ",\"open\":\"true\"", ",\"open\":1", ",\"open\":0" })
            Assert.Null(P("{\"type\":\"update-dialog\"" + bad + "}"));
    }

    [Fact]
    public void Parser_update_idle_facts()
    {
        Assert.Equal(new UpdateIdleFactsMessage(true, 1_700_000_000_000), P("""{"type":"update-idle-facts","promptEmpty":true,"lastInputAt":1700000000000}"""));
        Assert.Equal(new UpdateIdleFactsMessage(false, 0), P("""{"type":"update-idle-facts","promptEmpty":false,"lastInputAt":0}"""));
        Assert.Equal(new UpdateIdleFactsMessage(null, null), P("""{"type":"update-idle-facts","promptEmpty":null,"lastInputAt":null}"""));
        Assert.Equal(new UpdateIdleFactsMessage(null, null), P("""{"type":"update-idle-facts"}"""));
        Assert.Equal(new UpdateIdleFactsMessage(true, null), P("""{"type":"update-idle-facts","promptEmpty":true}"""));
        foreach (var bad in new[] { ",\"promptEmpty\":\"ja\"", ",\"promptEmpty\":1", ",\"lastInputAt\":-1", ",\"lastInputAt\":\"5\"",
                                    ",\"lastInputAt\":true", ",\"lastInputAt\":1.5", ",\"lastInputAt\":1e30" })
            Assert.Null(P("{\"type\":\"update-idle-facts\"" + bad + "}"));
    }

    [Fact]
    public void TypeName_und_Annahme_der_Fenster()
    {
        WebMessage[] all = [new UpdateCheckNowMessage(), new UpdateAutoCheckMessage(true), new UpdateOpenNotesMessage(), new UpdateInstallMessage(), new UpdateWaitMessage(),
                           new UpdateWaitCancelMessage(), new UpdateDialogMessage(true), new UpdateIdleFactsMessage(true, 5)];
        string[] names = ["update-check-now", "update-auto-check", "update-open-notes", "update-install", "update-wait", "update-wait-cancel", "update-dialog", "update-idle-facts"];
        for (var i = 0; i < all.Length; i++)
        {
            Assert.Equal(names[i], WebMessageParser.TypeName(all[i]));
            Assert.False(WebMessageParser.IsTerminalMessage(all[i]));
            Assert.True(CentralMessages.Accepts(all[i], out _), names[i]);
            Assert.False(AgentWindowMessages.Accepts(all[i], out var reason));
            Assert.Equal("nur im Hauptfenster", reason);
            Assert.False(TasksWindowMessages.Accepts(all[i], out reason));
            Assert.Equal("nur im Hauptfenster", reason);
            Assert.False(ArtifactWindowMessages.Accepts(all[i]));
        }
    }

    [Fact]
    public void Toast_Ziel_update_nur_ohne_Schluessel()
    {
        Assert.Equal("update", ToastTarget.UpdateKind);
        Assert.Equal("update", ToastTags.Update);
        Assert.True(new ToastTarget(ToastTarget.UpdateKind, null).IsValid);
        Assert.False(new ToastTarget(ToastTarget.UpdateKind, "x").IsValid);
        Assert.False(new ToastTarget(ToastTarget.UpdateKind, "").IsValid);
        Assert.Throws<ArgumentException>(() => ToastLaunch.Build(1, new ToastTarget(ToastTarget.UpdateKind, "x")));
    }

    [Fact]
    public void Toast_Launch_update_hin_und_zurück()
    {
        var target = new ToastTarget(ToastTarget.UpdateKind, null);
        var launch = ToastLaunch.Build(4711, target);
        Assert.Equal("cockpit=4711;target=update", launch);
        Assert.True(ToastLaunch.TryParse(launch, out var pid, out var back));
        Assert.Equal(4711, pid);
        Assert.Equal(target, back);
        Assert.False(ToastLaunch.TryParse("cockpit=4711;target=update:x", out _, out _));
        Assert.False(ToastLaunch.TryParse("cockpit=4711;target=update:", out _, out _));
    }

    [Fact]
    public void Update_hat_alle_Felder()
    {
        var version = new UpdateVersion(1, 5, 1);
        var offer = new UpdateOfferInfo(new UpdateManifest(version, UpdateManifest.ExpectedFileName(version), 1234, new string('a', 64)),
            "k1", "c2ln", "Neues", new Uri("https://github.com/SpecialT131/ClaudeCockpit/releases/tag/v1.5.1"));
        var at = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
        var state = new UpdateState(UpdatePhase.Ready, new UpdateCheckInfo(at, UpdateCheckOutcome.HttpError, 500), offer,
            LastInstall: new UpdateInstallResult(version, UpdateInstallOutcome.Failed, UpdateInstallReason.WindowsDidNotClose, null, at, @"C:\Work\Alpha"));
        var facts = new UpdateDialogFacts([new UpdateWindowRow("session", "Alpha", "working", true, true, false),
                                           new UpdateWindowRow("central", "", "idle", false, false, false)], 2, 1);
        var setup = new UpdateSetup(UpdateDisabledReason.None, UpdateUrlPolicy.GitHub, [], null);
        var view = UpdateView.Build(setup, new UpdateVersion(1, 5, 0), state, true, false, true, facts);

        var json = HostMessages.Update(view);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string[] names =
        [
            "enabled", "disabled", "installed", "phase", "version", "excerpt", "hasReleasePage", "reason", "lastCheckAt",
            "lastCheckOutcome", "lastCheckHttpStatus", "checking", "autoCheck", "canCheckNow",
            "windows", "backgroundSessions", "taskRuns", "lastInstallReason", "lastInstallVersion", "lastInstallDetail",
        ];
        Assert.Equal("update", root.GetProperty("type").GetString());
        foreach (var n in names) Assert.True(root.TryGetProperty(n, out _), n);
        Assert.Equal(names.Length + 1, root.EnumerateObject().Count());   // + type; kein lastInstallOutcome
        Assert.True(root.GetProperty("enabled").GetBoolean());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("disabled").ValueKind);
        Assert.Equal("1.5.0", root.GetProperty("installed").GetString());
        Assert.Equal("ready", root.GetProperty("phase").GetString());
        Assert.Equal("1.5.1", root.GetProperty("version").GetString());
        Assert.True(root.GetProperty("hasReleasePage").GetBoolean());
        Assert.Equal(at.ToUnixTimeMilliseconds(), root.GetProperty("lastCheckAt").GetInt64());
        Assert.Equal("httpError", root.GetProperty("lastCheckOutcome").GetString());
        Assert.Equal(500, root.GetProperty("lastCheckHttpStatus").GetInt32());
        Assert.True(root.GetProperty("checking").GetBoolean());
        Assert.False(root.GetProperty("autoCheck").GetBoolean());
        Assert.True(root.GetProperty("canCheckNow").GetBoolean());

        var windows = root.GetProperty("windows");
        Assert.Equal(2, windows.GetArrayLength());
        var first = windows[0];
        Assert.Equal(["kind", "name", "state", "newSession", "noStartArgs", "attached"], first.EnumerateObject().Select(p => p.Name));
        Assert.Equal("session", first.GetProperty("kind").GetString());
        Assert.Equal("Alpha", first.GetProperty("name").GetString());   // der Ordnername, nie ein Pfad
        Assert.Equal("working", first.GetProperty("state").GetString());
        Assert.True(first.GetProperty("newSession").GetBoolean());
        Assert.True(first.GetProperty("noStartArgs").GetBoolean());
        Assert.False(first.GetProperty("attached").GetBoolean());
        Assert.Equal("central", windows[1].GetProperty("kind").GetString());
        Assert.Equal(2, root.GetProperty("backgroundSessions").GetInt32());
        Assert.Equal(1, root.GetProperty("taskRuns").GetInt32());
        Assert.Equal("windowsDidNotClose", root.GetProperty("lastInstallReason").GetString());
        Assert.Equal("1.5.1", root.GetProperty("lastInstallVersion").GetString());
        Assert.Equal("Alpha", root.GetProperty("lastInstallDetail").GetString());
        Assert.DoesNotContain('\\', root.GetProperty("lastInstallDetail").GetString()!);
        Assert.DoesNotContain("github.com", json, StringComparison.Ordinal);   // nie eine Adresse
        Assert.DoesNotContain("C:", json, StringComparison.Ordinal);            // nie ein Pfad
    }
}
