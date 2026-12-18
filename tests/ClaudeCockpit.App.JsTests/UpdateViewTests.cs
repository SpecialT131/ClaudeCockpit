// UpdateViewTests.cs – Tests für update-view.js (Knopf, Statuszeile und Menügruppe der Update-Funktion)
// Zweck: describeUpdateButton für alle Phasen und enabled false; jede Zeile der Tabelle der
//        Statuszeile (Deutsch und Englisch) mit festem „jetzt“; „wann“ für heute, gestern und älter; updateMenuItems (null → leer,
//        gesperrte Zustände, bei „bereit“ der Eintrag „ansehen“ statt der Statuszeile). Werte aus der Nachricht nur als Text.
//        Knopf für ready, ready mit Fehlschlag, waitingIdle und installing (de/en), Zeilen im Menü ⚙ für wartet,
//        wird installiert und Fehlschlag, Gründe (jeder Code, Rückfall, Schlüsselmengen in de und en gleich).
// Stand: 2026-12-17
using Jint;

namespace ClaudeCockpit.App.JsTests;

public sealed class UpdateViewTests
{
    private const string EnUs = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";

    private const string Setup = """
        const base = { enabled: true, disabled: null, installed: '1.5.0', phase: 'none', version: null, excerpt: '',
          hasReleasePage: false, reason: null, lastCheckAt: null, lastCheckOutcome: null, lastCheckHttpStatus: null,
          checking: false, autoCheck: true, canCheckNow: true };
        const v = o => ({ ...base, ...o });
        const now = new Date(2026, 11, 17, 10, 30);
        const at = (d, h, m) => new Date(2026, 11, d, h, m).getTime();
        const last = (outcome, extra = {}) => v({ lastCheckAt: at(17, 9, 12), lastCheckOutcome: outcome, ...extra });

        """;

    private static void Check(string body) => JsModule.Load("update-view.js", "icons.js").Check(Setup + body);

    private static void CheckEn(string body) =>
        JsModule.LoadWithQuery(EnUs, "update-view.js", "icons.js").Check(Setup + body);

    [Fact]
    public void Knopf_nur_bei_enabled_und_bereit() => Check("""
        const ready = describeUpdateButton(v({ phase: 'ready', version: '1.6.0' }));
        eq(ready, { shown: true, text: '1.6.0', title: 'Update auf 1.6.0 bereit – klicken für Einzelheiten' }, 'bereit');
        for (const phase of ['none', 'downloading', 'untrusted']) {
          eq(describeUpdateButton(v({ phase, version: '1.6.0' })).shown, false, phase);
        }
        eq(describeUpdateButton(v({ enabled: false, disabled: 'notInstalled', phase: 'ready', version: '1.6.0' })).shown, false, 'deaktiviert');
        eq(describeUpdateButton(null).shown, false, 'ohne Nachricht');
        eq(describeUpdateButton(undefined).shown, false, 'undefined');
        eq(describeUpdateButton(v({ phase: 'installing', version: '1.6.0' })).shown, false, 'installing verborgen');
        eq(typeof ICONS.update, 'string', 'Symbol „update“ in ICONS');
        eq(describeUpdateButton(v({ phase: 'ready', version: '<b>x</b>' })).text, '<b>x</b>', 'Version nur als Text');
        """);

    [Fact]
    public void Knopf_englisch() => CheckEn("""
        eq(describeUpdateButton(v({ phase: 'ready', version: '1.6.0' })).title, 'Update 1.6.0 ready – click for details', 'Titel');
        """);

    [Fact]
    public void Knopf_wartet_und_Fehlschlag() => Check("""
        eq(describeUpdateButton(v({ phase: 'waitingIdle', version: '1.6.0' })),
           { shown: true, text: '1.6.0 · wartet', title: 'Update auf 1.6.0 wartet, bis alle fertig sind – klicken für Einzelheiten' }, 'wartet');
        eq(describeUpdateButton(v({ phase: 'ready', version: '1.6.0', lastInstallReason: 'setupFailed', lastInstallVersion: '1.6.0' })),
           { shown: true, text: '1.6.0 !', title: 'Update auf 1.6.0 fehlgeschlagen – klicken für einen neuen Versuch' }, 'Fehlschlag');
        eq(describeUpdateButton(v({ phase: 'ready', version: '1.6.0', lastInstallReason: null })).text, '1.6.0', 'kein Fehlschlag bei null');
        eq(describeUpdateButton(v({ phase: 'waitingIdle', version: '1.6.0', lastInstallReason: 'setupFailed' })).text, '1.6.0 · wartet', 'wartet geht vor');
        eq(describeUpdateButton(v({ phase: 'ready', version: '1.6.0', lastInstallReason: 'none' })).text, '1.6.0 !', 'none ist gesetzt: Rückfalltext');
        """);

    [Fact]
    public void Knopf_wartet_und_Fehlschlag_englisch() => CheckEn("""
        eq(describeUpdateButton(v({ phase: 'waitingIdle', version: '1.6.0' })),
           { shown: true, text: '1.6.0 · waiting', title: 'Update 1.6.0 is waiting until everything is done – click for details' }, 'wartet');
        eq(describeUpdateButton(v({ phase: 'ready', version: '1.6.0', lastInstallReason: 'setupFailed' })),
           { shown: true, text: '1.6.0 !', title: 'Update 1.6.0 failed – click to try again' }, 'Fehlschlag');
        """);

    [Fact]
    public void Menue_wartet_installiert_und_Fehlschlag() => Check("""
        const waiting = updateMenuItems(v({ phase: 'waitingIdle', version: '1.6.0' }), now);
        eq(waiting[2], { id: 'update-show', label: '1.6.0 wartet, bis alle fertig sind – ansehen' }, 'wartet');
        eq(waiting.map(i => i.kind ?? 'item'), ['separator', 'heading', 'item', 'check', 'item'], 'kein note');
        const installing = updateMenuItems(v({ phase: 'installing', version: '1.6.0' }), now);
        eq(installing[2], { kind: 'note', label: '1.6.0 wird installiert …' }, 'installiert');
        eq(updateStatusText(v({ phase: 'installing', version: '1.6.0' }), now), '1.6.0 wird installiert …', 'Statuszeile');
        const failed = updateMenuItems(v({ phase: 'ready', version: '1.6.0', lastInstallReason: 'setupCanceled' }), now);
        eq(failed.slice(2, 4), [{ kind: 'note', label: 'Letztes Update fehlgeschlagen: Setup abgebrochen' }, { id: 'update-show', label: '1.6.0 bereit – ansehen' }], 'Fehlschlag vor ansehen');
        const failedWaiting = updateMenuItems(v({ phase: 'waitingIdle', version: '1.6.0', lastInstallReason: 'setupCanceled' }), now);
        eq(failedWaiting[2].kind, 'note', 'auch beim Warten');
        """);

    [Fact]
    public void Menue_Teil3_englisch() => CheckEn("""
        eq(updateMenuItems(v({ phase: 'waitingIdle', version: '1.6.0' }), now)[2].label, '1.6.0 is waiting until everything is done – view', 'wartet');
        eq(updateMenuItems(v({ phase: 'installing', version: '1.6.0' }), now)[2].label, 'Installing 1.6.0…', 'installiert');
        eq(updateMenuItems(v({ phase: 'ready', version: '1.6.0', lastInstallReason: 'restartNeeded' }), now)[2].label, 'Last update failed: Windows needs to restart', 'Fehlschlag');
        """);

    [Fact]
    public void Gruende_jeder_Code_und_Rueckfall() => Check("""
        const expected = {
          setupBlocked: 'Ein Cockpit startete während des Setups', setupCanceled: 'Setup abgebrochen', setupFailed: 'Setup mit Fehler beendet',
          mcpServerRunning: 'Ein Werkzeug-Server einer Hintergrund-Sitzung läuft noch', restartNeeded: 'Windows muss neu starten',
          otherLocation: 'An einem anderen Ort installiert', signatureInvalid: 'Signatur des Setups stimmt nicht', setupMissing: 'Setup-Datei fehlt',
          setupTimeout: 'Setup brauchte länger als 10 Minuten', helperGone: 'Hilfsprogramm beendet', helperNotStarted: 'Hilfsprogramm startete nicht',
        };
        for (const [code, text] of Object.entries(expected)) eq(installReasonText(code, 'x'), text, code);
        eq(installReasonText('windowsDidNotClose', 'Cockpit 2'), 'Fenster Cockpit 2 ließ sich nicht schließen', 'mit Name');
        eq(installReasonText('windowsDidNotClose', ''), 'Ein Fenster ließ sich nicht schließen', 'ohne Name');
        eq(installReasonText('windowsDidNotClose', null), 'Ein Fenster ließ sich nicht schließen', 'null');
        for (const code of ['none', 'unknown', 'fremd', '', null, 7]) eq(installReasonText(code, null), 'Unbekannter Fehler (siehe Protokoll)', 'Rückfall ' + code);
        eq(updateFailureReason(v({ phase: 'none', lastInstallReason: 'setupFailed' })), null, 'nur in ready und waitingIdle');
        eq(updateFailureReason(v({ phase: 'ready', lastInstallReason: '' })), null, 'leer');
        eq(updateFailureReason(v({ phase: 'ready', lastInstallReason: 'windowsDidNotClose', lastInstallDetail: '<b>x</b>' })), 'Fenster <b>x</b> ließ sich nicht schließen', 'Detail nur als Text');
        eq(updateFailureReason(null), null, 'null');
        """);

    [Fact]
    public void Gruende_englisch() => CheckEn("""
        eq(installReasonText('windowsDidNotClose', 'A'), 'Window A could not be closed', 'mit Name');
        eq(installReasonText('windowsDidNotClose', null), 'A window could not be closed', 'ohne Name');
        eq(installReasonText('setupTimeout', null), 'Setup took longer than 10 minutes', 'Timeout');
        eq(installReasonText('helperNotStarted', null), 'Helper program did not start', 'Helfer');
        eq(installReasonText('unknown', null), 'Unknown error (see log)', 'Rückfall');
        """);

    [Fact]
    public void Gruende_Schluesselmenge_in_de_und_en_gleich_und_deckt_alle_Codes()
    {
        string[] codes = ["windowsDidNotClose", "setupBlocked", "setupCanceled", "setupFailed", "mcpServerRunning", "restartNeeded", "otherLocation",
            "signatureInvalid", "setupMissing", "setupTimeout", "helperGone", "helperNotStarted"];
        string[] Keys(string file)
        {
            var engine = new Engine(o => o.EnableModules(JsModule.Root));
            var reasons = engine.Modules.Import("./texts/" + file).Get("default").AsObject().Get("reasons").AsObject();
            return reasons.GetOwnPropertyKeys().Select(k => k.AsString()).Order(StringComparer.Ordinal).ToArray();
        }
        var de = Keys("update.de.js");
        Assert.Equal(de, Keys("update.en.js"));
        foreach (var code in codes) Assert.Contains(code, de);
        Assert.Contains("fallback", de);
        Assert.Contains("windowsDidNotCloseNamed", de);
    }

    [Fact]
    public void Statuszeile_Zeilen_der_Tabelle() => Check("""
        const t = view => updateStatusText(view, now);
        eq(t(v({ enabled: false, disabled: 'notInstalled' })), 'Updates nur in der installierten Fassung', 'notInstalled');
        eq(t(v({ enabled: false, disabled: 'testOptions' })), 'Updates im Prüflauf aus', 'testOptions');
        eq(t(v({ enabled: false, disabled: null })), 'Updates nur in der installierten Fassung', 'deaktiviert ohne Grund: wie notInstalled');
        eq(t(v({ checking: true })), 'Suche nach Updates …', 'checking');
        eq(t(v({ phase: 'downloading', version: '1.6.0' })), '1.6.0 wird geladen …', 'downloading');
        eq(t(v({ phase: 'untrusted', version: '1.6.0', reason: 'badSignature' })), 'Update 1.6.0 nicht vertrauenswürdig – nicht installiert', 'untrusted');
        eq(t(v({})), 'Version 1.5.0 · noch nicht geprüft', 'kein lastCheckAt');
        for (const o of ['current', 'ignored', 'ready', 'untrusted']) {
          eq(t(last(o)), 'Version 1.5.0 · aktuell (geprüft heute 09:12)', o);
        }
        eq(t(last('noResponse')), 'Prüfen gescheitert: GitHub nicht erreichbar', 'noResponse');
        eq(t(last('httpError', { lastCheckHttpStatus: 403 })), 'Prüfen gescheitert: GitHub antwortete 403', 'httpError');
        eq(t(last('downloadFailed')), 'Laden gescheitert – neuer Versuch in einer Stunde', 'downloadFailed');
        eq(t(last('corrupt')), 'Geladene Datei beschädigt – neuer Versuch in einer Stunde', 'corrupt');
        eq(t(v({ checking: true, phase: 'downloading', version: '1.6.0' })), 'Suche nach Updates …', 'checking vor downloading (Reihenfolge der Tabelle)');
        eq(t(v({ phase: 'ready', version: '1.6.0' })), '1.6.0 bereit – ansehen', 'bereit: der Satz des Eintrags');
        """);

    [Fact]
    public void Statuszeile_wann_heute_gestern_aelter() => Check("""
        const when = ms => updateStatusText(v({ lastCheckAt: ms, lastCheckOutcome: 'current' }), now);
        eq(when(at(17, 9, 12)), 'Version 1.5.0 · aktuell (geprüft heute 09:12)', 'heute');
        eq(when(at(16, 23, 5)), 'Version 1.5.0 · aktuell (geprüft gestern 23:05)', 'gestern');
        eq(when(at(16, 9, 12)), 'Version 1.5.0 · aktuell (geprüft gestern 09:12)', 'gestern 09:12');
        eq(when(at(15, 9, 12)), 'Version 1.5.0 · aktuell (geprüft 15.12. 09:12)', 'älter');
        eq(when(new Date(2026, 10, 30, 8, 0).getTime()), 'Version 1.5.0 · aktuell (geprüft 30.11. 08:00)', 'anderer Monat');
        eq(updateStatusText(last('current'), new Date(2026, 11, 18, 0, 5)), 'Version 1.5.0 · aktuell (geprüft gestern 09:12)', 'nach Mitternacht');
        """);

    [Fact]
    public void Statuszeile_englisch_mit_Profil() => CheckEn("""
        const t = view => updateStatusText(view, now);
        eq(t(v({ enabled: false, disabled: 'testOptions' })), 'Updates are off in a test run', 'testOptions');
        eq(t(v({ checking: true })), 'Checking for updates…', 'checking');
        eq(t(v({ phase: 'downloading', version: '1.6.0' })), 'Downloading 1.6.0…', 'downloading');
        eq(t(v({ phase: 'untrusted', version: '1.6.0' })), 'Update 1.6.0 not trusted – not installed', 'untrusted');
        eq(t(v({})), 'Version 1.5.0 · not checked yet', 'noch nicht');
        eq(t(last('current')), 'Version 1.5.0 · up to date (checked today 9:12 AM)', 'heute');
        eq(updateStatusText(v({ lastCheckAt: at(16, 9, 12), lastCheckOutcome: 'current' }), now), 'Version 1.5.0 · up to date (checked yesterday 9:12 AM)', 'gestern');
        eq(updateStatusText(v({ lastCheckAt: at(15, 9, 12), lastCheckOutcome: 'current' }), now), 'Version 1.5.0 · up to date (checked 12/15 9:12 AM)', 'älter');
        eq(t(last('noResponse')), 'Check failed: GitHub not reachable', 'noResponse');
        eq(t(last('httpError', { lastCheckHttpStatus: 500 })), 'Check failed: GitHub answered 500', 'httpError');
        eq(t(last('downloadFailed')), 'Download failed – trying again in an hour', 'downloadFailed');
        eq(t(last('corrupt')), 'Downloaded file is damaged – trying again in an hour', 'corrupt');
        eq(t(v({ enabled: false, disabled: 'notInstalled' })), 'Updates only in the installed version', 'notInstalled');
        const items = updateMenuItems(v({ phase: 'ready', version: '1.6.0' }), now);
        eq(items.map(i => i.label ?? null), [null, 'Updates', '1.6.0 ready – view', 'Check for updates automatically', 'Check for updates now'], 'Menü englisch');
        """);

    [Fact]
    public void Menue_Eintraege_ohne_Nachricht_leer() => Check("""
        eq(updateMenuItems(null, now), [], 'null');
        eq(updateMenuItems(undefined, now), [], 'undefined');
        eq([UPDATE_AUTO, UPDATE_CHECK_NOW, UPDATE_SHOW], ['update-auto', 'update-check-now', 'update-show'], 'Kennungen');
        """);

    [Fact]
    public void Menue_Gruppe_aktiv() => Check("""
        eq(updateMenuItems(last('current'), now), [
          { kind: 'separator' },
          { kind: 'heading', label: 'Updates' },
          { kind: 'note', label: 'Version 1.5.0 · aktuell (geprüft heute 09:12)' },
          { id: 'update-auto', label: 'Automatisch nach Updates suchen', kind: 'check', checked: true, disabled: false },
          { id: 'update-check-now', label: 'Jetzt nach Updates suchen', disabled: false },
        ], 'aktiv');
        eq(updateMenuItems(v({ autoCheck: false }), now)[3].checked, false, 'Schalter aus');
        """);

    [Fact]
    public void Menue_Gesperrte_Zustaende() => Check("""
        const off = updateMenuItems(v({ enabled: false, disabled: 'notInstalled', autoCheck: true, canCheckNow: true }), now);
        eq([off[2], off[3].disabled, off[4].disabled], [{ kind: 'note', label: 'Updates nur in der installierten Fassung' }, true, true], 'deaktiviert: beides gesperrt');
        eq(updateMenuItems(v({ canCheckNow: false }), now)[4].disabled, true, 'canCheckNow false');
        eq(updateMenuItems(v({ checking: true }), now)[4].disabled, true, 'checking');
        eq(updateMenuItems(v({ checking: true }), now)[3].disabled, false, 'Schalter bleibt frei beim Prüfen');
        """);

    [Fact]
    public void Menue_bereit_zeigt_den_Eintrag_ansehen_statt_der_Statuszeile() => Check("""
        const items = updateMenuItems(v({ phase: 'ready', version: '1.6.0' }), now);
        eq(items.map(i => i.kind ?? 'item'), ['separator', 'heading', 'item', 'check', 'item'], 'kein note');
        eq(items[2], { id: 'update-show', label: '1.6.0 bereit – ansehen' }, 'ansehen');
        const off = updateMenuItems(v({ enabled: false, disabled: 'testOptions', phase: 'ready', version: '1.6.0' }), now);
        eq(off[2].kind, 'note', 'deaktiviert: nie „ansehen“');
        """);
}
