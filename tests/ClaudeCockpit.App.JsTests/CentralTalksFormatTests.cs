// CentralTalksFormatTests.cs – Tests der reinen Regeln der Gruppe „In Gesprächen“
// Zweck: prüft ohne DOM die Begriffe nach derselben Regel wie ArchiveQuery.Parse (Leerraum trennt, "…" bildet eine Phrase, „\“ wird „/“,
//        jeder Begriff ≥ 3 Codepunkte), den Zeitraum als Tage yyyy-MM-dd nach der Tagesregel von inPeriod (auch um die Zeitumstellung),
//        die Markierung aus Segmenten (Groß/Klein egal, Sonderzeichen ohne Regex, nie HTML), Kopf, Zustände der Gruppe nach 5.5, Zeile und
//        Name eines Treffers (10), die Fundstellen (höchstens fünf, „und ‹n› weitere Fundstellen“), die geprüfte Antwort central-talks,
//        Platzhalter und Namen des Suchfelds (5.1) und die Sätze der Gruppe. Zeitzone der Engine Europe/Berlin.
// Stand: 2026-12-08
namespace ClaudeCockpit.App.JsTests;

public sealed class CentralTalksFormatTests
{
    private static void Check(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-talks-format.js", "central-format.js").Check("""
            const NOW = Date.UTC(2026, 9, 21, 10, 10);   // Mittwoch, 21.10.2026, 12:10 in Berlin
            const seg = list => list.map(s => (s.mark ? `[${s.text}]` : s.text)).join('');
            const spot = (f = {}) => ({ main: true, name: null, at: '2026-10-21T09:55:00Z', text: 'Der Rahmen hält die Cockpits.', ...f });
            const hit = (f = {}) => ({ sessionId: 's1', title: 'Rahmen bauen', cwd: 'C:\\Projekte\\Alpha', newest: '2026-10-21T09:55:00Z', events: 3,
              agentEvents: 0, agentNames: [], agentCount: 0, spots: [spot()], ...f });

            """ + body);

    [Fact]   // dieselbe Regel wie ArchiveQuery.Parse (Leerraum trennt, "…" Phrase, offenes " bis zum Ende, leere Phrasen fallen weg, „\“ → „/“)
    public void talkTerms_drei_Zeichen_je_Wort_Phrase_Codepunkte() => Check("""
        eq(talkTerms('Rahmen'), { terms: ['Rahmen'], phrases: [], short: false }, 'ein Wort');
        eq(talkTerms('  Rahmen   Kontrast '), { terms: ['Rahmen', 'Kontrast'], phrases: [], short: false }, 'Leerraum trennt');
        eq(talkTerms('Ra').short, true, 'zwei Zeichen: zu kurz');
        eq(talkTerms('Rahmen ab').short, true, 'ein kurzes Wort genügt für „zu kurz“');
        eq(talkTerms('"Rahmen ab" Kontrast'), { terms: ['Rahmen ab', 'Kontrast'], phrases: ['Rahmen ab'], short: false }, 'Phrase in Anführungszeichen');
        eq(talkTerms('"ab'), { terms: ['ab'], phrases: ['ab'], short: true }, 'offenes " reicht bis zum Ende');
        eq(talkTerms('""  " "'), { terms: [], phrases: [], short: false }, 'leere Phrasen fallen weg');
        eq(talkTerms('abc"def"'), { terms: ['abc', 'def'], phrases: ['def'], short: false }, '" beendet ein Wort');
        eq(talkTerms('C:\\Pro').terms, ['C:/Pro'], '„\\“ wird „/“ wie ArchiveText.Normalize');
        eq([talkTerms('\uD83D\uDE00\uD83D\uDE00\uD83D\uDE00').short, talkTerms('\uD83D\uDE00\uD83D\uDE00').short], [false, true],
          'Codepunkte zählen (drei Zeichen außerhalb der BMP genügen, zwei nicht)');
        eq(talkTerms('abc\u00a0def').terms, ['abc', 'def'], 'geschütztes Leerzeichen trennt (char.IsWhiteSpace)');
        eq(talkTerms('abc\uFEFFdef').terms, ['abc\uFEFFdef'], 'U+FEFF trennt nicht (kein Leerraum in .NET)');
        eq([talkTerms(null).terms, talkTerms(undefined).short], [[], false], 'kein Text');
        """);

    [Fact]   // from/to aus dem Zeitraum nach derselben Tagesregel wie inPeriod (all = ohne)
    public void talkPeriod_wie_inPeriod_heute_7_30_alle() => Check("""
        eq(talkPeriod('today', NOW), { from: '2026-10-21', to: '2026-10-21' }, 'heute');
        eq(talkPeriod('7d', NOW), { from: '2026-10-15', to: '2026-10-21' }, '7 Tage: heute und sechs Tage davor');
        eq(talkPeriod('30d', NOW), { from: '2026-09-22', to: '2026-10-21' }, '30 Tage');
        eq([talkPeriod('all', NOW), talkPeriod('irgendwas', NOW), talkPeriod('7d', NaN)],
          [{ from: null, to: null }, { from: null, to: null }, { from: null, to: null }], 'alle, Unbekanntes und ohne Uhr: ohne Grenzen');
        const justAfter = Date.UTC(2026, 9, 20, 22, 30);   // 00:30 in Berlin am 21.10.
        eq(talkPeriod('today', justAfter), { from: '2026-10-21', to: '2026-10-21' }, 'Ortszeit, nicht UTC');
        const after = Date.UTC(2026, 9, 26, 10, 0);        // nach der Zeitumstellung am 25.10.
        eq(talkPeriod('7d', after), { from: '2026-10-20', to: '2026-10-26' }, 'über die Zeitumstellung');
        // Gegenprobe mit inPeriod: Mitternacht des ersten Tags liegt drin, eine Minute davor nicht.
        eq([inPeriod('2026-10-19T22:00:00Z', '7d', after), inPeriod('2026-10-19T21:59:00Z', '7d', after)], [true, false],
          'erster Tag 00:00 Ortszeit drin, 23:59 davor nicht (inPeriod)');
        eq([inPeriod('2026-09-21T22:00:00Z', '30d', NOW), inPeriod('2026-09-21T21:59:00Z', '30d', NOW)], [true, false], '30 Tage wie inPeriod');
        const tz = ms => -120;   // fester Abstand (UTC+2), wie der Parameter tz der Zeiten
        eq(talkPeriod('today', Date.UTC(2026, 10, 21, 22, 30), tz), { from: '2026-11-22', to: '2026-11-22' }, 'tz als Funktion');
        """);

    [Fact]   // 5.3, 10: Markierung aus Segmenten, Groß/Klein egal, ohne Regex aus Eingaben, nie HTML
    public void markSegments_Gross_Klein_Sonderzeichen_ohne_HTML() => Check("""
        eq(markSegments('Der Rahmen hält', ['rahmen']), [{ text: 'Der ', mark: false }, { text: 'Rahmen', mark: true }, { text: ' hält', mark: false }],
          'Groß/Klein egal');
        eq(seg(markSegments('Rahmen, rahmen, RAHMEN', ['Rahmen'])), '[Rahmen], [rahmen], [RAHMEN]', 'jedes Vorkommen');
        eq(seg(markSegments('abcdef', ['bcd', 'cde'])), 'a[bcde]f', 'überlappende Begriffe werden eins');
        eq(seg(markSegments('abc abc', ['abc', 'c a'])), '[abc abc]', 'angrenzende ebenso');
        eq(seg(markSegments('Preis (a+b)*2 und .*', ['(a+b)', '.*'])), 'Preis [(a+b)]*2 und [.*]', 'Sonderzeichen wörtlich (kein Regex)');
        eq(markSegments('<b>fett</b> Rahmen', ['<b>']), [{ text: '<b>', mark: true }, { text: 'fett</b> Rahmen', mark: false }],
          'Text aus Claudes Daten bleibt Text (Segmente, kein HTML)');
        eq(seg(markSegments('C:\\Projekte\\Alpha', ['c:/projekte'])), '[C:\\Projekte]\\Alpha', '„\\“ und „/“ gleich (ArchiveText.Normalize)');
        eq(seg(markSegments('Istanbul und \u0130stanbul', ['stan'])), 'I[stan]bul und \u0130[stan]bul', 'Zeichen, deren Kleinform länger ist, verschieben nichts');
        eq(seg(markSegments('\uD83D\uDE00Rahmen', ['rahmen'])), '\uD83D\uDE00[Rahmen]', 'Zeichen außerhalb der BMP');
        eq([markSegments('Rahmen', []), markSegments('Rahmen', null), markSegments('', ['x']), markSegments(null, ['x'])],
          [[{ text: 'Rahmen', mark: false }], [{ text: 'Rahmen', mark: false }], [], []], 'ohne Begriffe, ohne Text');
        eq(markSegments('aaaa', ['aa']).map(s => [s.text, s.mark]), [['aaaa', true]], 'je Begriff ohne Überlappung, zusammengelegt');
        """);

    [Fact]   // 5.2, 11: „12 Treffer“, „12 Treffer in 30 Tagen“, „5 Treffer heute“, „Sucht …“
    public void talksHead_Zahl_mit_und_ohne_Zeitraum() => Check("""
        eq([talksHead({ total: 12, period: 'all' }), talksHead({ total: 12, period: '30d' }), talksHead({ total: 12, period: '7d' }),
            talksHead({ total: 5, period: 'today' }), talksHead({ total: 1, period: 'all' }), talksHead({ total: 0, period: '30d' })],
          ['12 Treffer', '12 Treffer in 30 Tagen', '12 Treffer in 7 Tagen', '5 Treffer heute', '1 Treffer', '0 Treffer in 30 Tagen'], 'Zahl und Zeitraum');
        eq([talksHead({ total: 12, period: 'all', busy: true }), talksHead({ total: null, period: 'all' })], ['Sucht …', ''], 'sucht; ohne Zahl leer');
        """);

    [Fact]   // 5.5: kein Suchtext, zu kurz, kein lesbarer Ort, sucht, Treffer, keine, Fehler, beschäftigt
    public void talksState_alle_Faelle_aus_5_5() => Check("""
        const A = { enabled: true, readable: 1, places: 1 };
        const ok = (hits, f = {}) => ({ query: 'Rahmen', from: null, to: null, cursor: null, total: hits.length, next: null, error: null, partial: false, hits, ...f });
        const s = (query, archive, active, answer) => talksState({ query, archive, active, answer });
        eq([s('', A, false, null), s('   ', A, true, null), s('""', A, false, null)], ['none', 'none', 'none'], 'kein Suchtext (auch nur leere Phrasen)');
        eq(s('Rahmen', null, false, null), 'none', 'Lage des Archivs noch unbekannt: keine Gruppe (der Host schickt sie im Handschlag)');
        eq([s('Rahmen', { enabled: true, readable: 0, places: 2 }, false, null), s('Ra', { enabled: false, readable: 0, places: 0 }, false, null)],
          ['noArchive', 'noArchive'], 'kein lesbarer Ort (vor „zu kurz“)');
        eq(s('Ra', A, false, null), 'short', 'zu kurz');
        eq([s('Rahmen', A, true, ok([hit()])), s('Rahmen', A, false, null)], ['busy', 'busy'], 'Antwort steht aus');
        eq(s('Rahmen', A, false, ok([hit()])), 'results', 'Treffer');
        eq(s('Rahmen', { enabled: false, readable: 1, places: 1 }, false, ok([hit()])), 'results', 'Übernahme aus: es wird trotzdem gesucht');
        eq(s('Rahmen', A, false, ok([])), 'empty', 'keine Treffer');
        eq([s('Rahmen', A, false, ok([], { error: 'failed' })), s('Rahmen', A, false, ok([], { error: 'busy' })),
            s('Rahmen', A, false, ok([], { error: 'tooShort' }))], ['failed', 'archiveBusy', 'short'], 'Fehler, beschäftigt, zu kurz vom Host');
        """);

    [Fact]   // 5.3, 10: Name „‹Titel›, ‹Projekt›, ‹Zeit›, ‹n› Fundstellen, Ausschnitt: ‹Text›“; Zeile 2 „Projekt · ‹n› Fundstellen · davon …“
    public void talkRowName_nach_10() => Check("""
        const names = new Map([['c:\\projekte\\alpha', 'Alpha']]);
        const ctx = { now: NOW, names, terms: ['rahmen'] };
        eq(talkRowName(hit(), ctx), 'Rahmen bauen, Alpha, 11:55, 3 Fundstellen, Ausschnitt: Der Rahmen hält die Cockpits.', 'Name der Hauptsitzung');
        const both = talkRowView(hit({ agentEvents: 2, agentNames: ['Prüfer', 'Leser'], agentCount: 2 }), ctx);
        eq([both.title, both.time, both.meta, seg(both.segments)], ['Rahmen bauen', '11:55', 'Alpha · 3 Fundstellen · davon 2 in Agenten', 'Der [Rahmen] hält die Cockpits.'],
          'Zeile: Titel, Zeit, Projekt · Fundstellen · davon in Agenten, Ausschnitt markiert');
        eq(both.label, 'Rahmen bauen, Alpha, 11:55, 3 Fundstellen, davon 2 in Agenten, Ausschnitt: Der Rahmen hält die Cockpits.', 'Name mit Agenten');
        const only = talkRowView(hit({ events: 1, agentEvents: 1, agentNames: ['Prüfer'], agentCount: 1 }), ctx);
        eq([only.meta, only.label.includes('1 Fundstelle, in Agent „Prüfer“')], ['Alpha · 1 Fundstelle · in Agent „Prüfer“', true], 'nur in einem Agenten, Einzahl');
        const many = talkRowView(hit({ events: 4, agentEvents: 4, agentNames: ['Prüfer', 'Leser'], agentCount: 2 }), ctx);
        eq(many.meta, 'Alpha · 4 Fundstellen · davon 4 in Agenten', 'nur in mehreren Agenten');
        eq([talkRowView(hit({ newest: '2026-10-20T15:40:00Z' }), ctx).time, talkRowView(hit({ newest: '2026-10-17T15:40:00Z' }), ctx).time,
            talkRowView(hit({ newest: '2025-10-17T15:40:00Z' }), ctx).time], ['gestern', '17.10.', '17.10.25'], 'Zeit wie die Liste (rowTime)');
        const bare = talkRowView(hit({ title: null, cwd: 'D:\\Beta\\', spots: [] }), ctx);
        eq([bare.title, bare.meta, bare.segments, bare.label], ['Beta', 'Beta · 3 Fundstellen', [], 'Beta, Beta, 11:55, 3 Fundstellen'],
          'ohne Titel der Ordnername, ohne Ausschnitt keine dritte Zeile');
        eq(talkRowView(hit({ cwd: null, title: '  ' }), ctx).meta, 'Ordner unbekannt · 3 Fundstellen', 'ohne Ordner');
        eq(talkRowView(hit({ cwd: null, title: null }), ctx).title, 'Sitzung', 'weder Titel noch Ordner');
        """);

    [Fact]   // 5.4: je Agent eine Zeile, höchstens fünf, dann „und ‹n› weitere Fundstellen“; Ausschnitte aus dem Agenten-Archiv
    public void spotsView_fuenf_und_weitere() => Check("""
        const five = [spot(), spot({ main: false, name: 'Prüfer', at: '2026-10-20T15:40:00Z', text: 'Prüfer liest den RAHMEN.' }),
          spot({ main: false, name: null }), spot({ main: false, name: 'C' }), spot({ main: false, name: 'D' }), spot({ main: false, name: 'E' })];
        const v = spotsView(hit({ events: 9, spots: five }), ' Rahmen ', { now: NOW });
        eq([v.title, v.count, v.rows.length, v.more, v.note], ['Fundstellen zu „Rahmen“', 9, 5, 'und 4 weitere Fundstellen', 'Ausschnitte aus dem Agenten-Archiv.'],
          'Kopf, Zahl, höchstens fünf Zeilen, Rest, Quelle');
        eq(v.rows.slice(0, 3).map(r => [r.who, r.when, seg(r.segments)]),
          [['Hauptsitzung', '11:55', 'Der [Rahmen] hält die Cockpits.'], ['Agent „Prüfer“', 'gestern 17:40', 'Prüfer liest den [RAHMEN].'],
            ['Agent', '11:55', 'Der [Rahmen] hält die Cockpits.']], 'wer, wann (whenText), Ausschnitt markiert');
        eq([spotsView(hit({ events: 6, spots: five.slice(0, 5) }), 'Rahmen', { now: NOW }).more, spotsView(hit({ events: 2, spots: five.slice(0, 2) }), 'Rahmen', { now: NOW }).more],
          ['und 1 weitere Fundstelle', null], 'Einzahl; ohne Rest kein Satz');
        const none = spotsView(hit({ events: 9, spots: [] }), 'Rahmen', { now: NOW });
        eq([none.rows, none.more, none.note, none.count], [[], null, 'Die Ausschnitte ließen sich nicht lesen.', 9],
          'ohne Ausschnitt (UX-K5): keine Zeile, kein „weitere“, statt der Quelle der Satz; der Zähler bleibt');
        """);

    [Fact]   // der Schlüssel der Fundstelle bleibt (nur Text), Kaputtes wird null; archiveKey = erste Fundstelle mit Schlüssel
    public void normalizeSpot_behaelt_key_verwirft_kaputte() => Check("""
        const n = normalizeTalks({ type: 'central-talks', query: 'Rahmen', hits: [hit({ spots: [spot({ key: 's1/main' }), spot({ key: 7 }), spot({ key: '' }), spot()] })] });
        eq(n.hits[0].spots.map(s => s.key), ['s1/main', null, null, null], 'nur ein nichtleerer Text bleibt');
        const view = spots => spotsView(hit({ spots }), 'Rahmen', { now: NOW });
        eq(view([spot(), spot({ key: 's1/a' }), spot({ key: 's1/b' })]).archiveKey, 's1/a', 'erste Fundstelle mit Schlüssel');
        eq([view([spot()]).archiveKey, view([]).archiveKey, view([spot({ key: 5 })]).archiveKey], [null, null, null], 'ohne Schlüssel null');
        """);

    [Fact]   // Form von central-talks geprüft; ungültige Treffer fallen weg
    public void normalizeTalks_prueft_die_Antwort() => Check("""
        eq(normalizeTalks(null), null, 'keine Nachricht');
        eq(normalizeTalks({ type: 'central-talks', query: 5 }), null, 'ohne Suchtext');
        const n = normalizeTalks({ type: 'central-talks', query: 'Rahmen', from: '2026-10-15', to: '2026-10-21', cursor: '20', total: 45, next: 40,
          error: null, partial: true, hits: [hit(), null, { sessionId: '' }, hit({ sessionId: 's2', events: -1, agentNames: ['A', 3], spots: [null, spot({ text: 7 })] })] });
        eq([n.query, n.from, n.to, n.cursor, n.total, n.next, n.error, n.partial, n.hits.map(h => h.sessionId)],
          ['Rahmen', '2026-10-15', '2026-10-21', '20', 45, 40, null, true, ['s1', 's2']], 'Echo, Zahlen, nur gültige Treffer');
        eq([n.hits[1].events, n.hits[1].agentNames, n.hits[1].spots], [0, ['A'], [{ main: true, name: null, at: '2026-10-21T09:55:00Z', text: '', key: null }]],
          'Zahlen nie negativ, Namen nur Text, Ausschnitt ohne Text leer');
        const e = normalizeTalks({ type: 'central-talks', query: 'Rahmen', error: 'busy', hits: 'x' });
        eq([e.from, e.to, e.cursor, e.total, e.next, e.error, e.partial, e.hits], [null, null, null, 0, null, 'busy', false, []], 'fehlende Felder');
        eq(normalizeTalks({ type: 'central-talks', query: 'Rahmen', error: 'kaputt' }).error, 'failed', 'unbekannter Fehler gilt als gescheitert');
        """);

    [Fact]   // 5.1, 5.5, 11: Platzhalter und Name des Suchfelds, Sätze der Gruppe, Ansage
    public void Platzhalter_und_Saetze_der_Gruppe() => Check("""
        eq([talksSearchLabels(null), talksSearchLabels({ enabled: true, readable: 0, places: 1 })],
          [{ placeholder: 'Titel oder Ordner suchen', label: 'In Titeln und Ordnern suchen' },
            { placeholder: 'Titel oder Ordner suchen', label: 'In Titeln und Ordnern suchen' }], 'ohne lesbares Archiv wie bisher');
        eq(talksSearchLabels({ enabled: false, readable: 2, places: 2 }),
          { placeholder: 'Titel, Ordner und Gespräche durchsuchen', label: 'In Titeln, Ordnern und Gesprächen suchen' }, 'lesbar (auch bei Übernahme aus)');
        const A = { enabled: true, readable: 1, places: 1 };
        const notes = (state, f = {}) => talksNotes({ state, query: 'Rahmen', period: 'all', archive: A, partial: false, ...f })
          .map(n => [n.kind, n.icon ?? null, n.title ?? null, n.text, n.action ? [n.action.id, n.action.label] : null]);
        eq(notes('short'), [['short', null, null, 'Ab 3 Zeichen je Wort sucht die Zentrale auch in Gesprächen.', null]], 'zu kurz');
        // Archiv-Standardort, Task 7 (AS12, AS20): der Satz nennt den echten Grund.
        const none = { enabled: true, readable: 0, places: 0 };
        eq(notes('noArchive', { archive: none }), [['noArchive', '', 'Volltext braucht das Agenten-Archiv.',
          'Ohne Archiv sucht die Zentrale nur in Titeln und Ordnern.', ['open-config', 'Einstellungen öffnen']]],
          'anderer Grund: Titel, neuer Satz ohne „archive.enabled“, Knopf');
        eq(notes('noArchive', { archive: { ...none, room: null } })[0][3].includes('archive.enabled'), false, 'kein Hinweis auf archive.enabled mehr');
        eq(notes('noArchive', { archive: { enabled: false, readable: 0, places: 0, room: null } }),
          [['noArchiveOff', '', null, 'Das Archiv ist ausgeschaltet – die Zentrale sucht nur in Titeln und Ordnern.', ['open-config', 'Einstellungen öffnen']]],
          'ausgeschaltet');
        eq(notes('noArchive', { archive: { ...none, room: { drive: 'C:', freeBytes: 1, neededBytes: 2 } } }),
          [['noRoom', '', null,
            'Das Archiv ist nicht eingerichtet: zu wenig Platz auf C:. Anderen Ordner wählen: in einem Cockpit „Archiv“ › „Ablageorte …“.', null]],
          'zu wenig Platz: Warnsymbol, kein Knopf (AS20)');
        eq(notes('noArchive', { archive: { ...none, room: { drive: null, freeBytes: 0, neededBytes: 0 } } })[0][3],
          'Das Archiv ist nicht eingerichtet: zu wenig Platz auf dem Laufwerk. Anderen Ordner wählen: in einem Cockpit „Archiv“ › „Ablageorte …“.',
          'ohne Laufwerk: „dem Laufwerk“');
        eq(notes('noArchive', { archive: { enabled: false, readable: 0, places: 0, room: { drive: 'C:', freeBytes: 1, neededBytes: 2 } } })[0][0],
          'noArchiveOff', 'ausgeschaltet geht vor Platzmangel');
        eq([notes('empty'), notes('empty', { period: '30d' }), notes('empty', { period: 'today' })[0][3]],
          [[['empty', null, null, 'Kein Gespräch enthält „Rahmen“.', null]], [['empty', null, null, 'Kein Gespräch enthält „Rahmen“ in 30 Tagen.', ['period-all', 'Zeitraum: Alle']]],
            'Kein Gespräch enthält „Rahmen“ heute.'], 'keine Treffer, mit Zeitraum und „Zeitraum: Alle“');
        eq([notes('failed'), notes('archiveBusy')],
          [[['failed', '\uE7BA', null, 'Die Suche im Archiv ist gescheitert. Einzelheiten stehen im Protokoll der Zentrale.', ['retry', 'Erneut versuchen']]],
            [['archiveBusy', '\uE7BA', null, 'Das Archiv ist gerade beschäftigt – gleich noch einmal versuchen.', ['retry', 'Erneut versuchen']]]], 'Fehler und beschäftigt');
        const off = { enabled: false, readable: 1, places: 1 };
        eq(notes('results', { archive: off, partial: true }).map(n => [n[0], n[3]]),
          [['partial', 'Ein Teil des Archivs ließ sich nicht lesen – Treffer oder Ausschnitte von dort können in dieser Suche fehlen.'], ['off', 'Die Übernahme ins Archiv ist aus – neuere Sitzungen fehlen in dieser Suche.']],
          'teilweise (Wortlaut des Leads, Ruling R9-1), dann „Übernahme aus“ am Ende');
        eq([notes('results'), notes('busy', { archive: off }).map(n => n[0]), notes('short', { archive: off }).map(n => n[0])], [[], ['off'], ['short']],
          '„Übernahme aus“ nur, wenn gesucht wird');
        eq([talksAnnounce('results', { total: 12 }, 'Rahmen', 'all'), talksAnnounce('results', { total: 1 }, 'Rahmen', 'all'),
            talksAnnounce('empty', { total: 0 }, 'Rahmen', '7d'), talksAnnounce('failed', null, 'Rahmen', 'all'), talksAnnounce('short', null, 'Ra', 'all')],
          ['In Gesprächen: 12 Treffer.', 'In Gesprächen: 1 Treffer.', 'Kein Gespräch enthält „Rahmen“ in 7 Tagen.',
            'Die Suche im Archiv ist gescheitert. Einzelheiten stehen im Protokoll der Zentrale.', ''], 'Ansage nur für Ergebnisse einer Suche');
        // Fix-Runde 1 (Ruling R9-1, UX zu R6-2): teilweise hängt die Ansage den Satz an, auch bei keinen Treffern.
        eq([talksAnnounce('results', { total: 4, partial: true }, 'Rahmen', 'all'), talksAnnounce('empty', { total: 0, partial: true }, 'Rahmen', 'all')],
          ['In Gesprächen: 4 Treffer. Ein Teil des Archivs ließ sich nicht lesen – Treffer oder Ausschnitte von dort können in dieser Suche fehlen.', 'Kein Gespräch enthält „Rahmen“. Ein Teil des Archivs ließ sich nicht lesen – Treffer oder Ausschnitte von dort können in dieser Suche fehlen.'], 'Ansage mit „teilweise“');
        // Fix-Runde 1 (UX-K3, Code-K1): scheitert eine Folgeseite, bleiben die Treffer; der Satz der Stufe mit „Erneut versuchen“ steht darunter.
        eq([notes('results', { pageError: 'failed' }), notes('results', { pageError: 'busy' }), notes('busy', { pageError: 'failed' })],
          [[['pageFailed', '\uE7BA', null, 'Die Suche im Archiv ist gescheitert. Einzelheiten stehen im Protokoll der Zentrale.', ['retry', 'Erneut versuchen']]],
            [['pageBusy', '\uE7BA', null, 'Das Archiv ist gerade beschäftigt – gleich noch einmal versuchen.', ['retry', 'Erneut versuchen']]], []],
          'Fehler einer Folgeseite unter den Treffern (nicht während einer neuen Suche)');
        const more = (total, shown, next, pages) => talksMore({ total, shown, next, pages });
        eq([more(45, 20, 20, 1), more(45, 40, 40, 2), more(21, 20, 20, 1), more(20, 20, 20, 1)],
          ['20 weitere Treffer zeigen', '5 weitere Treffer zeigen', '1 weiteren Treffer zeigen', '20 weitere Treffer zeigen'],
          '„20 weitere Treffer zeigen“, am Ende der Rest (UX-K4 von Task 9: mit Hauptwort wie im Bereich „Artefakte“)');
        eq([more(45, 20, null, 1), more(900, 400, 400, 20), more(900, 380, 380, 19)], [null, null, '20 weitere Treffer zeigen'],
          'nur solange next ≠ null und höchstens 20 Seiten (Ruling R6-2, CentralTalks.MaxPages)');
        eq([TALKS_DELAY_MS, TALKS_PAGE, TALKS_MAX_PAGES, TALKS_MAX_QUERY], [350, 20, 20, 200], 'feste Zahlen (Q-15, CentralTalks.PageSize/MaxPages, MaxQueryChars)');
        """);

    private const string EnglishQuery = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";

    /// <summary>Wie <see cref="Check"/>, aber mit der Sprache en.</summary>
    private static void CheckEn(string body) =>
        JsModule.LoadWithQuery(EnglishQuery, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-talks-format.js", "central-format.js").Check("""
            const NOW = Date.UTC(2026, 9, 21, 10, 10);
            const de = text => /[äöüÄÖÜß„“]/.test(String(text));
            const spot = (f = {}) => ({ main: true, name: null, at: '2026-10-21T09:55:00Z', text: 'The frame holds the Cockpits.', ...f });
            const hit = (f = {}) => ({ sessionId: 's1', title: 'Build frame', cwd: 'C:\\Projects\\Alpha', newest: '2026-10-21T09:55:00Z', events: 3,
              agentEvents: 0, agentNames: [], agentCount: 0, spots: [spot()], ...f });

            """ + body);

    [Fact]
    public void Gespraeche_englisch() => CheckEn("""
        const row = talkRowView(hit({ title: null, cwd: null, events: 1 }), { now: NOW });
        eq([row.title, row.count], ['Session', '1 match'], 'ohne Titel und Ordner: Session');
        eq(talkRowView(hit({ title: '', cwd: 'C:\\Projects\\Alpha' }), { now: NOW }).title, 'Alpha', 'ohne Titel: der Ordner');
        const spots = spotsView(hit({ events: 7, spots: [spot({ main: true }), spot({ main: false, name: 'Hauptsitzung' }), spot({ main: false, name: null })] }),
          'frame', { now: NOW });
        eq(spots.rows.map(r => r.who), ['Main session', 'Agent "Hauptsitzung"', 'Agent'], 'Rollen nach main, nicht nach dem Namen (P9)');
        eq([spots.title, spots.note, spots.more], ['Matches for "frame"', 'Excerpts from the agent archive.', 'and 4 more matches'], 'Fundstellen');
        eq([talksHead({ total: 12, period: 'all' }), talksHead({ total: 1, period: 'today' }), talksHead({ total: 5, period: '7d' }),
            talksHead({ total: 12, period: '30d' }), talksHead({ busy: true })],
          ['12 hits', '1 hit today', '5 hits in 7 days', '12 hits in 30 days', 'Searching…'], 'Zeiträume und Kopf: all liefert kein Wort');
        const empty = period => talksNotes({ state: 'empty', query: 'xyz', period, archive: { enabled: true }, partial: false, pageError: null })[0];
        eq([empty('all').text, empty('today').text, empty('30d').text],
          ['No conversation contains "xyz".', 'No conversation contains "xyz" today.', 'No conversation contains "xyz" in 30 days.'], 'leerer Satz');
        eq([empty('all').action, empty('7d').action.label], [null, 'Period: All'], 'Knopf nur mit Zeitraum');
        eq([talksMore({ total: 45, shown: 20, next: 20, pages: 1 }), talksMore({ total: 21, shown: 20, next: 20, pages: 1 })],
          ['Show 20 more hits', 'Show 1 more hit'], 'weitere Treffer');
        eq([TALKS_TEXTS.title, TALKS_TEXTS.fromArchive, TALKS_TEXTS.source, TALKS_TEXTS.retry, TALKS_TEXTS.openInArchive],
          ['In conversations', 'from the archive', 'Agent archive', 'Try again', 'Open in archive'], 'Wortlaut wie Kern und Liste');
        const all = [...Object.values(TALKS_TEXTS).filter(v => typeof v === 'string'), TALKS_TEXTS.hits(2), TALKS_TEXTS.spots(2), TALKS_TEXTS.inAgents(2),
          TALKS_TEXTS.inAgent('Rev'), TALKS_TEXTS.snippet('x'), TALKS_TEXTS.more(2), TALKS_TEXTS.noRoom('D:'), TALKS_TEXTS.none('q', 'today'),
          TALKS_TEXTS.announce(2), TALKS_TEXTS.spotsTitle('q'), TALKS_TEXTS.agent(null), TALKS_TEXTS.moreSpots(2)];
        eq(all.filter(de), [], 'kein deutsches Zeichen in den Texten der Gruppe');
        eq(all.some(t => /\b(Treffer|Fundstelle|Gespräch|Archiv|Sitzung)\b/.test(t)), false, 'kein deutsches Wort');
        eq(talksAnnounce('results', { total: 3 }, 'q', 'all'), 'In conversations: 3 hits.', 'Ansage');
        """);
}
