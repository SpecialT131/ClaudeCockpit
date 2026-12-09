// ArtifactFormatTests.cs – Tests für artifact-format.js
// Zweck: Zeitangabe (heute, gestern, früher), Zeile 2 mit Art, Änderung, Version und Urheber, Reihenfolge und Trennung
//        der früheren Sitzung, gelöschte Einträge ohne „Öffnen“, Reiterbeschriftung, Punkt am Reiter und am Knopf
//        „Agenten“. Zeiten in Ortszeit: die Erwartung baut der Test mit denselben Date-Konstruktoren.
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class ArtifactFormatTests
{
    private const string Fixture = """
        const local = (y, mo, d, h, mi) => new Date(y, mo - 1, d, h, mi).toISOString();
        const NOW = new Date(2026, 10, 11, 15, 0).getTime();
        const entry = (key, f = {}) => ({ key, url: 'https://claude.ai/artifact/' + key, title: 'T ' + key, kind: 'page', typeTitle: null,
          version: 2, change: 'updated', at: local(2026, 11, 11, 14, 32), whoKind: 'lead', whoName: null, currentSession: true,
          unseen: false, backfilled: false, ...f });
        const snap = (...artifacts) => ({ artifacts, version: 1, at: local(2026, 11, 11, 15, 0) });
        """;

    private static void Check(string body) => JsModule.Load("artifact-format.js").Check(Fixture + body);

    [Fact]
    public void Zeit_heute_gestern_und_frueher() => Check("""
        eq(timeText(local(2026, 11, 11, 14, 32), NOW), '14:32', 'heute');
        eq(timeText(local(2026, 11, 10, 17, 40), NOW), 'gestern 17:40', 'gestern');
        eq(timeText(local(2026, 11, 3, 9, 5), NOW), '03.11. 09:05', 'früher');
        eq(timeText(local(2025, 12, 31, 23, 59), new Date(2026, 0, 1, 8, 0).getTime()), 'gestern 23:59', 'gestern über den Jahreswechsel');
        eq(timeText('kaputt', NOW), '', 'ungültig');
        eq(timeText(null, NOW), '', 'fehlt');
        """);

    [Fact]
    public void Zeile_2_mit_Art_Aenderung_Version_und_wer() => Check("""
        const row = e => artifactRows(snap(e), NOW).current[0];
        eq(metaText(row(entry('a'))), 'Seite · geändert 14:32 · Version 2 · Lead', 'Lead');
        eq(metaText(row(entry('a', { change: 'created', kind: 'markdown', whoKind: 'agent', whoName: 'reviewer' }))),
          'Seite (Markdown) · neu 14:32 · Version 2 · Agent „reviewer“', 'Agent');
        eq(metaText(row(entry('a', { kind: 'doc', whoKind: 'background', whoName: 'nacht' }))),
          'Doc · geändert 14:32 · Version 2 · Hintergrund-Sitzung „nacht“', 'Hintergrund');
        eq(metaText(row(entry('a', { whoKind: 'background' }))), 'Seite · geändert 14:32 · Version 2 · Hintergrund-Sitzung', 'Hintergrund ohne Namen');
        eq(metaText(row(entry('a', { whoKind: 'agent' }))), 'Seite · geändert 14:32 · Version 2 · Agent', 'Agent ohne Namen');
        eq(metaText(row(entry('a', { version: null }))), 'Seite · geändert 14:32 · Lead', 'Version fehlt');
        eq(metaText(row(entry('a', { kind: null }))), '– · geändert 14:32 · Version 2 · Lead', 'Art fehlt');
        eq(metaText(row(entry('a', { kind: 'typed', typeTitle: 'Whiteboard' }))), 'Whiteboard · geändert 14:32 · Version 2 · Lead', 'typed');
        eq(metaText(row(entry('a', { kind: 'typed', typeTitle: null }))), '– · geändert 14:32 · Version 2 · Lead', 'typed ohne Titel');
        eq(metaText(row(entry('a', { change: 'deleted' }))), 'Seite · gelöscht 14:32 · Version 2 · Lead', 'gelöscht');
        const r = row(entry('a', { title: null, url: 'https://claude.ai/artifact/abcdefghijklmnopqrstuvwxyz?x=1' }));
        eq(r.title, 'abcdefghijkl', 'Titel fehlt: gekürzte Kennung aus dem Link');
        eq(row(entry('a', { title: '', url: 'https://claude.ai/artifact/kurz/' })).title, 'kurz', 'ohne Schrägstrich am Ende');
        eq(row(entry('a', { title: 'Mein Plan' })).title, 'Mein Plan', 'Titel bleibt');
        eq(ARTIFACT_KIND_ICONS, { page: 'text', markdown: 'markdown', doc: 'artifactDoc', typed: 'artifact' }, 'Namen der Art-Symbole (UX Teil 2, Task 10)');
        eq(row(entry('a', { kind: 'page' })).icon, ARTIFACT_KIND_ICONS.page, 'Symbol der Art Seite');
        eq(row(entry('a', { kind: null })).icon, ARTIFACT_KIND_ICONS.typed, 'unbekannte Art: das allgemeine Artefakt-Symbol');
        eq(new Set(['page', 'markdown', 'doc', 'typed'].map(k => ARTIFACT_KIND_ICONS[k])).size, 4, 'verschiedene Arten tragen verschiedene Symbole');
        eq(ARTIFACT_CHANGE_ICONS, { created: 'added', updated: 'changed', deleted: 'deleted', read: 'read', opened: 'external', linked: 'linked', mentioned: 'linked' }, 'Namen der Bezug-Symbole');
        eq(['created', 'updated', 'deleted', 'read', 'opened', 'linked', 'mentioned'].map(c => row(entry('a', { change: c })).changeIcon),
          ['added', 'changed', 'deleted', 'read', 'external', 'linked', 'linked'], 'Symbol je Bezug');
        eq(row(entry('a', { change: 'unbekannt' })).changeIcon, ARTIFACT_CHANGE_ICONS.updated, 'unbekannter Bezug wie „geändert“');
        eq(Object.values(ARTIFACT_KIND_ICONS).concat(Object.values(ARTIFACT_CHANGE_ICONS)).every(n => /^[a-zA-Z]+$/.test(n)), true, 'nur Namen, nie Zeichen');
        """);

    [Fact]
    public void Neueste_zuerst_und_fruehere_Sitzung_getrennt() => Check("""
        const s = snap(
          entry('alt', { at: local(2026, 11, 11, 9, 0) }),
          entry('neu', { at: local(2026, 11, 11, 14, 50) }),
          entry('frueher', { currentSession: false, at: local(2026, 11, 10, 8, 0) }),
          entry('frueher2', { currentSession: false, at: local(2026, 11, 10, 18, 0) }),
          entry('mitte', { at: local(2026, 11, 11, 12, 0) }));
        const rows = artifactRows(s, NOW);
        eq(rows.current.map(r => r.key), ['neu', 'mitte', 'alt'], 'aktuell, neueste zuerst');
        eq(rows.earlier.map(r => r.key), ['frueher2', 'frueher'], 'früher, neueste zuerst');
        eq(artifactRows(null, NOW), { current: [], earlier: [] }, 'kein Schnappschuss');
        eq(artifactRows({ artifacts: 5 }, NOW), { current: [], earlier: [] }, 'kaputter Schnappschuss');
        eq(Object.keys(rows.current[0]).sort(),
          ['changeIcon', 'changeText', 'deleted', 'icon', 'key', 'kindText', 'timeText', 'title', 'unseen', 'url', 'versionText', 'whoText'], 'Felder');
        """);

    [Fact]
    public void Geloescht_ohne_Oeffnen() => Check("""
        const rows = artifactRows(snap(entry('a', { change: 'deleted', unseen: true }), entry('b')), NOW).current;
        eq(rows.map(r => [r.key, r.deleted, r.unseen]), [['a', true, true], ['b', false, false]], 'deleted nach change');
        eq(canOpenRow(rows[0]), false, 'gelöscht öffnet nicht');
        eq(canOpenRow(rows[1]), true, 'sonst offen');
        eq(canOpenRow(null), false, 'keine Zeile');
        """);

    [Fact]
    public void Geloescht_ohne_Link_kopieren() => Check("""
        const rows = artifactRows(snap(entry('a', { change: 'deleted' }), entry('b'), entry('c', { url: '' })), NOW).current;
        eq(canCopyRow(rows.find(r => r.key === 'a')), false, 'gelöscht: kein Link kopieren');
        eq(canCopyRow(rows.find(r => r.key === 'b')), true, 'sonst kopierbar');
        eq(canCopyRow(rows.find(r => r.key === 'c')), false, 'ohne Link nichts zu kopieren');
        eq(canCopyRow(null), false, 'keine Zeile');
        """);

    [Fact]
    public void Reiterbeschriftung_mit_Anzahl() => Check("""
        eq([tabLabel(0), tabLabel(1), tabLabel(3), tabLabel(undefined), tabLabel(-2)], ['Artefakte', 'Artefakte 1', 'Artefakte 3', 'Artefakte', 'Artefakte'], 'Beschriftung');
        eq(currentCount(snap(entry('a'), entry('b', { change: 'deleted' }), entry('c', { currentSession: false }))), 1, 'zählt aktuelle, nicht gelöschte');
        eq(currentCount(null), 0, 'leer');
        """);

    [Fact]
    public void Punkt_am_Reiter_nur_fuer_Neues_nach_dem_Ansehen() => Check("""
        const t = local(2026, 11, 11, 14, 32);
        const at = new Date(t).getTime();
        const s = snap(entry('a', { unseen: true, at: t }));
        eq(tabDot(s, at - 1000), true, 'neu nach dem Ansehen');
        eq(tabDot(s, at + 1000), false, 'vor dem Ansehen');
        eq(tabDot(s, at), false, 'gleichzeitig zählt als gesehen');
        eq(tabDot(snap(entry('a', { unseen: false, at: t })), 0), false, 'nicht unseen');
        eq(tabDot(snap(entry('a', { unseen: true, at: t, currentSession: false })), 0), false, 'frühere Sitzung zählt nicht');
        eq(tabDot(snap(entry('a', { unseen: true, at: 'kaputt' })), 0), false, 'ungültige Zeit');
        eq(tabDot(null, 0), false, 'kein Schnappschuss');
        """);

    [Fact]
    public void Punkt_am_Knopf_nur_bei_geschlossener_Schublade() => Check("""
        eq([toggleDot(false, true), toggleDot(true, true), toggleDot(false, false), toggleDot(true, false)], [true, false, false, false], 'Knopf');
        """);

    private const string ProjectFixture = """
        const pe = (key, f = {}) => ({ key, url: 'https://claude.ai/artifact/' + key, title: 'P ' + key, kind: 'page', typeTitle: null,
          version: 3, deleted: false, lastChange: 'updated', lastAt: local(2026, 11, 9, 10, 0), firstAt: local(2026, 11, 1, 8, 0),
          sessionId: 's1', sessionTitle: null, sessionStarted: null, aliases: [], ...f });
        const proj = (...entries) => ({ entries, reading: false, progress: null });
        """;

    private static void CheckP(string body) => Check(ProjectFixture + body);

    [Fact]
    public void Neue_Bezuege_haben_Texte() => Check("""
        const row = c => artifactRows(snap(entry('a', { change: c })), NOW).current[0];
        eq([row('read').changeText, row('opened').changeText, row('linked').changeText, row('mentioned').changeText], ['gelesen', 'geöffnet', 'von dir verlinkt', 'von Claude genannt'], 'Texte');
        eq(metaText(row('read')), 'Seite · gelesen 14:32 · Version 2 · Lead', 'Zeile 2');
        """);

    [Fact]
    public void Geloescht_aus_Merkmal() => Check("""
        const rows = artifactRows(snap(entry('a', { deleted: true, change: 'linked' }), entry('b', { change: 'linked' })), NOW).current;
        eq(rows[0].deleted, true, 'Merkmal');
        eq(canOpenRow(rows[0]), false, 'nicht öffnen');
        eq(canCopyRow(rows[0]), false, 'nicht kopieren');
        eq(rows[1].deleted, false, 'sonst nicht');
        """);

    [Fact]
    public void Projekt_ohne_aktuelle_Eintraege() => CheckP("""
        const s = snap(entry('a'), entry('b', { currentSession: true }));
        const rows = projectRows(proj(pe('a'), pe('c'), pe('d', { aliases: ['b'] })), s, NOW);
        eq(rows.map(r => r.key), ['c'], 'a (Schlüssel) und d (Alias von b) fallen weg');
        eq(rows[0].lastMs, new Date(2026, 10, 9, 10, 0).getTime(), 'lastMs');
        eq(rows[0].firstMs, new Date(2026, 10, 1, 8, 0).getTime(), 'firstMs');
        eq(rows[0].timeText, '09.11. 10:00', 'Zeit');
        eq(rows[0].changeText, 'geändert', 'Bezug');
        eq(projectRows({ entries: null, reading: true, progress: 5 }, s, NOW), [], 'entries null');
        eq(projectRows(null, null, NOW), [], 'nichts');
        """);

    [Fact]
    public void Fruehere_Sitzung_geht_ins_Projekt() => CheckP("""
        const s = snap(entry('cur'), entry('alt', { currentSession: false, at: local(2026, 11, 10, 8, 0) }),
          entry('neuer', { currentSession: false, at: local(2026, 11, 10, 12, 0), title: 'Aus Schnappschuss' }),
          entry('aliased', { currentSession: false, at: local(2026, 11, 10, 9, 0) }));
        const rows = projectRows(proj(pe('neuer', { lastAt: local(2026, 11, 9, 10, 0) }), pe('x', { aliases: ['aliased'], lastAt: local(2026, 11, 10, 20, 0) })), s, NOW);
        eq(rows.map(r => r.key).sort(), ['alt', 'neuer', 'x'], 'alt kommt dazu, neuer gewinnt, aliased steckt in x');
        eq(rows.find(r => r.key === 'neuer').title, 'Aus Schnappschuss', 'der jüngere gewinnt');
        eq(rows.find(r => r.key === 'x').title, 'P x', 'Projekt jünger bleibt');
        eq(rows.find(r => r.key === 'alt').lastMs, new Date(2026, 10, 10, 8, 0).getTime(), 'lastMs aus at');
        """);

    [Fact]
    public void Gespraech_in_Zeile_3() => CheckP("""
        const one = f => projectRows(proj(pe('k', f)), null, NOW)[0].sessionText;
        eq(one({ sessionTitle: 'Stufe 6 umsetzen' }), 'Gespräch „Stufe 6 umsetzen“', 'Titel');
        eq(one({ sessionStarted: local(2026, 11, 17, 9, 0) }), 'Gespräch vom 17.11.', 'ohne Titel');
        eq(one({ sessionTitle: '', sessionStarted: local(2026, 3, 5, 9, 0) }), 'Gespräch vom 05.03.', 'leerer Titel');
        eq(one({}), '', 'ohne beides');
        """);

    [Fact]
    public void Suche_ist_Teiltext_ohne_Muster() => CheckP("""
        const rows = [pe('1', { title: 'Plan a(b)' }), pe('2', { title: 'Zeit*Plan' }), pe('3', { title: 'v1.2 Bericht' }), pe('4', { title: 'Ab' })]
          .map(e => projectRows(proj(e), null, NOW)[0]);
        const t = q => filterRows(rows, q).map(r => r.key);
        eq(t('a(b'), ['1'], 'Klammer');
        eq(t('*'), ['2'], 'Stern');
        eq(t('.'), ['3'], 'Punkt');
        eq(t('   '), ['1', '2', '3', '4'], 'Leerraum = alle');
        eq(t(''), ['1', '2', '3', '4'], 'leer = alle');
        eq(t(null), ['1', '2', '3', '4'], 'null = alle');
        eq(t('PLAN'), ['1', '2'], 'Groß/klein egal');
        eq(t(' ab '), ['4'], 'Rand wird getrimmt');
        """);

    [Fact]
    public void Sortierungen() => CheckP("""
        const mk = (key, title, last, first) => projectRows(proj(pe(key, { title, lastAt: local(2026, 11, last, 10, 0), firstAt: local(2026, 11, first, 10, 0) })), null, NOW)[0];
        const rows = [mk('b', 'Birne', 3, 1), mk('a', 'Äpfel', 5, 2), mk('u', 'Über', 4, 9), mk('b2', 'birne', 8, 3)];
        const k = mode => sortRows(rows, mode).map(r => r.key);
        eq(k('recent'), ['b2', 'a', 'u', 'b'], 'zuletzt');
        eq(k('created'), ['u', 'b2', 'a', 'b'], 'erstellt');
        eq(k('name'), ['a', 'b2', 'b', 'u'], 'Name, gleich: jüngster zuerst');
        eq(k('unbekannt'), ['b2', 'a', 'u', 'b'], 'unbekannt = zuletzt');
        eq(rows.map(r => r.key), ['b', 'a', 'u', 'b2'], 'Eingabe bleibt');
        eq(nameKey('Über'), 'uber', 'nameKey ü');
        eq(nameKey('Äpfel ÖlßX'), 'apfel olssx', 'nameKey ä ö ß');
        """);

    [Fact]
    public void Titel_aus_dem_Verzeichnis() => CheckP("""
        const s = snap(entry('r', { title: null, kind: 'typed', typeTitle: null, change: 'read' }), entry('q', { title: null, url: 'https://claude.ai/artifact/q' }));
        const p = proj(pe('r', { title: 'Aus Projekt', typeTitle: 'Whiteboard' }), pe('z', { title: 'Alias-Titel', aliases: ['q'] }));
        const rows = artifactRows(s, NOW, p).current;
        eq(rows[0].title, 'Aus Projekt', 'Schlüssel');
        eq(rows[0].kindText, 'Whiteboard', 'typeTitle');
        eq(rows[1].title, 'Alias-Titel', 'Alias');
        eq(artifactRows(s, NOW).current[0].title, 'r', 'ohne Projekt wie bisher');
        """);

    [Fact]
    public void Kopf_des_Projekts() => Check("""
        const parts = o => projectHeadParts(o);
        eq(parts({ count: 23, matches: 23, query: '', reading: false, progress: null }), { label: 'Ganzes Projekt', count: 23, extra: '' }, 'Anzahl');
        eq(parts({ count: 23, matches: 4, query: 'plan', reading: false, progress: null }), { label: 'Ganzes Projekt', count: null, extra: '4 Treffer' }, 'Treffer');
        eq(parts({ count: 23, matches: 23, query: '   ', reading: false, progress: null }), { label: 'Ganzes Projekt', count: 23, extra: '' }, 'Leerraum');
        eq(parts({ count: 23, matches: 23, query: '', reading: true, progress: 37 }), { label: 'Ganzes Projekt', count: 23, extra: 'liest nach … 37 %' }, 'liest');
        eq(parts({ count: 0, matches: 0, query: '', reading: true, progress: null }), { label: 'Ganzes Projekt', count: 0, extra: 'liest nach …' }, 'ohne Fortschritt');
        eq(parts({ count: 23, matches: 3, query: 'plan', reading: true, progress: 5 }), { label: 'Ganzes Projekt', count: null, extra: '3 Treffer · liest nach … 5 %' }, 'Treffer und Lesen');
        eq(parts({ count: 23, matches: 0, query: 'x', reading: false, progress: null }).extra, '0 Treffer', 'null Treffer');
        eq(parts({ count: 23, matches: 1, query: 'x', reading: false, progress: 150 }).extra, '1 Treffer', 'Fortschritt ohne Lesen zählt nicht');
        eq(parts({ count: 23, matches: 23, query: '', reading: true, progress: 250 }).extra, 'liest nach … 100 %', 'Fortschritt auf 100 begrenzt');
        // Task 7, Fix-Runde 1 (AV10): Zahl erst, wenn sie bekannt ist – unbekannt (null) ohne Zahl und ohne Treffer.
        eq(parts({ count: null, matches: null, query: '', reading: false, progress: null }), { label: 'Ganzes Projekt', count: null, extra: '' }, 'Zahl unbekannt');
        eq(parts({ count: null, matches: 2, query: 'plan', reading: false, progress: null }), { label: 'Ganzes Projekt', count: null, extra: '' }, 'unbekannt auch bei Suche');
        eq(parts({ count: null, matches: null, query: '', reading: true, progress: 5 }), { label: 'Ganzes Projekt', count: null, extra: 'liest nach … 5 %' }, 'unbekannt beim Lesen');
        eq(parts(), { label: 'Ganzes Projekt', count: null, extra: '' }, 'ohne Angaben');
        eq(typeof projectHead, 'undefined', 'der alte Text-Kopf entfällt');
        """);

    [Fact]
    public void Geloescht_mit_spaeterem_Bezug_zeigt_beides() => CheckP("""
        const at = local(2026, 11, 11, 14, 32);
        const prow = f => projectRows(proj(pe('k', { version: null, lastAt: at, ...f })), null, NOW)[0];
        eq(metaText(prow({ deleted: true, lastChange: 'linked' })), 'Seite · von dir verlinkt 14:32 · gelöscht', 'Projekt');
        eq(metaText(prow({ deleted: true, lastChange: 'deleted' })), 'Seite · gelöscht 14:32', 'kein zweites gelöscht');
        eq(metaText(prow({ deleted: false, lastChange: 'linked' })), 'Seite · von dir verlinkt 14:32', 'nicht gelöscht');
        eq(metaText(prow({ deleted: true, lastChange: 'mentioned' })), 'Seite · von Claude genannt 14:32 · gelöscht', 'genannt');
        const srow = artifactRows(snap(entry('a', { deleted: true, change: 'read', version: null })), NOW).current[0];
        eq(metaText(srow), 'Seite · gelesen 14:32 · Lead · gelöscht', 'Schnappschuss');
        """);

    [Fact]
    public void Ohne_gueltigen_Bezug_kein_Bezugswort() => CheckP("""
        const r = projectRows(proj(pe('k', { lastChange: null, version: null, lastAt: local(2026, 11, 11, 14, 32) }), pe('m', { lastChange: 'xyz', version: null })), null, NOW);
        eq(r.map(x => x.changeText), ['', ''], 'leer');
        eq(metaText(r[0]), 'Seite', 'Teil entfällt samt Zeit');
        """);

    [Fact]
    public void Gleichstand_ungueltige_Zeiten_und_kaputte_Aliase() => CheckP("""
        const same = ['x', 'y', 'z'].map(k => pe(k, { title: 'Gleich' }));
        const rows = projectRows(proj(...same), null, NOW);
        eq(['recent', 'created', 'name'].map(m => sortRows(rows, m).map(r => r.key).join('')), ['xyz', 'xyz', 'xyz'], 'Gleichstand: Reihenfolge der Eingabe');
        const bad = projectRows(proj(pe('a', { lastAt: 'kaputt', firstAt: null }), pe('b'), pe('c', { lastAt: null })), null, NOW);
        eq(bad.map(r => r.timeText), ['', '09.11. 10:00', ''], 'Zeit leer');
        eq(sortRows(bad, 'recent').map(r => r.key).join(''), 'bac', 'ungültig ans Ende, Reihenfolge bleibt');
        eq(sortRows(bad, 'created').map(r => r.key).join(''), 'bca', 'created: ungültig ans Ende');
        const odd = projectRows(proj(pe('a', { aliases: 'b' }), pe('b', { aliases: null }), pe('c', { aliases: 5 })), snap(entry('b')), NOW);
        eq(odd.map(r => r.key), ['a', 'c'], 'Aliase, die kein Array sind, werden übergangen');
        eq(artifactRows(snap(entry('q', { title: null })), NOW, proj(pe('z', { aliases: 7 }))).current[0].title, 'q', 'kein Wurf im Fallback');
        """);

    // „Dieses Gespräch“ übernimmt „gelöscht“, Art, Typname und Version aus dem Verzeichnis.
    [Fact]
    public void Geloescht_Art_und_Version_aus_dem_Verzeichnis_in_Dieses_Gespraech() => CheckP("""
        const linked = entry('x', { change: 'linked', title: null, kind: null, typeTitle: null, version: null, deleted: false });
        const p = proj(pe('X', { title: 'Tot', deleted: true, kind: 'typed', typeTitle: 'Whiteboard', version: 3, aliases: ['x'] }));
        const row = artifactRows(snap(linked), NOW, p).current[0];
        eq([row.deleted, canOpenRow(row), canCopyRow(row)], [true, false, false], 'im Verzeichnis gelöscht: durchgestrichen, nicht zu öffnen');
        eq([row.icon, row.kindText, row.versionText, row.title], [ARTIFACT_KIND_ICONS.typed, 'Whiteboard', 'Version 3', 'Tot'], 'Art, Typname, Version und Titel aus dem Verzeichnis');
        eq(metaText(row), 'Whiteboard · von dir verlinkt 14:32 · Version 3 · Lead · gelöscht', 'Zeile 2');
        eq(currentCount(snap(linked, entry('b')), p), 1, 'zählt nicht mit');
        eq(currentCount(snap(linked, entry('b'))), 2, 'ohne Verzeichnis wie bisher');
        const fresh = entry('x', { change: 'created', unseen: true });
        const t = new Date(fresh.at).getTime();
        eq([tabDot(snap(fresh), t - 1000, p), tabDot(snap(fresh), t - 1000)], [false, true], 'Punkt: im Verzeichnis gelöscht zählt nicht');
        const own = artifactRows(snap(entry('x', { kind: 'doc', version: 7 })), NOW, p).current[0];
        eq([own.kindText, own.versionText, own.deleted], ['Doc', 'Version 7', true], 'Werte des Trackers gehen vor, gelöscht gilt trotzdem');
        const alive = artifactRows(snap(linked), NOW, proj(pe('x', { kind: 'page', version: 2 }))).current[0];
        eq([alive.deleted, alive.kindText, alive.versionText, canOpenRow(alive)], [false, 'Seite', 'Version 2', true], 'nicht gelöscht: offen, Art aus dem Verzeichnis');
        const earlier = projectRows(p, snap(entry('x', { currentSession: false, change: 'read', kind: null, version: null, at: local(2026, 11, 8, 9, 0) })), NOW);
        eq(earlier.map(r => [r.key, r.deleted, r.kindText, r.versionText]), [['X', true, 'Whiteboard', 'Version 3']],
          '„Ganzes Projekt“, früherer Eintrag älter: die Zeile des Verzeichnisses');
        const newer = projectRows(p, snap(entry('x', { currentSession: false, change: 'read', kind: null, version: null, at: local(2026, 11, 10, 9, 0) })), NOW);
        eq(newer.map(r => [r.key, r.deleted, r.kindText, r.versionText]), [['x', true, 'Whiteboard', 'Version 3']],
          '„Ganzes Projekt“, früherer Eintrag jünger: seine Zeile mit gelöscht, Art und Version aus dem Verzeichnis');
        """);

    // Gewinnt ein früherer Eintrag des Trackers, nennt Zeile 3 kein (älteres) Gespräch aus dem Verzeichnis.
    [Fact]
    public void Juengerer_frueherer_Eintrag_ohne_Gespraech_aus_dem_Verzeichnis() => CheckP("""
        const s = snap(entry('k', { currentSession: false, at: local(2026, 11, 11, 9, 0) }));
        const p = proj(pe('k', { sessionTitle: 'Altes Gespräch', lastAt: local(2026, 11, 9, 10, 0), firstAt: local(2026, 11, 1, 8, 0) }));
        const row = projectRows(p, s, NOW)[0];
        eq([row.key, row.sessionText], ['k', ''], 'der jüngere Eintrag des Trackers: ohne Gespräch');
        eq(row.firstMs, new Date(2026, 10, 1, 8, 0).getTime(), 'Erstellt weiter aus dem Verzeichnis');
        const older = projectRows(p, snap(entry('k', { currentSession: false, at: local(2026, 11, 8, 9, 0) })), NOW)[0];
        eq(older.sessionText, 'Gespräch „Altes Gespräch“', 'Verzeichnis jünger: sein Gespräch');
        """);

    // Artefakte von Claude genannt: eine Nennung setzt keinen Punkt, zählt mit und ist von „verlinkt“ nur im Text verschieden.
    [Fact]
    public void Genannt_setzt_keinen_Punkt_und_zaehlt_mit() => Check("""
        const m = entry('a', { change: 'mentioned', unseen: false });
        eq([tabDot(snap(m), 0), currentCount(snap(m))], [false, 1], 'kein Punkt, zählt mit');
        const r = artifactRows(snap(m), NOW).current[0];
        eq([r.changeText, r.changeIcon], ['von Claude genannt', 'linked'], 'Text, gleiches Symbol wie verlinkt');
        eq(artifactRows(snap(entry('a', { change: 'bogus' })), NOW).current[0].changeText, 'geändert', 'Unbekanntes bleibt „geändert“');
        """);

    // ein schwacher Titel (Linktext) verdeckt nie einen Namen aus dem Verzeichnis.
    [Fact]
    public void Schwacher_Titel_verdeckt_keinen_Namen_aus_dem_Verzeichnis() => CheckP("""
        const p = proj(pe('x', { title: 'Echter Name' }));
        const weak = entry('x', { change: 'mentioned', title: 'hier', titleWeak: true });
        eq(artifactRows(snap(weak), NOW, p).current[0].title, 'Echter Name', 'Dieses Gespräch: Verzeichnis geht vor');
        eq(artifactRows(snap(weak), NOW).current[0].title, 'hier', 'ohne Verzeichnis der Linktext');
        eq(artifactRows(snap(weak), NOW, proj(pe('x', { title: null }))).current[0].title, 'hier', 'Verzeichnis ohne Titel verdeckt nichts');
        eq(artifactRows(snap(entry('x', { change: 'updated', title: 'Werkzeugtitel' })), NOW, p).current[0].title, 'Werkzeugtitel', 'Titel aus einem Werkzeugaufruf bleibt');
        const earlier = projectRows(p, snap(entry('x', { currentSession: false, change: 'mentioned', title: 'das Dashboard', titleWeak: true, at: local(2026, 11, 10, 9, 0) })), NOW);
        eq(earlier.map(r => r.title), ['Echter Name'], 'Ganzes Projekt: jüngere Nennung ersetzt den Namen nicht');
        """);

    // Claude nennt nur den Link eines im Verzeichnis gelöschten Artefakts. Der Tracker
    // kennt die artifact_id nicht (Schlüssel = Link, ArtifactCalls.Keys); das Verzeichnis führt es unter der artifact_id mit dem
    // Link als Alias. Ergebnis wie bei „verlinkt“: genau eine Zeile in „Dieses Gespräch“ unter dem Link,
    // durchgestrichen, Titel aus dem Verzeichnis; die Zeile des Verzeichnisses fällt in „Ganzes Projekt“ weg.
    [Fact]
    public void Genannter_Link_eines_geloeschten_Artefakts_eine_Zeile_unter_dem_Link() => CheckP("""
        const link = 'https://claude.ai/artifact/Zeichnung0001';
        const m = entry(link, { url: link, change: 'mentioned', title: null, kind: null, typeTitle: null, version: null, deleted: false });
        const p = proj(pe('id-zeichnung', { url: link, title: 'Zeichnung', deleted: true, version: 1, lastChange: 'deleted', aliases: [link] }));
        const s = snap(m);
        const cur = artifactRows(s, NOW, p).current;
        eq(cur.map(r => [r.key, r.title, r.deleted, r.changeText]), [[link, 'Zeichnung', true, 'von Claude genannt']],
          'Dieses Gespräch: eine Zeile unter dem Link des Trackers, Titel und gelöscht aus dem Verzeichnis');
        eq(metaText(cur[0]), 'Seite · von Claude genannt 14:32 · Version 1 · Lead · gelöscht', 'Zeile 2');
        eq([canOpenRow(cur[0]), canCopyRow(cur[0])], [false, false], 'gelöscht: weder öffnen noch kopieren');
        eq(projectRows(p, s, NOW).map(r => r.key), [], 'Ganzes Projekt: die Zeile unter der artifact_id fällt weg (Alias)');
        eq(currentCount(s, p), 0, 'zählt am Reiter nicht mit');
        """);

    // Ob der Titel nur ein Linktext ist, sagt das Merkmal titleWeak des Schnappschusses – nicht
    // der letzte Bezug. Nach „genannt“ → „verlinkt“/„geöffnet“ (ohne Titel) bleibt der Name aus dem Verzeichnis; ein echter
    // Titel des Trackers bleibt auch bei „genannt“.
    [Fact]
    public void Schwacher_Titel_folgt_dem_Merkmal_nicht_dem_Bezug() => CheckP("""
        const p = proj(pe('x', { title: 'Vertriebs-Dashboard' }));
        for (const change of ['mentioned', 'linked', 'opened', 'read', 'created']) {
          const e = entry('x', { change, title: 'das Dashboard', titleWeak: true });
          eq(artifactRows(snap(e), NOW, p).current[0].title, 'Vertriebs-Dashboard', 'Dieses Gespräch, ' + change);
          eq(projectRows(p, snap({ ...e, currentSession: false, at: local(2026, 11, 10, 9, 0) }), NOW).map(r => r.title), ['Vertriebs-Dashboard'],
            'Ganzes Projekt, ' + change);
        }
        eq(artifactRows(snap(entry('x', { change: 'linked', title: 'das Dashboard', titleWeak: true })), NOW).current[0].title, 'das Dashboard',
          'ohne Verzeichnis der Linktext');
        eq(artifactRows(snap(entry('x', { change: 'mentioned', title: 'Werkzeugtitel', titleWeak: false })), NOW, p).current[0].title, 'Werkzeugtitel',
          'genannt mit echtem Titel: der Titel des Trackers');
        eq(artifactRows(snap(entry('x', { change: 'mentioned', title: 'Werkzeugtitel' })), NOW, p).current[0].title, 'Werkzeugtitel',
          'ohne Merkmal: der Titel des Trackers');
        """);

    private const string EnglishQuery = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&hpad=0&clock=12&am=AM&pm=PM";

    /// <summary>Arten, Bezüge, Zeile 2, Zeit, Köpfe und Ansage der Suche in Englisch.</summary>
    [Fact]
    public void Format_englisch() => JsModule.LoadWithQuery(EnglishQuery, "artifact-format.js").Check(Fixture + """
        const row = e => artifactRows(snap(e), NOW).current[0];
        eq(timeText(local(2026, 11, 11, 14, 32), NOW), '2:32 PM', 'heute (12 Stunden)');
        eq(timeText(local(2026, 11, 10, 17, 40), NOW), 'yesterday 5:40 PM', 'gestern');
        eq(metaText(row(entry('a'))), 'Page · changed 2:32 PM · Version 2 · Lead', 'Lead');
        eq(metaText(row(entry('a', { change: 'created', kind: 'markdown', whoKind: 'agent', whoName: 'reviewer' }))),
          'Page (Markdown) · new 2:32 PM · Version 2 · Agent "reviewer"', 'Agent');
        eq(metaText(row(entry('a', { kind: 'doc', whoKind: 'background', whoName: 'nacht' }))),
          'Doc · changed 2:32 PM · Version 2 · Background session "nacht"', 'Hintergrund');
        eq(metaText(row(entry('a', { whoKind: 'background' }))), 'Page · changed 2:32 PM · Version 2 · Background session', 'ohne Namen');
        eq(metaText(row(entry('a', { change: 'linked', kind: null, version: null }))), '– · linked by you 2:32 PM · Lead', 'verlinkt');
        eq(metaText(row(entry('a', { change: 'mentioned' }))), 'Page · mentioned by Claude 2:32 PM · Version 2 · Lead', 'genannt');
        eq(metaText(row(entry('a', { change: 'read', deleted: true }))), 'Page · read 2:32 PM · Version 2 · Lead · deleted', 'gelöscht nach Lesen');
        eq([KIND_TEXT.page, KIND_TEXT.markdown, KIND_TEXT.doc], ['Page', 'Page (Markdown)', 'Doc'], 'Wörter der Arten');
        eq([CHANGE_TEXT.created, CHANGE_TEXT.opened], ['new', 'opened'], 'Wörter der Bezüge');
        eq([tabLabel(0), tabLabel(3)], ['Artifacts', 'Artifacts 3'], 'Reiter');
        eq(projectHeadParts({ count: 4 }), { label: 'Whole project', count: 4, extra: '' }, 'Kopf');
        eq(projectHeadParts({ count: 4, matches: 1, query: 'x' }).extra, '1 match', 'ein Treffer');
        eq(projectHeadParts({ count: 4, matches: 3, query: 'x', reading: true, progress: 40 }).extra, '3 matches · reading… 40%', 'Treffer und Lesen');
        eq(projectHeadParts({ count: 4, reading: true }).extra, 'reading…', 'Lesen ohne Fortschritt');
        eq([searchStatus({ query: '' }), searchStatus({ query: 'x', current: 0, project: 0 }), searchStatus({ query: 'x', current: 1 }),
            searchStatus({ query: 'x', current: 2, project: 5 })],
           ['', 'No matches.', '1 match in this conversation', '2 matches in this conversation, 5 in the whole project'], 'Ansage der Suche');
        """);

    /// <summary>Titel einer Zeile ohne Titel bleibt die gekürzte Kennung (kein Wort); Zeile 3 im Verzeichnis in Englisch.</summary>
    [Fact]
    public void Titel_englisch() => JsModule.LoadWithQuery(EnglishQuery, "artifact-format.js").Check(Fixture + """
        const row = e => artifactRows(snap(e), NOW).current[0];
        eq(row(entry('a', { title: null, url: 'https://claude.ai/artifact/abcdefghijklmnopqrstuvwxyz?x=1' })).title, 'abcdefghijkl', 'Titel fehlt: gekürzte Kennung wie im Deutschen');
        eq(row(entry('a', { title: 'Mein Plan' })).title, 'Mein Plan', 'Titel bleibt');
        const pe = (key, f = {}) => ({ key, url: 'https://claude.ai/artifact/' + key, title: 'P ' + key, kind: 'page', typeTitle: null, version: 2, deleted: false,
          lastChange: 'updated', lastAt: local(2026, 11, 5, 9, 0), firstAt: local(2026, 11, 1, 9, 0), sessionId: 's0', sessionTitle: 'Old chat', sessionStarted: null, aliases: [], ...f });
        const rows = projectRows({ entries: [pe('p1'), pe('p2', { sessionTitle: null, sessionStarted: local(2026, 11, 3, 8, 0) })] }, snap(), NOW);
        eq(rows.map(r => r.sessionText), ['Conversation "Old chat"', 'Conversation from 11/3'], 'Zeile 3');
        """);
}
