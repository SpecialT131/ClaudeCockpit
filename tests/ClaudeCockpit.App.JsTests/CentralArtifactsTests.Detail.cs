// CentralArtifactsTests.Detail.cs – Tests des Bereichs „Artefakte“ der Zentrale, Teil Detail, Öffnen, Kontextmenü und Tasten
// Zweck: prüft im Schein-DOM, wie der Host den Bereich bedient: Detail, Öffnen (Anzeige aus open-link mit dem Link, an nur artifact-open-browser { key } über den
//        ausdrücklichen Knopf und den Eintrag im Menü; Eingabe und Doppelklick dann nur Fokus; gehaltene Eingabe einmal; Doppelklick
//        an der Zeile des ersten Drucks), „Link kopieren“ mit „Kopiert“ 2 s und Strg+C in der Liste, „Zur Sitzung“ (wählt links,
//        Bereich „Sitzungen“, nie central-front, leert nur den Suchtext), gewählter Bezug, Kontextmenü samt Halten der
//        Anordnung bei offenem Menü und die Tasten aus 10 (Esc im Detail, Sortierung mit Pos1 und Ende).
//        Esc und ↓ im Suchfeld prüft schon Suche_markiert_mit_mark_Esc_und_Pfeil.
//        Zeitzone der Engine Europe/Berlin; die Uhr steht am Mittwoch, 21.10.2026, 12:10 Ortszeit.
//        Wechsel des Artefakts rollt an den Anfang, Fokus auf „Im Browser öffnen“ sichtbar und im Bild,
//        auch gesperrt, Bezugszahl wie die Zeile bei einer Tabelle, „Kopiert“ mit fester Breite und eigener Ansage, neuer Satz, Link mit Bruchstellen, Projekt mit Symbol, unbekannte Sitzung mit Grund.
// Stand: 2026-12-08
namespace ClaudeCockpit.App.JsTests;

public sealed partial class CentralArtifactsTests
{
    private static void CheckDetail(string body) => Check(DetailRig + body);

    /// <summary>Helfer für Detail, Tabellen, Menü und Anzeige claude.ai (nach Rig).</summary>
    private const string DetailRig = """
        const dbtn = a => walk(adetail, n => n.tagName === 'BUTTON' && n.dataset.act === a)[0] ?? null;
        const dacts = () => walk(adetail, n => n.tagName === 'BUTTON' && !!n.dataset.act && n.closest('.wb-actions') !== null).map(b => b.dataset.act);
        const dlabel = a => { const b = dbtn(a); return b ? text(b, 'wb-btn__label') : null; };
        const dregion = () => walk(adetail, n => n.getAttribute('role') === 'region')[0] ?? null;
        const dchips = () => walk(adetail, n => n.className.split(' ').includes('wb-chip__text')).map(n => n.textContent);
        const dfacts = () => { const dl = walk(adetail, n => n.tagName === 'DL')[0] ?? null; return dl ? dl.children.map(c => c.textContent) : null; };
        const dh = tag => walk(adetail, n => n.tagName === tag).map(n => n.textContent);
        const dtables = () => walk(adetail, n => n.tagName === 'TABLE');
        const plain = s => s.replace(/[\uE000-\uF8FF]/g, '');
        const trs = t => walk(t, n => n.tagName === 'TR' && !!n.parentNode && n.parentNode.tagName === 'TBODY');
        const cells = tr => tr.children.map(c => plain(c.textContent));
        const heads = t => walk(t, n => n.tagName === 'TH').map(n => n.textContent);
        const marked = () => { const out = []; for (const t of dtables()) for (const tr of trs(t)) if (tr.getAttribute('aria-current') === 'true') out.push(tr); return out; };
        const menuEl = () => byId('central-artifacts-menu');
        const mitems = () => (menuEl() ? walk(menuEl(), n => (n.getAttribute('role') ?? '').startsWith('menuitem')) : []);
        const mlabels = () => mitems().map(n => [text(n, 'context-menu__label'), n.getAttribute('aria-disabled') === 'true', text(n, 'context-menu__key')]);
        const mchoose = l => mitems().find(n => text(n, 'context-menu__label') === l).fire('click', { detail: 1 });
        const inApp = (on = true) => config({}, { sidebar: { artifactsInApp: on, tasksMcp: false } });
        const ctrlC = (node, f = {}) => press(node, 'c', { ctrlKey: true, keyCode: 67, ...f });
        const LINK = k => 'https://claude.ai/artifact/' + k;
        const GONE = 'Gelöscht – das Artefakt gibt es nicht mehr.';
        const UNKNOWN = 'Diese Sitzung kennt die Zentrale nicht mehr.';
        const NUDGE = 'wb-artd__nudged';
        const hasClass = (n, c) => !!n && n.className.split(' ').includes(c);
        // Fix-Runde 1 (UX W2): focus() mit Optionen mitschreiben (das Schein-DOM wertet sie nicht aus).
        const focusCalls = [];
        const plainFocus = FakeElement.prototype.focus;
        FakeElement.prototype.focus = function (opts) { focusCalls.push([this.dataset ? this.dataset.act ?? null : null, opts ?? null]); return plainFocus.call(this, opts); };
        const lastFocusOf = act => focusCalls.filter(c => c[0] === act).slice(-1)[0]?.[1] ?? null;

        """;

    [Fact]
    public void Detail_Kopf_Chips_Aktionen_Fakten_und_Bezuege_nach_4_8() => CheckDetail("""
        showArtifacts();
        astate([...ARTS(), art('k-zwei', { title: 'Zwei Projekte', kind: 'typed', typeTitle: 'Slides', version: 3, refCount: 3,
          refs: [aref(RUN, 'updated', loc(21, '11:00'), { version: 3 }), aref(G(4), 'read', loc(20, '09:00')),
            aref(G(4), 'created', loc(19, '08:00'), { version: 1, agent: true })] })]);
        arow('a:k-farb').fire('click', { detail: 1 });
        const title = one(adetail, 'wb-d__title');
        eq([dregion().getAttribute('aria-label'), title.tagName, title.textContent, title.getAttribute('title'), text(one(adetail, 'wb-d__badge'), 'wb-icon')],
          ['Artefakt: Farbpalette Werkbank', 'H2', 'Farbpalette Werkbank', 'Farbpalette Werkbank', '\uE7C3'], 'Kopf: Feld mit dem Symbol der Art, Titel als h2');
        eq(dchips(), ['Seite', 'Alpha', 'in 2 Sitzungen'], 'Chips: Art, Projekt, Sitzungen ab 2 (ohne bekannte Version kein Chip)');
        eq([dacts(), dlabel('browser'), dlabel('copy'), dlabel('to-session'), dbtn('browser').className, dbtn('copy').className, dbtn('to-session').className],
          [['browser', 'copy', 'to-session'], 'Im Browser öffnen', 'Link kopieren', 'Zur Sitzung', 'wb-btn wb-btn--primary', 'wb-btn', 'wb-btn'],
          'Aktionen: Hauptaktion zuerst, gefüllt');
        eq([text(dbtn('browser'), 'wb-icon'), text(dbtn('copy'), 'wb-icon'), text(dbtn('to-session'), 'wb-icon')], ['\uE8A7', '\uE8C8', '\uE8BD'], 'Symbole aus 4.13');
        eq([dbtn('to-session').getAttribute('title'), dbtn('to-session').getAttribute('aria-disabled'), byClass(adetail, 'wb-artd__hint').length],
          ['Sitzung „Läuft in Alpha“ in der Liste wählen', null, 0], '„Zur Sitzung“ nach dem jüngsten Bezug im Umfang; ohne Anzeige kein Satz');
        eq(dfacts(), ['Art', 'Seite', 'Link', LINK('k-farb'), 'Erstellt', 'Mo 19.10.2026, 10:00', 'Zuletzt geändert', 'heute 08:25', 'Bezüge',
          '4 in 2 Sitzungen aus 1 Projekt'], 'Fakten (Zeiten lang, Q-21)');
        eq([one(adetail, 'wb-artd__link').className.split(' ').includes('wb-mono'), dh('H3'), dh('H4'), dtables().length], [true, ['Bezüge (4)'], [], 1],
          'Link in Cascadia; ein Abschnitt „Bezüge“ mit einer Tabelle');
        eq([walk(one(adetail, 'wb-artd__link'), n => n.tagName === 'WBR').length, byClass(adetail, 'wb-artd__lpart').map(n => n.textContent),
            one(adetail, 'wb-artd__link').textContent], [3, ['https://', 'claude.ai/', 'artifact/', 'k-farb'], LINK('k-farb')],
          'Link mit Bruchstellen nach „/“, je Teil ein Block (UX K4); der Text bleibt'); 
        const t = dtables()[0];
        eq([heads(t), text(t, 'visually-hidden'), t.getAttribute('role'), trs(t).map(cells)], [['Zeit', 'Bezug', 'Sitzung', 'Wer', 'Version'], 'Bezüge', 'table', [
          ['heute 11:53', 'von dir verlinkt', 'Läuft in Alpha', '', '–'], ['heute 08:25', 'geändert', 'Zweite in Alpha', 'Agent', '–'],
          ['gestern 17:40', 'gelesen', 'Läuft in Alpha', '', '–'], ['Mo 19.10.2026, 10:00', 'neu', 'Zweite in Alpha', '', '–']]],
          'Tabelle: neueste zuerst, ohne Spalte „Projekt“ (ein Projekt), „Wer“ nur „Agent“ (Q-20)');
        const sb = walk(t, n => n.tagName === 'BUTTON')[1];
        eq([sb.className, sb.dataset.act, sb.dataset.ref, sb.getAttribute('title'), sb.textContent],
          ['wb-link', 'ref-session', '1', 'Sitzung „Zweite in Alpha“ in der Liste wählen', 'Zweite in Alpha'], 'Sitzung als Textknopf');
        arow('a:k-zwei').fire('click', { detail: 1 });
        eq(dchips(), ['Slides', 'Version 3', 'in 2 Projekten', 'in 2 Sitzungen'], 'Chips mit Typname, Version und mehreren Projekten');
        const t2 = dtables()[0];
        eq([heads(t2), trs(t2).map(cells), dfacts()[9]], [['Zeit', 'Bezug', 'Sitzung', 'Projekt', 'Wer', 'Version'], [
          ['heute 11:00', 'geändert', 'Läuft in Alpha', 'Alpha', '', 'Version 3'], ['gestern 09:00', 'gelesen', 'In Beta', 'Beta', '', '–'],
          ['Mo 19.10.2026, 08:00', 'neu', 'In Beta', 'Beta', 'Agent', 'Version 1']], '3 in 2 Sitzungen aus 2 Projekten'], 'mehrere Projekte: Spalte „Projekt“');
        const pcell = walk(trs(t2)[1], n => n.tagName === 'TD' && n.className === 'wb-arttable__proj')[0];
        eq([text(pcell, 'wb-icon'), one(pcell, 'wb-icon').getAttribute('aria-hidden'), pcell.getAttribute('title')], ['\uE8B7', 'true', 'Beta'],
          'Projekt mit Ordnersymbol wie in Liste und Chips und vollem Namen im Tooltip (UX K5, K8)');
        onlyAllowed();
        """);

    [Fact]   // Anzeige aus open-link mit dem Link; an ist „Anzeigen“ die Hauptaktion (artifact-view-open { key }), dann Browser, Kopieren, Sitzung; kein Satz
    public void Anzeigen_ist_Hauptaktion_und_sendet_artifact_view_open() => CheckDetail("""
        showArtifacts();
        astate(ARTS());
        arow('a:k-farb').fire('click', { detail: 1 });
        dbtn('browser').fire('click', { detail: 1 });
        eq([last('open-link'), count('artifact-open-browser'), count('artifact-view-open'), dbtn('view')], [{ type: 'open-link', uri: LINK('k-farb') }, 0, 0, null],
          'Anzeige aus: open-link mit dem Link des Eintrags, kein Knopf „Anzeigen“');
        inApp();
        eq([dacts(), dbtn('view').className, dbtn('browser').className, text(dbtn('view'), 'wb-icon'), dlabel('view'), byClass(adetail, 'wb-artd__hint').length,
            dbtn('browser').getAttribute('aria-describedby')],
          [['view', 'browser', 'copy', 'to-session'], 'wb-btn wb-btn--primary', 'wb-btn', '\uE8A1', 'Anzeigen', 0, null],
          'Anzeige an: „Anzeigen“ gefüllt als Hauptaktion zuerst, „Im Browser öffnen“ daneben, kein Satz darunter (Q-8)');
        const links = count('open-link');
        dbtn('view').fire('click', { detail: 1 });
        eq([last('artifact-view-open'), count('artifact-view-open'), count('artifact-open-browser'), count('open-link')],
          [{ type: 'artifact-view-open', key: 'k-farb' }, 1, 0, links], '„Anzeigen“: nur der Schlüssel');
        dbtn('browser').fire('click', { detail: 1 });
        eq([last('artifact-open-browser'), count('open-link'), count('artifact-view-open')], [{ type: 'artifact-open-browser', key: 'k-farb' }, links, 1],
          '„Im Browser öffnen“: nur der Schlüssel (R-RB1)');
        onlyAllowed();
        """);

    [Fact]   // 4.8: gelöscht – Anzeigen, Browser und Kopieren gesperrt mit Grund und ohne Nachricht, „Zur Sitzung“ geht; der Link steht trotzdem
    public void Geloescht_Anzeigen_Browser_Kopieren_gesperrt_mit_Grund() => CheckDetail("""
        showArtifacts();
        inApp();
        astate(ARTS());
        adel.fire('click', { detail: 1 });
        arow('a:k-weg').fire('click', { detail: 1 });
        const box = one(adetail, 'wb-callout');
        eq([dchips(), text(box, 'wb-callout__title'), text(box, 'wb-callout__text'), text(box, 'wb-icon'), one(adetail, 'wb-d__badge').className],
          [['Seite', 'Gelöscht', 'Alpha'], 'Gelöscht',
            'Claude hat dieses Artefakt heute 10:00 gelöscht, in der Sitzung „Läuft in Alpha“. Öffnen und „Link kopieren“ gehen nicht mehr.', '\uE74D',
            'wb-d__badge wb-artarea__dgone'], 'gelöscht: Chip, Kasten, Feld gedimmt');
        eq(['view', 'browser', 'copy', 'to-session'].map(a => [dbtn(a).className, dbtn(a).getAttribute('aria-disabled'), dbtn(a).getAttribute('title'),
            dbtn(a).getAttribute('aria-description')]),
          [['wb-btn', 'true', GONE, GONE], ['wb-btn', 'true', GONE, GONE], ['wb-btn', 'true', GONE, GONE],
            ['wb-btn', null, 'Sitzung „Läuft in Alpha“ in der Liste wählen', null]],
          'gelöscht: keine gefüllte Hauptaktion, Anzeigen, Öffnen und Kopieren gesperrt mit Grund, „Zur Sitzung“ geht');
        const before = sent().length;
        dbtn('view').fire('click', { detail: 1 });
        dbtn('browser').fire('click', { detail: 1 });
        dbtn('copy').fire('click', { detail: 1 });
        press(dbtn('view'), 'Enter');
        eq([sent().slice(before).filter(m => m.type !== 'log').map(m => m.type), byClass(adetail, 'wb-artd__hint').length, dfacts()[3]], [[], 0, LINK('k-weg')],
          'gesperrt: keine Nachricht; ohne Satz; der Link steht auch bei gelöschten');
        onlyAllowed();
        """);

    [Fact]   // 4.10: mit Anzeige zeigen Eingabe und Doppelklick das Artefakt (artifact-view-open { key }), je Folge einmal; nie still in den Browser
    public void Eingabe_und_Doppelklick_senden_artifact_view_open_einmal() => CheckDetail("""
        showArtifacts();
        inApp();
        astate(ARTS());
        const f = arow('a:k-farb');
        f.focus();
        press(f, 'Enter');
        eq([f.getAttribute('aria-selected'), last('artifact-view-open'), count('artifact-view-open'), count('artifact-open-browser'), count('open-link')],
          ['true', { type: 'artifact-view-open', key: 'k-farb' }, 1, 0, 0], 'Eingabe: wählt und zeigt, nur der Schlüssel, nie der Browser');
        const m = arow('a:k-mock');
        pointerClick(one(m, 'wb-artrow__name'), 1);
        pointerClick(one(m, 'wb-artrow__name'), 2);
        eq([m.getAttribute('aria-selected'), last('artifact-view-open'), count('artifact-view-open'), count('artifact-open-browser'), count('open-link')],
          ['true', { type: 'artifact-view-open', key: 'k-mock' }, 2, 0, 0], 'Doppelklick: ebenso einmal (der erste Druck wählt nur)');
        adel.fire('click', { detail: 1 });
        const w = arow('a:k-weg');
        w.focus();
        press(w, 'Enter');
        eq([w.getAttribute('aria-selected'), document.activeElement === dbtn('view'), dbtn('view').getAttribute('aria-disabled'), dbtn('view').getAttribute('aria-description'),
            hasClass(dbtn('view'), NUDGE), count('artifact-view-open'), count('artifact-open-browser')],
          ['true', true, 'true', GONE, true, 2, 0], 'gelöscht: Eingabe legt den Fokus auf den gesperrten Knopf „Anzeigen“ mit Grund, sichtbar (UX K6), keine Nachricht');
        onlyAllowed();
        """);

    [Fact]   // 4.10: gehaltene Eingabe wirkt einmal – an der Zeile und am Knopf; „Im Browser öffnen“ bleibt die ausdrückliche Wahl
    public void Gehaltene_Eingabe_oeffnet_einmal() => CheckDetail("""
        showArtifacts();
        inApp();
        astate(ARTS());
        const f = arow('a:k-farb');
        f.focus();
        press(f, 'Enter');
        press(f, 'Enter', { repeat: true });
        press(f, 'Enter', { repeat: true });
        eq([count('artifact-view-open'), count('artifact-open-browser')], [1, 0], 'die Zeile: Eingabe zeigt einmal, die Wiederholungen nichts');
        press(dbtn('view'), 'Enter', { repeat: true });
        press(dbtn('browser'), 'Enter', { repeat: true });
        eq([count('artifact-view-open'), count('artifact-open-browser')], [1, 0], 'am Knopf: die Wiederholung eines gehaltenen Enters wirkt nie');
        press(dbtn('browser'), 'Enter');
        eq([count('artifact-view-open'), count('artifact-open-browser'), last('artifact-open-browser')], [1, 1, { type: 'artifact-open-browser', key: 'k-farb' }],
          'ein frischer Druck auf „Im Browser öffnen“: artifact-open-browser einmal');
        onlyAllowed();
        """);

    [Fact]   // 4.8: „Im Browser öffnen“ schickt mit Anzeige artifact-open-browser { key }, nie open-link und nie artifact-view-open
    public void Im_Browser_oeffnen_bleibt_artifact_open_browser() => CheckDetail("""
        showArtifacts();
        inApp();
        astate(ARTS());
        arow('a:k-farb').fire('click', { detail: 1 });
        dbtn('browser').fire('click', { detail: 1 });
        eq([last('artifact-open-browser'), count('artifact-open-browser'), count('open-link'), count('artifact-view-open')],
          [{ type: 'artifact-open-browser', key: 'k-farb' }, 1, 0, 0], 'Knopf: artifact-open-browser { key }');
        onlyAllowed();
        """);

    [Fact]   // gehaltene Tasten wirken einmal (Artefakt: Im Browser öffnen; Bezug: „Zur Sitzung“, kein Cockpit nach vorn)
    public void gehaltene_Eingabe_wirkt_einmal() => CheckDetail("""
        showArtifacts();
        astate(ARTS());
        const f = arow('a:k-farb');
        f.focus();
        press(f, 'Enter');
        press(f, 'Enter', { repeat: true });
        press(f, 'Enter', { repeat: true });
        eq([count('open-link'), last('open-link'), f.getAttribute('aria-selected')], [1, { type: 'open-link', uri: LINK('k-farb') }, 'true'],
          'Anzeige aus: Eingabe öffnet einmal im Browser');
        one(f, 'wb-artrow__twisty').fire('click', { detail: 1 });
        const b = arow('b:k-farb:1');
        b.focus();
        press(b, 'Enter');
        const active = document.activeElement;
        press(active, 'Enter', { repeat: true });
        press(active, 'Enter', { repeat: true });
        eq([last('central-select'), last('central-area'), count('central-front'), count('open-link'), paneS.hidden, active === rowEl('s:' + G(2))],
          [{ type: 'central-select', scope: 'session', key: G(2) }, { type: 'central-area', area: 'sessions' }, 0, 1, false, true],
          'Eingabe auf dem Bezug = „Zur Sitzung“, einmal; die Wiederholungen holen kein Cockpit nach vorn');
        onlyAllowed();
        """);

    [Fact]
    public void Doppelklick_gilt_der_Zeile_des_ersten_Drucks() => CheckDetail("""
        showArtifacts();
        astate(ARTS());
        const scroll = byId('central-artifacts-scroll');
        focusEvents = true;
        scroll.rect = { left: 400, right: 1000, top: 100, bottom: 400, width: 600, height: 300 };
        scroll.clientHeight = 300;
        scroll.scrollHeight = 600;
        scroll.scrollTop = 0;
        asplit.rect = () => ({ left: 400, right: 1000, top: 260 - scroll.scrollTop, bottom: 560 - scroll.scrollTop, width: 600, height: 300 });
        const A = arow('a:k-mock'), Z = arow('a:k-beta');
        pointerClick(one(A, 'wb-artrow__name'), 1);
        eq([A.getAttribute('aria-selected'), scroll.scrollTop], ['true', 0], 'erster Klick: A gewählt, noch nicht gerollt');
        advance(0);
        eq(scroll.scrollTop, 160, 'nach dem Klick bis zur Teilung gerollt – unter dem Zeiger liegt jetzt eine andere Zeile');
        pointerClick(one(Z, 'wb-artrow__name'), 2);
        eq([A.getAttribute('aria-selected'), Z.getAttribute('aria-selected'), count('open-link'), last('open-link')],
          ['true', 'false', 1, { type: 'open-link', uri: LINK('k-mock') }], 'zweiter Klick an der neuen Stelle: der Doppelklick gilt A, Z bleibt unberührt');
        pointerClick(one(Z, 'wb-artrow__name'), 1);
        eq([Z.getAttribute('aria-selected'), count('open-link')], ['true', 1], 'ein neuer Klick trifft seine Zeile und öffnet nichts');
        focusEvents = false;
        onlyAllowed();
        """);

    [Fact]   // 4.11: Menü „Anzeigen“ (Hinweis „Eingabe“), „Im Browser öffnen“ ohne Hinweis, „Link kopieren“, Trenner, „Zur Sitzung“; jede Wahl handelt wie der Knopf
    public void Menue_Anzeigen_mit_Hinweis_Eingabe_dann_Browser_Link_Sitzung() => CheckDetail("""
        showArtifacts();
        inApp();
        astate(ARTS());
        const f = arow('a:k-farb');
        press(f, 'ContextMenu');
        eq([menuEl().hidden, menuEl().className, mlabels(), mitems().map(n => n.getAttribute('aria-keyshortcuts')), f.getAttribute('aria-selected')],
          [false, 'context-menu wb-glass wb-menu', [['Anzeigen', false, 'Eingabe'], ['Im Browser öffnen', false, null], ['Link kopieren', false, 'Strg+C'], ['Zur Sitzung', false, null]],
            ['Enter', null, 'Control+C', null], 'false'],
          'Anzeige an: „Anzeigen“ mit „Eingabe“, „Im Browser öffnen“ ohne Hinweis (R-RB1); Öffnen wählt nicht');
        mchoose('Im Browser öffnen');
        eq([last('artifact-open-browser'), count('open-link'), count('artifact-view-open'), f.getAttribute('aria-selected'), menuEl().hidden],
          [{ type: 'artifact-open-browser', key: 'k-farb' }, 0, 0, 'true', true], 'die Wahl „Im Browser öffnen“: nur der Schlüssel, bleibt artifact-open-browser; sie wählt die Zeile');
        press(f, 'ContextMenu');
        mchoose('Anzeigen');
        eq([last('artifact-view-open'), count('artifact-view-open'), count('artifact-open-browser'), count('open-link')],
          [{ type: 'artifact-view-open', key: 'k-farb' }, 1, 1, 0], 'die Wahl „Anzeigen“: artifact-view-open { key }');
        press(f, 'ContextMenu');
        mchoose('Link kopieren');
        eq([last('clipboard-write'), toastTexts().includes('Link kopiert.')], [{ type: 'clipboard-write', text: LINK('k-farb') }, true], '„Link kopieren“ wie bisher');
        press(f, 'ContextMenu');
        mchoose('Zur Sitzung');
        eq([last('central-select'), count('central-front'), count('artifact-view-open')], [{ type: 'central-select', scope: 'session', key: RUN }, 0, 1],
          '„Zur Sitzung“ wählt links, ohne Cockpit nach vorn und ohne Anzeige');
        onlyAllowed();
        """);

    [Fact]   // 4.11: Einträge an Artefakt und Bezug, Tastenhinweise, gesperrt bei gelöschten, eine Wahl wählt auch die Zeile; „weitere …“ ohne Menü
    public void Kontextmenue_nach_4_11() => CheckDetail("""
        showArtifacts();
        astate(ARTS());
        press(arow('a:k-farb'), 'ContextMenu');
        eq([mlabels(), mitems().map(n => n.getAttribute('aria-keyshortcuts')), walk(menuEl(), n => n.getAttribute('role') === 'separator').length,
            arow('a:k-farb').getAttribute('aria-selected')],
          [[['Im Browser öffnen', false, 'Eingabe'], ['Link kopieren', false, 'Strg+C'], ['Zur Sitzung', false, null]], ['Enter', 'Control+C', null], 1, 'false'],
          'Artefakt: Hauptaktion mit „Eingabe“, Trenner vor „Zur Sitzung“');
        mchoose('Link kopieren');
        eq([last('clipboard-write'), toastTexts().includes('Link kopiert.'), arow('a:k-farb').getAttribute('aria-selected')],
          [{ type: 'clipboard-write', text: LINK('k-farb') }, true, 'true'], '„Link kopieren“ aus dem Menü: Hinweis „Link kopiert.“, wählt die Zeile');
        one(arow('a:k-farb'), 'wb-artrow__twisty').fire('click', { detail: 1 });
        press(arow('b:k-farb:1'), 'ContextMenu');
        eq([mlabels(), mitems().map(n => n.getAttribute('aria-keyshortcuts'))],
          [[['Zur Sitzung', false, 'Eingabe'], ['Im Browser öffnen', false, null], ['Link kopieren', false, 'Strg+C']], ['Enter', null, 'Control+C']], 'Bezug');
        mchoose('Im Browser öffnen');
        eq([last('open-link'), arow('b:k-farb:1').getAttribute('aria-selected')], [{ type: 'open-link', uri: LINK('k-farb') }, 'true'],
          'Bezug: „Im Browser öffnen“ öffnet sein Artefakt und wählt den Bezug');
        press(arow('m:k-farb'), 'ContextMenu');
        eq(menuEl().hidden, true, '„‹n› weitere …“: kein Menü');
        press(arow('b:k-farb:1'), 'ContextMenu');
        mchoose('Zur Sitzung');
        eq([last('central-select'), last('central-area').area, count('central-front')], [{ type: 'central-select', scope: 'session', key: G(2) }, 'sessions', 0],
          'Bezug: „Zur Sitzung“ wählt links, ohne Cockpit nach vorn');
        tabA.fire('click', { detail: 1 });
        rowEl('all').fire('click', { detail: 1 });
        adel.fire('click', { detail: 1 });
        press(arow('a:k-weg'), 'ContextMenu');
        eq([mlabels(), mitems()[0].getAttribute('title'), mitems()[1].getAttribute('title')],
          [[['Im Browser öffnen', true, null], ['Link kopieren', true, 'Strg+C'], ['Zur Sitzung', false, null]], GONE, GONE], 'gelöscht: gesperrt mit Grund, sichtbar');
        const before = sent().length;
        mchoose('Im Browser öffnen');
        mchoose('Link kopieren');
        eq([sent().slice(before).filter(m => m.type !== 'log').map(m => m.type), menuEl().hidden], [[], false], 'gesperrte Einträge: nichts, das Menü bleibt offen');
        press(document.activeElement, 'Escape');
        eq(menuEl().hidden, true, 'Esc schließt');
        onlyAllowed();
        """);

    [Fact]   // bei offenem Kontextmenü bleibt die Anordnung wie unter der Maus; nach dem Schließen gilt „Zuletzt“
    public void Anordnung_haelt_bei_offenem_Kontextmenue() => CheckDetail("""
        showArtifacts();
        let cur = ARTS();
        astate(cur);
        eq(top(), ['a:k-mock', 'a:k-farb', 'a:k-ohne', 'a:k-beta'], 'Ausgang');
        press(arow('a:k-farb'), 'ContextMenu');
        cur = cur.map(a => (a.key === 'k-beta' ? { ...a, refs: [aref(G(4), 'updated', loc(21, '12:05')), ...a.refs] } : a));
        cur.push(art('k-neu', { title: 'Neues Artefakt', refs: [aref(RUN, 'created', loc(21, '12:06'))] }));
        astate(cur);
        eq([top(), menuEl().hidden], [['a:k-mock', 'a:k-farb', 'a:k-ohne', 'a:k-beta', 'a:k-neu'], false], 'Menü offen: die Folge hält, Neues hinten');
        press(document.activeElement, 'Escape');
        eq([menuEl().hidden, top()], [true, ['a:k-neu', 'a:k-beta', 'a:k-mock', 'a:k-farb', 'a:k-ohne']], 'Menü zu: die Folge nach „Zuletzt“');
        onlyAllowed();
        """);

    [Fact]   // 4.8, 4.10, 4.14, C 6.6: „Link kopieren“ zeigt 2 s „Kopiert“ (aria-live); Strg+C in der Liste kopiert mit „Link kopiert.“ – nicht bei
             // markiertem Text, nicht bei gelöschten, gehalten einmal
    public void Link_kopieren_zeigt_Kopiert_und_Strg_C_in_der_Liste() => CheckDetail("""
        showArtifacts();
        astate(ARTS());
        arow('a:k-farb').fire('click', { detail: 1 });
        dbtn('copy').fire('click', { detail: 1 });
        const c = dbtn('copy');
        const status = byId('central-artifacts-copy-status');
        eq([last('clipboard-write'), dlabel('copy'), c.dataset.copied, text(c, 'wb-icon'), one(c, 'wb-btn__label').getAttribute('aria-live'), toastTexts()],
          [{ type: 'clipboard-write', text: LINK('k-farb') }, 'Kopiert', 'true', '\uE73E', null, []], '„Kopiert“ am Knopf mit Haken, ohne Hinweis');
        eq([text(c, 'wb-btn__sizer'), one(c, 'wb-btn__sizer').getAttribute('aria-hidden'), one(c, 'wb-btn__label').parentNode.className,
            status ? [status.getAttribute('role'), status.className, status.textContent, c.contains(status)] : null],
          ['Link kopieren', 'true', 'wb-btn__swap', ['status', 'visually-hidden', 'Kopiert', false]],
          'feste Breite über den Platzhalter; angesagt wird nur „Kopiert“, in einem Status neben dem Knopf (UX K2)');
        astate(ARTS());
        eq([dbtn('copy') === c, dlabel('copy')], [true, 'Kopiert'], 'neue Daten: derselbe Knopf, „Kopiert“ bleibt');
        advance(1900);
        eq(dlabel('copy'), 'Kopiert', 'noch vor 2 s');
        advance(200);
        eq([dlabel('copy'), 'copied' in c.dataset, text(c, 'wb-icon'), byId('central-artifacts-copy-status').textContent], ['Link kopieren', false, '\uE8C8', ''],
          'nach 2 s zurück; der Status wird leer (leer sagt nichts an)');
        const f = arow('a:k-farb');
        f.focus();
        const n0 = count('clipboard-write');
        const ev = ctrlC(f);
        eq([count('clipboard-write'), last('clipboard-write').text, toastTexts().includes('Link kopiert.'), ev.defaultPrevented], [n0 + 1, LINK('k-farb'), true, true],
          'Strg+C in der Liste: Link kopiert mit Hinweis');
        ctrlC(f, { repeat: true });
        eq(count('clipboard-write'), n0 + 1, 'gehalten: einmal');
        document.getSelection = () => ({ isCollapsed: false, toString: () => 'markierter Text' });
        const ev2 = ctrlC(f);
        eq([count('clipboard-write'), ev2.defaultPrevented], [n0 + 1, false], 'mit markiertem Text: der Browser kopiert ihn');
        document.getSelection = () => ({ isCollapsed: true, toString: () => '' });
        one(f, 'wb-artrow__twisty').fire('click', { detail: 1 });
        const b1 = arow('b:k-farb:1');
        b1.focus();
        ctrlC(b1);
        eq([count('clipboard-write'), last('clipboard-write').text], [n0 + 2, LINK('k-farb')], 'auf einem Bezug: der Link seines Artefakts');
        adel.fire('click', { detail: 1 });
        const w = arow('a:k-weg');
        w.focus();
        const ev3 = ctrlC(w);
        eq([count('clipboard-write'), toastTexts().includes(GONE), ev3.defaultPrevented], [n0 + 2, true, true], 'gelöscht: nichts kopiert, der Grund als Hinweis');
        onlyAllowed();
        """);

    [Fact]   // „Zur Sitzung“ wählt links und wechselt nach „Sitzungen“, nie central-front; nur der Suchtext wird geleert; unbekannt gesperrt
    public void Zur_Sitzung_waehlt_links_leert_nur_den_Suchtext_und_unbekannt_gesperrt() => CheckDetail("""
        open();
        config();
        state([
          row(RUN, { cwd: P, source: 'cockpit', open: 'inCockpit', state: 'working', pid: 4711, title: 'Läuft in Alpha' }),
          row(G(2), { cwd: P, title: 'Zweite in Alpha', lastActivity: iso(-3 * 86400) }),
          row(G(3), { cwd: null, title: 'Ohne Ordner' }),
          row(G(4), { cwd: B, title: 'In Beta' }),
        ], { folders: [folder(P), folder(B)] });
        tabA.fire('click', { detail: 1 });
        astate([...ARTS(), art('k-doku', { title: 'Doku-Seite', refs: [aref(G(5), 'created', loc(21, '10:30'))] })]);
        arow('a:k-farb').fire('click', { detail: 1 });
        typeIn(search, 'Beta');   // search = Suchfeld der Kopfzeile (CentralDom.Build)
        eq(rowEl('s:' + RUN), null, 'die Sitzung ist nur durch den Suchtext verborgen');
        dbtn('to-session').fire('click', { detail: 1 });
        eq([last('central-select'), last('central-area'), count('central-front'), count('central-side-front'), search.value, paneS.hidden, paneA.hidden],
          [{ type: 'central-select', scope: 'session', key: RUN }, { type: 'central-area', area: 'sessions' }, 0, 0, '', false, true],
          '„Zur Sitzung“: wählt links, Bereich „Sitzungen“, Suchtext geleert, kein Cockpit nach vorn');
        eq([rowEl('s:' + RUN).getAttribute('aria-selected'), document.activeElement === rowEl('s:' + RUN), text(byId('central-detail'), 'wb-d__title')],
          ['true', true, 'Läuft in Alpha'], 'Sitzung links gewählt, Fokus auf ihrer Zeile, Detailseite der Sitzung');
        tabA.fire('click', { detail: 1 });
        rowEl('all').fire('click', { detail: 1 });
        periodOpt('today').fire('click', { detail: 1 });
        typeIn(search, 'Alpha');
        arow('a:k-mock').fire('click', { detail: 1 });
        dbtn('to-session').fire('click', { detail: 1 });
        eq([last('central-select'), search.value, last('central-prefs').period, rowEl('s:' + G(2)), document.activeElement === byId('central-detail'),
            text(byId('central-detail'), 'wb-d__title')],
          [{ type: 'central-select', scope: 'session', key: G(2) }, 'Alpha', 'today', null, true, 'Zweite in Alpha'],
          'vom Zeitraum verborgen: Suchtext und Zeitraum bleiben, die Detailseite zeigt die Sitzung ohne markierte Zeile');
        tabA.fire('click', { detail: 1 });
        rowEl('all').fire('click', { detail: 1 });
        arow('a:k-doku').fire('click', { detail: 1 });
        const n = count('central-select');
        eq([dbtn('to-session').getAttribute('aria-disabled'), dbtn('to-session').getAttribute('title'), dbtn('to-session').getAttribute('aria-description')],
          ['true', UNKNOWN, UNKNOWN], 'Sitzung unbekannt: gesperrt mit Grund');
        dbtn('to-session').fire('click', { detail: 1 });
        eq([count('central-select'), paneA.hidden], [n, false], 'gesperrt: nichts geschieht');
        const scell = walk(dtables()[0], n => n.tagName === 'TD' && n.className === 'wb-arttable__sess')[0];
        eq([text(scell, 'wb-arttable__nosess'), text(scell, 'visually-hidden')], ['Doku', ' (Diese Sitzung kennt die Zentrale nicht mehr.)'],
          'unbekannte Sitzung in der Tabelle: der Grund auch für Bildschirmleser (Code K7)');
        onlyAllowed();
        """);

    [Fact]   // 4.9: ein gewählter Bezug zeigt das Detail seines Artefakts, markiert seine Zeile (aria-current); „Zur Sitzung“ meint seine Sitzung
    public void Bezug_gewaehlt_markiert_seine_Zeile_und_Zur_Sitzung_meint_seine_Sitzung() => CheckDetail("""
        showArtifacts();
        astate(ARTS());
        one(arow('a:k-farb'), 'wb-artrow__twisty').fire('click', { detail: 1 });
        arow('b:k-farb:1').fire('click', { detail: 1 });
        const t = dtables()[0];
        eq([dregion().getAttribute('aria-label'), marked().length, marked().length ? cells(marked()[0]) : null, trs(t).indexOf(marked()[0])],
          ['Artefakt: Farbpalette Werkbank', 1, ['heute 08:25', 'geändert', 'Zweite in Alpha', 'Agent', '–'], 1], 'Detail des Artefakts, die Zeile des Bezugs markiert');
        eq(dbtn('to-session').getAttribute('title'), 'Sitzung „Zweite in Alpha“ in der Liste wählen', '„Zur Sitzung“ meint die Sitzung des Bezugs');
        adetail.rect = { left: 0, right: 600, top: 100, bottom: 500, width: 600, height: 400 };
        adetail.clientHeight = 400;
        adetail.scrollHeight = 2000;
        adetail.scrollTop = 0;
        layout = n => (n.tagName === 'TR' && n.getAttribute('aria-current') === 'true' ? { left: 0, right: 600, top: 900, bottom: 936, width: 600, height: 36 } : null);
        arow('b:k-farb:0').fire('click', { detail: 1 });
        eq([cells(marked()[0])[0], dbtn('to-session').getAttribute('title'), adetail.scrollTop], ['heute 11:53', 'Sitzung „Läuft in Alpha“ in der Liste wählen', 436],
          'anderer Bezug: seine Zeile markiert und ins Bild gerollt (scrollWithin, nearest)');
        adetail.scrollTop = 10;
        astate(ARTS());
        eq([adetail.scrollTop, marked().length], [10, 1], 'neuer Stand bei gleicher Wahl: kein Rollen (der Owner rollt selbst)');
        layout = null;
        arow('a:k-farb').fire('click', { detail: 1 });
        eq([marked().length, dbtn('to-session').getAttribute('title')], [0, 'Sitzung „Läuft in Alpha“ in der Liste wählen'], 'das Artefakt selbst: keine Zeile markiert');
        walk(dtables()[0], n => n.tagName === 'BUTTON' && n.dataset.ref === '3')[0].fire('click', { detail: 1 });
        eq([last('central-select'), last('central-area').area, count('central-front')], [{ type: 'central-select', scope: 'session', key: G(2) }, 'sessions', 0],
          'Sitzung in der Tabelle: wie „Zur Sitzung“');
        onlyAllowed();
        """);

    [Fact]   // „In der Auswahl“/„Außerhalb der Auswahl“, „Alle ‹n› zeigen“, „Ältere Bezüge sind nicht geladen …“; dieselbe Zahl wie die Zeile
    public void Tabellen_Auswahl_Alle_zeigen_nicht_geladen_und_dieselbe_Bezugszahl() => CheckDetail("""
        showArtifacts();
        const refs = [];
        for (let i = 0; i < 25; i++) refs.push(aref(i % 2 ? RUN : G(4), 'read', loc(20, `10:${String(i).padStart(2, '0')}`)));
        astate([...ARTS(), art('k-viel', { title: 'Viele Bezüge', refCount: 37, refs })]);
        eq(text(arow('a:k-viel'), 'wb-artrow__n'), '37 Bezüge', 'Zeile: refCount bei „Alle Projekte“ und Zeitraum „Alle“');
        arow('a:k-viel').fire('click', { detail: 1 });
        eq([dh('H3'), dh('H4'), trs(dtables()[0]).length, heads(dtables()[0]).includes('Projekt'), dlabel('all-refs'), text(adetail, 'wb-artd__note')],
          [['Bezüge (37)'], [], 20, true, 'Alle 25 zeigen', 'Ältere Bezüge sind nicht geladen (37 insgesamt).'],
          'Detail: dieselbe Zahl (R7-2), höchstens 20 Zeilen, „Alle 25 zeigen“, Vermerk der nicht geladenen');
        dbtn('all-refs').focus();
        dbtn('all-refs').fire('click', { detail: 1 });
        eq([trs(dtables()[0]).length, dlabel('all-refs'), document.activeElement === dbtn('all-refs')], [25, 'Weniger zeigen', true], 'alle; der Fokus bleibt am Knopf');
        rowEl(PK).fire('click', { detail: 1 });
        eq(text(arow('a:k-viel'), 'wb-artrow__n'), '12 Bezüge', 'Projekt: die Bezüge im Umfang');
        eq([dh('H3'), dh('H4'), dtables().map(t => trs(t).length), dtables().map(t => text(t, 'visually-hidden'))],
          [['Bezüge (37)'], ['In der Auswahl (12)', 'Außerhalb der Auswahl (13)'], [12, 13], ['Bezüge in der Auswahl', 'Bezüge außerhalb der Auswahl']],
          'zweite Tabelle außerhalb von Umfang oder Zeitraum; „In der Auswahl“ nennt die Zahl der Zeile');
        onlyAllowed();
        """);

    [Fact]   // eine Tabelle zählt wie die Zeile – auch bei gekürzten Bezügen in Projekt oder Zeitraum
    public void Bezugszahl_wie_die_Zeile_auch_mit_einer_Tabelle_im_Projekt_und_im_Zeitraum() => CheckDetail("""
        showArtifacts();
        const refs = [];
        for (let i = 0; i < 20; i++) refs.push(aref(i % 2 ? RUN : G(2), 'read', loc(20, `10:${String(i).padStart(2, '0')}`)));
        astate([...ARTS(), art('k-alpha', { title: 'Nur Alpha', refCount: 37, refs })]);
        rowEl(PK).fire('click', { detail: 1 });
        arow('a:k-alpha').fire('click', { detail: 1 });
        eq([text(arow('a:k-alpha'), 'wb-artrow__n'), dh('H3'), dh('H4'), dtables().length, trs(dtables()[0]).length, text(adetail, 'wb-artd__note')],
          ['20 Bezüge', ['Bezüge (20)'], [], 1, 20, 'Ältere Bezüge sind nicht geladen (37 insgesamt).'],
          'ein Projekt, 37 Bezüge, 20 geladen, Projekt gewählt, Zeitraum Alle: Zeile und Überschrift „20“, der Vermerk nennt alle');
        eq(dfacts().slice(6), ['Zuletzt geändert', '–nicht unter den jüngsten 20 Bezügen', 'Bezüge', '37die jüngsten 20 aus 2 Sitzungen in 1 Projekt'],
          'Fakten: Zahl aller mit dem Vermerk der geladenen; „Zuletzt geändert“ jenseits der geladenen kenntlich (UX K3)');
        rowEl('all').fire('click', { detail: 1 });
        periodOpt('7d').fire('click', { detail: 1 });
        eq([text(arow('a:k-alpha'), 'wb-artrow__n'), dh('H3'), dtables().length], ['20 Bezüge', ['Bezüge (20)'], 1],
          'Alle Projekte, 7 Tage, alle 20 im Zeitraum: dieselbe Zahl');
        periodOpt('all').fire('click', { detail: 1 });
        eq([text(arow('a:k-alpha'), 'wb-artrow__n'), dh('H3')], ['37 Bezüge', ['Bezüge (37)']], 'Alle Projekte, Zeitraum Alle: alle (countAll)');
        onlyAllowed();
        """);

    [Fact]   // wechselt das Artefakt, beginnt das Detail mit seinem Kopf; ein neuer Stand und ein Bezug desselben Artefakts rollen nicht
    public void Wechsel_des_Artefakts_rollt_das_Detail_an_den_Anfang() => CheckDetail("""
        showArtifacts();
        astate(ARTS());
        adetail.clientHeight = 400;
        adetail.scrollHeight = 2000;
        arow('a:k-farb').fire('click', { detail: 1 });
        adetail.scrollTop = 900;
        arow('a:k-mock').fire('click', { detail: 1 });
        eq([dregion().getAttribute('aria-label'), adetail.scrollTop], ['Artefakt: Zentrale – Mockup', 0], 'anderes Artefakt: an den Anfang');
        adetail.scrollTop = 300;
        astate(ARTS());
        eq(adetail.scrollTop, 300, 'neuer Stand: die Höhe bleibt (der Owner rollt selbst)');
        one(arow('a:k-farb'), 'wb-artrow__twisty').fire('click', { detail: 1 });
        arow('b:k-farb:1').fire('click', { detail: 1 });
        eq([dregion().getAttribute('aria-label'), adetail.scrollTop], ['Artefakt: Farbpalette Werkbank', 0], 'Bezug eines anderen Artefakts: auch an den Anfang');
        adetail.scrollTop = 250;
        arow('b:k-farb:0').fire('click', { detail: 1 });
        arow('a:k-farb').fire('click', { detail: 1 });
        eq(adetail.scrollTop, 250, 'Bezug und Artefakt desselben Artefakts: kein Sprung an den Anfang');
        onlyAllowed();
        """);

    [Fact]   // Doppelklick und Eingabe legen den Fokus sichtbar auf den gesperrten „Im Browser öffnen“ (ohne Link) und rollen ihn ins Bild
    public void Doppelklick_ohne_Link_Fokus_sichtbar_und_im_Bild() => CheckDetail("""
        showArtifacts();
        // ohne Anzeige und ohne Link ist „Im Browser öffnen“ gesperrt: Eingabe und Doppelklick legen nur den Fokus (UX K6; mit Anzeige zeigen sie, 7c-2)
        astate(ARTS().map(a => ({ ...a, url: '' })));
        adetail.rect = { left: 0, right: 600, top: 100, bottom: 500, width: 600, height: 400 };
        adetail.clientHeight = 400;
        adetail.scrollHeight = 2000;
        let btnTop = 150;
        layout = n => (n.tagName === 'BUTTON' && n.dataset.act === 'browser' ? { left: 20, right: 180, top: btnTop, bottom: btnTop + 32, width: 160, height: 32 } : null);
        const f = arow('a:k-farb');
        f.focus();
        press(f, 'Enter');
        eq([document.activeElement === dbtn('browser'), adetail.scrollTop], [true, 0], 'Knopf im Bild: kein Rollen');
        adetail.scrollTop = 800;
        btnTop = -580;
        f.focus();
        press(f, 'Enter');
        eq([document.activeElement === dbtn('browser'), adetail.scrollTop, lastFocusOf('browser'), hasClass(dbtn('browser'), NUDGE)],
          [true, 112, { preventScroll: true, focusVisible: true }, true], 'gerollt: der Knopf rollt samt Ring ins Bild (scrollWithin, nearest, 8 px Luft), Fokus sichtbar');
        focusEvents = true;
        f.focus();
        eq(hasClass(dbtn('browser'), NUDGE), false, 'der Rückfall fällt mit dem Fokus weg');
        btnTop = 150;
        const m = arow('a:k-mock');
        pointerClick(one(m, 'wb-artrow__name'), 1);
        pointerClick(one(m, 'wb-artrow__name'), 2);
        eq([document.activeElement === dbtn('browser'), lastFocusOf('browser'), hasClass(dbtn('browser'), NUDGE), count('artifact-open-browser'), count('open-link')],
          [true, { preventScroll: true, focusVisible: true }, true, 0, 0], 'Doppelklick: derselbe sichtbare Fokus, keine Nachricht');
        astate(ARTS().map(a => (a.key === 'k-mock' ? { ...a, title: 'Zentrale – Mockup 2' } : a)));
        eq([document.activeElement === dbtn('browser'), hasClass(dbtn('browser'), NUDGE)], [true, true], 'Neubau des Details: Fokus und Rückfall bleiben');
        focusEvents = false;
        layout = null;
        onlyAllowed();
        """);

    [Fact]   // 10: Esc im Detail legt den Fokus zurück in die Liste (auf die Wahl); Sortierung mit ← → Pos1 Ende
    public void Esc_im_Detail_Fokus_in_die_Liste_und_Sortierung_mit_Pos1_und_Ende() => CheckDetail("""
        showArtifacts();
        astate(ARTS());
        arow('a:k-farb').fire('click', { detail: 1 });
        dbtn('copy').focus();
        press(dbtn('copy'), 'Escape');
        eq(document.activeElement === arow('a:k-farb'), true, 'Esc auf einem Knopf des Details: Fokus auf die gewählte Zeile');
        adetail.focus();
        const ev = press(adetail, 'Escape');
        eq([document.activeElement === arow('a:k-farb'), ev.defaultPrevented], [true, true], 'Esc im Detail selbst');
        walk(dtables()[0], n => n.tagName === 'BUTTON')[0].focus();
        press(document.activeElement, 'Escape');
        eq(document.activeElement === arow('a:k-farb'), true, 'Esc auf einer Sitzung der Tabelle');
        sortOpt('recent').focus();
        press(sortOpt('recent'), 'End');
        eq([last('central-prefs').artifactsSort, document.activeElement === sortOpt('created')], ['created', true], 'Ende: „Erstellt“');
        press(sortOpt('created'), 'Home');
        eq([last('central-prefs').artifactsSort, document.activeElement === sortOpt('recent')], ['recent', true], 'Pos1: „Zuletzt“');
        press(sortOpt('recent'), 'ArrowRight');
        press(sortOpt('name'), 'ArrowLeft');
        eq([last('central-prefs').artifactsSort, document.activeElement === sortOpt('recent')], ['recent', true], '→ und ←');
        onlyAllowed();
        """);

    [Fact]   // 4.4, 4.10: untereinander rollt der Fokus auf den gesperrten „Im Browser öffnen“ (Eingabe ohne Link) bis zur Teilung
    public void Untereinander_Fokus_auf_den_Knopf_rollt_bis_zur_Teilung() => CheckDetail("""
        showArtifacts();
        // ohne Anzeige und ohne Link ist „Im Browser öffnen“ gesperrt: Eingabe und Doppelklick legen nur den Fokus (UX K6; mit Anzeige zeigen sie, 7c-2)
        astate(ARTS().map(a => ({ ...a, url: '' })));
        const scroll = byId('central-artifacts-scroll');
        focusEvents = true;
        scroll.rect = { left: 400, right: 1000, top: 100, bottom: 400, width: 600, height: 300 };
        scroll.clientHeight = 300;
        scroll.scrollHeight = 600;
        asplit.rect = { left: 400, right: 1000, top: 260, bottom: 560, width: 600, height: 300 };
        const f = arow('a:k-farb');
        f.focus();
        scroll.scrollTop = 0;
        press(f, 'Enter');
        eq([document.activeElement === dbtn('browser'), scroll.scrollTop, count('artifact-open-browser')], [true, 160, 0],
          'der Fokus auf dem Knopf rollt bis zur Teilung, ohne Nachricht');
        focusEvents = false;
        onlyAllowed();
        """);

    // Liste, Detail, Menü und Meldungen des Bereichs mit ?lang=en und dem Profil en-US.
    private const string EnglishQuery = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";

    [Fact]
    public void Artefakte_englisch_in_Liste_und_Detail() => JsModule.LoadWithQuery(EnglishQuery, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"),
        "central-page.js", "central-detail.js", "bridge.js", "central-areas.js", "central-artifacts.js", "central-artifacts-detail.js")
        .Check(AgentWindowDom.FakeDom + CentralDom.Build + CentralDom.Rig + Rig + DetailRig + """
        showArtifacts();
        astate(ARTS());
        const f = arow('a:k-farb');
        eq([text(f, 'wb-artrow__kind'), text(f, 'wb-artrow__ch'), text(f, 'wb-artrow__at'), text(f, 'wb-artrow__sess'), text(f, 'wb-artrow__n')],
          ['Page', 'linked by you', '11:53 AM', '"Läuft in Alpha"', '4 references'], 'Zeile');
        eq([text(arow('a:k-ohne'), 'wb-artrow__projname'), text(arow('a:k-ohne'), 'wb-artrow__sess')],
          ['Folder unknown', 'Session 0b1c2d3e'], 'ohne Ordner und Titel');
        eq(f.getAttribute('aria-label'), 'Farbpalette Werkbank, Page, linked by you 11:53 AM, Project Alpha, Session Läuft in Alpha, 4 references', 'Name der Zeile');
        f.fire('click', { detail: 1 });
        eq([dregion().getAttribute('aria-label'), dchips(), dacts(), dlabel('browser'), dlabel('copy'), dlabel('to-session'), dbtn('to-session').getAttribute('title')],
          ['Artifact: Farbpalette Werkbank', ['Page', 'Alpha', 'in 2 sessions'], ['browser', 'copy', 'to-session'], 'Open in browser', 'Copy link', 'Go to session',
            'Choose session "Läuft in Alpha" in the list'], 'Detail: Kopf, Chips, Handlungen');
        eq([dfacts(), dh('H3')], [['Type', 'Page', 'Link', LINK('k-farb'), 'Created', 'Mon 10/19/2026, 10:00 AM', 'Last changed', 'today 8:25 AM', 'References',
          '4 in 2 sessions from 1 project'], ['References (4)']], 'Fakten und Abschnitt');
        eq(heads(dtables()[0]), ['Time', 'Change', 'Session', 'Who', 'Version'], 'Spaltenköpfe');
        """);
}
