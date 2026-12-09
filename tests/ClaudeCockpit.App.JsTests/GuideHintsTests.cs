// GuideHintsTests.cs – Tests für guide-hints.js (Tabelle der Hinweise der „Ersten Anleitung“ und feste Texte)
// Zweck: 18 Hinweise, eindeutige sprachneutrale Kennungen, Wortlaute wörtlich aus G 2.1–2.3, 4–7, 10, Folgen und Symbolnamen der Legende (Muster FocusHintTests).
// Stand: 2026-12-05
namespace ClaudeCockpit.App.JsTests;

public sealed class GuideHintsTests
{
    private static void Check(string body) => JsModule.Load("guide-hints.js", "icons.js").Check(body);

    [Fact]
    public void Tabelle_vollstaendig_und_eindeutig() => Check("""
        eq(GUIDE_HINTS.length, 18, 'Anzahl');
        eq(Object.isFrozen(GUIDE_HINTS), true, 'eingefroren');
        const ids = GUIDE_HINTS.map(h => h.id);
        eq(new Set(ids).size, 18, 'eindeutig');
        for (const h of GUIDE_HINTS) {
          eq(/^[a-z]+(\.[a-z]+){1,3}$/.test(h.id), true, 'Kennung ' + h.id);
          eq(Number.isInteger(h.v) && h.v >= 1, true, 'Version ' + h.id);
          eq(['central', 'cockpit', 'agents'].includes(h.win), true, 'Fenster ' + h.id);
          eq(['bubble', 'chip'].includes(h.kind), true, 'Art ' + h.id);
          eq(['series', 'open', 'tab', 'detail', 'projects', 'session', 'working'].includes(h.trigger), true, 'Auslöser ' + h.id);
          eq(['right', 'left', 'below', 'above', null].includes(h.side), true, 'Seite ' + h.id);
          eq(['start', 'end', null].includes(h.align), true, 'Ausrichtung ' + h.id);
          eq(typeof hintText(h, 'title') === 'string' && hintText(h, 'title') !== '', true, 'Titel ' + h.id);
          for (const f of ['title', 'text', 'textEmpty', 'short', 'again']) eq(hintText(h, f).includes('<'), false, 'kein < in ' + h.id + '.' + f);
        }
        for (const [win, n] of [['central', 10], ['cockpit', 5], ['agents', 3]]) eq(GUIDE_HINTS.filter(h => h.win === win).length, n, 'Fenster ' + win);
        eq(GUIDE_HINTS.filter(h => h.kind === 'chip').map(h => h.id), ['cockpit.terminal', 'cockpit.offer'], 'Chips');
        for (const id of ['cockpit.terminal', 'cockpit.offer']) eq(hintText(hintById(id), 'short') !== '', true, 'short ' + id);
        for (const [win, list] of Object.entries(GUIDE_SERIES)) {
          for (const id of list) { eq(hintById(id) !== undefined, true, 'in Tabelle ' + id); eq(hintById(id).win, win, 'Fenster der Folge ' + id); eq(hintById(id).series, win, 'series ' + id); }
        }
        eq(GUIDE_SERIES.central.length, 4, 'Zentrale 4');
        eq(GUIDE_SERIES.cockpit, ['cockpit.tools', 'cockpit.sidebar', 'cockpit.windows'], 'Cockpit');
        eq(GUIDE_SERIES.agents.length, 3, 'Agentenfenster 3');
        eq(GUIDE_WINDOW_LABELS, { central: 'Zentrale', cockpit: 'Cockpit', agents: 'Agentenfenster' }, 'Fensternamen');
        eq(NOT_READY_WORKING, 'working', 'Code working');
        eq(GUIDE_LANG, 'de', 'Sprache');
        eq(knownItems().length, 18, 'known');
        eq(knownItems()[0], { id: 'central.projects', v: 1 }, 'known[0]');
        """);

    [Fact]
    public void Ziele_und_Lagen_aus_G() => Check("""
        eq(hintById('central.scope').target, '#central-list .wb-row--all[data-key="all"]', 'scope');
        eq(hintById('central.scope').needsProjects, true, 'scope braucht Projekte');
        eq(hintById('central.resume').target, '#central-detail .wb-actions > .wb-btn--primary', 'resume');
        eq(hintById('agents.frames').target, '#aw-frames .aw-frame__heading', 'frames');
        eq(hintById('central.projects').tall, true, 'projects hoch');
        eq(hintById('agents.detail').tall, true, 'detail hoch');
        eq(hintById('cockpit.windows').align, 'end', 'windows rechts bündig');
        eq(hintById('whatsnew.guide').target, '#central-settings', 'whatsnew');
        eq(hintById('nichts'), undefined, 'unbekannt');
        """);

    [Fact]
    public void Texte_aus_G() => Check("""
        eq(hintText(hintById('central.projects'), 'title'), 'Projekte und Sitzungen', 'Titel');
        eq(hintText(hintById('central.projects'), 'textEmpty'),
           'Hier stehen bald deine Projekte und darin ihre Sitzungen – so heißen hier die Chats mit Claude. Ein Projekt ist ein Ordner, in dem Claude gearbeitet hat.', 'textEmpty');
        eq(hintText(hintById('central.projects'), 'text'),
           'Links stehen deine Projekte und darin ihre Sitzungen – so heißen hier die Chats mit Claude. Ein Klick auf eine Sitzung zeigt rechts ihre letzten Nachrichten.', 'text');
        const w = hintById('cockpit.windows');
        eq(w.legend.length, 6, 'Legende');
        eq(w.legend[5].name.de, 'Einstellungen', 'letzte Zeile');
        eq(w.legend[4].onlyIfVisible, '#status-frame', 'Lösen nur sichtbar');
        for (const row of w.legend) eq(typeof ICONS[row.icon], 'string', 'Symbol ' + row.icon);
        eq(hintText(hintById('cockpit.offer'), 'again'), 'Die übrigen Knöpfe weiter erklären?', 'again');
        eq(hintText(hintById('cockpit.offer'), 'short'), 'Knöpfe erklären?', 'short');
        eq(hintText(hintById('cockpit.terminal'), 'short'), 'Enter schickt ab, / zeigt Befehle, Esc unterbricht.', 'Terminal kurz');
        const s = hintById('cockpit.sidebar');
        eq(hintText(s, 'title'), 'Seitenleiste und Suche', 'Seitenleiste Titel');
        eq(hintText(s, 'text'), 'Seitenleiste: rechts Agenten, Dateien, Nachrichten und Artefakte dieser Sitzung. „Suchen“ findet Text im Terminal.', 'Seitenleiste Text');
        eq(hintText(s, 'text').includes('„Agenten“'), false, 'Knopf heißt nie „Agenten“');
        const t = hintById('cockpit.tools');
        eq(t.noVoice.title.de, 'Modell und Effort', 'ohne Diktat Titel');
        eq(t.noVoice.text.de, 'Hier wechselst du Modell und Effort, nur für diese Sitzung.', 'ohne Diktat Text');
        eq(hintText(hintById('whatsnew.guide'), 'title'), 'Neu: Anleitung', 'Neu');
        for (const [k, v] of Object.entries({ next: 'Weiter', done: 'Verstanden', close: 'Schließen', off: 'Hinweise nicht mehr zeigen',
                                              closeSeries: 'Hinweise schließen', closeSingle: 'Hinweis schließen', closeTip: 'Schließen (Esc)',
                                              show: 'Zeigen', no: 'Nein danke', resetAll: 'Alle erneut zeigen', agentsAgain: 'Hinweise erneut zeigen' }))
          eq(GUIDE_TEXTS[k], v, 'GUIDE_TEXTS.' + k);
        eq(GUIDE_TEXTS.noteCockpit, 'Wieder einschalten: ⚙ → „Anleitung“', 'Hinweis Cockpit');
        eq(GUIDE_TEXTS.noteAgents, 'Wieder einschalten: ? → „Hinweise erneut zeigen“', 'Hinweis Agentenfenster');
        eq(GUIDE_TEXTS.announceSeries, 'Hinweis {n} von {m}: {title}. F6 springt hinein.', 'Ansage Folge');
        eq(GUIDE_TEXTS.resetAnnounce, 'Alle Hinweise werden wieder gezeigt.', 'Ansage zurücksetzen');
        eq(Object.isFrozen(GUIDE_TEXTS), true, 'eingefroren');
        """);

    // ---------- Englisch ----------

    [Fact]
    public void Jeder_Hinweis_hat_jedes_Feld_auch_englisch() => Check("""
        const ph = (s) => (s.match(/\{\w+\}/g) ?? []).sort().join(',');
        const pairs = [];
        const add = (where, entry) => { if (entry && typeof entry === 'object') pairs.push([where, entry]); };
        for (const h of GUIDE_HINTS) {
          for (const f of ['title', 'text', 'textEmpty', 'short', 'again']) add(h.id + '.' + f, h[f]);
          if (h.noVoice) { add(h.id + '.noVoice.title', h.noVoice.title); add(h.id + '.noVoice.text', h.noVoice.text); }
          (h.legend ?? []).forEach((r, i) => { add(h.id + '.legend' + i + '.name', r.name); add(h.id + '.legend' + i + '.text', r.text); });
        }
        eq(pairs.length >= 50, true, 'Felder gefunden: ' + pairs.length);
        for (const [where, e] of pairs) {
          eq(typeof e.de === 'string' && e.de.trim() !== '', true, 'de ' + where);
          eq(typeof e.en === 'string' && e.en.trim() !== '', true, 'en ' + where);
          eq(ph(e.en), ph(e.de), 'Platzhalter ' + where);
          eq(/[äöüßÄÖÜ„“]/.test(e.en ?? ''), false, 'kein Deutsch in en ' + where);
        }
        for (const table of ['texts', 'windowLabels', 'areaNames']) {
          const { de, en } = GUIDE_TABLES[table];
          eq(Object.keys(en).sort(), Object.keys(de).sort(), 'gleiche Schlüssel ' + table);
          for (const k of Object.keys(de)) {
            eq(typeof en[k] === 'string' && en[k].trim() !== '', true, 'en ' + table + '.' + k);
            eq(ph(en[k]), ph(de[k]), 'Platzhalter ' + table + '.' + k);
            eq(/[äöüßÄÖÜ„“]/.test(en[k]), false, 'kein Deutsch ' + table + '.' + k);
          }
        }
        """);

    [Fact]
    public void Versionen_der_Hinweise_unveraendert() => Check("""
        eq(knownItems().map(i => i.id + ':' + i.v), [
          'central.projects:1', 'central.add:1', 'central.scope:1', 'central.tabs:1', 'central.resume:1', 'central.tab.files:1',
          'central.tab.artifacts:1', 'central.tab.tasks:1', 'central.tab.stats:1', 'whatsnew.guide:1', 'cockpit.terminal:1',
          'cockpit.offer:1', 'cockpit.tools:1', 'cockpit.sidebar:1', 'cockpit.windows:1', 'agents.views:1', 'agents.frames:1',
          'agents.detail:1'], 'Kennungen und Versionen');
        """);

    [Fact]
    public void hintText_englisch() => JsModule.LoadWithQuery("?lang=en", "guide-hints.js", "icons.js").Check("""
        eq(GUIDE_LANG, 'en', 'Sprache');
        eq(hintText(hintById('central.projects'), 'title'), 'Projects and sessions', 'Titel');
        eq(hintText(hintById('cockpit.sidebar'), 'text').startsWith('Sidebar: '), true, 'fetter Anfang bleibt vor dem Doppelpunkt');
        eq(splitLead(hintText(hintById('cockpit.sidebar'), 'text')).lead, 'Sidebar:', 'splitLead englisch');
        eq(hintText(hintById('cockpit.offer'), 'again'), 'Keep explaining the remaining buttons?', 'again');
        eq(hintText(hintById('cockpit.tools').noVoice, 'title'), 'Model and effort', 'noVoice');
        eq(hintById('cockpit.windows').legend[3].name.en, 'Hub', 'Legende');
        eq(GUIDE_TEXTS.next, 'Next', 'GUIDE_TEXTS');
        eq(GUIDE_TEXTS.menuEntry, 'Guide…', 'Auslassungspunkte direkt am Wort');
        eq(GUIDE_WINDOW_LABELS, { central: 'Hub', cockpit: 'Cockpit', agents: 'Agents window' }, 'Fensternamen');
        eq(fillText(GUIDE_TEXTS.announceSeries, { n: 2, m: 3, title: 'X' }), 'Tip 2 of 3: X. F6 jumps into it.', 'Ansage');
        eq(hintText({ title: { de: 'nur deutsch' } }, 'title'), 'nur deutsch', 'ohne en: deutscher Text');
        """);
}
