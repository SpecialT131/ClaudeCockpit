// MessageFormatTests.cs – Tests für message-format.js (Nachrichtenzeilen, Filter, Abschnitte der Zeitleiste)
// Stand: 2026-12-06
using Jint;

namespace ClaudeCockpit.App.JsTests;

public sealed class MessageFormatTests
{
    private static void Check(string body) => JsModule.Load("message-format.js", "icons.js").Check(Helpers + body);

    private const string Helpers = """
        const L = (h, m, d = 27) => new Date(2026, 9, d, h, m).toISOString();
        const NOW = new Date(2026, 9, 27, 12, 0).getTime();
        const p = (key, name, color = null) => ({ key, name, color });
        const HAUPT = p('main', 'Haupt'), UI = p('a-ui', 'forscher-ui', 'blue'), WID = p('a-wid', 'widerleger', 'green');
        const m = (id, kind, x = {}) => ({ id, kind, at: L(10, 15), from: HAUPT, to: UI, summary: 'Bitte auch hell prüfen',
          text: 'Bitte auch hell prüfen.', truncated: false, control: null, delivery: null, deliveredAt: null, round: 1,
          roundState: null, runKey: null, sessionId: 's1', currentSession: true, ...x });
        const RUN = { key: 'r1', name: 'review-branch', state: 'running', agentCount: 5, doneCount: 3,
          gates: [{ index: 0 }, { index: 1 }, { index: -1 }] };
        const wf = (x = {}) => m('w1', 'workflow', { to: p('wf:r1', 'review-branch'), summary: 'review-branch', text: '',
          round: null, runKey: 'r1', ...x });

        """;

    [Fact]
    public void Zeile_je_Art_mit_Zeichen_Präfix_und_Farbe() => Check("""
        const b = messageRow(m('m1', 'briefing', { at: L(10, 2), summary: 'Skizze der Team-Gruppe' }), NOW);
        eq([b.time, b.icon, b.from, b.to, b.summary], ['10:02', MESSAGE_ICONS.briefing, 'Haupt', 'forscher-ui', 'Auftrag: Skizze der Team-Gruppe'], 'Auftrag');
        eq([b.fromColor, b.toColor], [null, '--teammate-blue'], 'Haupt ohne Farbe, Teammate in seiner');
        const t = messageRow(m('m2', 'team', { from: WID, to: p('a-api', 'forscher-api', 'magenta'), summary: 'Kein recipient_kind' }), NOW);
        eq([t.icon, t.summary, t.fromColor, t.toColor], [MESSAGE_ICONS.team, 'Kein recipient_kind', '--teammate-green', '--teammate-neutral'], 'Teammate-Symbol ohne Präfix, unbekannte Farbe neutral');
        eq([messageRow(m('m3', 'result', { from: UI, to: HAUPT, summary: 'Skizze liegt in docs' }), NOW).icon,
            messageRow(m('m3', 'result', { from: UI, to: HAUPT, summary: 'Skizze liegt in docs' }), NOW).summary], [MESSAGE_ICONS.result, 'Ergebnis: Skizze liegt in docs'], 'Ergebnis');
        eq(messageRow(m('m4', 'follow-up'), NOW).summary, 'Nachgereicht: Bitte auch hell prüfen', 'Nachgereicht');
        eq(messageRow(m('m5', 'follow-up', { from: p('user', 'Du') }), NOW).from, 'Du', 'Nachricht über das Agenten-Panel (M8)');
        eq(messageRow(m('m6', 'team', { at: L(23, 59, 26) }), NOW).time, '26.10. 23:59', 'anderer Tag mit Datum');
        eq(messageRow(m('m7', 'team', { summary: '', text: 'Erste Zeile\nzweite' }), NOW).summary, 'Erste Zeile', 'ohne summary: Anfang des Textes');
        eq(Object.keys(b), ['time', 'icon', 'from', 'to', 'fromColor', 'toColor', 'summary', 'deliveryText', 'deliveryState',
          'roundText', 'controlText'], 'Felder der Zeile');
        const odd = messageRow(m('m8', 'neu', { from: p('a-x', '  ', ' '), to: p('roh-name', null) }), NOW);
        eq([odd.icon, odd.from, odd.to, odd.fromColor, odd.summary], [MESSAGE_ICONS.team, 'a-x', 'roh-name', null, 'Bitte auch hell prüfen'],
          'unbekannte Art wie Nachricht eines Teammates; ohne Namen die Kennung (H8); leere Farbe → keine');
        eq(messageRow(m('m9', 'team', { at: 'kaputt' }), NOW).time, '', 'ungültige Zeit');
        """);

    [Fact]
    public void Zustellstand_und_Runde_nur_unter_Weitergabe() => Check("""
        const row = x => { const r = messageRow(m('f', 'follow-up', x), NOW); return [plainWords(r.deliveryText), r.deliveryState, r.roundText]; };
        eq(row({ delivery: 'delivered', round: 2, roundState: 'running' }), ['angekommen', 'delivered', 'Runde 2 läuft'], 'angekommen, Runde läuft');
        eq(row({ delivery: 'delivered', round: 2, roundState: 'done' }), ['angekommen', 'delivered', 'Runde 2 fertig'], 'Runde fertig');
        eq(row({ delivery: 'sent' }), ['gesendet', 'sent', ''], 'gesendet');
        eq(row({ delivery: 'pending' }), ['noch nicht aufgenommen', 'pending', ''], 'nach 60 s ohne Beleg (N5)');
        eq([row({ delivery: null }), row({ delivery: 'irgendwas' })], [['', '', ''], ['', '', '']], 'ohne bzw. unbekannter Zustellstand');
        eq([row({ round: null, roundState: 'running' }), row({ round: 2.5, roundState: 'done' }), row({ round: 2, roundState: 'seltsam' })],
          [['', '', ''], ['', '', ''], ['', '', '']], 'Runde nur ganzzahlig und mit bekanntem Zustand');
        const team = messageRow(m('t', 'team', { delivery: 'delivered', round: 3, roundState: 'running' }), NOW);
        eq([team.deliveryText, team.roundText], ['', ''], 'Teammate-Nachricht trägt keinen Zustellstand (N5)');
        eq(new Set(['briefing', 'follow-up', 'result', 'team'].map(k => MESSAGE_ICONS[k])).size, 4, 'Auftrag, Nachgereichtes, Ergebnis und Teammate-Nachricht tragen verschiedene Symbole');
        eq(Object.keys(MESSAGE_DELIVERY).map(k => MESSAGE_DELIVERY[k].text), ['gesendet', 'angekommen', 'noch nicht aufgenommen'], 'Wörter des Zustellstands (ohne Zeichen)');
        eq(Object.keys(MESSAGE_DELIVERY).map(k => [k, MESSAGE_DELIVERY[k].icon]), [['sent', 'sent'], ['delivered', 'check'], ['pending', 'pending']],
          'Symbol-Namen je Zustand');
        eq(Object.values(MESSAGE_DELIVERY).every(d => Object.hasOwn(ICONS, d.icon) && d.text === plainWords(d.text)), true, 'Namen aus ICONS, Texte ohne Zeichen');
        eq(Object.entries(MESSAGE_ICONS), [['briefing', 'send'], ['follow-up', 'forward'], ['result', 'reply'], ['team', 'mail'], ['workflow', 'workflow']],
          'Zeilenarten: Namen aus ICONS (P-14)');
        eq(Object.values(MESSAGE_ICONS).every(n => Object.hasOwn(ICONS, n)), true, 'jeder Name ist ein Schlüssel von ICONS');
        eq(messageRow(m('f', 'follow-up', { delivery: 'delivered' }), NOW).deliveryText, 'angekommen', 'deliveryText: nur Wörter');
        const toMate = (kind) => { const r = messageRow(m('f', 'follow-up', { delivery: 'delivered', round: 2, roundState: 'running' }), NOW, null, kind);
          return [plainWords(r.deliveryText), r.roundText]; };
        eq(toMate('teammate'), ['angekommen', ''], 'an einen Teammate: Zustellstand ja, Runde nicht (L-C9, H7)');
        eq([toMate('subagent'), toMate(null)], [['angekommen', 'Runde 2 läuft'], ['angekommen', 'Runde 2 läuft']], 'Subagent und ohne Art mit Runde');
        """);

    [Fact]
    public void Steuernachrichten_als_kurze_Zeilen() => Check("""
        const req = m('c1', 'control', { control: 'shutdown-request', text: '{"type":"shutdown_request","reason":"fertig"}',
          summary: '{"type":"shutdown_request"' });
        const r = messageRow(req, NOW);
        eq([r.controlText, r.summary, r.icon, r.deliveryText], ['Herunterfahren angefragt', 'Herunterfahren angefragt', MESSAGE_ICONS['follow-up'], ''], 'Anfrage der Hauptsitzung (M6)');
        const ok = messageRow(m('c2', 'control', { control: 'shutdown-approved', from: WID, to: HAUPT, text: '{"approve":true}' }), NOW);
        eq([ok.controlText, ok.icon, ok.from, ok.to], ['Herunterfahren bestätigt', MESSAGE_ICONS.team, 'widerleger', 'Haupt'], 'Zusage des Teammates');
        eq(messageRow(m('c3', 'control', { control: 'shutdown-rejected', from: WID, to: HAUPT }), NOW).controlText, 'Herunterfahren abgelehnt', 'abgelehnt');
        eq(messageRow(m('c4', 'control', { control: 'plan-approval' }), NOW).summary, 'Steuernachricht', 'unbekannte Steuerart');
        eq(messageRow(m('c5', 'control', { control: 'shutdown-request', from: p('user', 'Du') }), NOW).icon, MESSAGE_ICONS['follow-up'], 'vom Nutzer: Nachgereicht-Symbol');
        eq(messageText(req), { text: 'Herunterfahren angefragt', note: '' }, 'aufgeklappt nie JSON');
        eq(messageText(m('c6', 'control', { control: 'shutdown-request', text: 'x'.repeat(20000), truncated: true })),
          { text: 'Herunterfahren angefragt', note: '' }, 'auch gekürzt ohne Hinweis');
        eq(['briefing', 'follow-up', 'result', 'team', 'workflow'].map(k => messageRow(m('k', k, { control: 'shutdown-request' }), NOW).controlText),
          ['', '', '', '', ''], 'andere Arten ohne Steuertext');
        """);

    [Fact]
    public void Zusammenfassung_einzeilig_und_begrenzt() => Check("""
        eq(messageRow(m('s1', 'team', { summary: 'a\n\tb  c' }), NOW).summary, 'a b c', 'Leerraum zusammengefasst');
        eq(messageRow(m('s2', 'team', { summary: '  a' + String.fromCharCode(0x2028) + 'b\r\nc  ' }), NOW).summary, 'a b c', 'auch Zeilentrenner, getrimmt');
        const long = messageRow(m('s3', 'briefing', { summary: 'y'.repeat(300000) }), NOW).summary;
        const content = long.slice('Auftrag: '.length);
        eq([long.startsWith('Auftrag: '), content.length, content.endsWith('…'), content.slice(0, 199) === 'y'.repeat(199)],
          [true, 200, true, true], '199 Zeichen + …, der Präfix zählt nicht mit');
        eq(messageRow(m('s4', 'team', { summary: 'y'.repeat(200) }), NOW).summary, 'y'.repeat(200), 'genau 200 bleibt');
        const face = String.fromCodePoint(0x1F600);
        eq(messageRow(m('s5', 'team', { summary: 'y'.repeat(198) + face + 'yy' }), NOW).summary, 'y'.repeat(198) + '…',
          'Ersatzpaar an der Schnittstelle nicht zerschnitten');
        eq(messageRow(m('s6', 'team', { summary: 'y'.repeat(197) + face + 'yyy' }), NOW).summary, 'y'.repeat(197) + face + '…',
          'ganzes Ersatzpaar vor der Schnittstelle bleibt');
        eq(messageRow(m('s7', 'team', { summary: '', text: '\n   \n' + 'z'.repeat(500) + '\nnoch' }), NOW).summary, 'z'.repeat(199) + '…',
          'ohne summary: erste nicht leere Zeile, ebenso begrenzt');
        eq(messageRow(m('s8', 'team', { summary: ' ', text: '  zwei   Wörter  \r\nmehr' }), NOW).summary, 'zwei Wörter', 'Zeile mit \\r\\n');
        eq(messageRow(m('s9', 'briefing', { summary: '', text: '' }), NOW).summary, '', 'ohne Inhalt kein Präfix allein');
        eq(messageRow(m('s10', 'team', { summary: null, text: null }), NOW).summary, '', 'null als leer');
        """);

    [Fact]
    public void Workflow_als_eine_Zeile() => Check("""
        const r = messageRow(wf(), NOW, RUN);
        eq([r.icon, r.from, r.to, r.toColor, r.summary, r.deliveryText, r.roundText],
          [MESSAGE_ICONS.workflow, 'Haupt', 'Workflow review-branch', null, '5 Agenten in 2 Gates · läuft 3/5', '', ''], 'Start mit Name und Zähler (P14); „Ohne Gate“ zählt nicht');
        eq(messageRow(wf(), NOW, { ...RUN, state: 'done', doneCount: 5 }).summary, '5 Agenten in 2 Gates · fertig 5/5', 'fertig');
        eq(messageRow(wf(), NOW, { ...RUN, agentCount: 1, doneCount: 0, gates: [{ index: 0 }] }).summary, '1 Agent in 1 Gate · läuft 0/1', 'Einzahl');
        eq(messageRow(wf(), NOW, { ...RUN, gates: [] }).summary, '5 Agenten · läuft 3/5', 'keine Gates');
        eq(messageRow(wf(), NOW, { ...RUN, gates: [{ index: -1 }] }).summary, '5 Agenten · läuft 3/5', 'nur „Ohne Gate“');
        eq(messageRow(wf(), NOW, { ...RUN, gates: null, state: 'seltsam' }).summary, '5 Agenten · unbekannt 3/5', 'unbekannter Zustand');
        eq(messageRow(wf(), NOW).summary, 'review-branch', 'ohne Lauf: summary aus dem Eintrag');
        eq(messageRow(m('n', 'team'), NOW, RUN).summary, 'Bitte auch hell prüfen', 'Lauf nur für Workflow-Zeilen');
        eq(messageText(wf()), { text: '', note: '' }, 'bis zum Ende kein Text (L-C7)');
        eq(messageText(wf({ text: '3 Befunde' })), { text: 'Ergebnis: 3 Befunde', note: '' }, 'nach dem Ende das Ergebnis mit Präfix');
        eq(messageText(wf({ text: '3 Befunde', truncated: true })).note, TRUNCATED_TEXT, 'gekürztes Ergebnis sagt es');
        eq([matchesMessageFilter(wf({ text: '3 Befunde' }), 'befunde', RUN), matchesMessageFilter(wf(), 'REVIEW', RUN),
            matchesMessageFilter(wf({ to: p('wf:r1', '') }), 'review', RUN), matchesMessageFilter(wf(), 'review')],
          [true, true, true, true], 'Filter findet Ergebnis, Lauf und Empfänger');
        """);

    [Fact]
    public void Partei_eines_Laufs_heißt_Workflow() => Check("""
        const b = messageRow(m('b1', 'briefing', { from: p('wf:r1', 'review-branch', 'blue'), to: p('a-pr', 'prüfer', 'green'),
          summary: 'Prüfe den Branch' }), NOW);
        eq([b.from, b.fromColor, b.to, b.toColor, b.icon, b.summary],
          ['Workflow review-branch', null, 'prüfer', '--teammate-green', MESSAGE_ICONS.briefing, 'Auftrag: Prüfe den Branch'], 'Auftrag vom Lauf im Agentenfenster (L-C8, H12)');
        eq(messageRow(m('r1', 'result', { from: p('a-pr', 'prüfer'), to: p('wf:r1', ' review-branch ') }), NOW).to,
          'Workflow review-branch', 'Ergebnis an den Lauf, Name getrimmt');
        eq(messageRow(m('r2', 'result', { to: p('wf:r9', '') }), NOW).to, 'Workflow r9', 'ohne Namen die Kennung des Laufs');
        """);

    [Fact]
    public void Filter_nach_Namen_und_Text() => Check("""
        const item = m('m1', 'follow-up');
        eq([matchesMessageFilter(item, ''), matchesMessageFilter(item, '  '), matchesMessageFilter(item, null)], [true, true, true], 'leerer Filter');
        eq(matchesMessageFilter(item, 'FORSCHER'), true, 'Name des Empfängers, ohne Groß- und Kleinschreibung');
        eq(matchesMessageFilter(item, 'haupt'), true, 'Name des Absenders');
        eq(matchesMessageFilter(item, '  hell '), true, 'Text, Filter getrimmt');
        eq(matchesMessageFilter(m('m2', 'team', { summary: 'Kurz', text: 'Lang mit Ausnahme' }), 'ausnahme'), true, 'ganzer Text');
        eq(matchesMessageFilter(m('m3', 'team', { summary: 'Kurz und Bündig', text: '' }), 'bündig'), true, 'Zusammenfassung');
        const ctl = m('c', 'control', { control: 'shutdown-request', text: '{"type":"shutdown_request","reason":"fertig"}', summary: '{"type"' });
        eq([matchesMessageFilter(ctl, 'herunterfahren'), matchesMessageFilter(ctl, 'fertig'), matchesMessageFilter(ctl, 'shutdown')],
          [true, false, false], 'Steuerzeile über ihren Text, nie über das JSON');
        eq(matchesMessageFilter(wf(), 'review', RUN), true, 'Workflow über den Lauf');
        eq(matchesMessageFilter(item, 'xyz'), false, 'kein Treffer');
        eq(messageSearchText(m('m4', 'team', { from: WID, summary: 'Ä Ö', text: 'ÜBER' })).includes('über'), true, 'Suchtext kleingeschrieben');
        """);

    [Fact]
    public void Abschnitte_aktuell_und_früher() => Check("""
        const e1 = m('e1', 'team', { currentSession: false }), e2 = m('e2', 'briefing', { currentSession: false }), e3 = m('e3', 'team');
        eq(timelineSections([e1, e2, e3]), [{ key: 'earlier', heading: 'Frühere Sitzung', items: [e1, e2] },
          { key: 'current', heading: 'Diese Sitzung', items: [e3] }], 'nach /clear zwei Abschnitte (N6)');
        eq(timelineSections([e3, m('e4', 'team')]), [{ key: 'current', heading: '', items: [e3, m('e4', 'team')] }], 'nur aktuelle: ohne Überschrift');
        eq(timelineSections([e1]), [{ key: 'earlier', heading: 'Frühere Sitzung', items: [e1] }], 'nur frühere');
        eq([timelineSections([]), timelineSections(null)], [[], []], 'leer');
        const late = m('e5', 'result', { currentSession: false });
        eq(timelineSections([e1, e3, late]).map(s => s.items.map(x => x.id)), [['e1', 'e5'], ['e3']],
          'Reihenfolge des Hosts bleibt je Abschnitt, kein Sortieren');
        eq(timelineSections([m('e6', 'team', { currentSession: null })])[0].key, 'current', 'nur false ist früher');
        """);

    [Fact]
    public void Rundenkopf() => Check("""
        eq(roundHeading({ number: 2, started: L(10, 15), ended: L(10, 18), items: [] }, NOW), 'Runde 2 · 10:15–10:18', 'beendet (N7)');
        eq(roundHeading({ number: 2, started: L(10, 15), ended: null, items: [] }, NOW), 'Runde 2 · seit 10:15', 'laufend bzw. offen');
        eq(roundHeading({ number: 2, started: 'kaputt', ended: L(10, 18), items: [] }, NOW), 'Runde 2', 'Start ungültig');
        eq(roundHeading({ number: 3, started: L(23, 58, 26), ended: L(0, 3), items: [] }, NOW), 'Runde 3 · 26.10. 23:58–00:03', 'über Mitternacht');
        eq(roundHeading({ number: 1, started: L(9, 0), ended: 'kaputt', items: [] }, NOW), 'Runde 1 · seit 09:00', 'Ende unlesbar wie offen');
        eq(roundHeading(null, NOW), 'Runde', 'ohne Runde');
        """);

    // Runden der Detailansicht als Abschnitte der Liste. Der Fuß „Abschluss:
    // läuft …“ steht nur an der laufenden Runde (number === summary.round, ohne Ende) eines nicht finalen Agenten.
    [Fact]
    public void Runden_als_Abschnitte() => Check("""
        const b1 = m('b1', 'briefing', { at: L(10, 0) }), r1 = m('r1', 'result', { at: L(10, 1), from: UI, to: HAUPT });
        const f1 = m('f1', 'follow-up', { at: L(10, 2), round: 2, delivery: 'delivered', roundState: 'running' });
        const rounds = [
          { number: 1, started: L(10, 0), ended: L(10, 1), items: [b1, r1] },
          { number: 2, started: L(10, 2), ended: null, items: [f1] },
        ];
        const RUNNING = { round: 2, state: 'running' };
        eq(roundSections(rounds, NOW, RUNNING), [
          { key: 'r1', heading: 'Runde 1 · 10:00–10:01', items: [b1, r1], footer: '' },
          { key: 'r2', heading: 'Runde 2 · seit 10:02', items: [f1], footer: 'Abschluss: läuft …' }], 'Kopf je Runde, Fuß an der laufenden (N7)');
        const sections = roundSections(rounds, NOW, RUNNING);
        eq([sections[0].items[0] === b1, sections[1].items[0] === f1], [true, true], 'dieselben Einträge (die Liste gleicht über die Kennung ab)');
        const later = { number: 3, started: L(10, 5), ended: null, items: [] };
        eq(roundSections([...rounds, later], NOW, RUNNING).map(s => [s.key, s.footer]), [['r1', ''], ['r2', 'Abschluss: läuft …'], ['r3', '']],
          'Runde über summary.round hat noch nicht begonnen: kein Fuß (K3)');
        eq(['done', 'error', 'stopped', 'ended'].map(state => roundSections(rounds, NOW, { round: 2, state }).map(s => s.footer)),
          [['', ''], ['', ''], ['', ''], ['', '']], 'Agent final: kein Fuß');
        eq(['waiting', 'idle', 'irgendwas'].map(state => roundSections(rounds, NOW, { round: 2, state })[1].footer),
          [RUNNING_FOOTER, RUNNING_FOOTER, RUNNING_FOOTER], 'wartet, untätig, unbekannt: nicht final');
        eq([roundSections(rounds, NOW).map(s => s.footer), roundSections(rounds, NOW, null).map(s => s.footer)], [['', ''], ['', '']],
          'ohne summary: kein Fuß');
        eq(roundSections([{ ...rounds[1], ended: L(10, 3) }], NOW, RUNNING).map(s => [s.heading, s.footer]), [['Runde 2 · 10:02–10:03', '']],
          'mit Ende kein Fuß, auch wenn die Nummer passt');
        eq(roundSections([{ ...rounds[1], ended: 'kaputt' }], NOW, RUNNING).map(s => [s.heading, s.footer]),
          [['Runde 2 · seit 10:02', 'Abschluss: läuft …']], 'unlesbares Ende wie offen (wie der Kopf)');
        eq(roundSections([rounds[1], rounds[0]], NOW, RUNNING).map(s => s.key), ['r2', 'r1'], 'Reihenfolge des Hosts bleibt (C4, kein Sortieren)');
        eq([roundSections(null, NOW), roundSections(undefined, NOW), roundSections([], NOW, RUNNING)], [[], [], []], 'keine Runden');
        eq(roundSections([{ number: 4, started: L(10, 6), ended: L(10, 7) }, null], NOW).map(s => [s.key, s.items]), [['r4', []]],
          'Runde ohne items leer, kein Objekt übersprungen');
        """);

    [Fact]
    public void Erster_Auftrag_der_ersten_Runde() => Check("""
        // N7: zugeklappt außer dem Auftrag der ersten Runde (der Runde mit der kleinsten Nummer).
        const b1 = m('b1', 'briefing'), b2 = m('b2', 'briefing'), r1 = m('r1', 'result', { from: UI, to: HAUPT });
        const f1 = m('f1', 'follow-up', { round: 2 });
        eq(firstBriefingId([{ number: 1, items: [b1, r1] }, { number: 2, items: [f1] }]), 'b1', 'Auftrag der ersten Runde');
        eq(firstBriefingId([{ number: 2, items: [b2] }, { number: 1, items: [r1, b1] }]), 'b1', 'kleinste Nummer, erster Auftrag darin');
        eq(firstBriefingId([{ number: 1, items: [r1] }, { number: 2, items: [b2] }]), null, 'erste Runde ohne Auftrag: keiner');
        eq([firstBriefingId([]), firstBriefingId(null), firstBriefingId([{ number: 1 }])], [null, null, null], 'ohne Auftrag');
        eq(firstBriefingId([{ number: 1, items: [m('', 'briefing'), b2] }]), 'b2', 'nur Einträge mit Kennung');
        """);

    [Fact]
    public void Agent_eines_Eintrags() => Check("""
        eq([agentOf(m('a1', 'briefing')), agentOf(m('a2', 'follow-up'))], ['a-ui', 'a-ui'], 'Auftrag und Nachgereichtes: Empfänger');
        eq([agentOf(m('a3', 'result', { from: UI, to: HAUPT })), agentOf(m('a4', 'team', { from: WID }))], ['a-ui', 'a-wid'], 'Ergebnis und Teammate-Nachricht: Absender');
        eq([agentOf(m('a5', 'control', { to: WID })), agentOf(m('a6', 'control', { from: WID, to: HAUPT }))], ['a-wid', 'a-wid'], 'Steuernachricht: der Agent');
        eq(agentOf(wf()), null, 'Workflow-Zeile ohne Agent');
        eq([agentOf(m('a7', 'follow-up', { to: HAUPT })), agentOf(m('a8', 'team', { from: p('user', 'Du') })),
            agentOf(m('a9', 'result', { from: p('wf:r1', 'x') })), agentOf(m('a10', 'control', { from: HAUPT, to: p('user', 'Du') }))],
          [null, null, null, null], 'main, user und wf:… sind nie ein Agent');
        eq([agentOf(m('a11', 'briefing', { to: p('', 'x') })), agentOf(m('a12', 'briefing', { to: null })), agentOf(null)], [null, null, null], 'ohne Kennung');
        eq(agentOf(m('a13', 'neu', { from: WID })), 'a-wid', 'unbekannte Art wie Teammate-Nachricht');
        """);

    [Fact]
    public void Text_aufgeklappt_begrenzt() => Check("""
        const huge = messageText(m('t1', 'team', { text: 'x'.repeat(1000000), truncated: false }));
        eq([huge.text.length, huge.note], [16384, 'Gekürzt: Das Cockpit hält höchstens 16 384 Zeichen je Eintrag und von älteren langen Texten nur die Zusammenfassung.'], 'die Seite kürzt zur Sicherheit');
        eq(messageText(m('t2', 'team', { text: 'kurz', truncated: true })), { text: 'kurz', note: TRUNCATED_TEXT }, 'vom Host gekürzt');
        // Stufen-Review C, K2: Greift die Gesamtgrenze des Hosts (MessageLog.EnforceStoredLimit), steht nur noch die
        // Zusammenfassung da (≤ 200 Zeichen, truncated) – derselbe Hinweis nennt beide Gründe.
        const summed = messageText(m('t2b', 'result', { text: 'Zusammenfassung eines langen Ergebnisses', truncated: true }));
        eq([summed.text, summed.note], ['Zusammenfassung eines langen Ergebnisses',
          'Gekürzt: Das Cockpit hält höchstens 16 384 Zeichen je Eintrag und von älteren langen Texten nur die Zusammenfassung.'],
          'Gesamtgrenze: Zusammenfassung mit beiden Gründen');
        eq(messageText(m('t3', 'team', { text: 'Zeile 1\nZeile 2' })), { text: 'Zeile 1\nZeile 2', note: '' }, 'sonst ganz, mit Zeilen');
        eq(messageText(m('t4', 'team', { text: 'y'.repeat(16384) })).text.length, 16384, 'genau an der Grenze');
        const face = String.fromCodePoint(0x1F600);
        const cut = messageText(m('t5', 'team', { text: 'x'.repeat(16383) + face + 'x'.repeat(10) }));
        eq([cut.text.length, cut.text.endsWith('x'), cut.note === TRUNCATED_TEXT], [16383, true, true], 'Ersatzpaar nicht zerschnitten');
        eq(messageText(m('t6', 'team', { text: null })), { text: '', note: '' }, 'ohne Text');
        eq(messageText(m('t7', 'result', { text: 'Fertig.' })).text, 'Fertig.', 'Ergebnis aufgeklappt ohne Präfix');
        """);

    [Fact]
    public void Leertexte_und_Ausgelassene() => Check("""
        eq([EMPTY_TIMELINE, EMPTY_AGENT, EMPTY_FILTER, RUNNING_FOOTER],
          ['Noch keine Übergaben in dieser Sitzung.', 'Dieser Agent hat noch keine Nachrichten.', 'Keine Übergabe passt zum Filter.', 'Abschluss: läuft …'], 'Leertexte');
        eq([droppedText(0), droppedText(1), droppedText(5), droppedText(-2), droppedText(null)],
          ['', '1 ältere Übergabe wird nicht mehr gehalten.', '5 ältere Übergaben werden nicht mehr gehalten.', '', ''], 'Ausgelassene');
        eq([SUMMARY_MAX, MESSAGE_TEXT_MAX, PAGE_SIZE], [200, 16384, 200], 'Grenzen und Seitengröße (D8)');
        eq([TRUNCATED_TEXT, OPEN_WORKFLOW_TEXT], ['Gekürzt: Das Cockpit hält höchstens 16 384 Zeichen je Eintrag und von älteren langen Texten nur die Zusammenfassung.', 'Im Agentenfenster zeigen'], 'Texte aus D8 (Knopf seit Plan Stufe 3a, P14)');
        eq([olderText(1800), olderText(1), olderText(0)], ['Ältere Einträge zeigen (1800)', 'Ältere Einträge zeigen (1)', ''], 'Nachladen (C11)');
        """);

    [Fact]
    public void Lädt_neben_den_Modulen_die_es_importiert()
    {
        // JsModule.Load wirft bei gleichen Exportnamen; message-format.js exportiert nichts aus team-format.js,
        // agent-states.js und preview-text.js wieder.
        var js = JsModule.Load("message-format.js", "team-format.js", "agent-states.js");
        Assert.Equal("--teammate-blue", js.Evaluate("messageRow({ kind: 'team', from: { key: 'a', name: 'a', color: 'blue' }, to: null }, 0).fromColor").AsString());
        JsModule.Load("message-format.js", "preview-text.js");
    }

    // Zeilen, Zustellstand, Runden, Abschnitte und Leertexte der Nachrichten mit ?lang=en.
    [Fact]
    public void Nachrichten_Format_englisch() => JsModule.LoadWithQuery("?lang=en", "message-format.js", "icons.js").Check(Helpers + """
        eq(messageRow(m('m1', 'briefing', { summary: 'Sketch' }), NOW).summary, 'Prompt: Sketch', 'Auftrag');
        eq(messageRow(m('m2', 'result', { summary: 'Done' }), NOW).summary, 'Result: Done', 'Ergebnis');
        const f = messageRow(m('m3', 'follow-up', { summary: 'More', delivery: 'delivered', round: 2, roundState: 'running' }), NOW);
        eq([f.summary, f.deliveryText, f.roundText], ['Follow-up: More', 'delivered', 'Round 2 running'], 'Nachgereicht');
        eq(messageRow(m('m4', 'follow-up', { delivery: 'sent' }), NOW).deliveryText, 'sent', 'gesendet');
        eq(messageRow(m('m5', 'follow-up', { delivery: 'pending', round: 2, roundState: 'done' }), NOW).roundText, 'Round 2 done', 'Runde fertig');
        eq(messageRow(m('m6', 'follow-up', { delivery: 'pending' }), NOW).deliveryText, 'not picked up yet', 'noch nicht aufgenommen');
        eq(messageRow(m('c1', 'control', { control: 'shutdown-request', from: UI }), NOW).summary, 'Shutdown requested', 'Steuerung');
        eq(messageRow(m('c2', 'control', { control: 'shutdown-approved', from: UI }), NOW).summary, 'Shutdown approved', 'bestätigt');
        eq(messageRow(m('c3', 'control', { control: 'shutdown-rejected', from: UI }), NOW).summary, 'Shutdown rejected', 'abgelehnt');
        eq(messageRow(m('c4', 'control', { control: 'neu', from: UI }), NOW).summary, 'Control message', 'unbekannt');
        const w = messageRow(wf(), NOW, RUN);
        eq([w.to, w.summary], ['Workflow review-branch', '5 agents in 2 gates · running 3/5'], 'Lauf');
        eq(messageRow(wf(), NOW, { ...RUN, agentCount: 1, gates: [{ index: 0 }], doneCount: 0 }).summary, '1 agent in 1 gate · running 0/1', 'Einzahl');
        eq(messageText(wf({ text: '3 findings' })).text, 'Result: 3 findings', 'Lauftext');
        eq(messageText(m('t1', 'team', { text: 'x'.repeat(20000) })).note.startsWith('Truncated: the Cockpit keeps at most 16,384 characters'), true, 'gekürzt');
        eq(timelineSections([m('a', 'briefing', { currentSession: false }), m('b', 'briefing')]).map(s => s.heading), ['Earlier session', 'This session'], 'Abschnitte');
        eq(roundHeading({ number: 2, started: L(10, 15), ended: null }, NOW), 'Round 2 · since 10:15', 'Rundenkopf');
        eq(roundHeading({ number: 2, started: L(10, 15), ended: L(10, 18) }, NOW), 'Round 2 · 10:15–10:18', 'Runde mit Ende');
        eq(roundHeading({}, NOW), 'Round', 'Runde ohne Nummer');
        eq([droppedText(1), droppedText(3), olderText(5), droppedText(0)], ['1 older handoff is no longer kept.', '3 older handoffs are no longer kept.', 'Show older entries (5)', ''], 'Hinweise');
        eq([EMPTY_TIMELINE, EMPTY_AGENT, EMPTY_FILTER, RUNNING_FOOTER, OPEN_WORKFLOW_TEXT],
          ['No handoffs in this session yet.', 'This agent has no messages yet.', 'No handoff matches the filter.', 'Completion: running …', 'Show in the Agents window'], 'Konstanten');
        eq(/[äöüÄÖÜß„“]/.test(TRUNCATED_TEXT), false, 'kein deutsches Zeichen');
        """);
}
