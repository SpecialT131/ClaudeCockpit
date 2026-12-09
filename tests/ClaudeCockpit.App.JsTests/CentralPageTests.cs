// CentralPageTests.cs – Tests für central-page.js und central-detail.js
// Stand: 2026-12-08
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed partial class CentralPageTests
{
    private static void Check(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-page.js", "central-detail.js", "bridge.js")
            .Check(AgentWindowDom.FakeDom + CentralDom.Build + CentralDom.Rig + body);

    /// <summary>Drei Zeilen wie vom Host: wartendes und laufendes Cockpit, frühere Sitzung.</summary>
    private const string Three = """
        const WAIT = G(1), RUN = G(2), PAST = G(3);
        const three = () => [
          row(WAIT, { source: 'cockpit', open: 'inCockpit', state: 'waiting', waitingFor: 'permission', pid: 4711, lastActivity: iso(-600),
            title: 'Kontaktformular absichern', context: { used: 62000, size: 200000 }, model: 'claude-opus-5-5', effort: 'high' }),
          row(RUN, { source: 'cockpit', open: 'inCockpit', state: 'working', pid: 5120, cwd: 'D:\\Beta', lastActivity: iso(-300),
            title: 'Zentrale bauen' }),
          row(PAST, { lastActivity: iso(-7200), title: 'Altes Gespräch' }),
        ];

        """;

    [Fact]
    public void Handschlag_central_ready_Farbschema_und_Ansicht_aus_config() => Check("""
        open();
        eq(types(), ['central-ready'], 'genau einmal central-ready');
        eq([view().dataset.view, text(view(), 'wb-d__title'), text(view(), 'wb-hint')], ['loading', 'Alle Projekte', 'Sitzungen werden gelesen …'],
          'vor dem ersten Stand: lädt');
        eq(walk(view(), n => n.getAttribute && n.getAttribute('role') === 'status').length, 0, 'nur die Liste meldet das Laden (UX K10)');
        config({ listMode: 'time', period: '7d', onlyActive: true }, { terminal: { theme: 'light' } });
        eq(themes, ['light'], 'Farbschema aus config');
        const radios = g => g.children.map(b => [b.dataset.value, b.getAttribute('aria-checked'), b.getAttribute('tabindex')]);
        eq(radios(period), [['today', 'false', '-1'], ['7d', 'true', '0'], ['30d', 'false', '-1'], ['all', 'false', '-1']], 'Zeitraum aus config');
        eq(radios(order), [['project', 'false', '-1'], ['time', 'true', '0']], 'Liste ordnen aus config');
        eq(onlyActive.getAttribute('aria-checked'), 'true', 'Nur aktive aus config');
        eq(count('central-prefs'), 0, 'die Seite meldet übernommene Werte nicht zurück');
        open();
        eq(count('central-ready'), 2, 'jede Seite schickt ihren Handschlag selbst');
        """);

    [Fact]   // Strg+Tab, Strg+Umschalt+Tab, Strg+Umschalt+F
    public void Tasten_der_Seite_mit_Bereichen() => Check("""
        const k = (key, keyCode, f = {}) => centralKeyAction({ type: 'keydown', key, keyCode, ctrlKey: false, altKey: false, shiftKey: false,
          metaKey: false, isComposing: false, ...f });
        eq([k('Tab', 9, { ctrlKey: true }), k('Tab', 9, { ctrlKey: true, shiftKey: true }), k('F', 70, { ctrlKey: true, shiftKey: true }),
            k('f', 70, { ctrlKey: true }), k('F5', 116), k('F6', 117), k('F6', 117, { shiftKey: true })],
          ['area-next', 'area-prev', 'files', 'find', 'refresh', 'region-next', 'region-prev'], 'Tasten der Seite');
        eq([k('Tab', 9), k('Tab', 9, { ctrlKey: true, altKey: true }), k('F', 70, { ctrlKey: true, shiftKey: true, isComposing: true })],
          [null, null, null], 'Tab allein, Strg+Alt+Tab und eine IME-Komposition nicht');
        """);

    [Fact]
    public void Stand_zeichnet_Liste_Detail_und_Abzeichen() => Check(Three + """
        open();
        config();
        state(three(), { folders: [folder('C:\\Projekte\\Alpha', { branch: 'main' })] });
        const keys = items().map(n => n.dataset.key);
        eq(keys.includes('all') && keys.includes('s:' + WAIT) && keys.includes('s:' + RUN) && keys.includes('p:c:\\projekte\\alpha'), true, 'Liste gezeichnet');
        eq([view().dataset.view, text(view(), 'wb-d__title')], ['all', 'Alle Projekte'], 'Startansicht: Alle Projekte');
        eq(walk(view(), n => n.tagName === 'H2').map(h => text(h, 'wb-h2__text')), ['Wartet auf dich', 'Läuft', 'Zuletzt'], 'Abschnitte, leere entfallen');
        eq(walk(view(), n => n.className === 'wb-chip').map(c => text(c, 'wb-chip__text')), ['2 Projekte', '3 Sitzungen insgesamt'], 'Chips');
        eq([act('open-folder') !== null, act('open-folder').className.includes('wb-btn--primary')], [true, true], 'Hauptaktion Ordner öffnen …');
        eq([badge.hidden, badgeText.textContent, badge.getAttribute('aria-label')], [false, '1 wartet auf dich',
          '1 wartet auf dich, holt die erste wartende Sitzung nach vorn'], 'Abzeichen');
        state([...three(), row(G(9), { source: 'terminal', open: 'elsewhere', state: 'waiting', lastActivity: iso(-30) })]);
        eq(badgeText.textContent, '2 warten auf dich', 'Mehrzahl');
        state([three()[2]]);
        eq(badge.hidden, true, 'ohne Wartende kein Abzeichen');
        onlyAllowed();
        """);

    [Fact]
    public void Knopf_je_Zustand() => Check("""
        const A = 'C:\\Projekte\\Alpha';
        const s = (f, ctx = { canStart: true }) => {
          const a = sessionActions(row(G(1), f), ctx);
          return [a.primary.act, a.primary.label, a.primary.reason, a.primary.message, a.others.map(o => [o.act, o.reason]), a.hint];
        };
        const NO_OTHER = 'Kein anderes Cockpit offen – ruhende Sitzungen mit Strg+Klick in der Liste dazunehmen.';
        eq(s({ source: 'cockpit', open: 'inCockpit', state: 'idle', pid: 4711 }),
          ['front', 'Cockpit nach vorn', null, { type: 'central-front', fields: { sessionId: G(1) } }, [['side', NO_OTHER], ['reveal', null], ['copy', null]], ''],
          'inCockpit: Cockpit nach vorn, Nebeneinander (seit 7a-2; ohne anderes Cockpit gesperrt), Explorer, Kennung kopieren');
        const pid = sessionActions(row('pid:4711', { source: 'cockpit', open: 'inCockpit', state: 'working', pid: 4711 }), { canStart: false });
        eq([pid.primary.act, pid.primary.reason, pid.primary.message, pid.others.map(o => o.act)],
          ['front', null, { type: 'central-front', fields: { pid: 4711 } }, ['side', 'reveal']], 'pid: nach vorn über die Nummer, ohne Kennung, auch ohne Claude');
        eq(s({ open: 'notOpen' }), ['resume', 'Fortsetzen', null, { type: 'central-resume', fields: { sessionId: G(1) } },
          [['side', NO_OTHER], ['reveal', null], ['copy', null]], ''], 'notOpen: Fortsetzen, Nebeneinander (setzt fort)');
        const ended = sessionActions(row('pid:9', { source: 'cockpit', open: 'notOpen', state: 'ended', endedCockpit: true }), { canStart: true });
        eq([ended.primary.act, ended.primary.label, ended.primary.message], ['new', 'Neue Sitzung', { type: 'central-new', fields: { cwd: A } }],
          'notOpen pid: Neue Sitzung');
        eq(s({ source: 'background', open: 'backgroundRunning', state: 'working', backgroundId: 'a1b2c3d4' }),
          ['attach', 'Anhängen', null, { type: 'central-attach', fields: { backgroundId: 'a1b2c3d4', cwd: A } }, [['reveal', null], ['copy', null]],
           'Angehängt – ohne Agenten und Sitzungsstand.'], 'backgroundRunning: Anhängen mit Hinweis');
        eq(s({ source: 'terminal', open: 'elsewhere', state: 'idle' }).slice(0, 3), ['resume', 'Fortsetzen', 'Läuft in einem anderen Programm.'],
          'elsewhere: Fortsetzen gesperrt');
        eq(s({ open: 'notOpen' }, { canStart: false }).slice(0, 3), ['resume', 'Fortsetzen', 'Claude Code wurde nicht gefunden – siehe Voraussetzungen.'],
          'ohne Claude gesperrt');
        eq(s({ source: 'background', open: 'backgroundRunning', backgroundId: 'a1' }, { canStart: false })[2],
          'Claude Code wurde nicht gefunden – siehe Voraussetzungen.', 'Anhängen ohne Claude gesperrt');
        const noDir = s({ open: 'notOpen', cwd: null });
        eq([noDir[2], noDir[4]], ['Ordner unbekannt.', [['reveal', 'Ordner unbekannt.'], ['copy', null]]], 'ohne Ordner: Fortsetzen und Explorer gesperrt');
        eq(s({ open: 'irgendwas' })[0], 'resume', 'unbekanntes open wie notOpen');
        eq(s({ source: 'past', open: 'gone', state: 'ended', backgroundId: 'a1b2c3d4' }),
          ['resume', 'Fortsetzen', 'Nicht mehr zu öffnen.', { type: 'central-resume', fields: { sessionId: G(1) } }, [['reveal', null], ['copy', null]], ''],
          'gone: Fortsetzen gesperrt, kein Anhängen, kein Nebeneinander');
        eq(s({ source: 'past', open: 'gone', state: 'ended', backgroundId: 'a1b2c3d4' }, { canStart: false })[2], 'Nicht mehr zu öffnen.', 'gone: der Grund bleibt');
        """);

    [Fact]
    public void Fortsetzen_bei_Elsewhere_gesperrt_mit_Hinweis() => Check("""
        const T = G(4);
        open();
        config();
        state([row(T, { source: 'terminal', open: 'elsewhere', state: 'waiting', waitingFor: 'permission', lastActivity: iso(-60), title: 'Im Terminal' })]);
        rowEl('s:' + T).fire('click', { detail: 1 });
        eq(last('central-select').scope, 'session', 'Klick wählt sofort');
        eq(count('central-front'), 0, 'kein Cockpit nach vorn: läuft woanders');
        const primary = act('resume');
        eq([primary.className.includes('wb-btn--primary'), primary.getAttribute('aria-disabled'), primary.getAttribute('title'),
            primary.getAttribute('aria-description'), label(primary)],
          [true, 'true', 'Läuft in einem anderen Programm.', 'Läuft in einem anderen Programm.', 'Fortsetzen'], 'gesperrt, erreichbar, Grund');
        const callout = one(view(), 'wb-callout');
        eq([callout.dataset.level, text(callout, 'wb-callout__title'), text(callout, 'wb-callout__text')],
          ['info', 'Läuft in einem anderen Programm', 'Die Sitzung ist außerhalb des Cockpits offen, etwa in Windows Terminal, und wartet dort auf dich. '
            + 'Die Zentrale holt sie nicht nach vorn und setzt sie nicht ein zweites Mal fort.'], 'Kasten (vor „wartet auf Freigabe“)');
        primary.fire('click', { detail: 1 });
        press(primary, 'Enter');
        eq(count('central-resume'), 0, 'gesperrt: ohne Wirkung');
        eq(walk(view(), n => n.className.split(' ').includes('wb-chip')).map(c => text(c, 'wb-chip__text')), ['Wartet seit 11:59', 'Terminal'], 'Chips Zustand und Quelle');
        onlyAllowed();
        """);

    [Fact]
    public void Verwaiste_Hintergrund_Sitzung_nennt_claude_rm_und_startet_nichts() => Check("""
        const T = G(4);
        open();
        config();
        state([row(T, { source: 'past', open: 'gone', state: 'ended', backgroundId: 'a1b2c3d4', lastActivity: iso(-60), title: 'Verwaist' }),
               row(G(5), { source: 'cockpit', open: 'inCockpit', state: 'idle', pid: 4711 })]);   // klappt das Projekt auf
        rowEl('s:' + T).fire('click', { detail: 1 });
        const primary = act('resume');
        eq([primary.getAttribute('aria-disabled'), primary.getAttribute('title'), label(primary)], ['true', 'Nicht mehr zu öffnen.', 'Fortsetzen'], 'gesperrt mit Grund');
        const callout = one(view(), 'wb-callout');
        eq([callout.dataset.level, text(callout, 'wb-callout__title'), text(callout, 'wb-callout__text')],
          ['info', 'Nicht mehr zu öffnen', 'Claude hat kein Protokoll dieser Hintergrund-Sitzung mehr und führt sie nur noch in seiner Liste. '
            + 'Entfernen: „claude rm a1b2c3d4“ in einem Terminal.'], 'Kasten mit der Kennung');
        primary.fire('click', { detail: 1 });
        press(primary, 'Enter');
        eq([count('central-resume'), count('central-attach')], [0, 0], 'gesperrt: ohne Wirkung');
        const chips = walk(view(), n => n.className.split(' ').includes('wb-chip')).map(c => text(c, 'wb-chip__text'));
        eq([chips.length, chips[0].startsWith('Nicht mehr zu öffnen'), chips[1]], [2, true, 'Hintergrund'], 'Chips Zustand und Quelle');
        onlyAllowed();
        """);

    [Fact]
    public void Prefs_Wechsel_sendet_central_prefs() => Check("""
        open();
        config({ period: '30d' });
        state([]);
        period.children[0].fire('click', { detail: 1 });
        eq(last('central-prefs'), { type: 'central-prefs', listMode: 'project', period: 'today', onlyActive: false }, 'Zeitraum: alle drei Felder');
        press(period.children[0], 'ArrowRight');
        eq([last('central-prefs').period, document.activeElement === period.children[1], period.children[1].getAttribute('aria-checked')],
          ['7d', true, 'true'], 'Pfeil rechts wählt das nächste Segment');
        press(period.children[1], 'End');
        eq(last('central-prefs').period, 'all', 'Ende');
        onlyActive.fire('click', { detail: 1 });
        eq([last('central-prefs').onlyActive, onlyActive.getAttribute('aria-checked')], [true, 'true'], 'Nur aktive');
        order.children[1].fire('click', { detail: 1 });
        eq(last('central-prefs').listMode, 'time', 'Liste ordnen');
        const n = count('central-prefs');
        order.children[1].fire('click', { detail: 1 });
        eq(count('central-prefs'), n, 'gleiche Wahl schickt nichts');
        config({ period: '30d', listMode: 'project', onlyActive: false });
        eq([period.children[3].getAttribute('aria-checked'), order.children[1].getAttribute('aria-checked'), onlyActive.getAttribute('aria-checked')],
          ['true', 'true', 'true'], 'älteres Echo kehrt die neuere Wahl nicht um (R10-6)');
        config({ period: 'all', listMode: 'time', onlyActive: true });
        config({ period: '30d', listMode: 'project', onlyActive: false });
        eq([period.children[2].getAttribute('aria-checked'), order.children[0].getAttribute('aria-checked')], ['true', 'true'],
          'nach dem Echo der eigenen Wahl gilt eine Änderung von außen');
        onlyAllowed();
        """);

    [Fact]
    public void Klick_und_Tasten_in_der_Liste() => Check(Three + """
        open();
        config();
        state(three());
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        eq([last('central-select'), last('central-front')], [{ type: 'central-select', scope: 'session', key: RUN },
          { type: 'central-front', sessionId: RUN }], 'Klick auf ein Cockpit: sofort wählen und nach vorn (ZE18)');
        eq([view().dataset.view, text(view(), 'wb-d__title')], ['session', 'Zentrale bauen'], 'Detailseite der Sitzung');
        const fronts = count('central-front');
        const selects = count('central-select');
        press(document.activeElement, 'ArrowUp');
        eq([count('central-select'), count('central-front')], [selects, fronts], 'Pfeil: noch nichts');
        advance(200);
        eq([count('central-select'), count('central-front')], [selects + 1, fronts], 'nach 200 ms central-select, nie nach vorn');
        const key = document.activeElement.dataset.key;
        state(three());
        eq(document.activeElement.dataset.key, key, 'neuer Stand: Fokus bleibt');
        rowEl('s:' + PAST).focus();
        press(rowEl('s:' + PAST), 'Enter');
        advance(200);
        eq([document.activeElement.dataset.act, count('central-resume')], ['resume', 0], 'Enter: Fokus auf die Hauptaktion, nichts startet');
        rowEl('s:' + WAIT).focus();
        press(rowEl('s:' + WAIT), 'Enter');
        eq(last('central-front'), { type: 'central-front', sessionId: WAIT }, 'Enter auf einem Cockpit: nach vorn');
        onlyAllowed();
        """);

    [Fact]
    public void Abzeichen_holt_die_erste_wartende_nach_vorn() => Check(Three + """
        open();
        config();
        state(three());
        eq([badge.getAttribute('title'), badge.getAttribute('aria-label'), badgeCount.textContent],
          ['1 wartet auf dich, holt die erste wartende Sitzung nach vorn', '1 wartet auf dich, holt die erste wartende Sitzung nach vorn', '1'],
          'auch verdichtet nennen Tooltip und Name den Zustand (UX N2 der Nachprüfung)');
        badge.fire('click', { detail: 1 });
        eq(last('central-front'), { type: 'central-front', sessionId: WAIT }, 'erste wartende im Cockpit nach vorn');
        const T = G(5);
        state([three()[1], row(T, { source: 'terminal', open: 'elsewhere', state: 'waiting', lastActivity: iso(-30), title: 'Draußen' })]);
        const fronts = count('central-front');
        state([three()[0], three()[1], row(T, { source: 'terminal', open: 'elsewhere', state: 'waiting', lastActivity: iso(-30), title: 'Draußen' })]);
        eq([badge.getAttribute('title'), badgeCount.textContent], ['2 warten auf dich, holt die erste wartende Sitzung nach vorn', '2'], 'Mehrzahl');
        state([three()[1], row(T, { source: 'terminal', open: 'elsewhere', state: 'waiting', lastActivity: iso(-30), title: 'Draußen' })]);
        badge.fire('click', { detail: 1 });
        eq([count('central-front'), last('central-select'), text(view(), 'wb-d__title')],
          [fronts, { type: 'central-select', scope: 'session', key: T }, 'Draußen'], 'ohne Cockpit: wählt die erste wartende (Detailseite)');
        onlyAllowed();
        """);

    [Fact]
    public void Tasten_der_Seite() => Check(Three + """
        open();
        config();
        state(three());
        const ctrlF = docKey('f', 70, { ctrlKey: true });
        eq([document.activeElement === search, ctrlF.prevented], [true, true], 'Strg+F: ins Suchfeld');
        search.value = 'zentrale';
        search.fire('input', {});
        eq([items().filter(n => n.dataset.key.startsWith('s:')).map(n => n.dataset.key), searchClear.hidden, searchKbd.hidden],
          [['s:' + RUN], false, true], 'Suche filtert sofort; Knopf „Suche leeren“ statt Tastenhinweis');
        press(search, 'Escape');
        eq([search.value, searchClear.hidden, items().filter(n => n.dataset.key.startsWith('s:')).length], ['', true, 3], 'Esc leert');
        press(search, 'Escape');
        eq(listEl.contains(document.activeElement), true, 'Esc im leeren Feld: in die Liste');
        search.focus();
        press(search, 'ArrowDown');
        eq(listEl.contains(document.activeElement), true, '↓ im Suchfeld: in die Liste');
        const f5 = docKey('F5', 116);
        eq([count('central-refresh'), f5.prevented], [1, true], 'F5 aktualisiert');
        refresh.fire('click', { detail: 1 });
        eq(count('central-refresh'), 2, 'Knopf Aktualisieren');
        const f6 = () => docKey('F6', 117);
        f6();
        eq(document.activeElement === detail, true, 'F6 aus der Liste: Detailseite');
        f6();
        eq(document.activeElement === search, true, 'F6 aus der Detailseite: Suchfeld');
        const altF4 = docKey('F4', 115, { altKey: true });
        eq([last('command'), altF4.prevented], [{ type: 'command', name: 'close' }, true], 'Alt+F4 schließt nur die Zentrale (K4)');
        onlyAllowed();
        """);

    // der Knopf „claude.ai-Reiter“ der Kopfzeile ist nur mit eingeschalteter
    // Anzeige und gemerkten Reitern (central-artifact-tabs { count }) zu sehen und schickt nur artifact-tab { action: 'window' }.
    [Fact]
    public void Knopf_nur_mit_InApp_und_Reitern() => Check("""
        open();
        eq(artifactTabsBtn.hidden, true, 'vor dem Handschlag verborgen');
        config({}, { sidebar: { artifactsInApp: true, tasksMcp: false } });
        eq(artifactTabsBtn.hidden, true, 'Anzeige an, aber keine Reiter: verborgen');
        host('central-artifact-tabs', { count: 2 });
        eq(artifactTabsBtn.hidden, false, 'Anzeige an und Reiter: sichtbar');
        config({}, { sidebar: { artifactsInApp: false, tasksMcp: false } });
        eq(artifactTabsBtn.hidden, true, 'Anzeige aus: verborgen (die Reiter bleiben gemerkt, MA16)');
        config({}, { sidebar: { artifactsInApp: true, tasksMcp: false } });
        eq(artifactTabsBtn.hidden, false, 'Anzeige wieder an: wieder da');
        host('central-artifact-tabs', { count: 0 });
        eq(artifactTabsBtn.hidden, true, 'keine Reiter mehr');
        host('central-artifact-tabs', { count: -3 });
        host('central-artifact-tabs', { count: 'x' });
        host('central-artifact-tabs', {});
        eq(artifactTabsBtn.hidden, true, 'Unsinn zählt als keine Reiter');
        host('central-artifact-tabs', { count: 1 });
        artifactTabsBtn.focus();
        host('central-artifact-tabs', { count: 0 });
        eq(document.activeElement === refresh, true, 'mit Fokus verborgen: der Fokus geht nicht auf body');
        """);

    [Fact]
    public void Knopf_sendet_window() => Check("""
        open();
        config({}, { sidebar: { artifactsInApp: true, tasksMcp: false } });
        host('central-artifact-tabs', { count: 3 });
        eq([artifactTabsBtn.getAttribute('aria-label'), artifactTabsBtn.getAttribute('title')], ['claude.ai-Reiter öffnen', 'claude.ai-Reiter'], 'Name und Tooltip');
        artifactTabsBtn.fire('click', { detail: 1 });
        eq(sent().filter(m => m.type === 'artifact-tab'), [{ type: 'artifact-tab', action: 'window' }], 'nur action window, kein Schlüssel');
        artifactTabsBtn.fire('keydown', { key: 'Enter', ctrlKey: false, altKey: false, metaKey: false, repeat: false, isComposing: false });
        eq(count('artifact-tab'), 2, 'Eingabe drückt ebenso');
        onlyAllowed();
        """);

    [Fact]
    public void Startet_bis_zum_naechsten_Stand_und_Kopiert() => Check(Three + """
        open();
        config();
        state(three());
        rowEl('s:' + PAST).fire('click', { detail: 1 });
        const resume = act('resume');
        resume.fire('click', { detail: 1 });
        eq(last('central-resume'), { type: 'central-resume', sessionId: PAST }, 'Fortsetzen');
        eq([label(act('resume')), act('resume').getAttribute('aria-busy')], ['Startet …', 'true'], 'Startet …');
        act('resume').fire('click', { detail: 1 });
        eq(count('central-resume'), 1, 'zweiter Druck ohne Wirkung');
        state(three());
        eq(label(act('resume')), 'Startet …', 'unveränderte Zeile: weiter Startet …');
        const changed = three();
        changed[2] = { ...changed[2], source: 'cockpit', open: 'inCockpit', state: 'working', pid: 6000 };
        state(changed);
        eq([act('resume'), label(act('front'))], [null, 'Cockpit nach vorn'], 'neuer Stand der Zeile: Startet … endet');
        rowEl('s:' + PAST).fire('click', { detail: 1 });
        act('copy').fire('click', { detail: 1 });
        eq([last('central-copy-id'), label(act('copy')), text(act('copy'), 'wb-icon')], [{ type: 'central-copy-id', sessionId: PAST }, 'Kopiert', '\uE73E'],
          'Kopiert mit Haken');
        advance(2000);
        eq(label(act('copy')), 'Kennung kopieren', 'nach 2 s wieder');
        state([three()[2]]);
        rowEl('s:' + PAST).fire('click', { detail: 1 });
        act('resume').fire('click', { detail: 1 });
        advance(5000);
        eq(label(act('resume')), 'Fortsetzen', 'höchstens 5 s Startet …');
        onlyAllowed();
        """);

    [Fact]
    public void Letzte_Nachrichten_aufklappen() => Check(Three + """
        open();
        config();
        state(three());
        rowEl('s:' + PAST).fire('click', { detail: 1 });
        const disc = act('messages');
        eq([disc.getAttribute('aria-expanded'), one(view(), 'wb-log')], ['false', undefined], 'zu beim ersten Zeigen');
        disc.fire('click', { detail: 1 });
        eq([last('central-messages'), act('messages').getAttribute('aria-expanded'), text(view(), 'wb-log__msg')],
          [{ type: 'central-messages', sessionId: PAST }, 'true', 'Wird gelesen …'], 'Aufklappen fragt den Host');
        host('central-messages', { sessionId: WAIT, items: [{ role: 'user', at: iso(0), text: 'fremd' }], error: null });
        eq(text(view(), 'wb-log__msg'), 'Wird gelesen …', 'Antwort zu einer anderen Sitzung verworfen');
        host('central-messages', { sessionId: PAST, items: [{ role: 'user', at: iso(0), text: 'Wie geht es?' },
          { role: 'assistant', at: null, text: 'Gut.\n\n- Punkt' }], error: null });
        const entries = walk(view(), n => n.className && n.className.split(' ').includes('wb-log__item'));
        eq(entries.map(e => [e.getAttribute('role'), text(e, 'wb-log__name'), text(e, 'wb-log__at'), text(e, 'wb-log__text')]),
          [['listitem', 'Du', '12:00', 'Wie geht es?'], ['listitem', 'Claude', '', 'Gut.\n\n- Punkt']], 'Einträge (ohne markdown-it als Text)');
        eq([entries[0].className.includes('wb-log__item--user'), one(view(), 'wb-log').getAttribute('role')], [true, 'list'], 'Eingabe hervorgehoben');
        act('messages').fire('click', { detail: 1 });
        eq(one(view(), 'wb-log'), undefined, 'zuklappen');
        act('messages').fire('click', { detail: 1 });
        host('central-messages', { sessionId: PAST, items: [], error: 'failed' });
        eq(text(view(), 'wb-log__msg'), 'Die Nachrichten ließen sich nicht lesen. Einzelheiten stehen im Protokoll der Zentrale.',
          'failed mit Erneut versuchen');
        const n = count('central-messages');
        act('messages-retry').fire('click', { detail: 1 });
        eq(count('central-messages'), n + 1, 'Erneut versuchen fragt neu');
        host('central-messages', { sessionId: PAST, items: [], error: 'not-found' });
        eq(text(view(), 'wb-log__msg'), 'Zu dieser Sitzung gibt es kein Protokoll mehr.', 'not-found');
        onlyAllowed();
        """);

    [Fact]
    public void Beendetes_Cockpit_Angehaengt_und_Fakten() => Check("""
        const E = G(6);
        open();
        config();
        state([row(E, { source: 'past', state: 'ended', endedCockpit: true, lastActivity: iso(600), model: 'claude-x', cwd: 'D:\\Beta' }),
          row('pid:7777', { source: 'cockpit', open: 'inCockpit', state: 'working', pid: 7777, attached: true, backgroundId: 'a1b2c3d4',
            cwd: 'D:\\Beta', title: 'Angehängte' })]);
        rowEl('s:' + E).fire('click', { detail: 1 });
        eq([text(rowEl('s:' + E), 'wb-row__state'), walk(view(), n => n.className === 'wb-chip wb-chip--state wb-st--ended').map(c => text(c, 'wb-chip__text'))],
          ['beendet', ['Beendet um 12:10']], 'R11-2: beendet statt früher');
        eq([text(view(), 'wb-callout__title'), text(view(), 'wb-callout__text')], ['Claude ist in diesem Cockpit beendet',
          'Das Fenster zeigt die Ende-Anzeige. „Fortsetzen“ startet die Sitzung neu und schließt das alte Fenster.'], 'Kasten 6.6');
        eq(one(view(), 'wb-figures'), undefined, 'keine Kennzahlen für beendete Zeilen');
        rowEl('s:pid:7777').fire('click', { detail: 1 });
        eq(last('central-front'), { type: 'central-front', pid: 7777 }, 'Klick holt das angehängte Cockpit über die Nummer');
        eq([text(view(), 'wb-callout__title'), walk(view(), n => n.className === 'wb-chip').map(c => text(c, 'wb-chip__text'))],
          ['Angehängt – ohne Agenten und Sitzungsstand', ['Angehängt']], 'Marke aus attached');
        const facts = walk(one(view(), 'wb-facts'), n => n.tagName === 'DT' || n.tagName === 'DD').map(n => n.textContent);
        eq(facts, ['Ordner', 'D:\\Beta', 'Branch', '–', 'Zuletzt aktiv', 'heute 11:00', 'Kennung', 'keine (angehängt)', 'Quelle', 'Cockpit, Prozess 7777'],
          'Fakten');
        eq([act('messages'), act('copy')], [null, null], 'ohne Kennung: keine Nachrichten, nichts zu kopieren');
        """);

    [Fact]
    public void Hinweise_unter_der_Liste_und_Nachlesen() => Check(Three + """
        open();
        config();
        state(three(), { agents: 'pending' });
        eq(text(notes, 'wb-note__text'), 'Sucht Sitzungen außerhalb des Cockpits …', 'erstes Laden');
        state(three(), { agents: 'failed' });
        eq([text(notes, 'wb-note__text'), one(notes, 'wb-note').getAttribute('role')],
          ['Sitzungen außerhalb des Cockpits fehlen gerade – die Abfrage bei Claude ist gescheitert.', 'status'], 'gescheitert');
        one(notes, 'wb-linkbtn').fire('click', { detail: 1 });
        eq(count('central-refresh'), 1, 'Erneut versuchen');
        state(three(), { agents: 'ok' });
        eq(one(notes, 'wb-note'), undefined, 'ok: kein Hinweis');
        host('central-reading', { reading: { done: 0, total: 1, percent: 42 } });
        const bar = one(notes, 'wb-progress');
        eq([text(notes, 'wb-reading__text'), bar.getAttribute('role'), bar.getAttribute('aria-label'), bar.getAttribute('aria-valuenow')],
          ['Liest frühere Sitzungen nach … 42 %', 'progressbar', 'Nachlesen', '42'], 'Nachlesen');
        eq(walk(notes, n => n.getAttribute('aria-live') !== null || n.getAttribute('role') === 'status').length, 0, 'kein Live-Bereich');
        win.fire('blur');
        eq(text(notes, 'wb-reading__text'), 'Liest frühere Sitzungen nach … 42 % (pausiert, solange die Zentrale nicht aktiv ist)', 'pausiert');
        win.fire('focus');
        host('central-reading', { reading: { done: 1, total: 3, percent: 7 } });
        eq(text(notes, 'wb-reading__text'), 'Liest nach … 2 von 3 Projekten, 7 %', 'mehrere Projekte');
        host('central-reading', { reading: null });
        eq(one(notes, 'wb-reading'), undefined, 'fertig: Zone weg');
        """);

    [Fact]
    public void Drehen_nur_bei_aktiver_Zentrale() => Check(Three + """
        open();
        config();
        state(three());
        const root = document.documentElement;
        eq(root.getAttribute('data-window'), 'active', 'Start mit Fokus: aktiv');
        win.fire('blur');
        eq(root.getAttribute('data-window'), 'inactive', 'blur: inaktiv, central.css hält „läuft“ an');
        state(three(), { agents: 'failed' });
        eq(root.getAttribute('data-window'), 'inactive', 'ein neuer Stand ändert nichts');
        win.fire('focus');
        eq(root.getAttribute('data-window'), 'active', 'focus: wieder aktiv');
        """);

    [Fact]
    public void Fokus_im_Rahmen_der_Vorschau_lässt_die_Zentrale_aktiv() => Check(Three + """
        open();
        config();
        state(three());
        const root = document.documentElement;
        let focused = true;
        document.hasFocus = () => focused;
        const frameWin = {
          ls: [],
          addEventListener(t, fn, o) { this.ls.push({ t, fn, once: !!(o && o.once) }); },
          fire(t) { const l = this.ls.filter(x => x.t === t); this.ls = this.ls.filter(x => !(x.t === t && x.once)); l.forEach(x => x.fn({})); },
          count(t) { return this.ls.filter(x => x.t === t).length; },
        };
        const frame = { tagName: 'IFRAME', contentWindow: frameWin, contentDocument: {} };
        const reading = () => host('central-reading', { reading: { done: 0, total: 1, percent: 42 } });
        reading();
        // Chromium: blur am Fenster, wenn der Fokus ins Kind-iframe der Vorschau geht; hasFocus() bleibt wahr.
        document.activeElement = frame;
        win.fire('blur');
        eq([root.getAttribute('data-window'), frameWin.count('blur'), text(notes, 'wb-reading__text')],
          ['active', 1, 'Liest frühere Sitzungen nach … 42 %'], 'Fokus in den Rahmen: bleibt aktiv, nichts pausiert, Hörer am Rahmen');
        win.fire('blur');
        eq(frameWin.count('blur'), 1, 'derselbe Rahmen: kein zweiter Hörer');
        focused = false;
        frameWin.fire('blur');
        advance(1);
        eq([root.getAttribute('data-window'), text(notes, 'wb-reading__text')],
          ['inactive', 'Liest frühere Sitzungen nach … 42 % (pausiert, solange die Zentrale nicht aktiv ist)'],
          'Fenster verliert den Fokus im Rahmen: inaktiv, pausiert');
        focused = true;
        frameWin.fire('focus');
        eq([root.getAttribute('data-window'), frameWin.count('blur')], ['active', 1], 'Fenster wieder vorn mit Fokus im Rahmen: aktiv, Hörer neu');
        document.activeElement = document.body;
        frameWin.fire('blur');
        advance(1);
        eq(root.getAttribute('data-window'), 'active', 'Fokus aus dem Rahmen zurück in die Seite: bleibt aktiv');
        focused = false;
        win.fire('blur');
        eq(root.getAttribute('data-window'), 'inactive', 'blur ohne Rahmen: sofort inaktiv wie bisher');
        focused = true;
        win.fire('focus');
        const broken = { tagName: 'IFRAME', get contentWindow() { throw new Error('fremder Ursprung'); } };
        document.activeElement = broken;
        win.fire('blur');
        advance(1);
        eq(root.getAttribute('data-window'), 'inactive', 'Rahmen ohne Zugriff: pausiert wie bisher, kein Fehler, auch nach dem Takt');
        """);

    /// <summary>Schein-Rahmen mit Navigation: contentWindow ist wie die WindowProxy im Browser immer dasselbe Objekt, die Hörer
    /// landen aber am Fenster dahinter, das jede Navigation ersetzt (srcdoc der Vorschau); contentDocument wechselt mit.</summary>
    private const string NavFrame = """
        const fakeWin = () => ({
          ls: [],
          addEventListener(t, fn, o) { this.ls.push({ t, fn, once: !!(o && o.once) }); },
          fire(t) { const l = this.ls.filter(x => x.t === t); this.ls = this.ls.filter(x => !(x.t === t && x.once)); l.forEach(x => x.fn({})); },
          count(t) { return this.ls.filter(x => x.t === t).length; },
        });
        let frameWinNow = fakeWin();
        let frameDocNow = { n: 1 };
        const proxy = { addEventListener(t, fn, o) { frameWinNow.addEventListener(t, fn, o); } };
        const frame = {
          tagName: 'IFRAME', ls: [],
          get contentWindow() { return proxy; },
          get contentDocument() { return frameDocNow; },
          addEventListener(t, fn) { this.ls.push({ t, fn }); },
          fire(t) { this.ls.filter(x => x.t === t).forEach(x => x.fn({})); },
          count(t) { return this.ls.filter(x => x.t === t).length; },
        };
        /** Navigation an Ort und Stelle: neues Fenster und Dokument hinter demselben Rahmen, dann load am Rahmen. */
        const navigate = () => { frameWinNow = fakeWin(); frameDocNow = { n: frameDocNow.n + 1 }; frame.fire('load'); return frameWinNow; };

        """;

    [Fact]   // die Vorschau lädt ihren Rahmen neu (srcdoc), die Hörer hängen am alten Fenster
    public void Navigation_im_Rahmen_der_Vorschau_hängt_die_Hörer_neu_an() => Check(Three + NavFrame + """
        open();
        config();
        state(three());
        const root = document.documentElement;
        let focused = true;
        document.hasFocus = () => focused;
        const winA = frameWinNow;
        document.activeElement = frame;
        win.fire('blur');
        eq([root.getAttribute('data-window'), winA.count('blur'), frame.count('load')], ['active', 1, 1],
          'Fokus in den Rahmen: aktiv, blur-Hörer am Fenster, ein load-Hörer am Rahmen');
        // Abfolge 1: Datei ändert sich (neues Fenster B), dann verliert das ganze Fenster den Fokus – nur B bekommt blur.
        const winB = navigate();
        eq([winB.count('blur'), root.getAttribute('data-window')], [1, 'active'], 'nach der Navigation: blur-Hörer am neuen Fenster');
        win.fire('blur');
        eq(winB.count('blur'), 1, 'neues Dokument: kein zweiter Hörer');
        focused = false;
        winB.fire('blur');
        advance(1);
        eq([root.getAttribute('data-window'), winB.count('focus')], ['inactive', 1], 'blur nur am neuen Fenster: pausiert, focus-Hörer für die Rückkehr');
        // Abfolge 2: pausiert, die Datei ändert sich (Fenster C), Rückkehr mit Fokus im Rahmen – nur C bekommt focus.
        const winC = navigate();
        eq([winC.count('focus'), root.getAttribute('data-window')], [1, 'inactive'], 'pausiert, Navigation: focus-Hörer am neuen Fenster');
        focused = true;
        winC.fire('focus');
        eq([root.getAttribute('data-window'), winC.count('blur'), frame.count('load')], ['active', 1, 1],
          'focus nur am neuen Fenster: wieder aktiv, blur-Hörer neu, weiter genau ein load-Hörer');
        // Navigation ohne Fokus im Rahmen: keine Hörer am neuen Fenster.
        document.activeElement = document.body;
        const winD = navigate();
        eq([winD.count('blur'), winD.count('focus'), root.getAttribute('data-window')], [0, 0, 'active'], 'Fokus nicht im Rahmen: nichts angehängt');
        """);

    [Fact]
    public void Rahmen_erst_nach_dem_blur_im_Fokus_holt_die_Zentrale_einen_Takt_später_zurück() => Check(Three + NavFrame + """
        open();
        config();
        state(three());
        const root = document.documentElement;
        document.hasFocus = () => true;
        document.activeElement = document.body;
        win.fire('blur');
        eq(root.getAttribute('data-window'), 'inactive', 'blur ohne Rahmen: sofort inaktiv');
        document.activeElement = frame;
        advance(1);
        eq([root.getAttribute('data-window'), frameWinNow.count('blur'), frame.count('load')], ['active', 1, 1],
          'ein Takt später gilt der Rahmen: wieder aktiv, genau ein blur-Hörer am Rahmen');
        """);

    [Fact]
    public void Kontingent_unten_links() => Check("""
        open();
        config();
        state([], { quota: { windows: [{ name: 'seven_day', percent: 46, resetsAt: iso(3 * 86400) }, { name: 'five_hour', percent: 97, resetsAt: iso(3 * 3600) }],
          at: iso(0), live: true } });
        eq([quotaToggle.getAttribute('aria-expanded'), quotaSum.textContent], ['true', 'Woche 46 %'], 'beim Start auf; Kurzform');
        const bars = walk(quotaBody, n => n.getAttribute('role') === 'progressbar');
        eq(bars.map(b => [b.getAttribute('aria-label'), b.getAttribute('aria-valuenow')]), [['Woche', '46'], ['Sitzung, fast voll', '97']], 'Balken');
        eq(walk(quotaBody, n => n.className === 'wb-quota__note').map(n => n.textContent), ['neu am Samstag um 12:00', 'neu um 15:00'], 'Rücksetzzeiten');
        eq(walk(quotaBody, n => n.className.startsWith('wb-quota__fill')).map(n => n.className), ['wb-quota__fill is-ok', 'wb-quota__fill is-high'], 'Stufen');
        state([], { quota: { windows: [{ name: 'seven_day', percent: 50, resetsAt: null }], at: '2026-10-16T09:43:00Z', live: false } });
        eq(text(quotaBody, 'wb-quota__stamp'), 'Stand Fr 11:43', 'gemerkter Stand');
        quotaToggle.fire('click', { detail: 1 });
        eq([quotaToggle.getAttribute('aria-expanded'), quotaBody.hidden], ['false', true], 'zuklappen');
        state([], { quota: null });
        eq([quotaSum.textContent, text(quotaBody, 'wb-quota__empty')], ['unbekannt', 'Noch kein Stand – den liefert ein Cockpit mit Statuszeile.'], 'kein Stand');
        """);

    [Fact]
    public void Projekt_und_Alle_Projekte() => Check(Three + """
        open();
        config();
        const ALPHA = 'C:\\Projekte\\Alpha';
        state(three(), { folders: [folder(ALPHA, { branch: 'main' }), folder('E:\\Gamma', { exists: false })] });
        rowEl('p:c:\\projekte\\alpha').fire('click', { detail: 1 });
        eq([view().dataset.view, text(view(), 'wb-d__title'), last('central-select')], ['project', 'Alpha', { type: 'central-select', scope: 'project', key: ALPHA }],
          'Projekt gewählt');
        eq(walk(one(view(), 'wb-actions'), n => n.tagName === 'BUTTON').map(b => [b.dataset.act, b.className.includes('primary')]),
          [['continue-last', true], ['new', false], ['reveal', false], ['more', false]], 'Letzte fortsetzen zuerst; Weitere Aktionen für die Ordnerliste');
        act('continue-last').fire('click', { detail: 1 });
        eq(last('central-continue-last'), { type: 'central-continue-last', cwd: ALPHA }, 'Letzte fortsetzen');
        eq(walk(view(), n => n.tagName === 'TH').map(n => n.textContent), ['Zustand', 'Sitzung', 'Zuletzt', 'Kontext'], 'Tabelle');
        const link = walk(view(), n => n.dataset && n.dataset.goto === 's:' + PAST)[0];
        link.fire('click', { detail: 1 });
        eq([view().dataset.view, last('central-select')], ['session', { type: 'central-select', scope: 'session', key: PAST }], 'Klick auf den Titel wählt');
        eq(rowEl('s:' + PAST).getAttribute('aria-selected'), 'true', 'auch in der Liste');
        state([row(G(7), { cwd: ALPHA, endHint: 'no-conversation', source: 'cockpit', open: 'notOpen', state: 'ended', sessionId: 'pid:5' })],
          { folders: [folder(ALPHA)] });
        rowEl('p:c:\\projekte\\alpha').fire('click', { detail: 1 });
        eq([walk(one(view(), 'wb-actions'), n => n.tagName === 'BUTTON').map(b => b.dataset.act)[0], text(view(), 'wb-callout__title')],
          ['new', 'Kein Gespräch zum Fortsetzen'], 'endHint no-conversation: Neue Sitzung zuerst (P-8)');
        const goneRow = { cwd: ALPHA, source: 'past', open: 'gone', state: 'ended', backgroundId: 'a1b2c3d4', lastActivity: iso(-5) };
        const firstTwo = () => walk(one(view(), 'wb-actions'), n => n.tagName === 'BUTTON').map(b => [b.dataset.act, b.className.includes('primary')]).slice(0, 2);
        state([row(G(8), goneRow)], { folders: [folder(ALPHA)] });
        rowEl('p:c:\\projekte\\alpha').fire('click', { detail: 1 });
        eq(firstTwo(), [['new', true], ['continue-last', false]], 'nur eine verwaiste Sitzung: Neue Sitzung zuerst');
        state([row(G(8), goneRow), row(G(9), { cwd: ALPHA, source: 'past', open: 'notOpen', state: 'ended', lastActivity: iso(-60) })],
          { folders: [folder(ALPHA)] });
        rowEl('p:c:\\projekte\\alpha').fire('click', { detail: 1 });
        eq(firstTwo(), [['continue-last', true], ['new', false]], 'verwaiste neben einer früheren: Letzte fortsetzen bleibt zuerst');
        state([row(G(8), goneRow), row(G(9), { cwd: ALPHA, endHint: 'no-conversation', source: 'cockpit', open: 'notOpen', state: 'ended', lastActivity: iso(-60) })],
          { folders: [folder(ALPHA)] });
        rowEl('p:c:\\projekte\\alpha').fire('click', { detail: 1 });
        eq([firstTwo()[0][0], text(view(), 'wb-callout__title')], ['new', 'Kein Gespräch zum Fortsetzen'], 'die jüngere verwaiste zählt nicht als letzte');
        state([], { folders: [folder('E:\\Gamma', { exists: false })] });
        rowEl('p:e:\\gamma').fire('click', { detail: 1 });
        eq([text(view(), 'wb-callout__title'), walk(one(view(), 'wb-actions'), n => n.tagName === 'BUTTON').map(b => b.dataset.act)],
          ['Ordner nicht gefunden', ['forget', 'open-folder']], 'fehlender Ordner');
        act('forget').fire('click', { detail: 1 });
        eq(last('central-forget'), { type: 'central-forget', cwd: 'E:\\Gamma' }, 'aus der Ordnerliste entfernen');
        state([], { folders: [] });
        eq([view().dataset.view, text(view(), 'wb-empty__title')], ['welcome', 'Willkommen in der Zentrale'], 'nichts da: Willkommen');
        onlyAllowed();
        """);

    /// <summary>tasks-state wie vom Host für die Kurzform „Aufgaben“.</summary>
    private const string TasksRig = """
        const ALPHA = 'C:\\Projekte\\Alpha', AK = 'p:c:\\projekte\\alpha', BK = 'p:d:\\beta';
        const loc = (day, hm) => `2026-10-${day}T${hm}:00+02:00`;
        const ttask = (id, f = {}) => ({ id, name: 'Aufgabe ' + id, prompt: 'Tu etwas', folder: ALPHA, active: true, needsReview: false,
          claudeChangedAt: null, describe: 'täglich', nextRuns: [], runs: [], toastOnDone: false, ...f });
        const tstate = tasks => host('tasks-state', { runner: 'self', nextRun: null, tasks, warnings: [], cockpitFolder: '',
          suggestions: { models: [], efforts: [] } });
        const digest = () => one(view(), 'wb-tarea-digest') ?? null;
        const lines = () => (digest() ? byClass(digest(), 'wb-tarea-digest__text').map(n => n.textContent) : null);
        const TASKS3 = () => [
          ttask('c0000001', { name: 'Bericht', nextRuns: [loc(21, '17:00')] }),
          ttask('c0000002', { name: 'Prüfen', active: false, needsReview: true, folder: 'D:\\Beta' }),
          ttask('c0000003', { name: 'Kaputt', runs: [{ runId: 'r1', state: 'toolDenied', started: loc(21, '02:00'), seen: false }] }),
        ];

        """;

    [Fact]   // 4.14: Kurzform „Aufgaben“ nach den Tabellen auf der Projektseite und auf „Alle Projekte“, nur mit Aufgaben im Umfang
    public void Kurzform_Aufgaben_auf_Projektseite_und_Alle_Projekte() => Check(Three + TasksRig + """
        open();
        config();
        state(three(), { folders: [folder(ALPHA)] });
        eq([view().dataset.view, digest()], ['all', null], 'ohne tasks-state: kein Abschnitt');
        tstate(TASKS3());
        eq(lines(), ['1 zu prüfen', '1 mit neuem Problem', 'Nächster Lauf heute 17:00: Bericht'], 'Alle Projekte: drei Zeilen in fester Folge');
        eq(byClass(digest(), 'wb-tarea-digest__icon').map(n => [n.textContent, n.dataset.tone, n.getAttribute('aria-hidden')]),
          [['\uE7BA', 'warn', 'true'], ['\uE72E', 'warn', 'true'], ['\uE787', 'accent', 'true']], 'Symbole nach 4.14, nur fürs Auge');
        const page = view().children;
        const section = page[page.length - 1];
        eq([section.className, text(section, 'wb-h2__text'), digest().tagName, digest().getAttribute('aria-labelledby'), act('tasks-all').textContent],
          ['wb-slot wb-slot--tasks', 'Aufgaben', 'UL', 'central-h-tasks', 'Alle Aufgaben zeigen'], 'Abschnitt nach den Tabellen mit Überschrift und Textknopf');
        eq([byId('central-h-tasks').tagName, byId('central-h-tasks').className], ['H2', 'wb-h2'], 'Überschrift „Aufgaben“ in subtitle');
        rowEl(AK).fire('click', { detail: 1 });
        eq([view().dataset.view, lines()], ['project', ['1 mit neuem Problem', 'Nächster Lauf heute 17:00: Bericht']], 'Projekt Alpha: nur seine Aufgaben');
        eq([text(byId('central-h-tasks'), 'wb-h2__text'), digest().getAttribute('aria-labelledby')], ['Aufgaben in diesem Projekt', 'central-h-tasks'],
          'UX K8: auf der Projektseite „Aufgaben in diesem Projekt“ (wie „Sitzungen in diesem Projekt“)');
        rowEl(BK).fire('click', { detail: 1 });
        eq(lines(), ['1 zu prüfen'], 'Projekt Beta');
        rowEl('s:' + PAST).fire('click', { detail: 1 });
        eq([view().dataset.view, digest()], ['session', null], 'Sitzung: keine Kurzform');
        rowEl(AK).fire('click', { detail: 1 });
        act('tasks-all').focus();
        tstate(TASKS3().map(t => (t.id === 'c0000001' ? { ...t, nextRuns: [loc(21, '13:00')] } : t)));
        eq([lines(), document.activeElement === act('tasks-all')], [['1 mit neuem Problem', 'Nächster Lauf heute 13:00: Bericht'], true],
          'neuer Stand an Ort und Stelle, der Fokus bleibt auf „Alle Aufgaben zeigen“');
        tstate([ttask('c0000004', { folder: 'D:\\Beta' })]);
        eq(digest(), null, 'Projekt ohne Aufgaben: der Abschnitt entfällt');
        tstate([ttask('c0000005', { active: false })]);
        eq(lines(), ['Keine Aufgabe ist eingeplant.'], 'nur pausierte: ein Satz');
        eq(byClass(digest(), 'wb-tarea-digest__icon').map(n => [n.textContent.codePointAt(0).toString(16), n.dataset.tone]), [['e787', 'muted']],
          'UX K7: mit dem Kalender in der dritten Textfarbe');
        eq([buildDetailView('s:' + PAST, { loaded: true, sessions: three(), folders: [], now: NOW, tasks: { tasks: TASKS3() } }).tasks,
            buildDetailView('all', { loaded: true, sessions: three(), folders: [], now: NOW, tasks: null }).tasks,
            buildDetailView('all', { loaded: true, sessions: three(), folders: [], now: NOW, tasks: { tasks: TASKS3() } }).tasks.rows.length],
          [undefined, null, 3], 'buildDetailView nimmt tasks: nur Projekt und „Alle Projekte“');
        onlyAllowed();
        """);

    [Fact]   // 4.14, 5: „Alle Aufgaben zeigen“ wechselt in den Bereich „Aufgaben“ bei gleicher Auswahl; ein neuer Stand im Bereich gilt danach auch hier
    public void Alle_Aufgaben_zeigen_wechselt_den_Bereich_bei_gleicher_Auswahl() => Check(Three + TasksRig + """
        open();
        config();
        state(three(), { folders: [folder(ALPHA)] });
        tstate(TASKS3());
        rowEl(AK).fire('click', { detail: 1 });
        const selects = count('central-select');
        const link = act('tasks-all');
        link.focus();
        link.fire('click', { detail: 1 });
        eq([last('central-area'), byId('central-panel-tasks').hidden, byId('central-panel-sessions').hidden, count('central-select'),
            rowEl(AK).getAttribute('aria-selected'), document.activeElement === byId('central-tab-tasks')],
          [{ type: 'central-area', area: 'tasks' }, false, true, selects, 'true', true],
          'Bereich „Aufgaben“, die Auswahl bleibt (kein central-select), der Fokus geht auf den Reiter wie bei jedem Bereichswechsel');
        eq([walk(byId('central-tasks-chips'), n => n.className.split(' ').includes('wb-chip__text')).map(n => n.textContent)[0],
            walk(byId('central-tasks-tree'), n => n.getAttribute('role') === 'treeitem' && n.dataset.key.startsWith('t:')).map(n => n.dataset.key)],
          ['Alpha', ['t:c0000003', 't:c0000001']], 'der Bereich zeigt das Projekt mit seinen Aufgaben');
        tstate([...TASKS3(), ttask('c0000006', { name: 'Neu', nextRuns: [loc(21, '12:30')] })]);
        byId('central-tab-sessions').fire('click', { detail: 1 });
        eq(lines(), ['1 mit neuem Problem', 'Nächster Lauf heute 12:30: Neu'], 'zurück in „Sitzungen“: die Kurzform kennt den neuen Stand');
        const areasBefore = count('central-area');
        press(act('tasks-all'), 'Enter');
        press(act('tasks-all'), 'Enter', { repeat: true });
        eq([count('central-area') - areasBefore, last('central-area').area], [1, 'tasks'], 'Eingabe wie Klick, gehalten einmal');
        onlyAllowed();
        """);

    [Fact]
    public void Hinweise_in_Glas_mit_Symbolen() => Check("""
        open();
        config();
        host('banner', { level: 'error', text: 'Start gescheitert.' });
        host('banner', { level: 'info', text: 'Ein Cockpit startet noch – gleich noch einmal versuchen.' });
        const rows = toasts.children;
        eq(rows.map(r => [r.className, r.dataset.level]), [['banner wb-toast', 'error'], ['banner wb-toast', 'info']], 'Hinweise deckend');
        eq(toasts.className.split(' ').includes('wb-glass'), true, 'der Stapel ist die eine Glasfläche (Ruling R12-2, Code K7)');
        eq([text(rows[0], 'banner__symbol'), text(rows[0], 'banner__label'), one(rows[0], 'banner__label').className,
            rows[0].getAttribute('role'), text(rows[0], 'banner__close')],
          ['\uEA39', 'Fehler:', 'banner__label visually-hidden', 'alert', '\uE711'], 'Glyphen, unsichtbare Stufe');
        eq([rows[1].getAttribute('role'), toasts.getAttribute('role'), toasts.getAttribute('aria-live')], [null, 'status', null],
          'Hinweis ohne eigene Rolle; der Stapel ist dauerhaft role="status", ohne eigenes aria-live (Gestaltung 6.9, Ruling R-FW5)');
        for (let i = 0; i < 4; i++) host('banner', { level: 'warn', text: 'Warnung ' + i });
        eq([toasts.children.length, toasts.children.map(r => r.getAttribute('role')), toasts.getAttribute('role')], [3, [null, null, null], 'status'],
          'höchstens drei; Warnungen ohne eigene Rolle, der Stapel bleibt role="status"');
        """);

    // Der Knopf „Aufgaben“ der Kopfzeile entfällt samt tasks-window und tasks-dot – dieser
    // Test prüft bewusst nur noch das Menü ⚙; Zahl und Punkt am Reiter „Aufgaben“ prüft CentralTasksTests.
    [Fact]
    public void Menue_Einstellungen() => Check("""
        open();
        config();
        gear.fire('click', { detail: 1 });
        const menu = document.getElementById('central-settings-menu');
        const entries = walk(menu, n => n.tagName === 'BUTTON').map(b => text(b, 'context-menu__label'));
        eq(entries, ['Wie Windows', 'Dunkel', 'Hell', 'Artefakte im Cockpit anzeigen', 'Aufgaben für Claude freigeben (MCP)', 'Statistik für Claude freigeben (MCP)',
          'claude.ai im Cockpit: abmelden und Daten löschen', 'Anleitung …', 'Voraussetzungen …', 'Alle Einstellungen: config.json im Editor öffnen'], 'Menü ⚙ (6.10)');
        eq([menu.className, text(walk(menu, n => n.tagName === 'BUTTON')[0], 'context-menu__check')], ['context-menu wb-glass wb-menu', '\uE73E'],
          'Glas und Haken als Glyphe');
        walk(menu, n => n.tagName === 'BUTTON')[8].fire('click', { detail: 1 });
        eq([dialog.hidden, document.activeElement === dialogClose], [false, true], 'Voraussetzungen … öffnet den Dialog');
        onlyAllowed();
        """);


    private static readonly string MarkdownItPath =
        Path.Combine(AppContext.BaseDirectory, "vendor", "markdown-it", "markdown-it.umd.min.js");

    /// <summary>Wie Check, dazu markdown-it 15.0.3 in der Engine (global markdownit), damit „Letzte Nachrichten“ Markdown baut.</summary>
    private static void CheckWithMarkdown(string body)
    {
        var js = JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-page.js", "central-detail.js", "bridge.js");
        js.Engine.Evaluate(File.ReadAllText(MarkdownItPath));
        js.Check(AgentWindowDom.FakeDom + CentralDom.Build + CentralDom.Rig + body);
    }

    [Fact]   // blockweise nachführen
    public void Neuer_Stand_ersetzt_weder_Knopf_noch_Markdown() => CheckWithMarkdown(Three + """
        open({ markdownit });
        config();
        state(three());
        rowEl('s:' + WAIT).fire('click', { detail: 1 });
        act('messages').fire('click', { detail: 1 });
        host('central-messages', { sessionId: WAIT, error: null, items: [{ role: 'assistant', at: iso(0),
          text: 'Siehe [die Doku](https://example.com/doku) und `code`.' }] });
        const link = walk(view(), n => n.className && n.className.split(' ').includes('md-link'))[0];
        eq(link !== undefined, true, 'Markdown mit Link gebaut');
        const front = act('front');
        const log = document.getElementById('central-log');
        const badgeIcon = one(one(view(), 'wb-d__badge'), 'wb-icon');
        link.focus();
        const rows = three();
        rows[0] = { ...rows[0], context: { used: 66000, size: 200000 } };
        state(rows);
        eq([act('front') === front, document.getElementById('central-log') === log, walk(view(), n => n === link).length,
            document.activeElement === link, one(one(view(), 'wb-d__badge'), 'wb-icon') === badgeIcon],
          [true, true, 1, true, true], 'Knopf, Protokoll, Link im Markdown, Fokus und Zustandsfeld bleiben dieselben Knoten');
        eq(walk(view(), n => n.className === 'wb-fig__v').map(n => n.textContent)[2], '33 %', 'der Kontextwert ist an Ort und Stelle neu');
        front.focus();
        rows[0] = { ...rows[0], context: { used: 70000, size: 200000 }, lastActivity: iso(-30) };
        state(rows);
        eq([act('front') === front, document.activeElement === front, text(view(), 'wb-chip__text')], [true, true, 'Wartet seit 11:59'],
          'auch ein neuer Chip lässt den fokussierten Knopf stehen');
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        const spins = () => walk(view(), n => n.className === 'wb-icon wb-icon--spin');
        const before = spins();
        rows[1] = { ...rows[1], lastActivity: iso(-20), context: { used: 5000, size: 200000 } };
        state(rows);
        eq([before.length, spins().length, spins().every((n, i) => n === before[i])], [2, 2, true],
          '„läuft“ dreht sich weiter: Zustandsfeld und Chip behalten ihr Symbol (die Drehung beginnt nicht neu)');
        """);

    [Fact]   // „Letzte Nachrichten“ je Eintrag; ein Link im Markdown behält den Fokus
    public void Letzte_Nachrichten_je_Eintrag_nachgefuehrt() => CheckWithMarkdown(Three + """
        open({ markdownit });
        config();
        state(three());
        rowEl('s:' + WAIT).fire('click', { detail: 1 });
        act('messages').fire('click', { detail: 1 });
        const long = Array.from({ length: 30 }, (_, i) => `Zeile ${i + 1}`).join('\n');
        const first = [{ role: 'user', at: iso(-120), text: 'Siehe [die Doku](https://example.com/doku).' },
          { role: 'assistant', at: iso(-60), text: long }];
        host('central-messages', { sessionId: WAIT, error: null, items: first });
        const logItems = () => walk(document.getElementById('central-log'), n => n.getAttribute && n.getAttribute('role') === 'listitem');
        const before = logItems();
        const link = walk(view(), n => n.className && n.className.split(' ').includes('md-link'))[0];
        const more = walk(view(), n => n.dataset && n.dataset.act === 'log-more')[0];
        eq([before.length, link !== undefined, more.textContent, more.getAttribute('aria-expanded')], [2, true, 'Mehr zeigen', 'false'], 'Ausgang');
        link.focus();
        more.fire('click', { detail: 1 });
        const now1 = logItems();
        eq([now1[0] === before[0], now1[1] === before[1], walk(view(), n => n === link).length, document.activeElement === link,
            more.textContent, more.getAttribute('aria-expanded')],
          [true, true, 1, true, 'Weniger zeigen', 'true'], '„Mehr zeigen“ ändert nur seinen Eintrag; der Link behält den Fokus');
        host('central-messages', { sessionId: WAIT, error: null, items: [...first, { role: 'user', at: iso(0), text: 'Danke.' }] });
        const now2 = logItems();
        eq([now2.length, now2[0] === before[0], now2[1] === before[1], document.activeElement === link, more.textContent],
          [3, true, true, true, 'Weniger zeigen'], 'ein neuer Eintrag kommt dazu, die übrigen bleiben samt Fokus und „Weniger zeigen“');
        host('central-messages', { sessionId: WAIT, error: null, items: [first[1], { role: 'user', at: iso(0), text: 'Danke.' }] });
        const now3 = logItems();
        eq([now3.length, now3[0] === before[1], now3[1] === now2[2], more.textContent],
          [2, true, true, 'Weniger zeigen'], 'der älteste fällt weg; „Weniger zeigen“ hängt am Inhalt, nicht an der Stelle');
        """);

    [Fact]
    public void Links_in_Letzten_Nachrichten() => CheckWithMarkdown(Three + """
        open({ markdownit });
        config();
        state(three());
        rowEl('s:' + WAIT).fire('click', { detail: 1 });
        act('messages').fire('click', { detail: 1 });
        host('central-messages', { sessionId: WAIT, error: null, items: [{ role: 'assistant', at: iso(0),
          text: 'Siehe [README](README.md) und [Web](https://example.com/x).' }] });
        const links = walk(view(), n => n.className && n.className.split(' ').includes('md-link'));
        eq(links.length, 2, 'zwei Links');
        links[0].fire('click', { detail: 1 });
        eq([count('open-file'), text(toasts, 'banner__text')],
          [0, 'Datei-Links aus Nachrichten öffnet die Zentrale nicht; „Im Explorer zeigen“ zeigt den Ordner der Sitzung.'], 'Datei-Link: nur Hinweis');
        links[1].fire('click', { detail: 1 });
        eq(last('open-link'), { type: 'open-link', uri: 'https://example.com/x' }, 'Web-Link an den Host (UrlPolicy)');
        """);

    [Fact]   // „Letzte fortsetzen“ endet mit der Antwort des Hosts, spätestens nach 5 s
    public void Startet_bei_Letzte_fortsetzen_endet_mit_der_Antwort_des_Hosts() => Check(Three + """
        open();
        config();
        const alpha = folder('C:\\Projekte\\Alpha');
        state([three()[2]], { folders: [alpha] });
        rowEl('p:c:\\projekte\\alpha').fire('click', { detail: 1 });
        act('continue-last').fire('click', { detail: 1 });
        eq([last('central-continue-last'), label(act('continue-last'))],
          [{ type: 'central-continue-last', cwd: 'C:\\Projekte\\Alpha' }, 'Startet …'], 'Startet …');
        state([{ ...three()[2], context: { used: 1000, size: 200000 }, lastActivity: iso(-5) }], { folders: [alpha] });
        eq(label(act('continue-last')), 'Startet …', 'Kontext und Zeit derselben Sitzung beenden es nicht');
        const resumed = { ...three()[2], source: 'cockpit', open: 'inCockpit', state: 'idle', pid: 6100 };
        state([resumed], { folders: [alpha] });
        eq(label(act('continue-last')), 'Letzte fortsetzen', 'dieselbe Kennung jetzt offen im Cockpit: der Host hat den Start abgeschlossen');
        act('continue-last').fire('click', { detail: 1 });
        eq(label(act('continue-last')), 'Startet …', 'zweiter Start');
        host('banner', { level: 'info', text: 'Ein Cockpit startet noch – gleich noch einmal versuchen.' });
        eq(label(act('continue-last')), 'Letzte fortsetzen', 'abgelehnt (Hinweis des Hosts): Startet … endet sofort');
        act('continue-last').fire('click', { detail: 1 });
        host('banner', { level: 'error', text: 'Das neue Cockpit ließ sich nicht starten.' });
        eq(label(act('continue-last')), 'Letzte fortsetzen', 'gescheitert: ebenso');
        act('continue-last').fire('click', { detail: 1 });
        state([resumed], { folders: [alpha] });
        advance(4900);
        eq(label(act('continue-last')), 'Startet …', 'ohne Antwort noch Startet …');
        advance(100);
        eq(label(act('continue-last')), 'Letzte fortsetzen', 'spätestens nach 5 s');
        """);

    [Fact]   // die Auswahl bleibt, wenn ihre Zeile kurz fehlt
    public void Fehlende_Zeile_laesst_die_Auswahl_stehen() => Check(Three + """
        const T = G(4);
        const term = row(T, { source: 'terminal', open: 'elsewhere', state: 'idle', lastActivity: iso(-60), title: 'Im Terminal' });
        open();
        config();
        state([...three(), term]);
        rowEl('s:' + T).fire('click', { detail: 1 });
        const selects = count('central-select');
        state(three(), { agents: 'failed' });
        eq([view().dataset.view, text(view(), 'wb-d__title'), text(view(), 'wb-callout__title'),
            walk(one(view(), 'wb-actions'), n => n.tagName === 'BUTTON').length, count('central-select')],
          ['session', 'Im Terminal', 'Sitzung gerade nicht in der Liste', 0, selects], 'letzter Stand, kein Befehl, kein Sprung auf „Alle Projekte“');
        state([...three(), term]);
        eq([text(view(), 'wb-callout__title'), act('resume') !== null, rowEl('s:' + T).getAttribute('aria-selected')],
          ['Läuft in einem anderen Programm', true, 'true'], 'die Zeile ist zurück: Kasten und Knöpfe wie vorher, weiter gewählt');
        state(three(), { folders: [folder('E:\\Gamma')] });
        rowEl('p:e:\\gamma').fire('click', { detail: 1 });
        state(three());
        eq([view().dataset.view, text(view(), 'wb-callout__title')], ['project', 'Projekt gerade nicht in der Liste'], 'ebenso ein Projekt');
        """);

    [Fact]   // Leertexte nach Fall mit Textknopf, wie die Liste
    public void Leere_Tabellen_nach_Fall_mit_Textknopf() => Check(Three + """
        open();
        config();
        state(three(), { folders: [folder('E:\\Leer')] });
        rowEl('p:e:\\leer').fire('click', { detail: 1 });
        eq([text(view(), 'wb-empty-text'), walk(view(), n => n.tagName === 'TABLE').length],
          ['Noch keine Sitzung in diesem Ordner. „Neue Sitzung“ beginnt die erste.', 0], 'Projekt ohne Sitzung');
        rowEl('p:c:\\projekte\\alpha').fire('click', { detail: 1 });
        onlyActive.fire('click', { detail: 1 });
        state([three()[2]], { folders: [folder('C:\\Projekte\\Alpha')] });
        const empty = one(view(), 'wb-empty-text');
        eq([empty !== undefined, one(empty, 'wb-linkbtn').textContent], [true, '„Nur aktive“ ausschalten'], 'Nur aktive mit Knopf');
        eq(walk(empty, n => n.tagName === 'B').map(n => n.textContent), ['Gerade ist keine Sitzung offen.'], 'Satz wie die Liste');
        one(empty, 'wb-linkbtn').fire('click', { detail: 1 });
        eq([last('central-prefs').onlyActive, onlyActive.getAttribute('aria-checked')], [false, 'false'], 'Knopf schaltet aus');
        rowEl('all').fire('click', { detail: 1 });
        search.value = 'gibtsnicht';
        search.fire('input', {});
        const all = one(view(), 'wb-empty-text');
        eq([walk(all, n => n.tagName === 'B').map(n => n.textContent), one(all, 'wb-linkbtn').textContent],
          [['Keine Sitzung passt zu „gibtsnicht“.'], 'Suche leeren'], 'Übersicht mit Suche');
        eq([all.className.split(' ').includes('wb-empty-text--below'), empty.className.split(' ').includes('wb-empty-text--below')], [true, false],
          'nur der leere Satz der Übersicht trägt den Abstand unter der Handlungszeile (UX-N1)');
        one(all, 'wb-linkbtn').fire('click', { detail: 1 });
        eq([search.value, document.activeElement === search], ['', true], 'Suche leeren');
        """);

    [Fact]   // Wiederholungen der Eingabetaste ohne Wirkung
    public void Gehaltene_Eingabetaste_klappt_nicht_wiederholt() => Check("""
        open();
        config();
        const many = [];
        for (let i = 0; i < 14; i++) many.push(row(G(10 + i), { lastActivity: iso(-3600 - i * 60), title: 'Alt ' + i }));
        state(many);
        const more = walk(view(), n => n.dataset && n.dataset.act === 'show-all')[0];
        eq(text(more, 'wb-btn__label'), 'Alle 14 zeigen', 'Knopf');
        press(more, 'Enter');
        eq(text(more, 'wb-btn__label'), 'Weniger zeigen', 'erster Druck');
        press(more, 'Enter', { repeat: true });
        press(more, 'Enter', { repeat: true });
        eq([text(more, 'wb-btn__label'), walk(view(), n => n.tagName === 'TR').length - 1], ['Weniger zeigen', 14], 'Wiederholungen ohne Wirkung');
        """);

    [Fact]   // Hinweise unter der Liste an Ort und Stelle
    public void Hinweis_zu_claude_agents_behaelt_den_Fokus() => Check(Three + """
        open();
        config();
        state(three(), { agents: 'failed', reading: { done: 0, total: 1, percent: 10 } });
        const retry = one(notes, 'wb-linkbtn');
        const readingText = one(notes, 'wb-reading__text');
        retry.focus();
        host('central-reading', { reading: { done: 0, total: 1, percent: 55 } });
        state(three(), { agents: 'failed', reading: { done: 0, total: 1, percent: 60 } });
        eq([one(notes, 'wb-linkbtn') === retry, document.activeElement === retry, one(notes, 'wb-reading__text') === readingText,
            readingText.textContent, one(notes, 'wb-progress').getAttribute('aria-valuenow')],
          [true, true, true, 'Liest frühere Sitzungen nach … 60 %', '60'], 'Knopf und Fokus bleiben; das Nachlesen wird nachgeführt');
        """);

    [Fact]
    public void Reine_Aufbereitung_nach_den_Reviews() => Check("""
        const many = [];
        for (let i = 0; i < 30; i++) many.push(row(G(10 + i), { lastActivity: iso(-3600 - i * 60) }));
        const base = { loaded: true, sessions: many, folders: [], selected: null, canStart: true, filter: { query: '', period: 'all', onlyActive: false }, now: Date.now() };
        const recent = v => v.groups.find(g => g.title === 'Zuletzt').table;
        eq([recent(buildDetailView('all', base)).rows.length, recent(buildDetailView('all', base)).total], [10, 30], 'nur gezeigte Zeilen (Code K3)');
        eq(recent(buildDetailView('all', { ...base, showAll: new Set(['all:recent']) })).rows.length, 30, 'alle mit „Alle n zeigen“');
        const project = { key: 'p:c:\\x', cwd: 'C:\\x', name: 'x', exists: true, inList: true, sessions: [] };
        const menu = rowMenuItems({ kind: 'project', project }, { canStart: true, latest: null });
        eq(menu.items.map(i => i.id ?? i.kind), ['new', 'continue-last', 'separator', 'reveal', 'separator', 'forget'], 'Folge wie die Detailseite (UX K12)');
        eq(menu.items.find(i => i.id === 'forget').shortcut, 'Delete', 'aria-keyshortcuts für Entf (UX K11)');
        const front = rowMenuItems({ kind: 'session', session: row(G(1), { source: 'cockpit', open: 'inCockpit', state: 'idle', pid: 1 }) }, {});
        eq([front.items[0].hint, front.items[0].shortcut], ['Eingabe', 'Enter'], 'Eingabe');
        eq(sessionCallout(row(G(1), { cwd: null })).text,
          'Die Zentrale kennt den Ordner dieser Sitzung nicht und kann sie deshalb nicht fortsetzen. Eine neue Sitzung beginnst du mit „Ordner öffnen …“.',
          'Kasten „Ordner unbekannt“ (UX W6)');
        const id = f => sessionFacts(row('pid:5', { source: 'cockpit', state: 'ended', pid: 5, ...f }), {}).find(x => x.label === 'Kennung').value;
        eq([id({}), id({ endHint: 'no-conversation' }), id({ attached: true })], ['noch keine', 'keine (kein Gespräch)', 'keine (angehängt)'], 'Kennung');
        eq(sessionFacts(row(G(2), { endedCockpit: true, pid: 77 }), {}).find(x => x.label === 'Quelle').value, 'Cockpit, Prozess 77', 'Quelle mit Prozess');
        eq([logLines('kurz'), logLines('x'.repeat(2000)), logLines('a\nb\nc')], [1, 28, 3], 'Zeilen eines Eintrags ≈ ⌈Länge/72⌉ je Textzeile');
        const cached = [{ key: 'p:c:\\cache', cwd: 'C:\\Cache', name: 'Aus dem Cache', exists: true, inList: true, sessions: [] }];
        eq([buildDetailView('p:c:\\cache', { ...base, projects: cached }).title, buildDetailView('p:c:\\cache', base).kind],
          ['Aus dem Cache', 'all'], 'ein gewähltes Projekt kommt aus ctx.projects (Nachprüfung N1), ohne sie wird selbst gruppiert');
        """);

    [Fact]
    public void Kleine_Befunde_der_Seite() => Check(Three + """
        open();
        config();
        state(three());
        rowEl('s:' + PAST).fire('click', { detail: 1 });
        act('messages').fire('click', { detail: 1 });
        host('central-messages', { sessionId: PAST, error: null, items: [null, { role: 'user', at: null, text: 'Hallo' }, 7] });
        eq(walk(view(), n => n.className === 'wb-log__item wb-log__item--user').length, 1, 'null und andere Werte in items fallen weg (Code K4)');
        rowEl('s:' + WAIT).fire('click', { detail: 1 });
        rowEl('s:' + PAST).fire('click', { detail: 1 });
        eq(act('messages').getAttribute('aria-expanded'), 'false', 'nach einem Wechsel der Auswahl ist das Gelesene weg');
        state(three(), { canStart: false });
        eq([openFolder.getAttribute('aria-disabled'), openFolder.getAttribute('title')], ['true', 'Claude Code wurde nicht gefunden – siehe Voraussetzungen.'],
          'gesperrt mit Grund im Tooltip (Code K5)');
        state(three());
        eq(openFolder.getAttribute('title'), 'Ordner wählen, in dem Claude arbeiten soll – oder einen Ordner auf die Zentrale ziehen', 'frei: alter Tooltip');
        badge.focus();
        state([three()[1], three()[2]]);
        eq([badge.hidden, document.activeElement === refresh], [true, true], 'verschwindet das Abzeichen mit dem Fokus, geht er auf Aktualisieren (UX K8)');
        state(three(), { folders: [folder('C:\\Projekte\\Alpha')] });
        rowEl('p:c:\\projekte\\alpha').fire('click', { detail: 1 });
        act('new').fire('click', { detail: 1 });
        const rows = three();
        rows[0] = { ...rows[0], context: { used: 99000, size: 200000 }, lastActivity: iso(-5) };
        state(rows, { folders: [folder('C:\\Projekte\\Alpha')] });
        eq(text(act('new'), 'wb-btn__label'), 'Startet …', 'eine andere Sitzung des Projekts ändert sich: weiter Startet … (Code K9)');
        state([...rows, row(G(8), { source: 'cockpit', open: 'inCockpit', state: 'working', pid: 9000 })], { folders: [folder('C:\\Projekte\\Alpha')] });
        eq(text(act('new'), 'wb-btn__label'), 'Neue Sitzung', 'eine neue Sitzung im Projekt beendet Startet …');
        const tr = walk(view(), n => n.tagName === 'TR' && one(n, 'wb-link') && one(n, 'wb-link').dataset.goto === 's:' + PAST)[0];
        tr.fire('click', { detail: 1 });
        eq([view().dataset.view, last('central-select')], ['session', { type: 'central-select', scope: 'session', key: PAST }], 'Klick auf die Zeile wählt (UX K5)');
        """);


    [Fact]   // Programmversion am Fuß des Bands
    public void Version_am_Fuss_des_Bands() => Check("""
        open();
        const ver = document.getElementById('central-version');
        eq([ver.hidden, ver.textContent], [true, ''], 'vor dem ersten Stand: leer und verborgen');
        config();
        eq([ver.hidden, ver.textContent], [true, ''], 'config trägt keine Version');
        state([]);
        eq([ver.hidden, ver.textContent], [false, 'Claude Cockpit 1.1.0'], 'Version aus central-state.version');
        state([], { version: '1.2.0' });
        eq([ver.hidden, ver.textContent, document.getElementById('central-version') === ver], [false, 'Claude Cockpit 1.2.0', true],
          'ein neuer Stand schreibt an Ort und Stelle');
        state([], { version: '  1.2.1 ' });
        eq(ver.textContent, 'Claude Cockpit 1.2.1', 'Leerraum am Rand fällt weg');
        for (const bad of ['', '   ', null, 7, { v: 1 }, undefined]) {
          state([], { version: '1.1.0' });
          state([], { version: bad });
          eq([ver.hidden, ver.textContent], [true, ''], 'ohne Version nichts: ' + JSON.stringify(bad));
        }
        onlyAllowed();
        """);

    [Fact]   // vor dem ersten central-state die Platzhalter, auch bei gespeicherter, abweichender Ansicht (6.5, 6.16)
    public void Vor_dem_ersten_Stand_laedt_die_Liste_auch_mit_eigener_Ansicht() => Check(Three + """
        open();
        const tree = () => walk(listEl, n => n.getAttribute && n.getAttribute('role') === 'tree')[0];
        const loadingNow = () => [tree().getAttribute('aria-busy'), one(listEl, 'wb-list-loading').hidden, text(listEl, 'wb-list-status'),
          text(listEl, 'wb-list-empty')];
        const LOADING = ['true', false, 'Sitzungen werden gelesen …', ''];
        eq(loadingNow(), LOADING, 'Ausgang: Platzhalter');
        config({ listMode: 'time', period: '7d', onlyActive: true });
        eq([loadingNow(), view().dataset.view], [LOADING, 'loading'], 'abweichende Ansicht aus config: weiter lädt, kein „Noch keine Sitzungen.“');
        search.value = 'zentrale';
        search.fire('input', {});
        eq(loadingNow(), LOADING, 'Suche vor dem ersten Stand: weiter lädt');
        period.children[0].fire('click', { detail: 1 });
        onlyActive.fire('click', { detail: 1 });
        order.children[0].fire('click', { detail: 1 });
        eq([loadingNow(), count('central-prefs')], [LOADING, 3], 'eigene Wahl vor dem ersten Stand: gesendet, Liste lädt weiter');
        advance(24 * 3600 * 1000);
        eq(loadingNow(), LOADING, 'auch der Takt um Mitternacht zeichnet die Liste nicht vorzeitig');
        state(three());
        eq([tree().getAttribute('aria-busy'), one(listEl, 'wb-list-loading').hidden, text(listEl, 'wb-list-status'),
            items().filter(n => n.dataset.key.startsWith('s:')).map(n => n.dataset.key)],
          ['false', true, '', ['s:' + RUN]], 'erster Stand: Liste mit Suche und Ansicht von eben');
        onlyAllowed();
        """);

    [Fact]   // „Ordner öffnen …“ genau einmal (Fuß, „Alle Projekte“, Willkommen), ohne Claude gar nicht
    public void Ordner_oeffnen_genau_einmal_auch_bei_Doppelklick_und_gehaltener_Taste() => Check(Three + """
        open();
        config();
        state(three());
        const opens = () => count('central-open-folder');
        openFolder.fire('click', { detail: 1 });
        openFolder.fire('click', { detail: 2 });
        eq(opens(), 1, 'Doppelklick am Fuß: einmal');
        press(openFolder, 'Enter', { repeat: true });
        press(openFolder, 'Enter');
        act('open-folder').fire('click', { detail: 1 });
        eq(opens(), 1, 'bis zum nächsten Stand gesperrt – auch die Hauptaktion der Detailseite (eine Sperre, claimStart)');
        state(three());
        press(openFolder, 'Enter');
        press(openFolder, 'Enter', { repeat: true });
        press(openFolder, 'Enter', { repeat: true });
        eq(opens(), 2, 'ein neuer Stand gibt frei; gehaltene Eingabetaste einmal');
        advance(2000);
        eq(view().dataset.view, 'all', 'Alle Projekte');
        act('open-folder').fire('click', { detail: 1 });
        act('open-folder').fire('click', { detail: 2 });
        eq(opens(), 3, 'Hauptaktion „Alle Projekte“: einmal, auch beim Doppelklick');
        advance(2000);
        state([], { folders: [] });
        eq(view().dataset.view, 'welcome', 'Willkommen');
        press(act('open-folder'), 'Enter');
        press(act('open-folder'), 'Enter', { repeat: true });
        act('open-folder').fire('click', { detail: 1 });
        eq(opens(), 4, 'Willkommen: einmal');
        advance(2000);
        state(three(), { canStart: false });
        openFolder.fire('click', { detail: 1 });
        press(openFolder, 'Enter');
        act('open-folder').fire('click', { detail: 1 });
        press(act('open-folder'), 'Enter');
        state([], { folders: [], canStart: false });
        act('open-folder').fire('click', { detail: 1 });
        eq(opens(), 4, 'ohne Claude gar nicht (Fuß, Alle Projekte, Willkommen)');
        state([], { folders: [] });
        openFolder.fire('click', { detail: 1 });
        eq(opens(), 5, 'mit Claude wieder frei');
        eq(sent().filter(m => m.type === 'central-open-folder').map(m => Object.keys(m)), [['type'], ['type'], ['type'], ['type'], ['type']],
          'ohne Felder');
        onlyAllowed();
        """);

    [Fact]   // „Im Explorer zeigen“ schickt central-reveal genau einmal je Druck
    public void Im_Explorer_zeigen_schickt_central_reveal_genau_einmal() => Check(Three + """
        open();
        config();
        state(three(), { folders: [folder('C:\\Projekte\\Alpha')] });
        rowEl('s:' + PAST).fire('click', { detail: 1 });
        let before = sent().length;
        act('reveal').fire('click', { detail: 1 });
        eq(sent().slice(before), [{ type: 'central-reveal', cwd: 'C:\\Projekte\\Alpha' }], 'Sitzung: genau ein central-reveal mit dem Ordner, sonst nichts');
        press(act('reveal'), 'Enter', { repeat: true });
        press(act('reveal'), 'Enter', { repeat: true });
        eq(count('central-reveal'), 1, 'gehaltene Eingabetaste ohne Wirkung');
        press(act('reveal'), 'Enter');
        eq(count('central-reveal'), 2, 'ein neuer Druck: noch einmal');
        rowEl('p:c:\\projekte\\alpha').fire('click', { detail: 1 });
        before = sent().length;
        act('reveal').fire('click', { detail: 1 });
        eq(sent().slice(before), [{ type: 'central-reveal', cwd: 'C:\\Projekte\\Alpha' }], 'Projekt: ebenso');
        const NODIR = G(8);
        state([row(NODIR, { cwd: null, title: 'Ohne Ordner' })]);
        rowEl('s:' + NODIR).fire('click', { detail: 1 });
        const n = count('central-reveal');
        act('reveal').fire('click', { detail: 1 });
        press(act('reveal'), 'Enter');
        eq([count('central-reveal'), act('reveal').getAttribute('aria-disabled')], [n, 'true'], 'ohne Ordner gesperrt: nichts');
        onlyAllowed();
        """);

    [Fact]   // ohne central-artifacts kennt die Seite keinen Eintrag – jeder Link geht als open-link, der Host hält ihn
    public void Artefakt_Link_schickt_nur_open_link_und_zeigt_den_Hinweis_des_Hosts() => CheckWithMarkdown(Three + """
        open({ markdownit });
        config({}, { sidebar: { artifactsInApp: true, tasksMcp: false } });
        state(three());
        rowEl('s:' + WAIT).fire('click', { detail: 1 });
        act('messages').fire('click', { detail: 1 });
        host('central-messages', { sessionId: WAIT, error: null, items: [{ role: 'assistant', at: iso(0),
          text: 'Fertig: [Bericht](https://claude.ai/artifact/abc123) und [Code](https://claude.ai/code/artifact/0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e).' }] });
        const links = walk(view(), n => n.className && n.className.split(' ').includes('md-link'));
        eq(links.length, 2, 'zwei Artefakt-Links');
        let before = sent().length;
        links[0].fire('click', { detail: 1 });
        eq([sent().slice(before), toasts.children.length], [[{ type: 'open-link', uri: 'https://claude.ai/artifact/abc123' }], 0],
          'Klick: genau ein open-link, kein eigener Hinweis');
        before = sent().length;
        press(links[1], 'Enter');
        press(links[1], 'Enter', { repeat: true });
        eq(sent().slice(before), [{ type: 'open-link', uri: 'https://claude.ai/code/artifact/0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e' }],
          'Enter: genau einmal, auch gehalten');
        host('banner', { level: 'info', text: 'Die Zentrale hat noch keine Anzeige claude.ai. Im Bereich „Artefakte“ öffnet „Im Browser öffnen“ das Artefakt im Browser.' });
        const toast = toasts.children[0];
        // Stufe info: die Zeile ohne eigene Rolle; den Live-Bereich trägt der Stapel dauerhaft mit role="status" (Ruling R-FW5).
        eq([toasts.children.length, toast.dataset.level, toast.getAttribute('role'), toasts.getAttribute('role'), text(toast, 'banner__text')],
          [1, 'info', null, 'status', 'Die Zentrale hat noch keine Anzeige claude.ai. Im Bereich „Artefakte“ öffnet „Im Browser öffnen“ das Artefakt im Browser.'], 'der Hinweis des Hosts steht in der Leiste');
        eq([document.getElementById('central-log') !== null, links[0].parentNode !== null], [true, true], 'Nachrichten bleiben offen');
        config({}, { sidebar: { artifactsInApp: false, tasksMcp: false } });
        before = sent().length;
        links[0].fire('click', { detail: 1 });
        eq(sent().slice(before), [{ type: 'open-link', uri: 'https://claude.ai/artifact/abc123' }], 'Anzeige aus: derselbe Weg (der Host öffnet im Browser)');
        onlyAllowed();
        """);

    [Fact]   // „Aktualisieren“, F5 und „Erneut versuchen“ senden je Druck; den Mindestabstand von 10 s hält der Host
    public void Aktualisieren_sendet_je_Druck_den_Abstand_haelt_der_Host() => Check(Three + """
        open();
        config();
        state(three(), { agents: 'failed' });
        docKey('F5', 116);
        docKey('F5', 116);
        docKey('F5', 116, { repeat: true });
        refresh.fire('click', { detail: 1 });
        press(refresh, 'Enter');
        press(refresh, 'Enter', { repeat: true });
        one(notes, 'wb-linkbtn').fire('click', { detail: 1 });
        eq(count('central-refresh'), 5, 'jedes neue Drücken (F5, Knopf, Erneut versuchen), keine Wiederholung');
        eq(sent().filter(m => m.type === 'central-refresh').every(m => Object.keys(m).length === 1), true, 'ohne Felder');
        state(three(), { agents: 'failed' });
        eq([text(notes, 'wb-note__text'), count('central-refresh')],
          ['Sitzungen außerhalb des Cockpits fehlen gerade – die Abfrage bei Claude ist gescheitert.', 5],
          'ein Stand ohne neue Abfrage (Mindestabstand) ändert den Hinweis nicht, die Seite fragt nicht selbst nach');
        onlyAllowed();
        """);

    // ---------- Rahmen auf der Seite ----------

    /// <summary>Cockpits im Rahmen: WAIT und RUN (je nach cols Spalten), OTHER vorn bzw. dahinter, LOOSE gelöst, PAST ruhend.</summary>
    private const string Framed = """
        const WAIT = G(1), RUN = G(2), PAST = G(3), OTHER = G(5), LOOSE = G(6);
        const live = (id, f) => row(id, { source: 'cockpit', open: 'inCockpit', state: 'idle', frame: 'framed', front: false, column: null, ...f });
        const framed = (cols = [], front = null) => [
          live(WAIT, { state: 'waiting', waitingFor: 'permission', pid: 4711, lastActivity: iso(-600), title: 'Kontaktformular absichern' }),
          live(RUN, { state: 'working', pid: 5120, cwd: 'D:\\Beta', lastActivity: iso(-300), title: 'Zentrale bauen' }),
          live(OTHER, { pid: 6100, lastActivity: iso(-900), title: 'Drittes Cockpit' }),
          live(LOOSE, { pid: 6200, frame: 'detached', lastActivity: iso(-1200), title: 'Lose' }),
          row(PAST, { lastActivity: iso(-7200), title: 'Altes Gespräch' }),
        ].map(r => ({ ...r, column: cols.includes(r.sessionId) ? cols.indexOf(r.sessionId) + 1 : null,
          front: cols.length < 2 && r.sessionId === front }));
        const frameOf = (cols, max = 3) => ({ frame: { maxColumns: max, columns: cols } });
        const liveText = () => byId('central-band-live').textContent;
        const acts = () => walk(one(view(), 'wb-actions'), n => n.tagName === 'BUTTON').map(b => b.dataset.act);
        const chips = () => walk(one(view(), 'wb-chips'), n => n.className.split(' ').includes('wb-chip')).map(c => text(c, 'wb-chip__text'));
        const menuEl = () => document.getElementById('central-menu');

        """;

    [Fact]
    public void Rahmen_Klick_auf_Spalte_andere_Sitzung_und_Nebeneinander() => Check(Framed + """
        open();
        config();
        state(framed([WAIT, RUN]), frameOf([WAIT, RUN]));
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        eq([last('central-side-front'), count('central-front')], [{ type: 'central-side-front', sessionId: RUN }, 0],
          'Klick auf eine Spalte: alle Spalten nach vorn, die geklickte zuletzt (F1 a)');
        rowEl('s:' + OTHER).fire('click', { detail: 1 });
        eq(last('central-front'), { type: 'central-front', sessionId: OTHER }, 'Klick auf eine andere laufende Sitzung: nach vorn (beendet beim Host)');
        rowEl('side').fire('click', { detail: 1 });
        eq([count('central-side-front'), last('central-side-front'), view().dataset.view, last('central-select')],
          [2, { type: 'central-side-front' }, 'side', { type: 'central-select', scope: 'side' }],
          'Klick auf „Nebeneinander“: wählt sie (central-select scope side, Zentrale 7c-1, PF-2) und holt alle Spalten');
        press(rowEl('side'), 'Enter');
        press(rowEl('side'), 'Enter', { repeat: true });
        eq([count('central-side-front'), last('central-side-front')], [3, { type: 'central-side-front' }], 'Eingabe auf „Nebeneinander“, ohne Wiederholung');
        press(rowEl('s:' + WAIT), 'Enter');
        eq(last('central-side-front'), { type: 'central-side-front', sessionId: WAIT }, 'Eingabe auf einer Spalte: Fokusspalte');
        const before = sent().length;
        rowEl('s:' + WAIT).focus();
        for (const key of ['ArrowDown', 'ArrowUp', 'Home', 'End', 'ArrowDown']) press(document.activeElement, key);
        eq(sent().slice(before).filter(m => /^central-(front|side|release|reframe)/.test(m.type)).length, 0, 'Pfeile holen nie etwas nach vorn');
        rowEl('s:' + PAST).fire('click', { detail: 1 });
        eq(count('central-front') + count('central-side-front'), 5, 'Klick auf eine ruhende Sitzung: nur die Seite');
        onlyAllowed();
        """);

    [Fact]   // 4.2, 4.5: Strg+Klick und Strg+Leertaste; Auswahl auf „Nebeneinander“ nur nach Strg+Klick; Ansagen nur nach Handlungen
    public void Strg_Klick_und_Strg_Leertaste_mit_Auswahl_und_Ansage() => Check(Framed + """
        open();
        config();
        state(framed([], WAIT), frameOf([]));
        rowEl('s:' + RUN).fire('click', { detail: 1, ctrlKey: true });
        eq([last('central-side-toggle'), count('central-front'), count('central-side-front'), view().dataset.view],
          [{ type: 'central-side-toggle', sessionId: RUN, raise: true }, 0, 0, 'all'], 'Strg+Klick: aufnehmen mit raise; die Auswahl wartet');
        eq(liveText(), '', 'keine Ansage vor dem neuen Stand');
        state(framed([WAIT, RUN]), frameOf([WAIT, RUN]));
        advance(200);
        eq([view().dataset.view, rowEl('side').getAttribute('aria-selected'), liveText()], ['side', 'true', 'Nebeneinander: Spalte 2 von 2.'],
          'das Nebeneinander steht: Auswahl auf „Nebeneinander“, Ansage');
        const space = (k, f = {}) => rowEl(k).fire('keydown', { key: ' ', code: 'Space', ctrlKey: true, altKey: false, shiftKey: false, metaKey: false,
          repeat: false, isComposing: false, ...f });
        space('s:' + WAIT);
        space('s:' + WAIT, { repeat: true });
        space('s:' + WAIT, { repeat: true });
        eq([count('central-side-toggle'), last('central-side-toggle'), count('central-front')],
          [2, { type: 'central-side-toggle', sessionId: WAIT, raise: false }, 0], 'Strg+Leertaste: genau einmal, holt nichts nach vorn');
        state(framed([], RUN), frameOf([]));
        advance(200);
        eq([liveText(), view().dataset.view, view().dataset.key], ['Nebeneinander beendet.', 'session', 's:' + RUN],
          'eine Spalte bleibt: Nebeneinander beendet, die Auswahl geht auf deren Sitzung');
        state(framed([WAIT, RUN]), frameOf([WAIT, RUN]));
        advance(200);
        eq([liveText(), view().dataset.view], ['Nebeneinander beendet.', 'session'], 'ohne Handlung keine Ansage und kein Wechsel der Auswahl');
        state(framed([WAIT, RUN]).concat([live('pid:7000', { pid: 7000, frame: 'detached', title: 'Ohne Kennung' })]), frameOf([WAIT, RUN]));
        rowEl('s:pid:7000').fire('click', { detail: 1, ctrlKey: true });
        eq(last('central-side-toggle'), { type: 'central-side-toggle', pid: 7000, raise: true }, 'Zeile ohne Kennung über pid (R2-1)');
        state(framed([WAIT, RUN]).concat([live('pid:7000', { pid: 7000, frame: 'framed', title: 'Ohne Kennung' })]), frameOf([WAIT, RUN]));
        advance(200);
        eq(liveText(), 'Nebeneinander beendet.', 'kein neuer Text, solange sich das Nebeneinander nicht ändert');
        state(framed([WAIT, RUN]).concat([live('pid:7000', { pid: 7000, column: 3, title: 'Ohne Kennung' })]), frameOf([WAIT, RUN, 'pid:7000']));
        advance(200);
        eq([liveText(), view().dataset.view], ['Nebeneinander: Spalte 3 von 3.', 'side'], 'dritte Spalte');
        state(framed([], WAIT), frameOf([]));
        rowEl('s:' + OTHER).fire('click', { detail: 1, ctrlKey: true });
        state(framed([], OTHER), frameOf([]));
        advance(200);
        eq(liveText(), 'Liegt vorn im Rahmen. Strg+Klick auf eine weitere Sitzung legt sie daneben.', 'allein vorn in den Rahmen');
        state(framed([WAIT, RUN]), frameOf([WAIT, RUN]));
        rowEl('side').fire('click', { detail: 1 });
        rowEl('s:' + WAIT).focus();
        state(framed([], RUN), frameOf([]));
        eq([view().dataset.key, document.activeElement.dataset.key], ['s:' + RUN, 's:' + WAIT],
          'Ende ohne Handlung: die Auswahl folgt, der Fokus bleibt auf seiner Zeile (UX K11)');
        onlyAllowed();
        """);

    [Fact]   // 4.4: Spaltenkarten in Spaltenfolge, Alle nach vorn, beenden, herausnehmen
    public void Detailseite_Nebeneinander_mit_Spaltenkarten() => Check(Framed + """
        open();
        config();
        state(framed([RUN, WAIT]), frameOf([RUN, WAIT]));
        rowEl('side').fire('click', { detail: 1 });
        const v = view();
        eq([v.dataset.view, text(v, 'wb-d__title'), chips(), v.className.includes('wb-d--wide'), text(one(v, 'wb-d__badge'), 'wb-icon')],
          ['side', 'Nebeneinander', ['2 Spalten', 'höchstens 3 im Rahmen'], true, '\uF57C'], 'Kopf, volle Breite');
        const ol = walk(v, n => n.tagName === 'OL')[0];
        eq([ol.getAttribute('aria-label'), ol.dataset.count, ol.children.map(li => li.getAttribute('aria-label'))],
          ['Spalten', '2', ['Spalte 1 von 2: Zentrale bauen, läuft', 'Spalte 2 von 2: Kontaktformular absichern, wartet']], 'Karten in Spaltenfolge');
        const card = ol.children[1];
        eq([text(card, 'wb-col__n'), one(card, 'wb-col__n').getAttribute('aria-hidden'), text(card, 'wb-col__title'), text(card, 'wb-chip__text'),
            walk(card, n => n.tagName === 'BUTTON').map(b => [b.dataset.act, b.getAttribute('aria-label') ?? text(b, 'wb-btn__label')])],
          ['2', 'true', 'Kontaktformular absichern', 'Wartet seit 11:50', [['front', 'Cockpit nach vorn'], ['side-remove', 'Aus dem Nebeneinander nehmen']]],
          'Karte: Ziffer, Titel, Zustand, Knöpfe');
        const h2 = walk(card, n => n.tagName === 'H2')[0];
        eq([h2.className, h2.id, walk(card, n => n.tagName === 'BUTTON').map(b => b.getAttribute('aria-describedby')),
            walk(card, n => n.dataset && n.dataset.act === 'front')[0].getAttribute('title'), walk(v, n => n.tagName === 'H3').length],
          ['wb-col__title', 'central-col-2', ['central-col-2', 'central-col-2'], 'Holt alle Spalten nach vorn, diese zuletzt', 0],
          'Kartentitel als h2, beide Knöpfe beschrieben, Tooltip des Kartenknopfs (UX K5)');
        eq([acts(), act('side-front').className.includes('wb-btn--primary'), label(act('side-front')), label(act('side-end'))],
          [['side-front', 'side-end'], true, 'Alle nach vorn', 'Nebeneinander beenden'], 'Aktionen');
        eq(text(v, 'wb-hint'), 'Weitere Sitzung dazunehmen: Strg+Klick oder Strg+Leertaste in der Liste. Ein Klick auf eine andere laufende Sitzung beendet das Nebeneinander.',
          'Satz nach F1');
        act('side-front').fire('click', { detail: 1 });
        eq(last('central-side-front'), { type: 'central-side-front' }, 'Alle nach vorn');
        walk(card, n => n.dataset && n.dataset.act === 'front')[0].fire('click', { detail: 1 });
        eq(last('central-side-front'), { type: 'central-side-front', sessionId: WAIT }, 'Cockpit nach vorn der Karte: diese zuletzt');
        walk(card, n => n.dataset && n.dataset.act === 'side-remove')[0].fire('click', { detail: 1 });
        eq(last('central-side-toggle'), { type: 'central-side-toggle', sessionId: WAIT, raise: false }, 'Aus dem Nebeneinander nehmen');
        act('side-end').fire('click', { detail: 1 });
        press(act('side-end'), 'Enter', { repeat: true });
        eq([count('central-side-end'), last('central-side-end')], [1, { type: 'central-side-end' }], 'Nebeneinander beenden über onPress');
        state(framed([], RUN), frameOf([]));
        advance(200);
        eq([view().dataset.key, liveText()], ['s:' + RUN, 'Nebeneinander beendet.'], 'danach die Sitzung, die vorn liegt, und die Ansage');
        onlyAllowed();
        """);

    [Fact]   // 4.3: Lage-Chip und Aktionen je Lage, „Nebeneinander“ mit Pfeil und dem Menü „Nebeneinander mit“
    public void Detailseite_einer_Sitzung_im_Rahmen() => Check(Framed + """
        open();
        config();
        state(framed([], WAIT), frameOf([]));
        rowEl('s:' + WAIT).fire('click', { detail: 1 });
        eq([chips(), acts(), act('front').getAttribute('title')],
          [['Wartet seit 11:50', 'Im Cockpit', 'Vorn im Rahmen'], ['front', 'side', 'release', 'reveal', 'copy'], 'Holt das Cockpit im Rahmen nach vorn'],
          'vorn im Rahmen: Chip und Aktionen');
        const side = act('side');
        eq([side.getAttribute('aria-haspopup'), side.getAttribute('aria-expanded'), label(side), walk(side, n => n.className.includes('wb-btn__chev')).length],
          ['menu', 'false', 'Nebeneinander', 1], 'Knopf „Nebeneinander“ mit Pfeil');
        eq(act('release').getAttribute('title'), 'Aus dem Rahmen lösen – das Cockpit kehrt an seine Lage davor zurück', 'Tooltip Lösen');
        act('release').fire('click', { detail: 1 });
        eq(last('central-release'), { type: 'central-release', sessionId: WAIT }, 'Lösen');
        side.fire('click', { detail: 1 });
        eq(walk(menuEl(), n => n.className === 'context-menu__heading').map(n => n.textContent), ['Nebeneinander mit'], 'Kopf des Menüs (der Fuß ist ein Hinweis)');
        const entries = walk(menuEl(), n => n.getAttribute('role') === 'menuitem');
        eq(entries.map(n => [text(n, 'context-menu__label'), text(n, 'context-menu__key'), text(n, 'context-menu__symbol').charCodeAt(0).toString(16)]),
          [['Zentrale bauen', 'Beta', 'e895'], ['Drittes Cockpit', 'Alpha', 'e708'], ['Lose', 'Alpha', 'e708']],
          'andere offene Cockpits mit Zustandssymbol: läuft, dann ruhig nach Zeit; Projekt rechts (UX K2)');
        eq([menuEl().getAttribute('aria-label'), text(menuEl(), 'context-menu__note')],
          ['Nebeneinander mit', 'Weitere Sitzungen: Strg+Klick oder Strg+Leertaste in der Liste'], 'Name des Menüs und Fuß (UX K3, K7, N3)');
        entries[0].fire('click', { detail: 1 });
        eq([last('central-side-with'), count('central-reframe'), count('central-side-toggle')],
          [{ type: 'central-side-with', sessionId: WAIT, withSessionId: RUN }, 0, 0], 'genau eine Nachricht central-side-with (R6-1)');
        state(framed([WAIT, RUN]), frameOf([WAIT, RUN]));
        advance(200);
        eq([view().dataset.view, liveText()], ['side', 'Nebeneinander: Spalte 1 von 2.'], 'danach Auswahl „Nebeneinander“ wie nach Strg+Klick (R6-1a)');
        state(framed([], WAIT), frameOf([]));
        rowEl('s:' + LOOSE).fire('click', { detail: 1 });
        eq([chips()[2], acts(), act('front').getAttribute('title')], ['Gelöst', ['front', 'reframe', 'side', 'reveal', 'copy'], 'Holt das Cockpit nach vorn, wo es liegt'],
          'gelöst');
        eq(act('reframe').getAttribute('title'), 'Legt das Cockpit wieder in den Rahmen der Zentrale', 'Tooltip In den Rahmen');
        act('reframe').fire('click', { detail: 1 });
        eq(last('central-reframe'), { type: 'central-reframe', sessionId: LOOSE }, 'In den Rahmen');
        act('side').fire('click', { detail: 1 });
        walk(menuEl(), n => n.getAttribute('role') === 'menuitem').find(n => text(n, 'context-menu__label') === 'Kontaktformular absichern').fire('click', { detail: 1 });
        eq([last('central-side-with'), count('central-reframe')], [{ type: 'central-side-with', sessionId: LOOSE, withSessionId: WAIT }, 1],
          'nicht vorn: dieselbe eine Nachricht, kein In den Rahmen (R6-1)');
        rowEl('s:' + PAST).fire('click', { detail: 1 });
        eq(acts(), ['resume', 'side', 'reveal', 'copy'], 'ruhend: Fortsetzen und Nebeneinander');
        act('side').fire('click', { detail: 1 });
        walk(menuEl(), n => n.getAttribute('role') === 'menuitem').find(n => text(n, 'context-menu__label') === 'Kontaktformular absichern').fire('click', { detail: 1 });
        eq([last('central-side-with'), label(act('side'))], [{ type: 'central-side-with', sessionId: PAST, withSessionId: WAIT }, 'Startet …'],
          'ruhend: dieselbe Nachricht, „Startet …“');
        advance(6000);
        eq(label(act('side')), 'Startet …', 'bis zur Antwort, länger als 5 s (R6-7)');
        state(framed([WAIT]).map(r => r.sessionId === PAST ? { ...r, source: 'cockpit', open: 'inCockpit', state: 'working', pid: 7100, frame: 'framed', column: 1 }
          : r.sessionId === WAIT ? { ...r, column: 2 } : r), frameOf([PAST, WAIT]));
        advance(200);
        eq([view().dataset.view, liveText()], ['side', 'Nebeneinander: Spalte 1 von 2.'], 'gestartet in Spalte 1, danach „Nebeneinander“');
        state(framed([WAIT, RUN]), frameOf([WAIT, RUN]));
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        eq([chips()[2], acts(), act('front').getAttribute('title')],
          ['Nebeneinander, Spalte 2 von 2', ['front', 'side-remove', 'release', 'reveal', 'copy'], 'Holt alle Spalten nach vorn, diese zuletzt'], 'Spalte');
        act('front').fire('click', { detail: 1 });
        eq(last('central-side-front'), { type: 'central-side-front', sessionId: RUN }, 'Cockpit nach vorn einer Spalte');
        rowEl('s:' + OTHER).fire('click', { detail: 1 });
        eq([acts(), label(act('side-add'))], [['front', 'side-add', 'release', 'reveal', 'copy'], 'Zum Nebeneinander hinzufügen'], 'besteht ein Nebeneinander');
        act('side-add').fire('click', { detail: 1 });
        eq(last('central-side-toggle'), { type: 'central-side-toggle', sessionId: OTHER, raise: false }, 'hinzufügen');
        state(framed([WAIT, RUN]), frameOf([WAIT, RUN], 2));
        eq([act('side-add').getAttribute('aria-disabled'), act('side-add').getAttribute('title')],
          ['true', 'Mehr passt nicht nebeneinander – höchstens 2 Spalten im Rahmen.'], 'voll: gesperrt mit dem Satz des Hinweises (UX N4)');
        state([live(WAIT, { pid: 4711, front: true, title: 'Allein' })], frameOf([]));
        rowEl('s:' + WAIT).fire('click', { detail: 1 });
        eq([act('side').getAttribute('aria-disabled'), act('side').getAttribute('title')],
          ['true', 'Kein anderes Cockpit offen – ruhende Sitzungen mit Strg+Klick in der Liste dazunehmen.'], 'kein anderes Cockpit');
        state(framed([], WAIT), frameOf([], 1));
        rowEl('s:' + WAIT).fire('click', { detail: 1 });
        eq([act('side').getAttribute('aria-disabled'), act('side').getAttribute('title')], ['true', 'Der Rahmen ist zu schmal für ein Nebeneinander.'],
          'zu schmal (K-3)');
        onlyAllowed();
        """);

    [Fact]   // 4.6: Kontextmenü mit menuitemcheckbox „Nebeneinander“, „Lösen“ bzw. „In den Rahmen“, Zeile „Nebeneinander“
    public void Kontextmenue_mit_Nebeneinander_und_Rahmen() => Check(Framed + """
        const NO = { maxColumns: 3, columns: [] };
        const ctx = (frame = NO, sessions = []) => ({ canStart: true, latest: null, frame, sessions });
        const s = (f, c = ctx()) => rowMenuItems({ kind: 'session', session: row(G(1), { source: 'cockpit', open: 'inCockpit', state: 'idle', pid: 1, ...f }) }, c);
        const ids = m => m.items.map(i => i.id ?? i.kind);
        const sideOf = m => { const i = m.items.find(x => x.id === 'side-toggle'); return [i.kind, i.label, i.checked, i.hint, i.shortcut, i.disabled, i.title]; };
        eq(ids(s({ frame: 'framed', front: true })), ['front', 'separator', 'side-toggle', 'release', 'separator', 'reveal', 'copy'], 'im Rahmen');
        eq(sideOf(s({ frame: 'framed', front: true })), ['check', 'Nebeneinander', false, 'Strg+Leertaste', 'Control+Space', false, ''], 'menuitemcheckbox, aus');
        const member = s({ frame: 'framed', column: 1 }, ctx({ maxColumns: 3, columns: [G(1), G(2)] }));
        eq([ids(member), sideOf(member)[2]], [['front', 'separator', 'side-toggle', 'release', 'separator', 'reveal', 'copy'], true], 'Spalte: Haken');
        eq(ids(s({ frame: 'detached' })), ['front', 'separator', 'side-toggle', 'reframe', 'separator', 'reveal', 'copy'], 'gelöst: In den Rahmen');
        eq(ids(s({ frame: 'none' })), ['front', 'separator', 'side-toggle', 'separator', 'reveal', 'copy'], 'nie im Rahmen: ohne Lösen');
        const col = (id, n) => row(id, { source: 'cockpit', open: 'inCockpit', state: 'idle', pid: 70 + n, frame: 'framed', column: n });
        const full = s({ frame: 'framed' }, ctx({ maxColumns: 2, columns: [G(7), G(8)] }, [col(G(7), 1), col(G(8), 2)]));
        eq(sideOf(s({ frame: 'framed' }, ctx({ maxColumns: 2, columns: [G(7), G(8)] }))).slice(5), [false, ''],
          'Spalten ohne Zeilen: kein Nebeneinander (K-5)');
        eq(sideOf(s({ frame: 'framed' }, ctx({ maxColumns: 1, columns: [] }))).slice(5), [true, 'Der Rahmen ist zu schmal für ein Nebeneinander.'],
          'zu schmal (K-3)');
        eq(sideOf(full).slice(5), [true, 'Mehr passt nicht nebeneinander – höchstens 2 Spalten im Rahmen.'], 'voll: gesperrt');
        const other = (f, c = ctx()) => rowMenuItems({ kind: 'session', session: row(G(3), f) }, c);
        eq([ids(other({})), sideOf(other({})).slice(2, 7)], [['resume', 'separator', 'side-toggle', 'separator', 'reveal', 'copy'],
          [false, 'Strg+Leertaste', 'Control+Space', false, '']], 'ruhend: Nebeneinander setzt fort');
        eq(sideOf(other({ source: 'terminal', open: 'elsewhere', state: 'idle' })).slice(5),
          [true, 'Diese Sitzung läuft in einem anderen Programm – nebeneinander geht nur mit Cockpits.'], 'Terminal: gesperrt, Satz aus 4.8 (UX K6)');
        eq(sideOf(other({ source: 'background', open: 'backgroundRunning', state: 'working', backgroundId: 'a1' })).slice(5),
          [true, 'Eine Hintergrund-Sitzung kommt erst nach „Anhängen“ ins Nebeneinander.'], 'Hintergrund: gesperrt');
        eq(sideOf(other({ cwd: null })).slice(5), [true, 'Ordner unbekannt – diese Sitzung kann nicht nebeneinander liegen.'], 'ohne Ordner: gesperrt (4.8)');
        eq(rowMenuItems({ kind: 'side' }, ctx()).items.map(i => [i.id, i.label, i.hint ?? '', i.shortcut ?? '']),
          [['side-front', 'Alle nach vorn', 'Eingabe', 'Enter'], ['side-end', 'Nebeneinander beenden', '', '']], 'Zeile „Nebeneinander“');
        open();
        config();
        state(framed([], WAIT), frameOf([]));
        rowEl('s:' + RUN).focus();
        press(rowEl('s:' + RUN), 'ContextMenu');
        const check = walk(menuEl(), n => n.getAttribute('role') === 'menuitemcheckbox')[0];
        eq([text(check, 'context-menu__label'), check.getAttribute('aria-checked'), check.getAttribute('aria-keyshortcuts'), text(check, 'context-menu__key')],
          ['Nebeneinander', 'false', 'Control+Space', 'Strg+Leertaste'], 'im Menü ein menuitemcheckbox');
        check.fire('click', { detail: 1 });
        eq([last('central-side-toggle'), count('central-front')], [{ type: 'central-side-toggle', sessionId: RUN, raise: false }, 0], 'Menü: ordnet um, holt nichts nach vorn');
        onlyAllowed();
        """);

    [Fact]   // Warten endet nur mit scope „frame“, „Startet …“ mit jedem Hinweis und nur mit der eigenen Antwort
    public void Warten_endet_mit_scope_frame_Startet_mit_jedem_Hinweis() => Check(Framed + """
        open();
        config();
        state(framed([], WAIT), frameOf([]));
        rowEl('s:' + RUN).fire('click', { detail: 1, ctrlKey: true });
        host('banner', { level: 'info', text: 'Mehr passt nicht nebeneinander – höchstens 2 Spalten im Rahmen.' });
        state(framed([WAIT, RUN]), frameOf([WAIT, RUN]));
        advance(200);
        eq([liveText(), view().dataset.view], ['Nebeneinander: Spalte 2 von 2.', 'side'],
          'ein Hinweis ohne scope beendet das Warten nicht – auch nicht mit dem Text eines Rahmenhinweises (R6-12)');
        rowEl('s:' + OTHER).fire('click', { detail: 1, ctrlKey: true });
        host('banner', { level: 'info', text: 'Irgendein Satz.', scope: 'frame' });
        state(framed([WAIT, RUN, OTHER]), frameOf([WAIT, RUN, OTHER]));
        advance(200);
        eq(liveText(), 'Nebeneinander: Spalte 2 von 2.', 'scope „frame“ beendet das Warten: keine neue Ansage (sonst „Spalte 3 von 3.“)');
        // „Startet …“ endet mit jedem Hinweis (R12-5), auch ohne scope
        state(framed([], WAIT), frameOf([]));
        rowEl('s:' + PAST).fire('click', { detail: 1 });
        act('side').fire('click', { detail: 1 });
        walk(menuEl(), n => n.getAttribute('role') === 'menuitem')[0].fire('click', { detail: 1 });
        eq(label(act('side')), 'Startet …', 'ruhend: Startet …');
        host('banner', { level: 'warn', text: 'Claude Code wurde nicht gefunden – siehe Voraussetzungen.' });
        eq(label(act('side')), 'Nebeneinander', 'ein Hinweis ohne scope beendet „Startet …“ (R12-5)');
        // Code N-4: eine zweite Handlung nimmt „Startet …“ und die Auswahl des laufenden Starts nicht weg
        act('side').fire('click', { detail: 1 });
        walk(menuEl(), n => n.getAttribute('role') === 'menuitem')[0].fire('click', { detail: 1 });
        rowEl('s:' + RUN).fire('keydown', { key: ' ', code: 'Space', ctrlKey: true, altKey: false, shiftKey: false, metaKey: false, repeat: false,
          isComposing: false });
        state(framed([WAIT, RUN]), frameOf([WAIT, RUN]));
        advance(200);
        eq([liveText(), label(act('side-add')), view().dataset.key], ['Nebeneinander: Spalte 2 von 2.', 'Startet …', 's:' + PAST],
          'die zweite Handlung ist beantwortet, „Startet …“ des Starts bleibt');
        state(framed([WAIT, RUN]).map(r => r.sessionId === PAST ? { ...r, source: 'cockpit', open: 'inCockpit', state: 'working', pid: 7100,
          frame: 'framed', column: 3 } : r), frameOf([WAIT, RUN, PAST]));
        advance(200);
        eq([liveText(), view().dataset.view], ['Nebeneinander: Spalte 3 von 3.', 'side'], 'dann der Start: Ansage und Auswahl „Nebeneinander“');
        onlyAllowed();
        """);

    [Fact]   // nach Lösen, In den Rahmen, Hinzufügen und Herausnehmen geht der Fokus auf das Gegenstück, nicht auf die Seite
    public void Fokus_geht_auf_das_Gegenstueck() => Check(Framed + """
        open();
        config();
        state(framed([], WAIT), frameOf([]));
        rowEl('s:' + WAIT).fire('click', { detail: 1 });
        act('release').focus();
        act('release').fire('click', { detail: 1 });
        state(framed([], null).map(r => r.sessionId === WAIT ? { ...r, frame: 'detached' } : r), frameOf([]));
        eq(document.activeElement.dataset.act, 'reframe', 'nach Lösen: In den Rahmen');
        act('reframe').fire('click', { detail: 1 });
        state(framed([], WAIT), frameOf([]));
        eq(document.activeElement.dataset.act, 'release', 'nach In den Rahmen: Lösen');
        state(framed([WAIT, RUN]), frameOf([WAIT, RUN]));
        rowEl('s:' + OTHER).fire('click', { detail: 1 });
        act('side-add').focus();
        act('side-add').fire('click', { detail: 1 });
        state(framed([WAIT, RUN, OTHER]), frameOf([WAIT, RUN, OTHER]));
        eq(document.activeElement.dataset.act, 'side-remove', 'nach Hinzufügen: Aus dem Nebeneinander nehmen');
        act('side-remove').fire('click', { detail: 1 });
        state(framed([WAIT, RUN]), frameOf([WAIT, RUN]));
        eq(document.activeElement.dataset.act, 'side-add', 'nach Herausnehmen: Zum Nebeneinander hinzufügen');
        onlyAllowed();
        """);

    [Fact]
    public void Rahmenflaeche_gebuendelt_und_nur_bei_Aenderung() => Check("""
        pane.rect = { left: 389, top: 118.4, right: 1898, bottom: 1040, width: 1509, height: 921.6 };
        open();
        eq(count('central-frame-bounds'), 0, 'erst im nächsten Bild');
        nextFrame();
        eq(last('central-frame-bounds'), { type: 'central-frame-bounds', x: 389, y: 118, width: 1509, height: 922 }, 'Spalte 2 des Panels in CSS-Pixeln');
        resize();
        resize();
        nextFrame();
        eq(count('central-frame-bounds'), 1, 'unverändert: keine Meldung');
        pane.rect = { left: 389, top: 160, right: 1400, bottom: 900, width: 1011, height: 740 };
        resize();
        win.fire('resize');
        resize();
        nextFrame();
        eq([count('central-frame-bounds'), last('central-frame-bounds')], [2, { type: 'central-frame-bounds', x: 389, y: 160, width: 1011, height: 740 }],
          'mehrere Anlässe, eine Meldung je Bild');
        pane.rect = null;
        resize();
        nextFrame();
        eq(count('central-frame-bounds'), 2, 'ohne Fläche keine Meldung');
        onlyAllowed();
        """);

    [Fact]
    public void Laeufe_in_der_Liste_und_Kontextmenues_von_Lauf_und_Kopf() => Check(Three + TasksRig + """
        const RUNNING = G(5), GONE = G(6);
        const trun = (id, f = {}) => ({ sessionId: id, taskId: 'c0000001', runId: 'r-' + id.slice(-2), name: 'Nachtbericht', folder: ALPHA,
          started: iso(-5400), ended: iso(-5300), state: 'done', costUsd: 0.1, seen: true, ...f });
        const TK = 't:c:\\projekte\\alpha';
        const menuEl = () => document.getElementById('central-menu');
        const entries = () => walk(menuEl(), n => n.getAttribute('role') === 'menuitem' || n.getAttribute('role') === 'separator')
          .map(n => n.getAttribute('role') === 'separator' ? 'sep' : [text(n, 'context-menu__label'), n.getAttribute('aria-disabled'), n.getAttribute('title')]);
        const choose = name => walk(menuEl(), n => n.getAttribute('role') === 'menuitem').find(n => text(n, 'context-menu__label') === name)
          .fire('click', { detail: 1 });
        const menuAt = key => { rowEl(key).focus(); press(rowEl(key), 'ContextMenu'); return entries(); };
        const shut = () => press(document.activeElement, 'Escape');
        open();
        config();
        tstate([ttask('c0000001', { name: 'Nachtbericht' })]);
        state(three());
        eq([items().some(n => n.dataset.key.startsWith('t:')), rowEl('s:' + PAST) !== null], [false, true],
          'vor der ersten central-task-runs: keine Gruppe, die Sitzung wie bisher');
        host('central-task-runs', { runs: [trun(PAST), trun(RUNNING, { state: 'running', ended: null, seen: false, started: iso(-60) }),
          trun(GONE, { taskId: 'weg', runId: 'r-x', started: iso(-9000), ended: iso(-8900) })], error: null });
        eq([rowEl('s:' + PAST), rowEl(TK) !== null, rowEl(TK).getAttribute('aria-expanded')], [null, true, 'false'],
          'central-task-runs erneuert die Liste: die Sitzung des Laufs steht in der Gruppe');
        state(three());
        eq([rowEl('s:' + PAST), rowEl(TK) !== null], [null, true], 'ein neuer central-state behält die Läufe');
        eq(menuAt(TK), [['Aufklappen', null, null]], 'Kopf zu: „Aufklappen“');
        eq(walk(menuEl(), n => n.getAttribute('role') === 'menuitem')[0].getAttribute('aria-keyshortcuts'), 'Space', 'Taste genannt');
        choose('Aufklappen');
        eq([rowEl(TK).getAttribute('aria-expanded'), rowEl('r:' + PAST) !== null], ['true', true], 'das Menü klappt auf');
        eq(menuAt(TK), [['Zuklappen', null, null]], 'Kopf auf: „Zuklappen“');
        choose('Zuklappen');
        eq(rowEl(TK).getAttribute('aria-expanded'), 'false', 'das Menü klappt zu');
        rowEl(TK).fire('click', { detail: 1 });
        eq(menuAt('r:' + PAST), [['Im Gespräch fortsetzen', null, null], ['Zur Aufgabe', null, null], 'sep', ['Kennung kopieren', null, null]],
          'Lauf: Fortsetzen, Zur Aufgabe, Trenner, Kennung kopieren');
        choose('Im Gespräch fortsetzen');
        eq([last('central-resume'), count('central-front')], [{ type: 'central-resume', sessionId: PAST }, 0], 'fortsetzen über central-resume');
        menuAt('r:' + PAST);
        choose('Kennung kopieren');
        eq(last('central-copy-id'), { type: 'central-copy-id', sessionId: PAST }, 'Kennung kopieren');
        eq(menuAt('r:' + RUNNING)[0], ['Im Gespräch fortsetzen', 'true', 'Der Lauf ist noch nicht zu Ende.'], 'laufend: gesperrt mit Grund');
        shut();
        eq(menuAt('r:' + GONE)[1], ['Zur Aufgabe', 'true', 'Die Aufgabe gibt es nicht mehr.'], 'Aufgabe gelöscht: „Zur Aufgabe“ gesperrt');
        shut();
        state(three().map(r => r.sessionId === PAST ? { ...r, source: 'cockpit', open: 'inCockpit', state: 'idle', pid: 7100 } : r));
        eq([rowEl('s:' + PAST), rowEl('r:' + PAST) !== null], [null, true], 'fortgesetzt: bleibt in der Gruppe');
        const front = menuAt('r:' + PAST);
        eq(front[0], ['Cockpit nach vorn', null, null], 'im Cockpit offen: „Cockpit nach vorn“');
        choose('Cockpit nach vorn');
        eq(last('central-front'), { type: 'central-front', sessionId: PAST }, 'holt das Cockpit nach vorn');
        menuAt('r:' + PAST);
        choose('Zur Aufgabe');
        eq(byId('central-tab-tasks').getAttribute('aria-selected'), 'true', '„Zur Aufgabe“ wechselt in den Bereich „Aufgaben“');
        onlyAllowed();
        """);

    [Fact]
    public void Quelltext_der_Zentrale_ohne_innerHTML_und_scrollIntoView()
    {
        var files = Directory.GetFiles(JsModule.Root, "central-*.js");
        Assert.Contains(files, f => Path.GetFileName(f) == "central-page.js");
        Assert.Contains(files, f => Path.GetFileName(f) == "central-detail.js");
        Assert.Contains(files, f => Path.GetFileName(f) == "central-start.js");
        foreach (var file in files)
        {
            var code = Regex.Replace(File.ReadAllText(file), @"^\s*//[^\n]*", "", RegexOptions.Multiline);
            code = Regex.Replace(code, @"/\*.*?\*/", "", RegexOptions.Singleline);
            Assert.DoesNotMatch(@"innerHTML|outerHTML|insertAdjacentHTML|scrollIntoView|document\.write|\beval\(|new Function", code);
            Assert.DoesNotMatch(@"#[0-9a-fA-F]{6}\b|\brgba?\(", code);   // Farben nur in tokens.css
        }
    }

    private const string EnglishQuery = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";

    /// <summary>Wie Check, aber mit der Sprache en.</summary>
    private static void CheckEn(string body) =>
        JsModule.LoadWithQuery(EnglishQuery, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-page.js", "central-detail.js", "bridge.js")
            .Check(AgentWindowDom.FakeDom + CentralDom.Build + CentralDom.Rig + body);

    [Fact]   // Laden, „Alle Projekte“, Sitzungsseite, Willkommen – ohne deutsche Zeichen
    public void Detailseite_englisch() => CheckEn(Three + """
        const de = t => /[äöüÄÖÜß„“]/.test(String(t));
        open();
        eq([view().dataset.view, text(view(), 'wb-d__title'), text(view(), 'wb-hint')], ['loading', 'All projects', 'Reading sessions…'], 'lädt');
        config();
        state(three(), { folders: [folder('C:\\Projekte\\Alpha', { branch: 'main' })] });
        eq(walk(view(), n => n.tagName === 'H2').map(h => text(h, 'wb-h2__text')), ['Waiting for you', 'Running', 'Recent'], 'Abschnitte');
        eq(walk(view(), n => n.className === 'wb-chip').map(c => text(c, 'wb-chip__text')), ['2 projects', '3 sessions in total'], 'Chips');
        eq(walk(view(), n => n.tagName === 'TH').map(h => h.textContent).slice(0, 5), ['State', 'Session', 'Project', 'Last', 'Context'], 'Spaltenköpfe');
        eq(act('open-folder').textContent.includes('Open folder…'), true, 'Ordner öffnen');
        rowEl('s:' + WAIT).fire('click', { detail: 1 });
        eq(walk(view(), n => n.tagName === 'DT').map(d => d.textContent), ['Folder', 'Branch', 'Last active', 'ID', 'Source'], 'Fakten');
        eq(text(view(), 'wb-disc__text'), 'Latest messages', 'Letzte Nachrichten');
        eq(walk(view(), n => n.getAttribute && n.getAttribute('role') === 'group').map(n => n.getAttribute('aria-label')), ['Figures'], 'Kennzahlen');
        const labels = walk(view(), n => n.tagName === 'BUTTON').map(b => b.textContent);
        eq(labels.some(l => l.includes('Bring Cockpit to front')), true, 'Cockpit nach vorn');
        eq(walk(view(), () => true).map(n => n.textContent ?? '').filter(de), [], 'Seite ohne deutsches Zeichen');
        rowEl('all').fire('click', { detail: 1 });
        state([], { folders: [] });
        eq([view().dataset.view, text(view(), 'wb-empty__title')], ['welcome', 'Welcome to the Hub'], 'nichts da: Willkommen');
        onlyAllowed();
        """);
}
