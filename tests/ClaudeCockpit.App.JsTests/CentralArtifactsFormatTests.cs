// CentralArtifactsFormatTests.cs – Tests der reinen Regeln des Bereichs „Artefakte“ der Zentrale
// Stand: 2026-12-08
namespace ClaudeCockpit.App.JsTests;

public sealed class CentralArtifactsFormatTests
{
    private static void Check(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-artifacts-format.js", "central-quota.js")
            .Check(Rig + body);

    /// <summary>Übersicht wie vom Host (HostMessages.CentralArtifacts), Sitzungen und Projekte wie central-state und das Band.</summary>
    private const string Rig = """
        const NOW = Date.UTC(2026, 10, 23, 12, 0);   // Montag, 23.11.2026, 13:00 in Berlin
        const at = (day, hm) => `2026-11-${day}T${hm}:00+01:00`;
        const G = n => `3d8b2e4a-3f0c-4b2a-9c7d-8e3f4a5b6c${String(n).padStart(2, '0')}`;
        const A = 'C:\\Projekte\\Alpha', AK = 'c:\\projekte\\alpha';
        const ref = (session, change, when, f = {}) => ({ at: when, change, cwd: null, session, agent: false, version: null, ...f });
        const entry = (key, f = {}) => ({ key, url: 'https://claude.ai/artifact/' + key, title: 'Artefakt ' + key, kind: 'page', typeTitle: null,
          version: null, deleted: false, first: null, last: null, refCount: 1, aliases: [], refs: [], ...f });
        const SESS = [
          { id: G(1), title: 'Gestaltung', cwd: A },
          { id: G(2), title: 'Rahmen', cwd: 'c:/projekte/ALPHA/' },              // anders geschrieben, mit Schlusstrenner
          { id: G(3), title: 'Beta-Arbeit', cwd: 'D:\\Beta' },
          { id: G(4), title: null, cwd: null },                                   // ohne Titel und ohne Ordner
          { id: G(5), title: 'Doku', cwd: 'C:\\Projekte\\Alpha\\docs' },          // Unterordner
        ];
        const msg = (entries, f = {}) => ({ type: 'central-artifacts', entries, sessions: SESS, failed: false, truncated: false, ...f });
        const rows = [
          { sessionId: G(1), cwd: A, title: 'Gestaltung', state: 'working', source: 'cockpit' },
          { sessionId: G(2), cwd: A, title: 'Rahmen', state: 'idle', source: 'cockpit' },
          { sessionId: G(3), cwd: 'D:\\Beta', title: 'Beta-Arbeit', state: 'ended', source: 'cockpit', endedCockpit: true },
          { sessionId: 'pid:4711', cwd: A, title: 'Angehängt', state: 'idle', source: 'terminal', attached: true },
        ];
        const projects = [{ key: 'p:' + AK, cwd: A, name: 'Alpha' }, { key: 'p:d:\\beta', cwd: 'D:\\Beta', name: 'Beta' }];
        const ctx = { sessions: rows, projects };
        const opts = (period = 'all') => ({ period, now: NOW });
        const keysOf = list => list.map(item => item.entry.key);

        """;

    [Fact]   // 4.2, Schwerpunkt 3: Projekt = Ordner gleich nach folderKey (Groß/Klein, „/“ statt „\“, Trenner am Ende zählen nicht)
    public void artifactsScope_Projekt_gleich_ohne_Gross_Klein_und_Schlusstrenner() => Check("""
        const scope = artifactsScope('p:' + AK, ctx);
        eq([scope.kind, scope.folders, scope.name, scope.path, scope.count], ['folder', [AK], 'Alpha', A, 1], 'Umfang Projekt');
        const state = normalizeArtifacts(msg([
          entry('k-a', { refs: [ref(G(1), 'created', at(23, '09:00'))] }),                                  // Ordner der Sitzung
          entry('k-b', { refs: [ref(G(2), 'updated', at(23, '09:10'))] }),                                  // „c:/projekte/ALPHA/“
          entry('k-c', { refs: [ref(G(3), 'updated', at(23, '09:20'), { cwd: 'C:/PROJEKTE/ALPHA\\' })] }),  // eigener Ordner des Bezugs
          entry('k-d', { refs: [ref(G(3), 'created', at(23, '09:30'))] }),                                  // Beta
        ]));
        eq(keysOf(scopeArtifacts(state, scope, opts()).items), ['k-a', 'k-b', 'k-c'], 'gleich ohne Groß/Klein und Schlusstrenner; Ordner des Bezugs vor dem der Sitzung');
        eq(artifactsScope('p:d:\\beta', ctx).name, 'Beta', 'Name aus dem Band');
        eq(artifactsScope('p:e:\\fremd', ctx), { kind: 'folder', folders: ['e:\\fremd'], sessionIds: [], name: 'fremd', path: null, title: null, count: 1 },
          'Projekt ohne Eintrag im Band: Schlüssel und letzter Teil');
        eq(artifactsScope('all', ctx).kind, 'all', 'Alle Projekte');
        """);

    [Fact]   // 4.2: Sitzung = genau ihre Kennung, nicht ihr Ordner; fehlt ihre Zeile, gilt die Kennung aus dem Schlüssel
    public void artifactsScope_Sitzung_genau_die_Kennung() => Check("""
        const scope = artifactsScope('s:' + G(1), ctx);
        eq([scope.kind, scope.sessionIds, scope.folders, scope.name, scope.path, scope.title, scope.count],
          ['session', [G(1)], [AK], 'Alpha', A, 'Gestaltung', 1], 'Umfang Sitzung');
        const state = normalizeArtifacts(msg([
          entry('k-a', { refs: [ref(G(1), 'created', at(23, '09:00'))] }),
          entry('k-b', { refs: [ref(G(2), 'updated', at(23, '09:10'))] }),      // gleicher Ordner, andere Sitzung
          entry('k-c', { refs: [ref(G(1).toUpperCase(), 'read', at(23, '09:20'))] }),
        ]));
        eq(keysOf(scopeArtifacts(state, scope, opts()).items), ['k-a', 'k-c'], 'nur Bezüge dieser Sitzung (Kennung ohne Groß/Klein)');
        const gone = artifactsScope('s:' + G(7), ctx);
        eq([gone.kind, gone.sessionIds, gone.folders, gone.title], ['session', [G(7)], [], null], 'Zeile fehlt: die Kennung aus dem Schlüssel');
        const remembered = artifactsScope('s:' + G(7), { ...ctx, remembered: { key: 's:' + G(7), row: { sessionId: G(7), cwd: 'D:\\Beta', title: 'Gemerkt' } } });
        eq([remembered.folders, remembered.title, remembered.name], [['d:\\beta'], 'Gemerkt', 'Beta'], 'zuletzt bekannter Stand der Auswahl (Code K10)');
        """);

    [Fact]   // 4.2, 4.12: angehängtes Cockpit (pid:…) meldet keine Kennung – keine Artefakte, leerer Zustand über die ganze Breite
    public void artifactsScope_angehaengt_ohne_Kennung() => Check("""
        const scope = artifactsScope('s:pid:4711', ctx);
        eq([scope.kind, scope.sessionIds, scope.count], ['attached', [], 0], 'angehängt');
        const state = normalizeArtifacts(msg([entry('k-a', { refs: [ref(G(1), 'created', at(23, '09:00'))] })]));
        eq(scopeArtifacts(state, scope, opts()).items, [], 'keine Artefakte');
        eq(artifactsTabBadge(state, scope, opts()), { count: null, label: 'Artefakte' }, 'keine Zahl');
        const empty = artifactsEmptyView({ scope, state, total: 1, scoped: 0, shown: 0 });
        eq([empty.place, empty.kind, empty.icon, empty.title, empty.text, empty.action],
          ['wide', 'attached', '\uE71B', 'Keine Sitzungskennung', 'Ein angehängtes Cockpit meldet keine Kennung – ihm lassen sich keine Artefakte zuordnen.',
            { id: 'all-projects', label: 'Alle Projekte zeigen' }], 'leerer Zustand 4.12');
        """);

    [Fact]   // 4.2, Schwerpunkt 3: Nebeneinander = die Sitzungen der Spalten – eine beendete Spalte zählt mit, eine ohne Kennung nicht
    public void artifactsScope_Nebeneinander_Sitzungen_der_Spalten_ohne_beendete_Luecke() => Check("""
        const frame = { maxColumns: 3, columns: [G(1), G(3), 'pid:4711'] };
        const scope = artifactsScope('side', { ...ctx, frame });
        eq([scope.kind, scope.sessionIds, scope.folders, scope.count], ['side', [G(1), G(3)], [AK, 'd:\\beta'], 2],
          'beendete Spalte G(3) zählt, angehängte Spalte ohne Kennung nicht');
        const missing = artifactsScope('side', { ...ctx, frame: { maxColumns: 3, columns: [G(1), G(8)] } });
        eq([missing.sessionIds, missing.folders], [[G(1), G(8)], [AK]], 'Spalte ohne Zeile: Kennung zählt, Ordner unbekannt');
        const state = normalizeArtifacts(msg([
          entry('k-a', { refs: [ref(G(1), 'created', at(23, '09:00'))] }),
          entry('k-b', { refs: [ref(G(3), 'updated', at(23, '09:10'))] }),
          entry('k-c', { refs: [ref(G(2), 'updated', at(23, '09:20'))] }),
        ]));
        const result = scopeArtifacts(state, scope, opts());
        eq([keysOf(result.items), result.elsewhere], [['k-a', 'k-b'], 1], 'Sitzungen der Spalten; k-c liegt im Ordner einer Spalte');
        """);

    [Fact]   // 4.2: Bezug ohne Ordner steht unter „Alle Projekte“ und unter seiner Sitzung, nirgends sonst
    public void scopeArtifacts_Bezug_ohne_Ordner_nur_unter_Alle_und_seiner_Sitzung() => Check("""
        const state = normalizeArtifacts(msg([entry('k-o', { refs: [ref(G(4), 'created', at(23, '09:00'))] })]));
        eq(keysOf(scopeArtifacts(state, artifactsScope('all', ctx), opts()).items), ['k-o'], 'Alle Projekte');
        eq(keysOf(scopeArtifacts(state, artifactsScope('s:' + G(4), ctx), opts()).items), ['k-o'], 'seine Sitzung');
        eq(keysOf(scopeArtifacts(state, artifactsScope('p:' + AK, ctx), opts()).items), [], 'kein Projekt');
        eq(artifactsScope('unknown', ctx).kind, 'none', 'Gruppe „Ordner unbekannt“ hat keinen Umfang');
        eq(keysOf(scopeArtifacts(state, artifactsScope('unknown', ctx), opts()).items), [], 'auch nicht unter „Ordner unbekannt“');
        const item = scopeArtifacts(state, artifactsScope('all', ctx), opts()).items[0];
        const view = artifactRowView(item, { now: NOW, showProject: true, sessions: state.sessions, names: new Map([[AK, 'Alpha']]) });
        eq([view.project, view.session], ['Ordner unbekannt', 'Sitzung 3d8b2e4a'], 'Projekt „Ordner unbekannt“, Sitzung ohne Titel mit Kurzkennung (R1-1)');
        """);

    [Fact]   // 4.2: Artefakte aus Sitzungen in Unterordnern stehen nicht in der Liste, sie werden nur gezählt (ohne gelöschte)
    public void scopeArtifacts_Unterordner_nur_gezaehlt() => Check("""
        const state = normalizeArtifacts(msg([
          entry('k-a', { refs: [ref(G(1), 'created', at(23, '09:00'))] }),
          entry('k-d', { refs: [ref(G(5), 'created', at(23, '09:10'))] }),
          entry('k-e', { refs: [ref(G(5), 'updated', at(22, '09:10')), ref(G(1), 'read', at(21, '09:10'))] }),   // auch im Projekt
          entry('k-g', { deleted: true, refs: [ref(G(5), 'deleted', at(23, '09:20'))] }),
          entry('k-x', { refs: [ref(G(1), 'created', at(23, '09:30'), { cwd: 'C:\\Projekte\\Alphabet' })] }),    // kein Unterordner
        ]));
        const result = scopeArtifacts(state, artifactsScope('p:' + AK, ctx), opts());
        eq([keysOf(result.items), result.subfolders, result.elsewhere], [['k-a', 'k-e'], 1, 0], 'k-d nur gezählt; gelöschte und Alphabet nicht');
        eq(scopeArtifacts(state, artifactsScope('p:d:\\beta', ctx), opts()).subfolders, 0, 'Beta ohne Unterordner');
        eq(scopeArtifacts(state, artifactsScope('s:' + G(1), ctx), opts()).subfolders, 0, 'Sitzung: keine Unterordner-Zeile');
        """);

    [Fact]   // 4.2: Ordner-Zeile der Sitzung – weitere nicht gelöschte Artefakte im Ordner der Sitzung, im Zeitraum
    public void scopeArtifacts_Ordner_Zeile_zaehlt_weitere_im_Ordner_der_Sitzung() => Check("""
        const state = normalizeArtifacts(msg([
          entry('k-a', { refs: [ref(G(1), 'created', at(23, '09:00'))] }),
          entry('k-b', { refs: [ref(G(2), 'updated', at(23, '09:10'))] }),
          entry('k-c', { refs: [ref(G(2), 'updated', at(10, '09:10'))] }),                 // im Ordner, aber außerhalb von 7 Tagen
          entry('k-f', { deleted: true, refs: [ref(G(2), 'deleted', at(23, '09:20'))] }),
          entry('k-h', { refs: [ref(G(3), 'created', at(23, '09:30'))] }),                 // anderer Ordner
        ]));
        const all = scopeArtifacts(state, artifactsScope('s:' + G(1), ctx), opts('all'));
        eq([keysOf(all.items), all.elsewhere], [['k-a'], 2], 'Zeitraum Alle: k-b und k-c');
        const week = scopeArtifacts(state, artifactsScope('s:' + G(1), ctx), opts('7d'));
        eq([keysOf(week.items), week.elsewhere], [['k-a'], 1], '7 Tage: nur k-b');
        eq(scopeArtifacts(state, artifactsScope('s:' + G(4), ctx), opts()).elsewhere, 0, 'Sitzung ohne Ordner: keine Ordner-Zeile');
        """);

    [Fact]   // 4.3: ein Artefakt steht im Zeitraum, wenn es im Umfang einen Bezug darin hat; Zeit und Sitzung vom jüngsten Bezug im Umfang
    public void scopeArtifacts_Zeitraum_nach_juengstem_Bezug_im_Umfang() => Check("""
        const state = normalizeArtifacts(msg([
          entry('k-g', { refs: [ref(G(3), 'updated', at(23, '12:00')), ref(G(1), 'linked', at(20, '10:00')), ref(G(2), 'created', at(10, '10:00'))] }),
        ]));
        const alpha = scopeArtifacts(state, artifactsScope('p:' + AK, ctx), opts('all'));
        eq([alpha.items[0].latest.session, alpha.items[0].latest.change, alpha.items[0].refs.length, alpha.anyTime], [G(1), 'linked', 2, 1],
          'jüngster Bezug im Umfang (nicht der aus Beta); nur Bezüge im Umfang');
        const week = scopeArtifacts(state, artifactsScope('p:' + AK, ctx), opts('7d'));
        eq([week.items[0].refs.length, week.items[0].latest.change], [1, 'linked'], '7 Tage: der Bezug vom 10.11. fällt weg');
        const today = scopeArtifacts(state, artifactsScope('p:' + AK, ctx), opts('today'));
        eq([today.items, today.anyTime], [[], 1], 'heute: kein Bezug im Umfang, aber einer zu anderer Zeit');
        eq(keysOf(scopeArtifacts(state, artifactsScope('all', ctx), opts('today')).items), ['k-g'], 'Alle Projekte heute: der Bezug aus Beta');
        eq(scopeArtifacts(state, artifactsScope('all', ctx), opts('all')).items[0].first, Date.parse(at(10, '10:00')), 'frühester bekannter Bezug');
        const known = normalizeArtifacts(msg([entry('k-f', { first: at('01', '08:00'), refs: [ref(G(1), 'read', at(23, '09:00'))] })]));
        eq(scopeArtifacts(known, artifactsScope('all', ctx), opts()).items[0].first, Date.parse(at('01', '08:00')), 'first des Hosts zählt (ältere Bezüge nicht geladen)');
        """);

    [Fact]   // 4.3: „Nur aktive“ wirkt auf den Bereich nicht
    public void scopeArtifacts_Nur_aktive_wirkt_nicht() => Check("""
        const state = normalizeArtifacts(msg([entry('k-a', { refs: [ref(G(3), 'created', at(23, '09:00'))] })]));
        const scope = artifactsScope('all', { ...ctx, sessions: rows.filter(r => r.state !== 'ended') });
        eq(keysOf(scopeArtifacts(state, scope, { period: 'all', now: NOW, onlyActive: true }).items), ['k-a'], 'Bezug einer beendeten Sitzung bleibt');
        eq(artifactsTabBadge(state, scope, { period: 'all', now: NOW, onlyActive: true }).count, 1, 'Zahl ebenso');
        """);

    [Fact]   // 4.7: Zuletzt nach jüngstem Bezug im Umfang, Name nach nameKey, Erstellt nach frühestem Bezug; Gleichstand nach Name
    public void orderArtifacts_Zuletzt_Name_Erstellt_mit_Gleichstand_nach_Name() => Check("""
        const state = normalizeArtifacts(msg([
          entry('k-1', { title: 'Zebra', refs: [ref(G(1), 'updated', at(23, '10:00')), ref(G(1), 'created', at(20, '10:00'))] }),
          entry('k-2', { title: 'Übersicht', refs: [ref(G(1), 'created', at(23, '10:00'))] }),
          entry('k-3', { title: 'apfel', refs: [ref(G(1), 'created', at(22, '10:00'))] }),
          entry('k-4', { title: 'Birne', refs: [ref(G(1), 'created', at(23, '11:00'))] }),
        ]));
        const items = scopeArtifacts(state, artifactsScope('all', ctx), opts()).items;
        eq(keysOf(orderArtifacts(items, 'recent')), ['k-4', 'k-2', 'k-1', 'k-3'], 'Zuletzt; 10:00 gleich: Übersicht (u…) vor Zebra');
        eq(keysOf(orderArtifacts(items, 'name')), ['k-3', 'k-4', 'k-2', 'k-1'], 'Name: apfel, Birne, Übersicht (ü→u), Zebra');
        eq(keysOf(orderArtifacts(items, 'created')), ['k-4', 'k-2', 'k-3', 'k-1'], 'Erstellt: neueste zuerst');
        eq(keysOf(orderArtifacts(items, 'unbekannt')), ['k-4', 'k-2', 'k-1', 'k-3'], 'unbekannte Sortierung wie Zuletzt');
        eq(keysOf(items), ['k-1', 'k-2', 'k-3', 'k-4'], 'die Eingabe bleibt unverändert');
        """);

    [Fact]   // Suche als Teiltext im Namen (Groß/Klein egal, Rand zählt nicht), ohne Titel die Kurzkennung; Gelöschte ausgeblendet
    public void filterArtifacts_Teiltext_im_Titel_und_Geloeschte_ausgeblendet() => Check("""
        const state = normalizeArtifacts(msg([
          entry('k-1', { title: 'Farbpalette Werkbank', refs: [ref(G(1), 'updated', at(23, '10:00'))] }),
          entry('k-2', { title: 'Alte Farben', deleted: true, refs: [ref(G(1), 'deleted', at(23, '09:00'))] }),
          entry('k-3', { title: null, url: 'https://claude.ai/artifact/farbe-ohne-titel-1234?x=1', refs: [ref(G(1), 'created', at(23, '08:00'))] }),
          entry('k-4', { title: 'Mockup', refs: [ref(G(1), 'created', at(23, '07:00'))] }),
        ]));
        const items = scopeArtifacts(state, artifactsScope('all', ctx), opts()).items;
        eq(keysOf(filterArtifacts(items, '  FARB ', false)), ['k-1', 'k-3'], 'Teiltext, gelöschte ausgeblendet; ohne Titel über die Kurzkennung');
        eq(keysOf(filterArtifacts(items, 'farb', true)), ['k-1', 'k-2', 'k-3'], 'mit „Gelöschte zeigen“');
        eq(keysOf(filterArtifacts(items, '', false)), ['k-1', 'k-3', 'k-4'], 'ohne Suche');
        eq(state.entries.find(e => e.key === 'k-3').name, 'farbe-ohne-t', 'Name ohne Titel: Kurzkennung aus dem Link wie die Schublade (K-14)');
        """);

    [Fact]   // Name gelesener Artefakte: ein Eintrag, dessen jüngster Bezug „gelesen“ ist, zeigt seinen Titel statt der Kurzkennung
    public void Gelesener_Eintrag_mit_Titel_zeigt_den_Namen() => Check("""
        const state = normalizeArtifacts(msg([
          entry('k-g', { title: 'Quartalsbericht Q3', url: 'https://claude.ai/artifact/geteilt-von-anderen-1234', refs: [ref(G(1), 'read', at(23, '09:00'))] }),
          entry('k-o', { title: null, url: 'https://claude.ai/artifact/geteilt-ohne-titel-5678', refs: [ref(G(1), 'read', at(23, '08:00'))] }),
        ]));
        const byKey = key => state.entries.find(e => e.key === key);
        eq([byKey('k-g').name, byKey('k-o').name], ['Quartalsbericht Q3', 'geteilt-ohne'], 'mit Titel der Name, ohne Titel die Kurzkennung');
        const items = scopeArtifacts(state, artifactsScope('all', ctx), opts()).items;
        const c = { now: NOW, showProject: false, showSession: false, sessions: state.sessions, names: new Map() };
        const v = artifactRowView(items.find(i => i.entry.key === 'k-g'), c);
        eq([v.name, v.change, v.label.startsWith('Quartalsbericht Q3, ')], ['Quartalsbericht Q3', 'gelesen', true], 'Zeile mit dem Titel');
        eq(keysOf(filterArtifacts(items, 'quartal', false)), ['k-g'], 'die Suche findet den Titel');
        """);

    [Fact]   // vor dem ersten Stand keine Zahl; Zahl ohne Suche und ohne gelöschte; ohne Artefakte keine Zahl
    public void tabBadge_ohne_Stand_keine_Zahl_ohne_Suche_ohne_Geloeschte() => Check("""
        eq(artifactsTabBadge(null, artifactsScope('all', ctx), opts()), { count: null, label: 'Artefakte' }, 'vor dem ersten Stand');
        const state = normalizeArtifacts(msg([
          entry('k-1', { refs: [ref(G(1), 'updated', at(23, '10:00'))] }),
          entry('k-2', { deleted: true, refs: [ref(G(1), 'deleted', at(23, '09:00'))] }),
          entry('k-3', { refs: [ref(G(3), 'created', at(10, '08:00'))] }),
        ]));
        eq(artifactsTabBadge(state, artifactsScope('all', ctx), opts()), { count: 2, label: 'Artefakte, 2' }, 'Alle: ohne gelöschte');
        eq(artifactsTabBadge(state, artifactsScope('all', ctx), opts('7d')), { count: 1, label: 'Artefakte, 1' }, 'im Zeitraum');
        eq(artifactsTabBadge(state, artifactsScope('p:d:\\beta', ctx), opts('7d')), { count: null, label: 'Artefakte' }, 'ohne Artefakte keine Zahl');
        """);

    [Fact]   // „13:55“, „gestern 17:40“, sonst Wochentag und Datum, anderes Jahr mit Jahr
    public void artifactTime_heute_gestern_Wochentag_anderes_Jahr() => Check("""
        eq([artifactTime(at(23, '09:05'), NOW), artifactTime(at(22, '17:40'), NOW), artifactTime(at(18, '14:00'), NOW),
            artifactTime('2025-11-18T14:00:00+01:00', NOW), artifactTime('kein Datum', NOW), artifactTime(null, NOW)],
          ['09:05', 'gestern 17:40', 'Mi 18.11.', 'Di 18.11.25', '', ''], 'Zeiten der Zeile');
        """);

    [Fact]   // Namen der Zeilen für Bildschirmleser; „Wer“ nur „Agent“; Version nur bekannt
    public void Namen_der_Zeilen_nach_Abschnitt_10() => Check("""
        const state = normalizeArtifacts(msg([
          entry('k-1', { title: 'Farbpalette Werkbank', refs: [ref(G(1), 'linked', at(23, '09:05')), ref(G(2), 'updated', at(22, '08:25'), { agent: true, version: 7 }),
            ref(G(4), 'read', at(18, '10:00'))] }),
          entry('k-2', { title: 'Alter Entwurf', kind: 'doc', deleted: true, refs: [ref(G(1), 'deleted', at(23, '10:00'))] }),
          entry('k-3', { title: 'Typisch', kind: 'typed', typeTitle: 'Slides', refs: [ref(G(3), 'created', at(23, '08:00'))] }),
        ]));
        const names = new Map([[AK, 'Alpha'], ['d:\\beta', 'Beta']]);
        const items = scopeArtifacts(state, artifactsScope('all', ctx), opts()).items;
        const byKey = key => items.find(i => i.entry.key === key);
        const c = { now: NOW, showProject: true, sessions: state.sessions, names, sort: 'recent' };
        eq(artifactRowName(byKey('k-1'), c), 'Farbpalette Werkbank, Seite, von dir verlinkt 09:05, Projekt Alpha, Sitzung Gestaltung, 3 Bezüge', 'Artefakt in Alle Projekte');
        eq(artifactRowName(byKey('k-1'), { ...c, showProject: false }), 'Farbpalette Werkbank, Seite, von dir verlinkt 09:05, Sitzung Gestaltung, 3 Bezüge', 'ohne Projekt');
        eq(artifactRowName(byKey('k-2'), c), 'Alter Entwurf, Doc, gelöscht 10:00, Projekt Alpha, Sitzung Gestaltung, gelöscht', 'gelöscht');
        eq(artifactRowName(byKey('k-3'), c), 'Typisch, Slides, neu 08:00, Projekt Beta, Sitzung Beta-Arbeit', 'Typname, ein Bezug');
        const refs = byKey('k-1').refs;
        eq(refRowName(refs[0], byKey('k-1').entry, c), 'von dir verlinkt 09:05, Sitzung Gestaltung, Projekt Alpha', 'Bezug des Leads ohne Wort');
        eq(refRowName(refs[1], byKey('k-1').entry, c), 'geändert gestern 08:25, Sitzung Rahmen, Projekt Alpha, Agent, Version 7', 'Agent und Version');
        eq(refRowName(refs[2], byKey('k-1').entry, { ...c, showProject: false }), 'gelesen 18.11. 10:00, Sitzung 3d8b2e4a', 'ohne Titel die Kurzkennung');
        const view = artifactRowView(byKey('k-1'), c);
        eq([view.key, view.icon, view.name, view.kind, view.change, view.time, view.project, view.session, view.quoted, view.refs, view.canOpen, view.deleted, view.label, view.title],
          ['a:k-1', '\uE7C3', 'Farbpalette Werkbank', 'Seite', 'von dir verlinkt', { text: '09:05', prefix: null, title: null }, 'Alpha', 'Gestaltung', true, 3, true, false,
            artifactRowName(byKey('k-1'), c), 'Farbpalette Werkbank'], 'Zeile');
        eq(artifactRowView(byKey('k-1'), { ...c, sort: 'created' }).time, { text: 'Mi 18.11.', prefix: 'zuerst',
          title: 'Frühester bekannter Bezug – erstellt wurde das Artefakt vielleicht früher.' }, 'nach „Erstellt“: frühester Bezug, ohne „neu“ dort „zuerst“ (Fix-Runde 1, UX K2)');
        eq([artifactRowView(byKey('k-3'), c).icon, artifactRowView(byKey('k-2'), c).icon, artifactRowView(byKey('k-3'), c).canOpen], ['\uE8A1', '\uE70B', false],
          'Symbole der Art (4.13); Pfeil erst ab zwei Bezügen');
        const rv = refRowView(refs[1], byKey('k-1').entry, c);
        eq([rv.key, rv.icon, rv.when, rv.change, rv.session, rv.project, rv.who, rv.version], ['b:k-1:1', '\uE70F', 'gestern 08:25', 'geändert', 'Rahmen', 'Alpha', 'Agent', 'Version 7'],
          'Bezugszeile');
        eq(['created', 'updated', 'deleted', 'read', 'opened', 'linked', 'mentioned'].map(ch => ARTIFACT_ICONS[ch]),
          ['\uE710', '\uE70F', '\uE74D', '\uE890', '\uE8A7', '\uE71B', '\uE71B'], 'Symbole der Bezüge (4.13)');
        """);

    [Fact]   // 4.12: alle leeren Zustände in ihrer Folge
    public void emptyView_alle_Faelle_aus_4_12() => Check("""
        const all = artifactsScope('all', ctx), alpha = artifactsScope('p:' + AK, ctx), sess = artifactsScope('s:' + G(1), ctx);
        const side = artifactsScope('side', { ...ctx, frame: { columns: [G(1), G(3)] } });
        const st = normalizeArtifacts(msg([entry('k-1', { refs: [ref(G(1), 'created', at(23, '09:00'))] })]));
        const view = v => (v ? [v.place, v.kind, v.title, v.text ?? null, v.action ? v.action.id : null, v.status === true] : null);
        eq(view(artifactsEmptyView({ scope: all, state: null })), ['loading', 'loading', 'Artefakte werden gelesen …', null, null, false], 'lädt');
        const none = normalizeArtifacts(msg([]));
        eq(view(artifactsEmptyView({ scope: all, state: none, total: 0 })), ['wide', 'none', 'Noch keine Artefakte',
          'Legt Claude in einer Sitzung eine Seite oder ein Doc auf claude.ai an, steht es hier – mit der Sitzung, aus der es stammt.', null, false], 'keine überhaupt');
        eq(artifactsEmptyView({ scope: all, state: none, total: 0 }).icon, '\uE8A1', 'Symbol des Bereichs');
        eq(view(artifactsEmptyView({ scope: all, state: none, total: 0, reading: true })), ['list', 'reading', 'Noch keine Artefakte gefunden.',
          'Die Zentrale liest noch nach – die Liste füllt sich.', null, false], 'liest nach, noch nichts');
        eq(view(artifactsEmptyView({ scope: alpha, state: st, total: 1, scoped: 0, reading: true })), ['list', 'reading', 'Noch keine Artefakte gefunden.',
          'Die Zentrale liest noch nach – die Liste füllt sich.', null, false], 'liest nach, im Projekt noch nichts');
        eq(artifactsEmptyView({ scope: all, state: st, total: 1, scoped: 1, shown: 1 }), null, 'Einträge: kein leerer Zustand');
        eq(view(artifactsEmptyView({ scope: alpha, state: st, total: 1, scoped: 0 })), ['list', 'folder', 'Keine Artefakte in diesem Ordner.',
          'Artefakte aus Sitzungen in Alpha erscheinen hier.', null, false], 'keine im Projekt');
        eq(view(artifactsEmptyView({ scope: sess, state: st, total: 1, scoped: 0 })), ['list', 'session', 'In dieser Sitzung gibt es keine Artefakte.', null, null, false],
          'keine in der Sitzung');
        eq(view(artifactsEmptyView({ scope: side, state: st, total: 1, scoped: 0 })), ['list', 'side', 'Keine Artefakte in den Sitzungen des Nebeneinanders.', null, null, false],
          'keine bei Nebeneinander');
        eq(view(artifactsEmptyView({ scope: artifactsScope('unknown', ctx), state: st, total: 1, scoped: 0 })), ['list', 'unknown', 'Keine Artefakte in diesem Ordner.', null, null, false],
          'Gruppe „Ordner unbekannt“ (Bezüge ohne Ordner stehen nur unter „Alle Projekte“ und ihrer Sitzung)');
        eq(view(artifactsEmptyView({ scope: alpha, state: st, total: 1, scoped: 0, anyTime: 1, period: '7d' })), ['list', 'period', 'Keine Artefakte in diesem Zeitraum.',
          null, 'period-all', true], 'Zeitraum ohne Treffer');
        eq(artifactsEmptyView({ scope: alpha, state: st, total: 1, scoped: 0, anyTime: 1, period: '7d' }).action.label, 'Zeitraum: Alle', 'Textknopf');
        eq(view(artifactsEmptyView({ scope: alpha, state: st, total: 1, scoped: 2, deleted: 2, shown: 0, anyTime: 2 })), ['list', 'deleted', 'Hier gibt es nur gelöschte Artefakte.',
          null, 'show-deleted', false], 'nur gelöschte');
        eq(artifactsEmptyView({ scope: alpha, state: st, total: 1, scoped: 2, deleted: 2, shown: 0, anyTime: 2 }).action.label, 'Gelöschte zeigen', 'Textknopf');
        eq(view(artifactsEmptyView({ scope: alpha, state: st, total: 1, scoped: 2, deleted: 1, shown: 0, anyTime: 2, query: ' zzz ' })), ['list', 'search',
          'Kein Artefakt passt zu „zzz“.', null, 'clear-search', true], 'Suche ohne Treffer');
        """);

    [Fact]   // zuerst die Ursache, die auch ohne Suche gälte; „liest nach“ nur ohne Artefakte im Umfang
    public void emptyView_Ursache_vor_Suche_und_liest_nach_nur_ohne_Artefakte_im_Umfang() => Check("""
        const alpha = artifactsScope('p:' + AK, ctx);
        const st = normalizeArtifacts(msg([entry('k-1', { refs: [ref(G(1), 'created', at(23, '09:00'))] })]));
        const kind = f => { const v = artifactsEmptyView({ scope: alpha, state: st, total: 1, ...f }); return v ? v.kind : null; };
        eq([kind({ scoped: 0, anyTime: 0, query: 'farb' }), kind({ scoped: 0, anyTime: 1, period: 'today', query: 'farb' }),
            kind({ scoped: 2, deleted: 2, anyTime: 2, query: 'farb' }), kind({ scoped: 2, deleted: 1, anyTime: 2, query: 'farb' })],
          ['folder', 'period', 'deleted', 'search'], 'Suche erst, wenn Umfang, Zeitraum und Gelöschte es nicht erklären');
        eq([kind({ scoped: 0, anyTime: 1, period: '7d', reading: true }), kind({ scoped: 0, anyTime: 0, reading: true })], ['period', 'reading'],
          'liest nach: nur ohne Artefakte im Umfang; sonst der Zeitraum mit „Zeitraum: Alle“');
        """);

    [Fact]   // im Umfang „Sitzung“ nennt keine Zeile die Sitzung (der Kopf nennt sie)
    public void Zeilen_im_Umfang_Sitzung_ohne_Sitzung() => Check("""
        const state = normalizeArtifacts(msg([entry('k-1', { title: 'Farbpalette', refs: [ref(G(1), 'linked', at(23, '09:05')), ref(G(1), 'read', at(22, '10:00'))] })]));
        const item = scopeArtifacts(state, artifactsScope('s:' + G(1), ctx), opts()).items[0];
        const c = { now: NOW, showProject: false, showSession: false, sessions: state.sessions, names: new Map() };
        const v = artifactRowView(item, c);
        eq([v.session, v.label], [null, 'Farbpalette, Seite, von dir verlinkt 09:05, 2 Bezüge'], 'Zeile ohne Sitzung, Name ohne „Sitzung …“');
        const rv = refRowView(item.refs[1], item.entry, c);
        eq([rv.session, rv.label], [null, 'gelesen gestern 10:00'], 'Bezug ohne Sitzung');
        eq(artifactRowView(item, { ...c, showSession: true }).session, 'Gestaltung', 'sonst mit Sitzung');
        """);

    [Fact]   // „erstellt“ nur, wenn ein Bezug „neu“ die früheste Zeit trägt, sonst „zuerst“; der Name nennt die Zeit
    public void Erstellt_nur_mit_Bezug_neu_sonst_zuerst_und_im_Namen() => Check("""
        const state = normalizeArtifacts(msg([
          entry('k-neu', { title: 'Neu', refs: [ref(G(1), 'updated', at(23, '10:00')), ref(G(1), 'created', at(20, '09:12'))] }),
          entry('k-link', { title: 'Verlinkt', refs: [ref(G(1), 'linked', at(23, '11:00')), ref(G(1), 'read', at(17, '09:12'))] }),
          entry('k-eins', { title: 'Eins', refs: [ref(G(1), 'created', at(23, '08:00'))] }),
        ]));
        const items = scopeArtifacts(state, artifactsScope('all', ctx), opts()).items;
        const byKey = key => items.find(i => i.entry.key === key);
        const c = { now: NOW, showProject: false, sessions: state.sessions, names: new Map(), sort: 'created' };
        const FIRST = 'Frühester bekannter Bezug – erstellt wurde das Artefakt vielleicht früher.';
        eq(artifactRowView(byKey('k-neu'), c).time, { text: 'Fr 20.11.', prefix: 'erstellt', title: null }, 'Bezug „neu“ trägt die früheste Zeit');
        eq(artifactRowView(byKey('k-link'), c).time, { text: 'Di 17.11.', prefix: 'zuerst', title: FIRST }, 'sonst „zuerst“ mit Tooltip');
        eq(artifactRowView(byKey('k-neu'), c).label, 'Neu, Seite, geändert 10:00, erstellt 20.11. 09:12, Sitzung Gestaltung, 2 Bezüge', 'Name mit der gezeigten Zeit');
        eq(artifactRowView(byKey('k-link'), c).label, 'Verlinkt, Seite, von dir verlinkt 11:00, zuerst 17.11. 09:12, Sitzung Gestaltung, 2 Bezüge', 'Name mit „zuerst“');
        eq(artifactRowView(byKey('k-eins'), c).label, 'Eins, Seite, neu 08:00, Sitzung Gestaltung', 'jüngster Bezug ist selbst „neu“ mit derselben Zeit: nicht doppelt');
        eq(artifactRowView(byKey('k-neu'), { ...c, sort: 'recent' }).time, { text: '10:00', prefix: null, title: null }, 'Zuletzt ohne Vorsatz');
        """);

    [Fact]   // „‹n› Bezüge“ bei „Alle Projekte“ und Zeitraum „Alle“ nach refCount, sonst die Bezüge im Umfang
    public void Bezuege_nach_refCount_bei_Alle_und_Zeitraum_Alle() => Check("""
        const refs = [];
        for (let i = 0; i < 20; i++) refs.push(ref(G(1), 'read', at(23, `0${Math.floor(i / 10)}:${String(i % 10).padStart(2, '0')}`)));
        const state = normalizeArtifacts(msg([entry('k-viel', { title: 'Viel', refCount: 37, refs })]));
        const item = scopeArtifacts(state, artifactsScope('all', ctx), opts()).items[0];
        const c = { now: NOW, showProject: false, sessions: state.sessions, names: new Map() };
        eq([artifactRowView(item, { ...c, countAll: true }).refs, artifactRowView(item, { ...c, countAll: true }).label.endsWith(', 37 Bezüge')], [37, true],
          'Alle Projekte, Zeitraum Alle: refCount des Hosts');
        eq(artifactRowView(item, c).refs, 20, 'sonst die Bezüge im Umfang');
        """);

    [Fact]   // Lesezeile je Umfang, „pausiert“ auch aus reading.paused, ohne scope wie bisher
    public void readingView_Alle_Projekt_Auswahl_pausiert_und_ohne_scope_wie_heute() => Check("""
        const r = (done, total, percent, paused = false) => ({ done, total, percent, paused });
        const PAUSE = ' (pausiert, solange die Zentrale nicht aktiv ist)';
        eq(readingView(r(2, 44, 18), false, { scope: 'all' }), { text: 'Liest nach … 3 von 44 Projekten, 18 %', percent: 18 }, 'Alle Projekte');
        eq(readingView(r(0, 1, 7), false, { scope: 'all' }).text, 'Liest nach … 1 von 1 Projekt, 7 %', 'Alle Projekte mit einem Projekt');
        eq(readingView(r(0, 1, 40), false, { scope: 'project' }).text, 'Liest dieses Projekt nach … 40 %', 'Projekt und Sitzung');
        eq(readingView(r(1, 2, 55), false, { scope: 'selection' }).text, 'Liest die Projekte der Auswahl nach … 2 von 2, 55 %', 'Nebeneinander');
        eq(readingView(r(0, 1, 40), false, { scope: 'selection' }).text, 'Liest das Projekt der Auswahl nach … 40 %', 'Nebeneinander mit einem Projekt (Fix-Runde 1, UX K8)');
        eq(readingView(r(0, 1, 40), true, { scope: 'project' }).text, 'Liest dieses Projekt nach … 40 %' + PAUSE, 'Fenster nicht aktiv');
        eq(readingView(r(0, 1, 40, true), false, { scope: 'project' }).text, 'Liest dieses Projekt nach … 40 %' + PAUSE, 'paused des Hosts');
        eq(readingView(r(1, 3, 18), false), { text: 'Liest nach … 2 von 3 Projekten, 18 %', percent: 18 }, 'ohne scope wie heute (mehrere)');
        eq(readingView(r(0, 1, 18), false).text, 'Liest frühere Sitzungen nach … 18 %', 'ohne scope wie heute (eines)');
        eq(readingView(r(0, 1, 18, true), false).text, 'Liest frühere Sitzungen nach … 18 %' + PAUSE, 'ohne scope: paused des Hosts zählt auch');
        eq([readingView(null, false, { scope: 'all' }), readingView(r(0, 1, null), false, { scope: 'project' }).percent], [null, 0], 'ohne Stand; ohne Anteil 0');
        """);

    [Fact]   // Muster CentralModulesTests: das Modul ist rein (kein DOM, kein dom.js), Symbole nur als \uXXXX
    public void Modul_ist_rein()
    {
        var code = System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(Path.Combine(JsModule.Root, "central-artifacts-format.js")), @"^\s*//[^\n]*", "",
            System.Text.RegularExpressions.RegexOptions.Multiline);
        Assert.DoesNotMatch(@"\bdocument\b|\bwindow\b|(?<![\w$.])el\(|addEventListener|innerHTML|scrollIntoView|localeCompare|\bIntl\b", code);
        Assert.DoesNotMatch(@"from\s+'\./dom\.js'", code);
        Assert.DoesNotMatch("[\uE000-\uF8FF]", code);
    }

    [Fact]   // 4.5: Quellenzeile; ohne lesbares Agenten-Archiv der Zusatz
    public void sourceLine_mit_und_ohne_lesbares_Archiv() => Check("""
        const BASE_TEXT = 'Aus den Sitzungen auf diesem Rechner; Titel und „gelöscht“ nach ihrem letzten Stand.';
        const MORE = ' Ohne Agenten-Archiv fehlen Sitzungen, deren Protokoll Claude schon entfernt hat.';
        eq([sourceLine(null), sourceLine({ enabled: true, readable: 1, places: 1 }), sourceLine({ enabled: false, readable: 2, places: 2 }),
            sourceLine({ enabled: true, readable: 0, places: 1 }), sourceLine({ enabled: false, readable: 0, places: 0 })],
          [BASE_TEXT, BASE_TEXT, BASE_TEXT, BASE_TEXT + MORE, BASE_TEXT + MORE], 'Zusatz nur ohne lesbaren Ort; vor central-archive ohne Zusatz');
        eq([ARTIFACTS_TEXTS.title, ARTIFACTS_TEXTS.searchLabel, ARTIFACTS_TEXTS.searchPlaceholder], ['Artefakte', 'Artefakte nach Namen suchen', 'Name suchen'],
          'Texte aus 11');
        """);

    // ---------- Detail, Öffnen, Kontextmenü ----------

    [Fact]   // Aktionen je Lage – Anzeige aus open-link mit dem Link; an „Anzeigen“ (artifact-view-open { key }) als Hauptaktion, dann Browser, Kopieren, Sitzung
    public void artifactActions_je_Lage_nach_4_8() => Check("""
        const state = normalizeArtifacts(msg([entry('k-a', { refs: [ref(G(1), 'updated', at(23, '09:00'))] }),
          entry('k-g', { deleted: true, refs: [ref(G(1), 'deleted', at(23, '10:00'))] })]));
        const [a, g] = state.entries;
        const GONE = 'Gelöscht – das Artefakt gibt es nicht mehr.';
        const s = { id: G(1), title: 'Gestaltung' };
        const off = artifactActions(a, { inApp: false, sessionKnown: true, session: s });
        eq(off.buttons.map(b => [b.act, b.label, b.icon, b.primary, b.reason]),
          [['browser', 'Im Browser öffnen', '\uE8A7', true, null], ['copy', 'Link kopieren', '\uE8C8', false, null], ['to-session', 'Zur Sitzung', '\uE8BD', false, null]],
          'Anzeige aus: Hauptaktion „Im Browser öffnen“ zuerst, gefüllt');
        eq([off.buttons[0].message, off.buttons[1].message, off.buttons[2].title, off.buttons[2].sessionId, off.hint, off.main, off.mainAct],
          [{ type: 'open-link', fields: { uri: 'https://claude.ai/artifact/k-a' } }, { type: 'clipboard-write', fields: { text: 'https://claude.ai/artifact/k-a' } },
            'Sitzung „Gestaltung“ in der Liste wählen', G(1), undefined, 'open', 'browser'], 'open-link mit dem Link des Eintrags (wie Stufe A); Eingabe öffnet');
        const on = artifactActions(a, { inApp: true, sessionKnown: true, session: s });
        eq(on.buttons.map(b => [b.act, b.label, b.icon, b.primary, b.reason]),
          [['view', 'Anzeigen', '\uE8A1', true, null], ['browser', 'Im Browser öffnen', '\uE8A7', false, null], ['copy', 'Link kopieren', '\uE8C8', false, null],
            ['to-session', 'Zur Sitzung', '\uE8BD', false, null]], 'Anzeige an (7c-2): „Anzeigen“ ist die Hauptaktion (gefüllt), dann Browser, Kopieren, Sitzung');
        eq([on.buttons[0].message, on.buttons[1].message, on.buttons[2].message.type, on.hint, on.main, on.mainAct],
          [{ type: 'artifact-view-open', fields: { key: 'k-a' } }, { type: 'artifact-open-browser', fields: { key: 'k-a' } }, 'clipboard-write', undefined, 'open', 'view'],
          'nur der Schlüssel (nie der Link); „Im Browser öffnen“ bleibt artifact-open-browser (R-RB1); kein Satz; Eingabe zeigt');
        const gone = artifactActions(g, { inApp: true, sessionKnown: false, session: { id: G(9), title: null } });
        eq(gone.buttons.map(b => [b.act, b.primary, b.reason, b.message]),
          [['view', false, GONE, null], ['browser', false, GONE, null], ['copy', false, GONE, null], ['to-session', false, 'Diese Sitzung kennt die Zentrale nicht mehr.', null]],
          'gelöscht mit Anzeige: gesperrt mit Grund, keine Nachricht; unbekannte Sitzung gesperrt');
        eq([gone.main, gone.mainAct, artifactActions(g, { inApp: false, sessionKnown: true, session: s }).main], ['focus', 'view', 'focus'],
          'gelöscht: Eingabe legt den Fokus auf den gesperrten Hauptknopf mit Grund (UX K6)');
        const bare = artifactActions({ ...a, url: '' }, { inApp: false, sessionKnown: true, session: s });
        eq([bare.buttons.map(b => b.reason !== null), bare.main], [[true, true, false], 'focus'], 'ohne Link: Öffnen und Kopieren gesperrt, Eingabe nur Fokus (UX K6)');
        const bareOn = artifactActions({ ...a, url: '' }, { inApp: true, sessionKnown: true, session: s });
        eq([bareOn.buttons.map(b => b.reason !== null), bareOn.main], [[false, false, true, false], 'open'], 'mit Anzeige holt der Host den Link: Anzeigen und Browser gehen');
        """);

    [Fact]   // „Eingabe“ nur an der Hauptaktion; mit Anzeige ist „Anzeigen“ die Hauptaktion, „Im Browser öffnen“ ohne Hinweis
    public void Menues_nach_4_11_mit_K_5() => Check("""
        const state = normalizeArtifacts(msg([entry('k-a', { refs: [ref(G(1), 'updated', at(23, '09:00'))] }),
          entry('k-g', { deleted: true, refs: [ref(G(1), 'deleted', at(23, '10:00'))] })]));
        const [a, g] = state.entries;
        const s = { id: G(1), title: 'Gestaltung' };
        const shape = items => items.map(i => (i.kind === 'separator' ? '-' : [i.id, i.label, i.hint ?? null, i.shortcut ?? null, i.disabled === true, i.title ?? null]));
        const TITLE = 'Sitzung „Gestaltung“ in der Liste wählen';
        const GONE = 'Gelöscht – das Artefakt gibt es nicht mehr.';
        eq(shape(artifactMenuItems(a, { inApp: false, sessionKnown: true, session: s })),
          [['browser', 'Im Browser öffnen', 'Eingabe', 'Enter', false, null], ['copy', 'Link kopieren', 'Strg+C', 'Control+C', false, null], '-',
            ['to-session', 'Zur Sitzung', null, null, false, TITLE]], 'Artefakt ohne Anzeige: „Im Browser öffnen“ ist die Hauptaktion (Eingabe)');
        eq(shape(artifactMenuItems(a, { inApp: true, sessionKnown: true, session: s })),
          [['view', 'Anzeigen', 'Eingabe', 'Enter', false, null], ['browser', 'Im Browser öffnen', null, null, false, null],
            ['copy', 'Link kopieren', 'Strg+C', 'Control+C', false, null], '-', ['to-session', 'Zur Sitzung', null, null, false, TITLE]],
          'mit Anzeige: „Anzeigen“ mit „Eingabe“, „Im Browser öffnen“ ohne Hinweis (ausdrückliche Wahl, R-RB1)');
        eq(shape(artifactMenuItems(g, { inApp: false, sessionKnown: true, session: s })),
          [['browser', 'Im Browser öffnen', null, null, true, GONE], ['copy', 'Link kopieren', 'Strg+C', 'Control+C', true, GONE], '-',
            ['to-session', 'Zur Sitzung', null, null, false, TITLE]], 'gelöscht: die ersten gesperrt mit Grund, „Zur Sitzung“ bleibt');
        eq(shape(artifactMenuItems(g, { inApp: true, sessionKnown: true, session: s })),
          [['view', 'Anzeigen', null, null, true, GONE], ['browser', 'Im Browser öffnen', null, null, true, GONE],
            ['copy', 'Link kopieren', 'Strg+C', 'Control+C', true, GONE], '-', ['to-session', 'Zur Sitzung', null, null, false, TITLE]],
          'gelöscht mit Anzeige: Anzeigen, Browser und Kopieren gesperrt mit Grund, ohne „Eingabe“');
        eq(shape(refMenuItems(a, { inApp: false, sessionKnown: true, session: s })),
          [['to-session', 'Zur Sitzung', 'Eingabe', 'Enter', false, TITLE], '-', ['browser', 'Im Browser öffnen', null, null, false, null],
            ['copy', 'Link kopieren', 'Strg+C', 'Control+C', false, null]], 'Bezug: „Zur Sitzung“ mit „Eingabe“, dann Öffnen und Kopieren');
        eq(shape(refMenuItems(a, { inApp: true, sessionKnown: false, session: { id: G(9), title: null } })),
          [['to-session', 'Zur Sitzung', 'Eingabe', 'Enter', true, 'Diese Sitzung kennt die Zentrale nicht mehr.'], '-',
            ['browser', 'Im Browser öffnen', null, null, false, null], ['copy', 'Link kopieren', 'Strg+C', 'Control+C', false, null]],
          'Bezug mit Anzeige: unbekannte Sitzung gesperrt mit Grund; „Im Browser öffnen“ und „Link kopieren“ des Artefakts');
        """);

    [Fact]   // 4.8: Tabellen „In der Auswahl“/„Außerhalb der Auswahl“, Spalte „Projekt“ nur bei mehreren Projekten, 20 Zeilen, nicht geladene Bezüge
    public void detailRefTables_Auswahl_Projekt_Grenze_und_nicht_geladen() => Check("""
        const refs = [];
        for (let i = 0; i < 25; i++) refs.push(ref(i % 2 ? G(1) : G(3), 'read', at(22, `10:${String(i).padStart(2, '0')}`)));
        const state = normalizeArtifacts(msg([entry('k-v', { refCount: 37, refs }),
          entry('k-e', { refs: [ref(G(1), 'created', at(23, '09:00')), ref(G(2), 'read', at(23, '10:00'))] })]));
        const [v, e] = state.entries;
        const o = { sessions: state.sessions };
        const all = detailRefTables(v, v.refs, o);
        eq([all.tables.length, all.tables[0].kind, all.tables[0].title, all.tables[0].caption, all.tables[0].total, all.tables[0].refs.length, all.tables[0].more,
            all.multiProject, all.total, all.note],
          [1, 'all', null, 'Bezüge', 25, 20, { label: 'Alle 25 zeigen', all: false }, true, 37, 'Ältere Bezüge sind nicht geladen (37 insgesamt).'],
          'alles in der Auswahl: eine Tabelle, höchstens 20 Zeilen; mehrere Projekte; der Host hat gekürzt');
        const shown = detailRefTables(v, v.refs, { ...o, showAll: new Set(['all']) }).tables[0];
        eq([shown.refs.length, shown.more], [25, { label: 'Weniger zeigen', all: true }], '„Alle 25 zeigen“ zeigt alle');
        eq(detailRefTables(v, v.refs, { ...o, current: v.refs[22].index }).tables[0].refs.length, 25, 'ein gewählter Bezug hinter Zeile 20 bleibt zu sehen');
        const split = detailRefTables(v, v.refs.filter(r => r.session === G(1)), o);
        eq(split.tables.map(t => [t.kind, t.title, t.caption, t.total, t.refs.length]),
          [['in', 'In der Auswahl (12)', 'Bezüge in der Auswahl', 12, 12], ['out', 'Außerhalb der Auswahl (13)', 'Bezüge außerhalb der Auswahl', 13, 13]],
          'Bezüge außerhalb von Umfang oder Zeitraum: zweite Tabelle');
        const one = detailRefTables(e, e.refs, o);
        eq([one.multiProject, one.note, one.total, one.tables.length], [false, null, 2, 1], 'ein Projekt (Ordner gleich nach folderKey): ohne Spalte; alles geladen');
        // Fix-Runde 1 (Code W1, Ruling R8-1): „Bezüge (‹n›)“ zählt bei einer Tabelle nach der Regel der Zeile – countAll (Alle Projekte, Zeitraum
        // Alle) alle Bezüge des Artefakts, sonst die Bezüge im Umfang; bei zwei Tabellen alle (die Unterüberschriften nennen die Teile).
        eq([all.count, detailRefTables(v, v.refs, { ...o, countAll: true }).count, split.count, detailRefTables(v, v.refs, { ...o, countAll: true }).note],
          [25, 37, 37, 'Ältere Bezüge sind nicht geladen (37 insgesamt).'], 'Zahl der Überschrift nach der Regel der Zeile; der Vermerk nennt alle');
        eq([one.count, detailRefTables(e, e.refs, { ...o, countAll: true }).count], [2, 2], 'ohne Kürzung gleich');
        """);

    [Fact]   // Detail – Kopf, Chips, Kasten „Gelöscht“, Fakten mit „frühester bekannter Bezug“, „Wer“ nur „Agent“
    public void artifactDetailView_Kopf_Chips_Kasten_Fakten_und_Bezuege() => Check("""
        const state = normalizeArtifacts(msg([
          entry('k-1', { title: 'Farbpalette', kind: 'markdown', version: 4, refCount: 9, refs: [ref(G(1), 'linked', at(23, '12:30')),
            ref(G(3), 'updated', at(22, '08:25'), { agent: true, version: 4 }), ref(G(4), 'read', at(18, '10:00'))] }),
          entry('k-2', { title: 'Weg', deleted: true, refs: [ref(G(2), 'deleted', at(22, '17:40')), ref(G(2), 'created', at(20, '09:00'))] }),
        ]));
        const names = new Map([[AK, 'Alpha'], ['d:\\beta', 'Beta']]);
        const items = scopeArtifacts(state, artifactsScope('all', ctx), opts()).items;
        const item = key => items.find(i => i.entry.key === key);
        const c = { now: NOW, inApp: false, sessions: state.sessions, names, band: rows, selectedRef: null, countAll: true };
        const v = artifactDetailView(item('k-1'), c);
        eq([v.key, v.label, v.name, v.icon, v.deleted, v.callout], ['k-1', 'Artefakt: Farbpalette', 'Farbpalette', '\uE8A5', false, null], 'Kopf');
        eq(v.chips.map(x => [x.icon, x.text]), [['\uE8A5', 'Seite (Markdown)'], [null, 'Version 4'], ['\uE8B7', 'in 3 Projekten'], ['\uE8BD', 'in 3 Sitzungen']],
          'Chips: Art, Version, Projekte (auch „Ordner unbekannt“ zählt), Sitzungen ab 2');
        eq(v.chips.map(x => x.title), ['Seite (Markdown)', 'Version 4', 'in 3 Projekten – unter den jüngsten 3 Bezügen', 'in 3 Sitzungen – unter den jüngsten 3 Bezügen'],
          'gekürzt (9 Bezüge, 3 geladen): gezählte Chips nennen im Tooltip, dass nur die geladenen zählen (UX K3)');
        eq(v.facts.map(f => [f.label, f.value, f.note ?? null, f.mono === true]),
          [['Art', 'Seite (Markdown)', null, false], ['Link', 'https://claude.ai/artifact/k-1', null, true], ['Erstellt', 'Mi 18.11.2026, 10:00', 'frühester bekannter Bezug', false],
            ['Zuletzt geändert', 'gestern 08:25', null, false], ['Bezüge', '9', 'die jüngsten 3 aus 3 Sitzungen in 3 Projekten', false]],
          'Fakten: ohne Bezug „neu“ der früheste bekannte mit Zusatz; Zeiten lang (Q-21); gekürzt die Zahl aller mit dem Vermerk der geladenen (UX K3)');
        eq(v.facts[1].parts, ['https://', 'claude.ai/', 'artifact/', 'k-1'], 'Link mit Bruchstellen nach „/“ (UX K4)');
        eq([v.refsTitle, v.note, v.multiProject, v.tables.length], ['Bezüge (9)', 'Ältere Bezüge sind nicht geladen (9 insgesamt).', true, 1],
          'Bezugszahl wie die Zeile bei „Alle Projekte“ und Zeitraum „Alle“ (R7-2)');
        eq(v.tables[0].rows.map(r => [r.when, r.change, r.icon, r.session.text, r.session.known, r.project, r.who, r.version, r.current]),
          [['heute 12:30', 'von dir verlinkt', '\uE71B', 'Gestaltung', true, 'Alpha', '', null, false],
            ['gestern 08:25', 'geändert', '\uE70F', 'Beta-Arbeit', true, 'Beta', 'Agent', 'Version 4', false],
            ['Mi 18.11.2026, 10:00', 'gelesen', '\uE890', 'Sitzung 3d8b2e4a', false, 'Ordner unbekannt', '', null, false]],
          'Zeilen: „Wer“ nur „Agent“, der Lead ohne Wort (Q-20)');
        eq([v.tables[0].rows[0].session.title, v.tables[0].rows[2].session.title], ['Sitzung „Gestaltung“ in der Liste wählen', 'Diese Sitzung kennt die Zentrale nicht mehr.'],
          'Sitzung in der Tabelle: Textknopf mit Ziel, unbekannt mit Grund');
        eq([v.actions.buttons[2].title, v.sessionId], ['Sitzung „Gestaltung“ in der Liste wählen', G(1)], '„Zur Sitzung“: jüngster Bezug im Umfang');
        const sel = artifactDetailView(item('k-1'), { ...c, selectedRef: 1 });
        eq([sel.tables[0].rows.map(r => r.current), sel.actions.buttons[2].title, sel.sessionId], [[false, true, false], 'Sitzung „Beta-Arbeit“ in der Liste wählen', G(3)],
          'gewählter Bezug: seine Zeile markiert, „Zur Sitzung“ meint seine Sitzung (4.9)');
        const g = artifactDetailView(item('k-2'), c);
        eq([g.deleted, g.chips.map(x => x.text), g.callout], [true, ['Seite', 'Gelöscht', 'Alpha'], { icon: '\uE74D', title: 'Gelöscht',
          text: 'Claude hat dieses Artefakt gestern 17:40 gelöscht, in der Sitzung „Rahmen“. Öffnen und „Link kopieren“ gehen nicht mehr.' }], 'gelöscht: Chip und Kasten');
        eq(g.facts.map(f => [f.label, f.value, f.note ?? null]),
          [['Art', 'Seite', null], ['Link', 'https://claude.ai/artifact/k-2', null], ['Erstellt', 'Fr 20.11.2026, 09:00', null], ['Zuletzt geändert', 'Fr 20.11.2026, 09:00', null],
            ['Bezüge', '2 in 1 Sitzung aus 1 Projekt', null]], 'Erstellt aus dem Bezug „neu“; der Link auch bei gelöschten');
        eq(g.chips.map(x => x.title), ['Seite', 'Gelöscht', 'Alpha'], 'ohne Kürzung: Tooltips ohne Vermerk');
        """);

    [Fact]   // eine Tabelle zählt wie die Zeile; Zahlen nur aus geladenen Bezügen sind kenntlich
    public void artifactDetailView_Bezugszahl_wie_die_Zeile_und_Vermerke_der_geladenen() => Check("""
        const refs = [];
        for (let i = 0; i < 20; i++) refs.push(ref(i % 2 ? G(1) : G(2), 'read', at(22, `10:${String(i).padStart(2, '0')}`)));
        const state = normalizeArtifacts(msg([entry('k-v', { refCount: 37, refs }),
          entry('k-n', { refCount: 2, refs: [ref(G(1), 'read', at(23, '09:00')), ref(G(2), 'opened', at(23, '08:00'))] })]));
        const names = new Map([[AK, 'Alpha']]);
        const alpha = scopeArtifacts(state, artifactsScope('p:' + AK, ctx), opts()).items;
        const c = { now: NOW, inApp: false, sessions: state.sessions, names, band: rows, selectedRef: null };
        const v = artifactDetailView(alpha.find(i => i.entry.key === 'k-v'), { ...c, countAll: false });
        eq([v.refsTitle, v.tables.length, v.tables[0].rows.length, v.note], ['Bezüge (20)', 1, 20, 'Ältere Bezüge sind nicht geladen (37 insgesamt).'],
          'Projekt gewählt, Zeitraum Alle, alle 20 geladenen im Umfang: „Bezüge (20)“ wie die Zeile, der Vermerk nennt alle 37');
        eq(v.facts.slice(3).map(f => [f.label, f.value, f.note, f.muted]),
          [['Zuletzt geändert', '–', 'nicht unter den jüngsten 20 Bezügen', true], ['Bezüge', '37', 'die jüngsten 20 aus 2 Sitzungen in 1 Projekt', false]],
          'gekürzt: „Zuletzt geändert“ ohne Änderung unter den geladenen mit Vermerk; Fakt „Bezüge“ mit allen und dem Vermerk der geladenen');
        eq(v.chips.map(x => [x.text, x.title]), [['Seite', 'Seite'], ['Alpha', 'Alpha – unter den jüngsten 20 Bezügen'],
          ['in 2 Sitzungen', 'in 2 Sitzungen – unter den jüngsten 20 Bezügen']], 'Chips: Text bleibt, Tooltip mit Vermerk');
        eq(artifactDetailView(alpha.find(i => i.entry.key === 'k-v'), { ...c, countAll: true }).refsTitle, 'Bezüge (37)', 'countAll: alle wie die Zeile');
        const n = artifactDetailView(alpha.find(i => i.entry.key === 'k-n'), { ...c, countAll: false });
        eq([n.refsTitle, n.note, n.facts.slice(3).map(f => [f.value, f.note]), n.chips.map(x => x.title)],
          ['Bezüge (2)', null, [['–', null], ['2 in 2 Sitzungen aus 1 Projekt', null]], ['Seite', 'Alpha', 'in 2 Sitzungen']],
          'ohne Kürzung: wie bisher, ohne Vermerke');
        """);

    [Fact]   // Bruchstellen des Links nach jedem „/“, das nicht vor einem weiteren „/“ steht – die Kennung bleibt ganz
    public void artifactLinkParts_bricht_nach_Schraegstrich() => Check("""
        eq(artifactLinkParts('https://claude.ai/artifact/5f0d4a6c-5b2e-4d4c-9e9f-0a1b2c3d4e5f'),
          ['https://', 'claude.ai/', 'artifact/', '5f0d4a6c-5b2e-4d4c-9e9f-0a1b2c3d4e5f'], 'Link mit UUID');
        eq(artifactLinkParts('https://claude.ai/code/artifact/k'), ['https://', 'claude.ai/', 'code/', 'artifact/', 'k'], '/code/artifact/');
        eq([artifactLinkParts(''), artifactLinkParts(null), artifactLinkParts('a/b/'), artifactLinkParts('ohne')], [[], [], ['a/', 'b/'], ['ohne']], 'Ränder');
        """);

    /// <summary>Übersicht für Kurzform und Links: fünf Artefakte in Alpha, eins in Beta, ein gelöschtes.</summary>
    private const string Digest = """
        const NAMES = new Map([[AK, 'Alpha'], ['d:\\beta', 'Beta']]);
        const ENTRIES = () => [
          entry('k1', { title: 'Eins', refs: [ref(G(1), 'updated', at(23, '11:55')), ref(G(1), 'created', at(1, '09:00'))] }),
          entry('k2', { title: 'Zwei', kind: 'markdown', refs: [ref(G(2), 'created', at(22, '17:40'))] }),
          entry('k3', { title: 'Drei', kind: 'doc', refs: [ref(G(1), 'read', at(19, '09:00'))] }),
          entry('k4', { title: 'Vier', kind: 'typed', typeTitle: 'Slides', refs: [ref(G(1), 'linked', at(10, '09:00'))] }),
          entry('k5', { title: 'Weg', deleted: true, refs: [ref(G(1), 'deleted', at(23, '12:50'))] }),
          entry('k6', { title: 'Beta-Plan', refs: [ref(G(3), 'created', at(23, '12:30'))] }),
          entry('k7', { title: null, kind: null, url: 'https://claude.ai/code/artifact/0b1c2d3e', refs: [ref(G(4), 'opened', at(23, '10:00'))] }),
        ];

        """;

    [Fact]   // höchstens drei jüngste nicht gelöschte im Umfang und Zeitraum, Zahl, Projekt nur bei „Alle Projekte“
    public void artifactsDigest_drei_juengste_nicht_geloeschte_im_Umfang_und_Zeitraum() => Check(Digest + """
        const state = normalizeArtifacts(msg(ENTRIES()));
        const all = artifactsDigest(state, artifactsScope('all', ctx), { period: 'all', now: NOW, names: NAMES });
        eq([all.total, all.rows.map(r => [r.key, r.icon, r.name, r.meta])],
          [6, [['k6', '\uE7C3', 'Beta-Plan', 'Beta · neu 12:30'], ['k1', '\uE7C3', 'Eins', 'Alpha · geändert 11:55'],
            ['k7', '\uE8A1', '0b1c2d3e', 'Ordner unbekannt · geöffnet 10:00']]],
          'Alle Projekte: jüngste zuerst, gelöschte nicht, mit Projekt; ohne Titel die Kurzkennung');
        const alpha = artifactsDigest(state, artifactsScope('p:' + AK, ctx), { period: 'all', now: NOW, names: NAMES });
        eq([alpha.total, alpha.rows.map(r => [r.key, r.meta])],
          [4, [['k1', 'geändert 11:55'], ['k2', 'neu gestern 17:40'], ['k3', 'gelesen Do 19.11.']]], 'Projekt: ohne Projektnamen, Zeiten nach Q-21');
        const week = artifactsDigest(state, artifactsScope('p:' + AK, ctx), { period: '7d', now: NOW, names: NAMES });
        eq([week.total, week.rows.map(r => r.key)], [3, ['k1', 'k2', 'k3']], 'Zeitraum wirkt (k4 vom 10.11. fällt weg)');
        eq(artifactsDigest(state, artifactsScope('p:' + AK, ctx), { period: 'today', now: NOW, names: NAMES }).rows.map(r => r.key), ['k1'],
          'heute: nur der Bezug von heute zählt (k1 im Umfang „heute“ mit seinem jüngsten Bezug)');
        const sess = artifactsDigest(state, artifactsScope('s:' + G(3), ctx), { period: 'all', now: NOW, names: NAMES });
        eq([sess.total, sess.rows.map(r => [r.key, r.meta])], [1, [['k6', 'neu 12:30']]], 'Sitzung: genau ihre Bezüge');
        eq([artifactsDigest(null, artifactsScope('all', ctx), opts()), artifactsDigest(state, artifactsScope('s:pid:4711', ctx), opts()),
            artifactsDigest(state, artifactsScope('s:' + G(5), ctx), opts()), artifactsDigest(normalizeArtifacts(msg([ENTRIES()[4]])), artifactsScope('all', ctx), opts())],
          [null, null, null, null], 'ohne Stand, angehängt, ohne Artefakte und nur gelöschte: kein Abschnitt');
        eq(JSON.stringify(artifactsDigest(state, artifactsScope('all', ctx), { period: 'all', now: NOW, names: NAMES })), JSON.stringify(all), 'gleiche Eingabe, gleiche Ausgabe');
        """);

    // Artefakte von Claude genannt: `mentioned` bleibt erhalten und trägt den Text „von Claude genannt“.
    [Fact]
    public void Genannt_bleibt_erhalten_und_zeigt_seinen_Text() => Check("""
        eq(ARTIFACT_ICONS.mentioned, ARTIFACT_ICONS.linked, 'dasselbe Symbol wie verlinkt');
        const state = normalizeArtifacts(msg([entry('k-1', { title: 'Farbpalette', refs: [ref(G(1), 'mentioned', at(23, '09:05'))] })]));
        eq(state.entries[0].refs[0].change, 'mentioned', 'nicht zu updated geworden');
        const item = scopeArtifacts(state, artifactsScope('s:' + G(1), ctx), opts()).items[0];
        const c = { now: NOW, showProject: false, showSession: false, sessions: state.sessions, names: new Map() };
        eq(artifactRowView(item, c).label, 'Farbpalette, Seite, von Claude genannt 09:05', 'Zeile');
        eq(refRowView(item.refs[0], item.entry, c).change, 'von Claude genannt', 'Bezugszeile');
        """);

    // Texte, Zeilen, Detail und Kurzform mit ?lang=en und dem Profil en-US; Sätze aus artifacts und centralList
    // sind dort schon da und werden nur importiert.
    private const string EnglishQuery = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";

    [Fact]
    public void Artefakte_englisch() => JsModule.LoadWithQuery(EnglishQuery, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"),
        "central-artifacts-format.js", "central-quota.js", "texts/artifacts.js", "texts/central-list.js", "texts/central-artifacts.js").Check(Rig + """
        const German = /[äöüÄÖÜß„“]|\b(Artefakt|Artefakte|Sitzung|Sitzungen|Bezug|Bezüge|Projekt|Ordner|Zeitraum|nicht|und|weitere|zeigen)\b/;
        const flat = o => Object.values(o).flatMap(v => (typeof v === 'string' ? [v] : typeof v === 'function' ? [v(2, 3, 4), v(1, 1, 1)] : v && typeof v === 'object' ? flat(v) : []));
        eq([...flat(ARTIFACTS_TEXTS), ...flat(ARTIFACT_DETAIL_TEXTS), ...flat(ARTIFACT_DIGEST_TEXTS)].filter(t => German.test(String(t))), [],
          'kein deutsches Wort in den Texten');
        // Ein Satz an einer Stelle: dieselben Werte wie in den Modulen artifacts und centralList
        eq([ARTIFACTS_TEXTS.title === artifactsTexts.list.tabLabel, ARTIFACTS_TEXTS.searchLabel === artifactsTexts.list.searchLabel,
            ARTIFACTS_TEXTS.sortLabel === artifactsTexts.list.sortLabel, ARTIFACTS_TEXTS.deletedMark === artifactsTexts.format.changes.deleted,
            ARTIFACTS_TEXTS.agent === artifactsTexts.format.whoAgent, ARTIFACTS_TEXTS.version(7) === artifactsTexts.format.version({ n: 7 }),
            ARTIFACT_DETAIL_TEXTS.copy === artifactsTexts.list.copyLink, ARTIFACT_DETAIL_TEXTS.copied === artifactsTexts.list.copied,
            ARTIFACT_DETAIL_TEXTS.linkCopied === artifactsTexts.list.linkCopied, ARTIFACT_DETAIL_TEXTS.browser === artifactsTexts.view.browser,
            ARTIFACTS_TEXTS.allProjects === centralListTexts.list.allProjects, ARTIFACTS_TEXTS.unknownFolder === centralListTexts.list.unknownFolder,
            ARTIFACTS_TEXTS.clearSearch === centralListTexts.list.clearSearch],
          [true, true, true, true, true, true, true, true, true, true, true, true, true], 'Sätze aus artifacts und centralList importiert');
        eq([ARTIFACTS_TEXTS.title, ARTIFACTS_TEXTS.allProjects, ARTIFACTS_TEXTS.unknownFolder, ARTIFACTS_TEXTS.version(2), ARTIFACTS_TEXTS.deletedMark,
            ARTIFACTS_TEXTS.sideChip(1), ARTIFACTS_TEXTS.sideChip(2), ARTIFACTS_TEXTS.refs(3), ARTIFACTS_TEXTS.moreRefs(1), ARTIFACTS_TEXTS.moreRefs(4),
            ARTIFACTS_TEXTS.moreArtifacts(1), ARTIFACTS_TEXTS.moreArtifacts(200), ARTIFACTS_TEXTS.sessionChip('Design')],
          ['Artifacts', 'All projects', 'Folder unknown', 'Version 2', 'deleted', 'Side by side, 1 session', 'Side by side, 2 sessions', '3 references',
            'Show 1 more reference', 'Show 4 more references', 'Show 1 more artifact', 'Show 200 more artifacts', 'Session "Design"'], 'Wörter des Bereichs');
        eq([ARTIFACTS_TEXTS.elsewhereSession(1), ARTIFACTS_TEXTS.elsewhereSession(3), ARTIFACTS_TEXTS.elsewhereSide(1), ARTIFACTS_TEXTS.subfolders(1), ARTIFACTS_TEXTS.subfolders(2)],
          ['The folder of this session has 1 more artifact.', 'The folder of this session has 3 more artifacts.', 'The folders of these sessions have 1 more artifact.',
            '1 artifact comes from sessions in a subfolder of this folder.', '2 artifacts come from sessions in subfolders of this folder.'], 'Ordner-Zeile');
        eq([ARTIFACT_DIGEST_TEXTS.all, ARTIFACT_DIGEST_TEXTS.project, ARTIFACT_DIGEST_TEXTS.session, ARTIFACT_DIGEST_TEXTS.showAll(5), ARTIFACT_DIGEST_TEXTS.showOne],
          ['Artifacts', 'Artifacts in this project', 'Artifacts of this session', 'Show all 5 artifacts', 'Show in the "Artifacts" area'], 'Kurzform');
        eq([sourceLine(null), sourceLine({ enabled: true, readable: 0, places: 1 })],
          ['From the sessions on this computer; titles and "deleted" as of their last state.',
            'From the sessions on this computer; titles and "deleted" as of their last state. Without the Agent archive, sessions whose log Claude has already removed are missing.'], 'Quellenzeile');
        // leere Zustände
        const all = artifactsScope('all', ctx), alpha = artifactsScope('p:' + AK, ctx);
        const st = normalizeArtifacts(msg([entry('k-1', { refs: [ref(G(1), 'updated', at(23, '09:00'))] })]));
        eq([artifactsEmptyView({ scope: alpha, state: st, total: 1, scoped: 0 }).text, artifactsEmptyView({ scope: all, state: null }).title,
            artifactsEmptyView({ scope: alpha, state: st, total: 1, scoped: 0, anyTime: 1, period: '7d' }).action.label,
            artifactsEmptyView({ scope: alpha, state: st, total: 1, scoped: 2, deleted: 1, shown: 0, anyTime: 2, query: ' zzz ' }).title],
          ['Artifacts from sessions in Alpha appear here.', 'Reading artifacts…', 'Period: All', 'No artifact matches "zzz".'], 'leere Zustände');
        // Zeilen: Zeit im Profil en-US, Sitzung ohne Titel, Projekt, Agent, Version
        const state = normalizeArtifacts(msg([entry('k-1', { title: 'Palette', refCount: 3, refs: [
          ref(G(1), 'linked', at(23, '09:05')), ref(G(2), 'updated', at(22, '08:25'), { agent: true, version: 7 }), ref(G(4), 'read', at(18, '10:00'))] })]));
        const items = scopeArtifacts(state, artifactsScope('all', ctx), opts()).items;
        const c = { now: NOW, showProject: true, sessions: state.sessions, names: new Map([[AK, 'Alpha']]), sort: 'recent' };
        const refs = items[0].refs;
        eq(artifactRowName(items[0], c), 'Palette, Page, linked by you 9:05 AM, Project Alpha, Session Gestaltung, 3 references', 'Zeile');
        eq([refRowName(refs[1], items[0].entry, c), refRowName(refs[2], items[0].entry, { ...c, showProject: false })],
          ['changed yesterday 8:25 AM, Session Rahmen, Project Alpha, Agent, Version 7', 'read 11/18 10:00 AM, Session 3d8b2e4a'], 'Bezüge: Datum, Kurzkennung');
        eq(artifactRowView(items[0], { ...c, sort: 'created' }).time, { text: 'Wed 11/18', prefix: 'first', title: 'Earliest known reference – the artifact may have been created earlier.' }, 'Zeit nach Erstellt');
        // Detail
        const dv = artifactDetailView(items[0], { now: NOW, sessions: state.sessions, names: new Map([[AK, 'Alpha']]), band: rows, inApp: true });
        eq([dv.label, dv.refsTitle, dv.facts.map(f => f.label), dv.actions.buttons.map(b => b.label), dv.tables[0].caption, dv.chips.map(x => x.text)],
          ['Artifact: Palette', 'References (3)', ['Type', 'Link', 'Created', 'Last changed', 'References'], ['Show', 'Open in browser', 'Copy link', 'Go to session'],
            'References', ['Page', 'in 2 projects', 'in 3 sessions']], 'Detail');
        eq([ARTIFACT_DETAIL_TEXTS.columns.bez, dv.facts[4].value, ARTIFACT_DETAIL_TEXTS.notLoaded(9), ARTIFACT_DETAIL_TEXTS.allRows(30), ARTIFACT_DETAIL_TEXTS.inScope(2)],
          ['Change', '3 in 3 sessions from 2 projects', 'Older references are not loaded (9 in total).', 'Show all 30', 'In the selection (2)'], 'Fakten und Tabellen');
        eq(artifactMenuItems(items[0].entry, { inApp: true, sessionKnown: true, session: { id: G(1), title: 'Design' } }).filter(i => i.hint).map(i => [i.id, i.hint]),
          [['view', 'Enter'], ['copy', 'Ctrl+C']], 'Hinweise im Menü');
        eq(artifactsDigest(state, all, { now: NOW, names: new Map([[AK, 'Alpha']]) }).rows[0].meta, 'Alpha · linked by you 9:05 AM', 'Kurzform: Zeit');
        """);
}
