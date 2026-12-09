// CentralArtifactsTests.cs – Tests des Bereichs „Artefakte“ der Zentrale im Schein-DOM
// Stand: 2026-11-24
namespace ClaudeCockpit.App.JsTests;

public sealed partial class CentralArtifactsTests
{
    private static void Check(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-page.js", "central-detail.js", "bridge.js", "central-areas.js",
            "central-artifacts.js", "central-artifacts-detail.js")
            .Check(AgentWindowDom.FakeDom + CentralDom.Build + CentralDom.Rig + Rig + body);

    /// <summary>Projekte Alpha und Beta, Sitzungen mit und ohne Ordner, Übersicht wie vom Host.</summary>
    internal const string Rig = """
        const P = 'C:\\Projekte\\Alpha', PK = 'p:c:\\projekte\\alpha';
        const B = 'D:\\Beta', BK = 'p:d:\\beta';
        const tabS = byId('central-tab-sessions'), tabF = byId('central-tab-files'), tabA = byId('central-tab-artifacts'), tabT = byId('central-tab-tasks');
        const paneS = byId('central-panel-sessions'), paneA = byId('central-panel-artifacts');
        const acount = () => tabA.children.find(n => n.className === 'wb-count');
        const atree = byId('central-artifacts-tree');
        const arows = () => walk(atree, n => n.getAttribute('role') === 'treeitem');
        const arow = key => arows().find(n => n.dataset.key === key) ?? null;
        const akeys = () => arows().map(r => r.dataset.key);
        const top = () => akeys().filter(k => k.startsWith('a:'));
        const asearch = byId('central-artifacts-search');
        const asort = byId('central-artifacts-sort');
        const sortOpt = v => asort.children.find(b => b.dataset.sort === v);
        const adel = byId('central-artifacts-deleted');
        const adetail = byId('central-artifacts-detail');
        const asub = byId('central-artifacts-sub');
        const asubAct = byId('central-artifacts-sub-act');
        const aempty = byId('central-artifacts-empty');
        const awide = byId('central-artifacts-wide');
        const aread = byId('central-artifacts-reading');
        const abars = byId('central-artifacts-bars');
        const asplit = byId('central-artifacts-split');
        const achips = () => walk(byId('central-artifacts-chips'), n => n.className.split(' ').includes('wb-chip__text')).map(n => n.textContent);
        const periodOpt = v => byId('central-period').children.find(b => b.dataset.value === v);
        const toastTexts = () => byClass(toasts, 'banner__text').map(n => n.textContent);
        const loc = (day, hm) => `2026-10-${day}T${hm}:00+02:00`;
        const RUN = G(1);
        const projects = () => state([
          row(RUN, { cwd: P, source: 'cockpit', open: 'inCockpit', state: 'working', pid: 4711, title: 'Läuft in Alpha' }),
          row(G(2), { cwd: P, title: 'Zweite in Alpha' }),
          row(G(3), { cwd: null, title: 'Ohne Ordner' }),
          row(G(4), { cwd: B, title: 'In Beta' }),
        ], { folders: [folder(P), folder(B)] });
        const aref = (session, change, when, f = {}) => ({ at: when, change, cwd: null, session, agent: false, version: null, ...f });
        const art = (key, f = {}) => ({ key, url: 'https://claude.ai/artifact/' + key, title: 'Artefakt ' + key, kind: 'page', typeTitle: null,
          version: null, deleted: false, first: null, last: null, refCount: 1, aliases: [], refs: [aref(RUN, 'created', loc(21, '09:00'))], ...f });
        const SESS = [{ id: RUN, title: 'Läuft in Alpha', cwd: P }, { id: G(2), title: 'Zweite in Alpha', cwd: P }, { id: G(3), title: null, cwd: null },
          { id: G(4), title: 'In Beta', cwd: B }, { id: G(5), title: 'Doku', cwd: P + '\\docs' }];
        const astate = (entries, f = {}) => host('central-artifacts', { entries, sessions: SESS, failed: false, truncated: false, ...f });
        const ARTS = () => [
          art('k-mock', { title: 'Zentrale – Mockup', version: 7, refs: [aref(G(2), 'updated', loc(21, '11:55'), { version: 7 })] }),
          art('k-farb', { title: 'Farbpalette Werkbank', refCount: 4, refs: [aref(RUN, 'linked', loc(21, '11:53')), aref(G(2), 'updated', loc(21, '08:25'), { agent: true }),
            aref(RUN, 'read', loc(20, '17:40')), aref(G(2), 'created', loc(19, '10:00'))] }),
          art('k-ohne', { title: 'Ohne Ordner', kind: 'doc', refs: [aref(G(3), 'created', loc(21, '07:00'))] }),
          art('k-beta', { title: 'Beta-Notizen', kind: 'markdown', refs: [aref(G(4), 'created', loc(20, '09:00'))] }),
          art('k-weg', { title: 'Alter Entwurf', deleted: true, refs: [aref(RUN, 'deleted', loc(21, '10:00')), aref(RUN, 'created', loc(18, '10:00'))] }),
        ];
        const showArtifacts = () => {
          open();
          config();
          projects();
          tabA.fire('click', { detail: 1 });
        };
        const typeIn = (input, value) => { input.value = value; input.fire('input', {}); };
        if (typeof FakeElement.prototype.select !== 'function') FakeElement.prototype.select = function () {};

        """;

    [Fact]   // Reiter zwischen „Dateien“ und „Aufgaben“, nie gesperrt; Strg+Tab und Pfeile durch fünf Bereiche
    public void Reiter_zwischen_Dateien_und_Aufgaben_nie_gesperrt_und_Strg_Tab_durch_fuenf_Bereiche() => Check("""
        open();
        config();
        projects();
        eq(byId('central-areas').children.map(n => n.id), ['central-tab-sessions', 'central-tab-files', 'central-tab-artifacts', 'central-tab-tasks', 'central-tab-stats'],
          'Reiterfolge Sitzungen | Dateien | Artefakte | Aufgaben | Statistik (seit 7d)');
        eq(CENTRAL_AREAS, ['sessions', 'files', 'artifacts', 'tasks', 'stats'], 'Bereiche (Q-17; seit 7d mit „Statistik“)');
        eq([tabA.getAttribute('aria-disabled'), tabA.getAttribute('aria-selected'), tabA.getAttribute('tabindex'), paneA.hidden, tabA.getAttribute('aria-label')],
          [null, 'false', '-1', true, 'Artefakte'], 'Reiter frei und nicht gewählt');
        byId('central-search').focus();
        docKey('Tab', 9, { ctrlKey: true });
        eq([last('central-area'), paneA.hidden, paneS.hidden, tabA.getAttribute('aria-selected'), tabA.getAttribute('tabindex')],
          [{ type: 'central-area', area: 'artifacts' }, false, true, 'true', '0'], 'Strg+Tab: „Dateien“ gesperrt, weiter zu „Artefakte“');
        docKey('Tab', 9, { ctrlKey: true });
        eq(last('central-area').area, 'tasks', 'dann „Aufgaben“');
        docKey('Tab', 9, { ctrlKey: true });
        eq(last('central-area').area, 'stats', 'dann „Statistik“ (seit 7d)');
        docKey('Tab', 9, { ctrlKey: true });
        eq(last('central-area').area, 'sessions', 'rundum, „Dateien“ ohne Ordner übersprungen');
        rowEl(PK).fire('click', { detail: 1 });
        const seen = [];
        for (let i = 0; i < 5; i++) { docKey('Tab', 9, { ctrlKey: true }); seen.push(last('central-area').area); }
        eq(seen, ['files', 'artifacts', 'tasks', 'stats', 'sessions'], 'mit Projekt: fünf Bereiche rundum');
        docKey('Tab', 9, { ctrlKey: true, shiftKey: true });
        docKey('Tab', 9, { ctrlKey: true, shiftKey: true });
        docKey('Tab', 9, { ctrlKey: true, shiftKey: true });
        eq(last('central-area').area, 'artifacts', 'Strg+Umschalt+Tab rückwärts');
        rowEl('s:' + G(3)).fire('click', { detail: 1 });
        eq([tabA.getAttribute('aria-disabled'), paneA.hidden], [null, false], 'mit einer Sitzung ohne Ordner nie gesperrt, bleibt gezeigt');
        tabA.focus();
        press(tabA, 'ArrowRight');
        eq([last('central-area').area, document.activeElement === tabT], ['tasks', true], '→ in der Reiterleiste');
        press(tabT, 'ArrowLeft');
        eq([last('central-area').area, document.activeElement === tabA], ['artifacts', true], '← zurück, „Dateien“ ohne Ordner bleibt gesperrt');
        onlyAllowed();
        """);

    [Fact]   // 10: F6 Suchfeld der Kopfzeile → Liste des Bands → Suchfeld „Artefakte“ → Liste der Artefakte → Detail
    public void F6_Folge_im_Bereich_Artefakte() => Check("""
        showArtifacts();
        astate(ARTS());
        const where = () => {
          const a = document.activeElement;
          if (a === byId('central-search')) return 'kopf';
          if (listEl.contains(a)) return 'liste';
          if (a === asearch) return 'suche';
          if (atree.contains(a)) return 'artefakte';
          if (a === adetail || adetail.contains(a)) return 'detail';
          return a.id || a.tagName;
        };
        byId('central-search').focus();
        const seen = [];
        for (let i = 0; i < 5; i++) { docKey('F6', 117); seen.push(where()); }
        eq(seen, ['liste', 'suche', 'artefakte', 'detail', 'kopf'], 'F6 durch die fünf Regionen');
        sortOpt('name').focus();
        docKey('F6', 117);
        eq(where(), 'artefakte', 'F6 aus der Werkzeugleiste: in die Liste der Artefakte');
        byId('central-search').focus();
        docKey('F6', 117, { shiftKey: true });
        eq(where(), 'detail', 'Umschalt+F6 rückwärts');
        eq([regionOrder('artifacts', false), regionOrder('artifacts', false, true), regionOrder('sessions', false, true), regionOrder('files', true, true),
            regionOrder('tasks', false, true), regionOrder('sessions', false)],
          [['search', 'list', 'artifacts-search', 'artifacts-tree', 'artifacts-detail'], ['search', 'list', 'talks', 'artifacts-search', 'artifacts-tree', 'artifacts-detail'],
            ['search', 'list', 'talks', 'detail'], ['search', 'list', 'talks', 'files-search', 'files-tree', 'files-preview'],
            ['search', 'list', 'talks', 'tasks-search', 'tasks-tree', 'tasks-detail'], ['search', 'list', 'detail']],
          'Regionen je Bereich (rein); „talks“ nach der Liste für Task 9 vorbereitet');
        onlyAllowed();
        """);

    [Fact]   // 4.2, 7, F3 a: Klick im Band wählt nur (kein Cockpit nach vorn), Eingabe auf einer Sitzung legt den Fokus ins Suchfeld
    public void Klick_im_Band_waehlt_nur_und_Eingabe_legt_den_Fokus_ins_Suchfeld() => Check("""
        showArtifacts();
        astate(ARTS());
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        eq([last('central-select'), count('central-front'), count('central-side-front')], [{ type: 'central-select', scope: 'session', key: RUN }, 0, 0],
          'Klick: wählt nur, kein Cockpit nach vorn');
        eq([achips(), top()], [['Sitzung „Läuft in Alpha“', 'Alpha'], ['a:k-farb']], 'Umfang = genau diese Sitzung, Chips nach 4.2');
        press(rowEl('s:' + RUN), 'Enter');
        eq([count('central-front'), document.activeElement === asearch], [0, true], 'Eingabe: Fokus ins Suchfeld „Artefakte“');
        rowEl('all').fire('click', { detail: 1 });
        eq(achips(), ['Alle Projekte'], 'Chip „Alle Projekte“');
        onlyAllowed();
        """);

    [Fact]   // 4.7, 10: Liste ohne Neubau, Projekt in der Zeile unter „Alle Projekte“, flach mit Ebene, Stelle und Zahl, Name nach 10
    public void Liste_ohne_Neubau_mit_Projekt_in_Alle_Projekte() => Check("""
        showArtifacts();
        astate(ARTS());
        eq(top(), ['a:k-mock', 'a:k-farb', 'a:k-ohne', 'a:k-beta'], 'Zuletzt nach dem jüngsten Bezug; gelöschte ausgeblendet');
        const f = arow('a:k-farb');
        eq([text(f, 'wb-artrow__name'), text(f, 'wb-artrow__at'), text(f, 'wb-artrow__pre'), text(f, 'wb-artrow__kind'), text(f, 'wb-artrow__ch'),
            text(f, 'wb-artrow__projname'), text(f, 'wb-artrow__sess'), text(f, 'wb-artrow__n'), text(f, 'wb-artrow__kicon')],
          ['Farbpalette Werkbank', '11:53', '', 'Seite', 'von dir verlinkt', 'Alpha', '„Läuft in Alpha“', '4 Bezüge', '\uE7C3'], 'Zeilen 1 und 2');
        const o = arow('a:k-ohne');
        eq([text(o, 'wb-artrow__projname'), text(o, 'wb-artrow__sess'), text(o, 'wb-artrow__kind'), one(o, 'wb-artrow__n').hidden],
          ['Ordner unbekannt', 'Sitzung 0b1c2d3e', 'Doc', true], 'ohne Ordner und ohne Titel (Kurzkennung, R1-1); ein Bezug ohne Zahl');
        eq([atree.getAttribute('aria-label'), f.getAttribute('aria-level'), f.getAttribute('aria-posinset'), f.getAttribute('aria-setsize'), f.getAttribute('title'),
            f.getAttribute('role'), f.getAttribute('aria-selected')], ['Artefakte und Bezüge', '1', '2', '4', 'Farbpalette Werkbank', 'treeitem', 'false'], 'flach: Ebene 1, Stelle 2 von 4');
        eq(f.getAttribute('aria-label'), 'Farbpalette Werkbank, Seite, von dir verlinkt 11:53, Projekt Alpha, Sitzung Läuft in Alpha, 4 Bezüge', 'Name nach 10');
        eq(arows().map(r => r.getAttribute('tabindex')), ['0', '-1', '-1', '-1'], 'ein Tab-Halt (rollender tabindex)');
        astate(ARTS().map(a => (a.key === 'k-farb' ? { ...a, title: 'Farbpalette Werkbank 2' } : a)));
        eq([arow('a:k-farb') === f, text(f, 'wb-artrow__name')], [true, 'Farbpalette Werkbank 2'], 'neuer Stand: dieselbe Zeile, kein Neubau');
        rowEl(PK).fire('click', { detail: 1 });
        eq([top(), one(f, 'wb-artrow__proj').hidden, arow('a:k-farb') === f, f.getAttribute('aria-posinset'), f.getAttribute('aria-setsize')],
          [['a:k-mock', 'a:k-farb'], true, true, '2', '2'], 'Projekt: nur seine Artefakte, ohne Projekt in der Zeile, dieselbe Zeile');
        eq(achips(), ['Alpha', P], 'Chips Projekt und Pfad');
        onlyAllowed();
        """);

    [Fact]   // 4.7, 10: Pfeil nur ab zwei Bezügen im Umfang; → und ← klappen; höchstens drei Bezüge, dann „‹n› weitere Bezüge zeigen“
    public void Pfeil_nur_ab_zwei_Bezuegen_Pfeiltasten_klappen_und_hoechstens_drei_Bezuege() => Check("""
        showArtifacts();
        astate(ARTS());
        const f = arow('a:k-farb'), m = arow('a:k-mock');
        eq([f.getAttribute('aria-expanded'), text(f, 'wb-artrow__twisty'), m.getAttribute('aria-expanded'), text(m, 'wb-artrow__twisty')],
          ['false', '\uE76C', null, ''], 'Pfeil nur ab zwei Bezügen, sonst derselbe Leerraum');
        one(f, 'wb-artrow__twisty').fire('click', { detail: 1 });
        eq([f.getAttribute('aria-expanded'), akeys().slice(1, 6), f.getAttribute('aria-selected')],
          ['true', ['a:k-farb', 'b:k-farb:0', 'b:k-farb:1', 'b:k-farb:2', 'm:k-farb'], 'false'], 'Pfeil klappt nur; höchstens drei Bezüge');
        eq(text(arow('m:k-farb'), 'wb-artrow__more'), '1 weiteren Bezug zeigen', 'Einzahl');
        const b1 = arow('b:k-farb:1');
        eq([text(b1, 'wb-artrow__when'), text(b1, 'wb-artrow__bw'), text(b1, 'wb-artrow__bs'), text(b1, 'wb-artrow__bpname'), text(b1, 'wb-artrow__who'),
            one(b1, 'wb-artrow__ver').hidden, b1.getAttribute('aria-level'), b1.getAttribute('aria-posinset'), b1.getAttribute('aria-setsize')],
          ['08:25', 'geändert', 'Zweite in Alpha', 'Alpha', 'Agent', true, '2', '2', '4'], 'Bezugszeile: Zeit, Wort, Sitzung, Projekt, wer; Stelle 2 von 4');
        eq(b1.getAttribute('aria-label'), 'geändert 08:25, Sitzung Zweite in Alpha, Projekt Alpha, Agent', 'Name des Bezugs nach 10');
        eq([text(arow('b:k-farb:0'), 'wb-artrow__who'), text(arow('b:k-farb:0'), 'wb-artrow__bicon')], ['', '\uE71B'], 'Lead ohne Wort; Symbol des Bezugs');
        arow('m:k-farb').fire('click', { detail: 1 });
        eq([akeys().slice(1, 7), text(arow('m:k-farb'), 'wb-artrow__more')],
          [['a:k-farb', 'b:k-farb:0', 'b:k-farb:1', 'b:k-farb:2', 'b:k-farb:3', 'm:k-farb'], 'Weniger Bezüge zeigen'], 'alle Bezüge');
        arow('m:k-farb').fire('click', { detail: 1 });
        eq(akeys().includes('b:k-farb:3'), false, 'wieder drei');
        f.focus();
        press(f, 'ArrowLeft');
        eq([f.getAttribute('aria-expanded'), akeys().includes('b:k-farb:0')], ['false', false], '← klappt zu');
        press(f, 'ArrowRight');
        eq([f.getAttribute('aria-expanded'), document.activeElement === f], ['true', true], '→ klappt auf');
        press(f, 'ArrowRight');
        const b0 = arow('b:k-farb:0');
        eq([document.activeElement === b0, b0.getAttribute('aria-selected'), b0.getAttribute('tabindex')], [true, 'true', '0'], '→ aufgeklappt: zum ersten Bezug, gewählt');
        press(b0, 'ArrowLeft');
        eq([document.activeElement === f, f.getAttribute('aria-selected'), f.getAttribute('aria-expanded'), b0.getAttribute('tabindex')], [true, 'true', 'true', '-1'],
          '← vom Bezug zum Artefakt');
        press(f, 'ArrowDown');
        eq(document.activeElement === arow('b:k-farb:0'), true, '↓ in die Bezüge');
        press(document.activeElement, 'End');
        eq(document.activeElement === arow('a:k-beta'), true, 'Ende');
        press(document.activeElement, 'Home');
        eq([document.activeElement === arow('a:k-mock'), arow('a:k-mock').getAttribute('aria-selected')], [true, 'true'], 'Pos1 wählt');
        press(document.activeElement, 'ArrowDown', { repeat: true });
        eq(document.activeElement === arow('a:k-farb'), true, 'gehaltenes ↓ läuft weiter (Pfeile wiederholen wie in jeder Liste)');
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        eq([akeys(), arow('a:k-farb').getAttribute('aria-expanded')], [['a:k-farb', 'b:k-farb:0', 'b:k-farb:2'], 'true'],
          'Sitzung: nur ihre Bezüge im Umfang; aufgeklappt bleibt (Speicher der Seite)');
        onlyAllowed();
        """);

    [Fact]   // 4.7, 4.12: höchstens 200 Zeilen gezeichnet, dann „‹n› weitere Artefakte zeigen“; Suche wirkt auf alle
    public void Hoechstens_200_Zeilen_und_weitere_Artefakte_zeigen() => Check("""
        showArtifacts();
        const many = [];
        for (let i = 0; i < 450; i++) many.push(art('n' + String(i).padStart(3, '0'), { title: 'Viele ' + String(i).padStart(3, '0') }));
        astate(many);
        eq([top().length, akeys().includes('x:more'), text(arow('x:more'), 'wb-artrow__more'), arow('a:n000').getAttribute('aria-setsize'),
            arow('x:more').getAttribute('aria-level')], [200, true, '200 weitere Artefakte zeigen', '201', '1'], '200 Zeilen, dann „weitere“');
        arow('x:more').fire('click', { detail: 1 });
        eq([top().length, text(arow('x:more'), 'wb-artrow__more')], [400, '50 weitere Artefakte zeigen'], '200 mehr');
        arow('x:more').focus();
        press(arow('x:more'), 'Enter');
        eq([top().length, arow('x:more'), document.activeElement === arow('a:n400')], [450, null, true], 'Eingabe zeigt den Rest; der Fokus geht auf die erste neue Zeile');
        typeIn(asearch, 'Viele 44');
        eq([top().length, arow('x:more')], [10, null], 'Suche über alle');
        onlyAllowed();
        """);

    [Fact]
    public void Unter_der_Maus_haelt_die_Anordnung_und_jeder_Wechsel_setzt_sie_zurueck() => Check("""
        showArtifacts();
        let cur = ARTS();
        astate(cur);
        const ls = byId('central-artifacts-list-scroll');
        ls.fire('pointerenter');
        const next = cur.filter(a => a.key !== 'k-ohne').map(a => (a.key === 'k-beta' ? { ...a, refs: [aref(G(4), 'updated', loc(21, '12:05')), ...a.refs] } : a));
        next.push(art('k-neu', { title: 'Neues Artefakt', refs: [aref(RUN, 'created', loc(21, '12:00'))] }));
        astate(next);
        eq(top(), ['a:k-mock', 'a:k-farb', 'a:k-beta', 'a:k-neu'], 'unter der Maus: Folge bleibt, Neues hinten, Entferntes weg');
        eq(arows().map(r => r.getAttribute('aria-posinset')), ['1', '2', '3', '4'], 'Stelle wie gezeichnet');
        cur = next;
        let minute = 20;
        const bump = key => {
          minute++;
          cur = cur.map(a => (a.key === key ? { ...a, refs: [aref(a.refs[0].session, 'read', loc(21, `12:${minute}`)), ...a.refs] } : a));
          astate(cur);
        };
        bump('k-farb');
        eq(top(), ['a:k-mock', 'a:k-farb', 'a:k-beta', 'a:k-neu'], 'neue Daten unter der Maus: gehalten');
        sortOpt('name').fire('click', { detail: 1 });
        eq(top(), ['a:k-beta', 'a:k-farb', 'a:k-neu', 'a:k-mock'], 'Sortierung: sofort');
        sortOpt('recent').fire('click', { detail: 1 });
        eq(top(), ['a:k-farb', 'a:k-beta', 'a:k-neu', 'a:k-mock'], 'zurück auf Zuletzt: sofort');
        bump('k-mock');
        eq(top(), ['a:k-farb', 'a:k-beta', 'a:k-neu', 'a:k-mock'], 'gehalten');
        typeIn(asearch, 'e');
        eq(top(), ['a:k-mock', 'a:k-farb', 'a:k-beta', 'a:k-neu'], 'Suche: sofort');
        typeIn(asearch, '');
        bump('k-neu');
        eq(top(), ['a:k-mock', 'a:k-farb', 'a:k-beta', 'a:k-neu'], 'gehalten');
        rowEl(PK).fire('click', { detail: 1 });
        eq(top(), ['a:k-neu', 'a:k-mock', 'a:k-farb'], 'Umfang: sofort');
        rowEl('all').fire('click', { detail: 1 });
        bump('k-beta');
        eq(top(), ['a:k-neu', 'a:k-mock', 'a:k-farb', 'a:k-beta'], 'gehalten');
        adel.fire('click', { detail: 1 });
        eq(top(), ['a:k-beta', 'a:k-neu', 'a:k-mock', 'a:k-farb', 'a:k-weg'], '„Gelöschte zeigen“: sofort');
        bump('k-farb');
        eq(top(), ['a:k-beta', 'a:k-neu', 'a:k-mock', 'a:k-farb', 'a:k-weg'], 'gehalten');
        periodOpt('today').fire('click', { detail: 1 });
        eq(top(), ['a:k-farb', 'a:k-beta', 'a:k-neu', 'a:k-mock', 'a:k-weg'], 'Zeitraum: sofort');
        bump('k-weg');
        ls.fire('pointerleave');
        eq(top(), ['a:k-weg', 'a:k-farb', 'a:k-beta', 'a:k-neu', 'a:k-mock'], 'nach dem Verlassen: Zuletzt');
        onlyAllowed();
        """);

    [Fact]   // 4.6, 10: Suche filtert sofort und markiert mit mark; Esc leert bzw. geht in die Liste des Bands; ↓ in die Liste
    public void Suche_markiert_mit_mark_Esc_und_Pfeil() => Check("""
        showArtifacts();
        astate(ARTS());
        const clear = byId('central-artifacts-search-clear');
        typeIn(asearch, 'farb');
        const nameEl = one(arow('a:k-farb'), 'wb-artrow__name');
        const mark = walk(nameEl, n => n.tagName === 'MARK')[0] ?? null;
        eq([top(), mark ? mark.textContent : null, mark ? mark.className : null, nameEl.textContent, clear.hidden, arow('a:k-farb').getAttribute('aria-label').startsWith('Farbpalette Werkbank,')],
          [['a:k-farb'], 'Farb', 'wb-match', 'Farbpalette Werkbank', false, true], 'Treffer im Titel markiert; der Name bleibt');
        typeIn(asearch, 'zzz');
        eq([top(), aempty.hidden, text(aempty, 'wb-artarea__empty-title'), aempty.getAttribute('role')], [[], false, 'Kein Artefakt passt zu „zzz“.', 'status'],
          'ohne Treffer');
        walk(aempty, n => n.tagName === 'BUTTON')[0].fire('click', { detail: 1 });
        eq([asearch.value, top().length, document.activeElement === asearch, aempty.hidden], ['', 4, true, true], '„Suche leeren“');
        typeIn(asearch, 'farb');
        asearch.focus();
        press(asearch, 'Escape');
        eq([asearch.value, top().length, clear.hidden], ['', 4, true], 'Esc leert');
        press(asearch, 'Escape');
        eq(listEl.contains(document.activeElement), true, 'Esc im leeren Feld: Liste des Bands');
        asearch.focus();
        press(asearch, 'ArrowDown');
        eq([atree.contains(document.activeElement), document.activeElement.getAttribute('tabindex'), document.activeElement.dataset.key], [true, '0', 'a:k-farb'],
          '↓: in die Liste der Artefakte, auf den Tab-Halt (er blieb beim gefilterten k-farb)');
        onlyAllowed();
        """);

    [Fact]   // Sortierung als radiogroup (ein Tab-Halt, Pfeile) schickt central-prefs mit artifactsSort; config stellt sie
    public void Sortierung_als_radiogroup_schickt_central_prefs_mit_artifactsSort() => Check("""
        showArtifacts();
        astate(ARTS());
        eq([asort.getAttribute('role'), asort.getAttribute('aria-label'), ['recent', 'name', 'created'].map(v => [sortOpt(v).getAttribute('aria-checked'), sortOpt(v).getAttribute('tabindex')])],
          ['radiogroup', 'Sortierung', [['true', '0'], ['false', '-1'], ['false', '-1']]], 'Segmentleiste mit rollendem tabindex');
        sortOpt('name').fire('click', { detail: 1 });
        eq([last('central-prefs'), top(), sortOpt('name').getAttribute('aria-checked'), sortOpt('name').getAttribute('tabindex')],
          [{ type: 'central-prefs', listMode: 'project', period: 'all', onlyActive: false, artifactsSort: 'name' }, ['a:k-beta', 'a:k-farb', 'a:k-ohne', 'a:k-mock'], 'true', '0'],
          'Name: central-prefs mit artifactsSort, Folge nach Name');
        sortOpt('name').focus();
        press(sortOpt('name'), 'ArrowRight');
        eq([last('central-prefs').artifactsSort, document.activeElement === sortOpt('created'), top()], ['created', true, ['a:k-mock', 'a:k-ohne', 'a:k-beta', 'a:k-farb']],
          '→ wählt „Erstellt“: frühester Bezug, neueste zuerst');
        const f = arow('a:k-farb');
        eq([text(f, 'wb-artrow__pre'), one(f, 'wb-artrow__pre').hidden, text(f, 'wb-artrow__at')], ['erstellt', false, 'Mo 19.10.'], 'nach „Erstellt“ mit Vorsatz');
        const n = count('central-prefs');
        sortOpt('created').fire('click', { detail: 1 });
        eq(count('central-prefs'), n, 'gleiche Wahl schickt nichts');
        periodOpt('7d').fire('click', { detail: 1 });
        eq(last('central-prefs'), { type: 'central-prefs', listMode: 'project', period: '7d', onlyActive: false }, 'Zeitraum: ohne artifactsSort (fehlt es, bleibt der Wert)');
        advance(6000);
        config({ period: '7d', artifactsSort: 'name' });
        eq([sortOpt('name').getAttribute('aria-checked'), top()[0]], ['true', 'a:k-beta'], 'config stellt die Sortierung');
        config({ period: '7d', artifactsSort: 'quer' });
        eq(sortOpt('recent').getAttribute('aria-checked'), 'true', 'unbekannter Wert: Standard Zuletzt');
        onlyAllowed();
        """);

    [Fact]   // gelöschte ausgeblendet; Schalter „Gelöschte zeigen ‹n›“ nur mit gelöschten im Umfang; „nur gelöschte“
    public void Schalter_Geloeschte_zeigen_nur_mit_geloeschten() => Check("""
        showArtifacts();
        astate(ARTS());
        eq([adel.hidden, adel.getAttribute('role'), adel.getAttribute('aria-checked'), adel.getAttribute('aria-label'), text(adel, 'wb-artarea__n'),
            acount().textContent, tabA.getAttribute('aria-label')],
          [false, 'switch', 'false', 'Gelöschte zeigen, 1', '1', '4', 'Artefakte, 4'], 'Schalter mit Zahl; der Reiter zählt gelöschte nicht');
        adel.fire('click', { detail: 1 });
        const w = arow('a:k-weg');
        eq([adel.getAttribute('aria-checked'), top().includes('a:k-weg'), w.className.split(' ').includes('wb-artrow--gone'), one(w, 'wb-artmark').hidden,
            text(w, 'wb-artmark'), w.getAttribute('aria-label').endsWith(', gelöscht'), acount().textContent],
          ['true', true, true, false, 'gelöscht', true, '4'], 'gezeigt: gedimmt mit Marke, Name mit „gelöscht“; Zahl am Reiter bleibt');
        rowEl(BK).fire('click', { detail: 1 });
        eq([adel.hidden, top()], [true, ['a:k-beta']], 'ohne gelöschte im Umfang: kein Schalter');
        rowEl('all').fire('click', { detail: 1 });
        adel.fire('click', { detail: 1 });
        astate(ARTS().filter(a => a.key !== 'k-farb'));
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        eq([top(), aempty.hidden, text(aempty, 'wb-artarea__empty-title'), adel.hidden], [[], false, 'Hier gibt es nur gelöschte Artefakte.', false], 'nur gelöschte');
        walk(aempty, n => n.tagName === 'BUTTON')[0].fire('click', { detail: 1 });
        eq([adel.getAttribute('aria-checked'), top(), document.activeElement === adel], ['true', ['a:k-weg'], true], '„Gelöschte zeigen“ schaltet den Schalter');
        onlyAllowed();
        """);

    [Fact]   // 4.5, 4.12: Laden mit sechs stillen Platzhaltern und aria-busy; Leiste bei failed, der letzte Stand bleibt
    public void Laden_mit_sechs_Platzhaltern_und_Leiste_bei_failed_mit_letztem_Stand() => Check("""
        showArtifacts();
        const loading = byId('central-artifacts-loading');
        eq([loading.hidden, walk(loading, n => n.className === 'wb-artarea__skel').length, atree.getAttribute('aria-busy'), acount().hidden,
            tabA.getAttribute('aria-label'), aempty.hidden, awide.hidden, adetail.children.length, adel.hidden],
          [false, 6, 'true', true, 'Artefakte', true, true, 0, true], 'lädt: sechs stille Platzhalter, aria-busy, keine Zahl, Detail leer');
        astate([], { failed: true });
        eq([loading.hidden, abars.children.length, text(abars, 'wb-artarea__notice-title')], [false, 1, 'Das Artefakt-Verzeichnis ließ sich gerade nicht lesen.'],
          'gescheitert vor dem ersten Stand: Leiste, es lädt weiter');
        astate(ARTS());
        eq([loading.hidden, atree.getAttribute('aria-busy'), top().length, abars.children.length, acount().textContent, text(adetail, 'wb-empty__title')],
          [true, null, 4, 0, '4', 'Kein Artefakt gewählt'], 'erster Stand');
        astate([], { failed: true });
        const bar = abars.children[0];
        eq([top().length, bar.getAttribute('role'), text(bar, 'wb-artarea__notice-title'), text(bar, 'wb-artarea__notice-text'), text(bar, 'wb-icon'), acount().textContent],
          [4, 'status', 'Das Artefakt-Verzeichnis ließ sich gerade nicht lesen.',
            'Vielleicht schreibt ein Cockpit hinein. Die Zentrale versucht es gleich wieder; bis dahin steht hier der letzte Stand. Einzelheiten stehen im Protokoll der Zentrale.',
            '\uE7BA', '4'], 'gescheitert: Leiste, der letzte Stand bleibt');
        astate([], { failed: true });
        eq(abars.children[0] === bar, true, 'gleiche Leiste nicht neu gebaut (role status meldet sich einmal)');
        astate(ARTS());
        eq(abars.children.length, 0, 'nächster Erfolg: Leiste weg');
        onlyAllowed();
        """);

    [Fact]   // die Lesezeile steht im Bereich im Kopf (mit dem Wortlaut des Umfangs), nicht unter der Liste des Bands
    public void Lesezeile_im_Kopf_statt_im_Band() => Check("""
        open();
        config();
        projects();
        host('central-reading', { reading: { done: 2, total: 44, percent: 18, paused: false } });
        const bandReading = () => walk(byId('central-notes'), n => n.className === 'wb-reading__text')[0] ?? null;
        eq([bandReading() ? bandReading().textContent : null, byId('central-notes').hidden], ['Liest nach … 3 von 44 Projekten, 18 %', false], 'Band: wie bisher');
        tabA.fire('click', { detail: 1 });
        astate(ARTS());
        const bar = byId('central-artifacts-reading-bar');
        eq([bandReading(), byId('central-notes').hidden, aread.hidden, text(aread, 'wb-artarea__readtext'), bar.getAttribute('aria-valuenow'), bar.getAttribute('aria-label'),
            bar.getAttribute('role'), one(bar, 'wb-progress__fill').style.getPropertyValue('--wb-pct')],
          [null, true, false, 'Liest nach … 3 von 44 Projekten, 18 %', '18', 'Nachlesen', 'progressbar', '18%'], 'im Bereich: im Kopf, nicht im Band');
        rowEl(PK).fire('click', { detail: 1 });
        host('central-reading', { reading: { done: 0, total: 1, percent: 40, paused: true } });
        eq(text(aread, 'wb-artarea__readtext'), 'Liest dieses Projekt nach … 40 % (pausiert, solange die Zentrale nicht aktiv ist)', 'Projekt, pausiert (Host)');
        host('central-reading', { reading: { done: 0, total: 1, percent: 41, paused: false } });
        win.fire('blur');
        eq(text(aread, 'wb-artarea__readtext'), 'Liest dieses Projekt nach … 41 % (pausiert, solange die Zentrale nicht aktiv ist)', 'Fenster nicht aktiv');
        win.fire('focus');
        host('central-reading', { reading: null });
        eq([aread.hidden, text(aread, 'wb-artarea__readtext'), bar.getAttribute('aria-valuenow'), one(bar, 'wb-progress__fill').style.getPropertyValue('--wb-pct')],
          [true, '', null, ''], 'fertig: die Zeile verschwindet und behält keinen alten Stand (Fix-Runde 1 von Task 8, Code K1)');
        host('central-reading', { reading: { done: 0, total: 1, percent: 10, paused: false } });
        tabS.fire('click', { detail: 1 });
        eq(bandReading() ? bandReading().textContent : null, 'Liest frühere Sitzungen nach … 10 %', 'zurück in „Sitzungen“: wieder im Band');
        onlyAllowed();
        """);

    [Fact]   // 4.2, 4.12, Schwerpunkt 3: ein gewähltes Artefakt bleibt beim Umfangswechsel nur im neuen Umfang; zusammengelegt folgt die Wahl
    public void Gewaehltes_Artefakt_bleibt_beim_Umfangswechsel_nur_im_neuen_Umfang() => Check("""
        showArtifacts();
        astate(ARTS());
        eq([text(adetail, 'wb-empty__title'), text(adetail, 'wb-empty__text'), asplit.dataset.pick], ['Kein Artefakt gewählt', 'Wähle in der Liste ein Artefakt.', 'none'],
          'beim ersten Zeigen ist nichts gewählt');
        arow('a:k-farb').fire('click', { detail: 1 });
        const region = () => adetail.children[0] ?? null;
        eq([arow('a:k-farb').getAttribute('aria-selected'), region().getAttribute('role'), region().getAttribute('aria-label'), asplit.dataset.pick],
          ['true', 'region', 'Artefakt: Farbpalette Werkbank', 'some'], 'Klick wählt, Detail sofort');
        rowEl(PK).fire('click', { detail: 1 });
        eq([arow('a:k-farb').getAttribute('aria-selected'), region().getAttribute('aria-label')], ['true', 'Artefakt: Farbpalette Werkbank'], 'im neuen Umfang: bleibt gewählt');
        rowEl(BK).fire('click', { detail: 1 });
        eq([top(), text(adetail, 'wb-empty__title'), asplit.dataset.pick], [['a:k-beta'], 'Kein Artefakt gewählt', 'none'], 'außerhalb des Umfangs: nichts gewählt');
        rowEl('all').fire('click', { detail: 1 });
        eq(arow('a:k-farb').getAttribute('aria-selected'), 'false', 'zurück: bleibt abgewählt');
        arow('a:k-mock').fire('click', { detail: 1 });
        astate(ARTS().map(a => (a.key === 'k-mock' ? { ...a, key: 'k-mock2', aliases: ['k-mock'] } : a)));
        eq([arow('a:k-mock2').getAttribute('aria-selected'), toastTexts()], ['true', []], 'zusammengelegt: die Wahl folgt dem neuen Schlüssel, ohne Hinweis');
        astate(ARTS().filter(a => a.key !== 'k-mock'));
        eq([top().includes('a:k-mock2'), text(adetail, 'wb-empty__title'), toastTexts()], [false, 'Kein Artefakt gewählt', ['Das Artefakt gibt es nicht mehr.']],
          'verschwunden: Hinweis (4.14)');
        onlyAllowed();
        """);

    [Fact]   // 4.2: Ordner-Zeile der Sitzung („Ganzes Projekt zeigen“) und Unterordner-Zeile des Projekts („Alle Projekte zeigen“)
    public void Ordner_Zeile_und_Unterordner_Zeile() => Check("""
        showArtifacts();
        astate([...ARTS(), art('k-doku', { title: 'Doku-Seite', refs: [aref(G(5), 'created', loc(21, '10:30'))] })]);
        eq(asub.hidden, true, 'Alle Projekte: keine Zeile');
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        eq([asub.hidden, byId('central-artifacts-sub-text').textContent, asubAct.dataset.act, asubAct.textContent, asub.getAttribute('role')],
          [false, 'Im Ordner dieser Sitzung gibt es 1 weiteres Artefakt.', 'whole-project', 'Ganzes Projekt zeigen', 'presentation'], 'Ordner-Zeile der Sitzung');
        asubAct.focus();
        asubAct.fire('click', { detail: 1 });
        eq([last('central-select'), rowEl(PK).getAttribute('aria-selected'), top()], [{ type: 'central-select', scope: 'project', key: P }, 'true', ['a:k-mock', 'a:k-farb']],
          '„Ganzes Projekt zeigen“ wählt das Projekt');
        eq([asub.hidden, byId('central-artifacts-sub-text').textContent, asubAct.dataset.act, asubAct.textContent],
          [false, '1 Artefakt stammt aus Sitzungen in einem Unterordner dieses Ordners.', 'all-projects', 'Alle Projekte zeigen'], 'Unterordner-Zeile des Projekts');
        asubAct.fire('click', { detail: 1 });
        eq([last('central-select'), asub.hidden, atree.contains(document.activeElement)], [{ type: 'central-select', scope: 'all' }, true, true],
          '„Alle Projekte zeigen“; der Knopf verschwindet, der Fokus geht in die Liste');
        onlyAllowed();
        """);

    [Fact]   // 4.2, 4.12: angehängtes Cockpit, keine Artefakte, liest nach, Zeitraum ohne Treffer
    public void Angehaengtes_Cockpit_und_leere_Zustaende() => Check("""
        open();
        config();
        state([row('pid:4711', { cwd: P, source: 'terminal', open: 'inTerminal', state: 'idle', attached: true, pid: 4711, title: 'Angehängt' }),
          row(RUN, { cwd: P, title: 'Läuft in Alpha' }), row(G(4), { cwd: B, title: 'In Beta' })], { folders: [folder(P), folder(B)] });
        tabA.fire('click', { detail: 1 });
        astate(ARTS());
        rowEl('s:pid:4711').fire('click', { detail: 1 });
        eq([awide.hidden, text(awide, 'wb-empty__title'), text(awide, 'wb-empty__text'), asplit.hidden, byId('central-artifacts-toolbar').hidden, acount().hidden],
          [false, 'Keine Sitzungskennung', 'Ein angehängtes Cockpit meldet keine Kennung – ihm lassen sich keine Artefakte zuordnen.', true, true, true],
          'angehängt: leerer Zustand über die ganze Breite');
        const allButton = walk(awide, n => n.tagName === 'BUTTON')[0];
        eq([allButton.className, allButton.textContent], ['wb-linkbtn', 'Alle Projekte zeigen'], 'Textknopf nach 4.12 (Fix-Runde 1, Code K7)');
        allButton.fire('click', { detail: 1 });
        eq([last('central-select'), awide.hidden, top().length], [{ type: 'central-select', scope: 'all' }, true, 4], '„Alle Projekte zeigen“');
        astate([]);
        eq([awide.hidden, text(awide, 'wb-empty__title'), walk(awide, n => n.tagName === 'BUTTON').length, asplit.hidden], [false, 'Noch keine Artefakte', 0, true],
          'keine überhaupt: ohne Knopf');
        host('central-reading', { reading: { done: 3, total: 44, percent: 5, paused: false } });
        eq([awide.hidden, aempty.hidden, text(aempty, 'wb-artarea__empty-title'), text(aempty, 'wb-artarea__empty-text')],
          [true, false, 'Noch keine Artefakte gefunden.', 'Die Zentrale liest noch nach – die Liste füllt sich.'], 'liest nach, noch nichts');
        host('central-reading', { reading: null });
        astate(ARTS());
        rowEl(BK).fire('click', { detail: 1 });
        periodOpt('today').fire('click', { detail: 1 });
        eq([top(), text(aempty, 'wb-artarea__empty-title'), aempty.getAttribute('role')], [[], 'Keine Artefakte in diesem Zeitraum.', 'status'], 'Zeitraum ohne Treffer');
        walk(aempty, n => n.tagName === 'BUTTON')[0].fire('click', { detail: 1 });
        eq([last('central-prefs').period, top()], ['all', ['a:k-beta']], '„Zeitraum: Alle“');
        onlyAllowed();
        """);

    [Fact]   // Zahl am Reiter in allen Bereichen (ohne Suche, ohne gelöschte), ohne Zeichnen der versteckten Liste
    public void Zahl_am_Reiter_in_allen_Bereichen_ohne_Arbeit_im_Verborgenen() => Check("""
        open();
        config();
        projects();
        eq([acount().hidden, tabA.getAttribute('aria-label')], [true, 'Artefakte'], 'vor dem ersten Stand keine Zahl');
        astate(ARTS());
        eq([acount().hidden, acount().textContent, acount().getAttribute('aria-hidden'), tabA.getAttribute('aria-label'), arows().length],
          [false, '4', 'true', 'Artefakte, 4', 0], 'Zahl auch im Bereich „Sitzungen“; die Liste wird erst gezeigt gezeichnet');
        rowEl(PK).fire('click', { detail: 1 });
        eq([acount().textContent, tabA.getAttribute('aria-label')], ['2', 'Artefakte, 2'], 'Zahl folgt der Auswahl links');
        tabA.fire('click', { detail: 1 });
        eq(top(), ['a:k-mock', 'a:k-farb'], 'gezeigt: gezeichnet');
        typeIn(asearch, 'farb');
        eq(acount().textContent, '2', 'ohne Suche des Bereichs');
        astate([]);
        eq([acount().hidden, tabA.getAttribute('aria-label')], [true, 'Artefakte'], 'ohne Artefakte keine Zahl');
        onlyAllowed();
        """);

    [Fact]   // Klick auf den leeren Pfeilplatz wählt; ein gewählter, nicht gezeichneter Bezug markiert sein Artefakt
    public void Pfeilplatz_waehlt_und_verborgener_Bezug_markiert_sein_Artefakt() => Check("""
        showArtifacts();
        astate(ARTS());
        one(arow('a:k-mock'), 'wb-artrow__twisty').fire('click', { detail: 1 });
        eq([arow('a:k-mock').getAttribute('aria-selected'), region() ? region().getAttribute('aria-label') : null], ['true', 'Artefakt: Zentrale – Mockup'],
          'ohne Pfeil (ein Bezug): der Klick auf den Leerraum wählt die Zeile');
        one(arow('a:k-farb'), 'wb-artrow__twisty').fire('click', { detail: 1 });
        arow('b:k-farb:1').fire('click', { detail: 1 });
        eq(arow('b:k-farb:1').getAttribute('aria-selected'), 'true', 'Bezug gewählt');
        one(arow('a:k-farb'), 'wb-artrow__twisty').fire('click', { detail: 1 });
        eq([arow('b:k-farb:1'), arow('a:k-farb').getAttribute('aria-selected'), arow('a:k-farb').getAttribute('tabindex')], [null, 'true', '0'],
          'zugeklappt: das Artefakt des Bezugs ist markiert und hält den Tab-Halt');
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        eq(arow('a:k-farb').getAttribute('aria-selected'), 'true', 'Umfang mit dem Artefakt, aber ohne diesen Bezug: das Artefakt bleibt markiert');
        onlyAllowed();
        """.Replace("region()", "(adetail.children[0] ?? null)"));

    [Fact]
    public void Neuer_Titel_der_Sitzung_unter_der_Maus_haelt_die_Folge() => Check("""
        showArtifacts();
        let cur = [...ARTS(), art('k-zwei', { title: 'Zweites in der Sitzung', refs: [aref(RUN, 'created', loc(21, '11:00'))] })];
        astate(cur);
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        eq(top(), ['a:k-farb', 'a:k-zwei'], 'Sitzung: k-farb 11:53, k-zwei 11:00');
        byId('central-artifacts-list-scroll').fire('pointerenter');
        astate(cur.map(a => (a.key === 'k-zwei' ? { ...a, refs: [aref(RUN, 'read', loc(21, '12:05')), ...a.refs] } : a)));
        eq(top(), ['a:k-farb', 'a:k-zwei'], 'neue Daten unter der Maus: gehalten');
        state([
          row(RUN, { cwd: P, source: 'cockpit', open: 'inCockpit', state: 'working', pid: 4711, title: 'Neuer Titel von Claude' }),
          row(G(2), { cwd: P, title: 'Zweite in Alpha' }), row(G(3), { cwd: null, title: 'Ohne Ordner' }), row(G(4), { cwd: B, title: 'In Beta' }),
        ], { folders: [folder(P), folder(B)] });
        eq([achips()[0], top()], ['Sitzung „Neuer Titel von Claude“', ['a:k-farb', 'a:k-zwei']], 'Chip neu, Folge bleibt (nur die Anzeige des Umfangs änderte sich)');
        byId('central-artifacts-list-scroll').fire('pointerleave');
        eq(top(), ['a:k-zwei', 'a:k-farb'], 'nach dem Verlassen: Zuletzt');
        onlyAllowed();
        """);

    [Fact]   // Claude löscht das gewählte Artefakt, „Gelöschte zeigen“ ist aus – Hinweis statt stillem Verschwinden
    public void Geloeschtes_gewaehltes_Artefakt_mit_Hinweis() => Check("""
        showArtifacts();
        astate(ARTS());
        arow('a:k-mock').fire('click', { detail: 1 });
        astate(ARTS().map(a => (a.key === 'k-mock' ? { ...a, deleted: true, refs: [aref(G(2), 'deleted', loc(21, '12:05')), ...a.refs] } : a)));
        eq([top().includes('a:k-mock'), text(adetail, 'wb-empty__title'), toastTexts()], [false, 'Kein Artefakt gewählt', ['Das Artefakt gibt es nicht mehr.']],
          'gelöscht und ausgeblendet: Hinweis (4.12, 4.14)');
        onlyAllowed();
        """);

    [Fact]   // im Umfang „Sitzung“ ohne Sitzung in den Zeilen; Projekt mit vollem Namen im Tooltip
    public void Sitzung_nicht_in_jeder_Zeile_und_Projekt_mit_Tooltip() => Check("""
        showArtifacts();
        astate(ARTS());
        const f = arow('a:k-farb');
        eq([one(f, 'wb-artrow__proj').getAttribute('title'), one(f, 'wb-artrow__sess').hidden], ['Alpha', false], 'Alle Projekte: Projekt mit Tooltip, Sitzung da');
        one(f, 'wb-artrow__twisty').fire('click', { detail: 1 });
        eq(one(arow('b:k-farb:0'), 'wb-artrow__bp').getAttribute('title'), 'Alpha', 'Bezug: Projekt mit Tooltip');
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        const b0 = arow('b:k-farb:0');
        eq([one(f, 'wb-artrow__sess').hidden, f.getAttribute('aria-label').includes('Sitzung'), one(b0, 'wb-artrow__bs').hidden, b0.getAttribute('aria-label')],
          [true, false, true, 'von dir verlinkt 11:53'], 'Sitzung gewählt: Zeile und Bezug ohne die Sitzung');
        onlyAllowed();
        """);

    [Fact]   // nach Mitternacht gelten „heute“ und die Zeiten neu – Zahl am Reiter und Liste ohne neue Daten nachgeführt
    public void Nach_Mitternacht_Zahl_und_Zeiten_neu() => Check("""
        open();
        config({ period: 'today' });
        projects();
        astate([art('k-heute', { title: 'Von heute', refs: [aref(RUN, 'created', loc(21, '09:00'))] })]);
        tabA.fire('click', { detail: 1 });
        eq([acount().textContent, text(arow('a:k-heute'), 'wb-artrow__at')], ['1', '09:00'], 'heute 09:00');
        advance(12 * 3600 * 1000);   // über Mitternacht: die Seite zeichnet neu (scheduleMidnight)
        eq([acount().hidden, top(), text(aempty, 'wb-artarea__empty-title')], [true, [], 'Keine Artefakte in diesem Zeitraum.'],
          'nach Mitternacht: gestern liegt nicht mehr in „Heute“');
        periodOpt('all').fire('click', { detail: 1 });
        eq(text(arow('a:k-heute'), 'wb-artrow__at'), 'gestern 09:00', 'Zeit der Zeile neu');
        onlyAllowed();
        """);

    [Fact]   // untereinander rollt der Kopf mit; ohne Auswahl nimmt die Liste die Höhe; Fokus rollt bis zur Teilung
    public void Untereinander_Teilung_ohne_Auswahl_und_Fokus_rollt() => Check("""
        showArtifacts();
        astate(ARTS());
        const scroll = byId('central-artifacts-scroll');
        eq([asplit.dataset.pick, scroll.contains(byId('central-artifacts-top')), scroll.contains(asplit), scroll.contains(awide)], ['none', true, true, true],
          'ohne Auswahl: data-pick none; Kopf, Teilung und leerer Zustand in einer Rollfläche');
        arow('a:k-farb').fire('click', { detail: 1 });
        eq(asplit.dataset.pick, 'some', 'mit Auswahl');
        focusEvents = true;
        scroll.rect = { left: 400, right: 1000, top: 100, bottom: 400, width: 600, height: 300 };
        scroll.clientHeight = 300;
        scroll.scrollHeight = 600;
        scroll.scrollTop = 0;
        asplit.rect = { left: 400, right: 1000, top: 260, bottom: 560, width: 600, height: 300 };
        arow('a:k-mock').focus();
        eq(scroll.scrollTop, 160, 'Fokus in die Liste: die Rollfläche rollt bis zur Teilung');
        sortOpt('name').focus();
        eq(scroll.scrollTop, 0, 'Fokus in die Werkzeugleiste: an den Anfang');
        adetail.focus();
        eq(scroll.scrollTop, 160, 'Fokus ins Detail: bis zur Teilung');
        focusEvents = false;
        """);
}
