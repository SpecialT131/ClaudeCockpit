// TaskReviewModelTests.cs – Tests für task-review-model.js (Regeln des Prüf-Dialogs „Auftrag prüfen“, rein, ohne DOM und Uhr)
// Zweck: die acht Zeilen „Vorher | Jetzt“ in der Folge REVIEW_FIELDS mit
//        Werten als Text (Auftrag ganz), „geändert“ nach Werten (der Takt nach dem Objekt, nie nach describe), ohne Vorstand
//        (null, Schlüssel fehlt wie bei 1.4.0, kein Objekt) alle „Vorher“ null und nichts geändert; der Zustand eines
//        offenen Dialogs nach einem neuen tasks-state (gone, resolved, changedAgain nach dem Text von claudeChangedAt, nie
//        nach der Zeit, open) und die Abbildung der Codes von task-review-result auf Schließen, Stufe und Satz.
//        Texte aus taskReviewTexts (Deutsch); die Engine lädt das Modell und das Textmodul.
// Stand: 2026-12-16
namespace ClaudeCockpit.App.JsTests;

public sealed class TaskReviewModelTests
{
    private const string Fixture = """
        const T = taskReviewTexts;
        const A = '0000000a';
        const daily = { kind: 'daily', interval: 1, times: ['09:00'], days: null, dayOfMonth: null, startDate: null, at: null, cron: null };
        const before = { name: 'Bericht', prompt: 'Alt bitte prüfen.', schedule: { ...daily }, describe: 'täglich um 09:00', model: 'sonnet',
          effort: null, maxMinutes: 30, toastOnDone: false, active: true };
        const claude = (f = {}) => ({ id: A, name: 'Bericht', prompt: 'Neu bitte prüfen.', folder: 'C:\\p', schedule: { ...daily },
          describe: 'täglich um 09:00', model: 'opus', effort: null, approval: 'inherit', allowedTools: [], maxBudgetUsd: null,
          maxMinutes: 30, toastOnDone: false, active: false, claudeChangedAt: '2026-10-21T09:05:00+02:00', needsReview: true,
          beforeClaude: { ...before }, runs: [], ...f });

        """;

    private static void Check(string body) =>
        JsModule.Load("task-review-model.js", "texts/task-review.js").Check(Fixture + body);

    [Fact]
    public void Zeilen_mit_Vorstand() => Check("""
        eq(REVIEW_FIELDS, ['name', 'prompt', 'schedule', 'model', 'effort', 'maxMinutes', 'toastOnDone', 'active'], 'Felder des Plans');
        eq(Object.isFrozen(REVIEW_FIELDS), true, 'unveränderlich');
        eq(REVIEW_ANSWER_MS, 10000, 'Frist wie FORM_SAVE_TIMEOUT_MS');
        const rows = reviewRows(claude(), T);
        eq(rows.map(r => r.field), REVIEW_FIELDS, 'acht Zeilen in der Folge REVIEW_FIELDS');
        eq(rows.map(r => r.label), ['Name', 'Auftrag', 'Takt', 'Modell', 'Effort', 'Höchstdauer', 'Hinweis bei „fertig“', 'Zustand'], 'Beschriftungen');
        eq(rows.map(r => [r.before, r.now]), [['Bericht', 'Bericht'], ['Alt bitte prüfen.', 'Neu bitte prüfen.'],
          ['täglich um 09:00', 'täglich um 09:00'], ['sonnet', 'opus'], ['Standard', 'Standard'], ['30 min', '30 min'], ['nein', 'nein'],
          ['aktiv', 'pausiert']], 'Werte als Text');
        eq(rows.filter(r => r.changed).map(r => r.field), ['prompt', 'model', 'active'], 'geändert genau bei Auftrag, Modell, Zustand');
        eq(rows.find(r => r.field === 'schedule').before, before.describe, 'Takt: describe des Vorstands');
        // Werte des Hosts: Modell und Effort null → Standard, Meldung ja, Höchstdauer als Zahl
        const other = reviewRows(claude({ model: null, effort: 'high', toastOnDone: true, maxMinutes: 120,
          beforeClaude: { ...before, model: null, effort: '', toastOnDone: false } }), T);
        eq(other.filter(r => ['model', 'effort', 'maxMinutes', 'toastOnDone'].includes(r.field)).map(r => [r.field, r.before, r.now, r.changed]),
          [['model', 'Claudes Standard', 'Claudes Standard', false], ['effort', 'Standard', 'high', true], ['maxMinutes', '30 min', '120 min', true],
           ['toastOnDone', 'nein', 'ja', true]], 'Standard, ja/nein, Minuten; leerer Effort gilt als Standard');
        // Der Auftrag bleibt ganz (nie gekürzt) und wird nicht umgeformt.
        const long = 'Zeile eins\n  <b>fett</b>\n' + 'x '.repeat(3990);
        eq(reviewRows(claude({ prompt: long }), T)[1].now === long, true, 'Auftrag ganz und unverändert');
        """);

    [Fact]
    public void Zeilen_ohne_Vorstand() => Check("""
        const none = claude({ beforeClaude: null });
        const missing = claude();
        delete missing.beforeClaude; // wie ein Stand von 1.4.0 (V3)
        for (const [name, t] of [['null', none], ['Schlüssel fehlt', missing], ['kein Objekt', claude({ beforeClaude: 'kaputt' })],
          ['Liste', claude({ beforeClaude: [] })]]) {
          const rows = reviewRows(t, T);
          eq(rows.map(r => r.field), REVIEW_FIELDS, `${name}: acht Zeilen`);
          eq(rows.map(r => r.before), [null, null, null, null, null, null, null, null], `${name}: kein Vorher`);
          eq(rows.filter(r => r.changed).length, 0, `${name}: nichts geändert`);
          eq(rows[1].now, 'Neu bitte prüfen.', `${name}: Jetzt bleibt`);
        }
        """);

    [Fact]
    public void Takt_nach_Objekt_nicht_nach_Text() => Check("""
        const other = { ...daily, times: ['10:00'] };
        const changed = reviewRows(claude({ schedule: other }), T).find(r => r.field === 'schedule');
        eq([changed.changed, changed.before, changed.now], [true, 'täglich um 09:00', 'täglich um 09:00'], 'gleiches describe, andere Zeiten → geändert');
        const same = reviewRows(claude({ describe: 'anders beschrieben' }), T).find(r => r.field === 'schedule');
        eq([same.changed, same.now], [false, 'anders beschrieben'], 'gleiches Objekt, anderes describe → nicht geändert');
        """);

    [Fact]
    public void Status() => Check("""
        const shown = '2026-10-21T09:05:00+02:00';
        eq(reviewStatus(claude(), shown), 'open', 'gleicher Text → open');
        eq(reviewStatus(claude({ claudeChangedAt: '2026-10-21T09:05:00+01:00' }), '2026-10-21T08:05:00Z'), 'changedAgain',
          'gleiche Zeit, anderer Text → changedAgain (Text, nicht Zeit)');
        eq(reviewStatus(claude({ claudeChangedAt: '2026-10-21T09:06:00+02:00' }), shown), 'changedAgain', 'neue Änderung');
        eq(reviewStatus(claude({ needsReview: false }), shown), 'resolved', 'needsReview false → resolved');
        eq(reviewStatus(claude({ needsReview: 'true' }), shown), 'resolved', 'nur true zählt');
        eq(reviewStatus(null, shown), 'gone', 'Aufgabe fehlt → gone');
        eq(reviewStatus(undefined, shown), 'gone', 'auch undefined');
        """);

    [Fact]
    public void Vorschlagszeilen() => Check("""
        eq(proposalRows(null), [], 'null');
        eq(proposalRows(undefined), [], 'fehlt');
        eq(proposalRows(claude()), [], 'kein Schlüssel proposal');
        eq(proposalRows(claude({ proposal: 'Bash' })), [], 'Zeichenkette');
        eq(proposalRows(claude({ proposal: {} })), [], 'Objekt');
        const rows = proposalRows(claude({ proposal: [{ rule: 'Bash', codes: ['broadShell'], broad: true }, { rule: 'Read', codes: [], broad: false }] }));
        eq(rows, [{ rule: 'Bash', codes: ['broadShell'], broad: true, preselected: false },
          { rule: 'Read', codes: [], broad: false, preselected: true }], 'zwei Zeilen, nur enge vorgewählt');
        const odd = proposalRows(claude({ proposal: [null, 7, { codes: [] }, { rule: 5 }, { rule: '' }, { rule: 'Glob' }, { rule: 'Grep', codes: 'x', broad: 'ja' }] }));
        eq(odd, [{ rule: 'Glob', codes: [], broad: false, preselected: true }, { rule: 'Grep', codes: [], broad: false, preselected: true }],
          'Einträge ohne Text-Regel fallen weg; nur broad === true ist breit');
        eq(proposalPending(claude(), T), null, 'ohne Vorschlag kein Satz');
        eq(proposalPending(claude({ proposal: [] }), T), null, 'leer kein Satz');
        eq(proposalPending(claude({ proposal: [{ rule: 'A' }, { rule: 'B' }] }), T), T.proposal.pending({ n: 2 }), 'Satz mit Zahl');
        eq(T.proposal.pending({ n: 2 }), 'Claude schlägt 2 Werkzeuge vor.', 'Wortlaut');
        const bad = reviewOutcome({ result: 'beforeInvalid', fields: ['allowedTools', 'name'] }, { action: 'activate', name: 'Bericht' }, T);
        eq(bad.text.includes('(Name, Erlaubte Werkzeuge)'), true, 'allowedTools mit Feldname: ' + bad.text);
        """);

    [Fact]
    public void Ergebnisse() => Check("""
        const of = (result, fields = [], action = 'activate') => reviewOutcome({ type: 'task-review-result', taskId: A, action, result, fields },
          { action, name: 'Bericht' }, T);
        eq(of('done'), { close: true, level: 'info', text: '„Bericht“ ist geprüft und aktiv.' }, 'done activate');
        eq(of('done', [], 'revert').text, '„Bericht“ ist auf den Stand vor Claudes Änderung zurückgenommen.', 'done revert');
        eq(of('done', [], 'dismiss').text, 'Prüfung von „Bericht“ verworfen – die Aufgabe ist pausiert.', 'done dismiss');
        eq(of('gone'), { close: true, level: 'warn', text: T.gone }, 'gone schließt');
        eq(of('stale'), { close: false, level: 'warn', text: T.changedAgain }, 'stale bleibt offen');
        eq(of('noBefore', [], 'revert'), { close: false, level: 'warn', text: T.result.noBefore }, 'noBefore');
        eq(of('busy'), { close: false, level: 'warn', text: T.result.busy }, 'busy');
        const invalid = fields => of('beforeInvalid', fields, 'revert');
        eq([invalid(['name']).close, invalid(['name']).level], [false, 'warn'], 'beforeInvalid offen, Warnung');
        eq(invalid(['prompt', 'name']).text.includes('(Name, Auftrag)'), true, 'Felder in der Folge REVIEW_FIELDS: ' + invalid(['prompt', 'name']).text);
        eq(invalid(['folder', 'name']).text.includes('(Name, folder)'), true, 'Fremdes unverändert dahinter: ' + invalid(['folder', 'name']).text);
        eq(invalid([]).text.includes('(–)'), true, 'leere Liste ergibt „–“: ' + invalid([]).text);
        eq(invalid([]).text.includes('()'), false, 'nie „()“');
        eq(invalid(['name', 'name', 7, null]).text.includes('(Name)'), true, 'doppelt und kein Text fallen weg: ' + invalid(['name', 'name', 7, null]).text);
        eq(reviewOutcome({ result: 'beforeInvalid' }, { action: 'revert', name: 'Bericht' }, T).text.includes('(–)'), true, 'fields fehlt');
        eq(of('failed'), { close: false, level: 'error', text: T.result.failed }, 'failed');
        eq(of('x'), { close: false, level: 'error', text: T.result.failed }, 'unbekannter Code wie failed');
        eq(reviewOutcome(null, { action: 'activate', name: 'Bericht' }, T), { close: false, level: 'error', text: T.result.failed }, 'keine Nachricht');
        """);
}
