// TaskFormTests.cs – Tests für task-form.js
// Zweck: prüft das Formular ohne Fenster im Schein-DOM (AgentWindowDom) zusammen mit tasks-page.js (Aufbau TasksPageTests.Setup):
//        „Neue Aufgabe“ mit Standards, Vorschlägen und Vorschau (task-preview sofort und nach Eingaben entprellt 300 ms, nur
//        die Antwort auf die letzte Anfrage zählt), Speichern mit Strg+Enter (task-save in der Form von tasks.json, nur nach
//        der lokalen Prüfung; ein Fehler im Takt markiert das betroffene Feld, nicht die Art), Fehler des Hosts am Feld
//        (aria-invalid, aria-describedby, „_“ oben), task-saved schließt und
//        wählt die Aufgabe, „Bearbeiten“ füllt alle Felder, Esc mit Rückfrage nur bei Änderungen, Fokusfalle (Tab, Umschalt+Tab,
//        Fokus außerhalb, Druck neben die Felder), Enter in einzeiligen Feldern speichert nicht, „Erlauben und erneut starten“
//        mit bearbeitbaren Vorschlägen und task-allow erst auf „Übernehmen“, task-prefill und das Warten auf eine
//        Antwort. Dazu: nur Nachrichten der festen Liste (TasksWindowMessages), nichts ins Protokoll, Quelltext ohne innerHTML.
//        Zeitzone der Engine Europe/Berlin; die Uhr der Tests steht auf Mi 2026-10-21 12:10 (Ortszeit).
//        task-allow trägt die runId des Laufs aus dem Detail. „bitte prüfen“ sperrt das offene „Erlauben …“ wirklich (eigener Platz für den Grund,
//        „Übernehmen“ aria-disabled mit Titel) und gibt es wieder frei, wenn der Vermerk geht.
// Stand: 2026-11-30
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed class TaskFormTests
{
    private const string Helpers = """
        const $ = id => document.getElementById(id);
        const type = (id, value) => { const n = $(id); n.value = value; n.fire('input'); };
        const choose = (id, value) => { const n = $(id); n.value = value; n.fire('change'); };
        const tick = (id, on) => { const n = $(id); n.checked = on; n.fire('change'); };
        const ctrlEnter = target => press(target, 'Enter', { ctrlKey: true });
        const openForm = () => open({ form: api => createTaskForm(api) });
        const shown = id => { for (let n = $(id); n && n !== document.body; n = n.parentNode) if (n.hidden) return false; return true; };
        const errorOf = key => ($(`tk-f-${key}-error`).hidden ? null : $(`tk-f-${key}-error`).textContent);
        const describedBy = id => ($(id).getAttribute('aria-describedby') ?? '').split(' ').filter(Boolean);
        const fill = () => { type('tk-f-name', 'Neue Prüfung'); type('tk-f-prompt', 'Prüfe die Lage bitte.'); type('tk-f-folder', 'C:\\p'); };

        """;

    private static void Check(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "tasks-page.js", "tasks-format.js", "task-form.js", "icons.js", "bridge.js")
            .Check(AgentWindowDom.FakeDom + TasksPageTests.Setup + Helpers + body);

    [Fact]
    public void Neue_Aufgabe_mit_Standards_Vorschlaegen_Vorschau_und_Speichern() => Check("""
        focusEvents = true;
        openForm();
        stateMsg([task(A, 'Erste', [], { model: 'modell-a', effort: 'hoch', folder: 'C:\\Projekte\\A',
          inheritedMode: 'bei dir: volle Rechte ohne Rückfrage (bypassPermissions)' })]);
        eq([newButton.getAttribute('aria-disabled'), editButton.getAttribute('aria-disabled')], [null, null], 'Knöpfe frei');
        newButton.click();
        eq([formEl.hidden, shown('tk-f-panel'), shown('tk-a-panel')], [false, true, false], 'Formular offen');
        eq($('tk-f-title').textContent, 'Neue Aufgabe', 'Titel');
        eq(document.activeElement === $('tk-f-name'), true, 'Fokus im Namen');
        eq([head.getAttribute('inert'), bodyEl.getAttribute('inert'), foot.getAttribute('inert'), banners.getAttribute('inert'), formEl.getAttribute('inert')],
           ['', '', '', '', null], 'Hintergrund inert');
        eq([$('tk-f-panel').getAttribute('role'), $('tk-f-panel').getAttribute('aria-modal')], ['dialog', 'true'], 'modaler Bereich');
        eq([$('tk-f-kind').value, $('tk-f-times').value, $('tk-f-maxMinutes').value, $('tk-f-active').checked, $('tk-f-toastOnDone').checked,
            $('tk-f-approval-inherit').checked, $('tk-f-folder').value], ['daily', '09:00', '30', true, false, true, ''], 'Standards');
        eq(byClass($('tk-f-approval'), 'tk-fchoice__label').map(n => n.textContent),
           ['Wie deine Sitzungen', 'Nur erlaubte Werkzeuge', 'Dateien ändern erlaubt', 'Auto'], 'Freigabemodi ohne bypassPermissions');
        eq(byClass($('tk-f-folder').parentNode, 'tk-ffield__hint').map(n => n.textContent).includes(ICONS.warn + ' Läufe vertrauen diesem Ordner ohne Nachfrage.'),
           true, 'Hinweis am Ordner');
        eq(last('task-preview'), { type: 'task-preview', schedule: { kind: 'daily', interval: 1, times: ['09:00'] }, folder: '' }, 'Vorschau sofort');
        host('task-preview-result', { next: ['2026-10-22T09:00:00+02:00', '2026-10-23T09:00:00+02:00', '2026-10-24T09:00:00+02:00'],
          describe: 'täglich um 09:00', error: null });
        eq([text(formEl, 'tk-fpreview__describe'), text(formEl, 'tk-fpreview__next')],
           ['täglich um 09:00', 'Nächste Termine: morgen 09:00 · Fr 23.10. 09:00 · Sa 24.10. 09:00'], 'drei Termine');
        eq(walk($('tk-f-model-chips'), n => n.tagName === 'BUTTON').map(n => n.textContent), ['modell-a'], 'Modell aus den Aufgaben');
        eq(walk($('tk-f-effort-chips'), n => n.tagName === 'BUTTON').map(n => n.textContent), ['hoch'], 'Effort aus den Aufgaben');
        eq($('tk-f-inherited').textContent, 'bei dir: unbekannt, bis ein Ordner eingetragen ist', 'ohne Ordner');
        walk($('tk-f-folder-chips'), n => n.tagName === 'BUTTON')[0].click();
        eq([$('tk-f-folder').value, $('tk-f-inherited').textContent], ['C:\\Projekte\\A', 'bei dir: volle Rechte ohne Rückfrage (bypassPermissions)'],
           'Ordner aus den Aufgaben, Text aus inheritedMode');
        walk($('tk-f-model-chips'), n => n.tagName === 'BUTTON')[0].click();
        eq($('tk-f-model').value, 'modell-a', 'Vorschlag übernommen');
        type('tk-f-name', 'Neue Prüfung');
        type('tk-f-prompt', 'Prüfe die Lage bitte.');
        ctrlEnter($('tk-f-prompt'));
        eq(last('task-save'), { type: 'task-save', task: { id: null, name: 'Neue Prüfung', prompt: 'Prüfe die Lage bitte.', folder: 'C:\\Projekte\\A',
          schedule: { kind: 'daily', interval: 1, times: ['09:00'] }, model: 'modell-a', effort: null, approval: 'inherit', allowedTools: [],
          maxBudgetUsd: null, maxMinutes: 30, toastOnDone: false, active: true } }, 'task-save in der Form von tasks.json');
        eq([$('tk-f-save').getAttribute('aria-disabled'), $('tk-f-save').textContent], ['true', 'Speichert …'], 'wartet auf den Host');
        ctrlEnter($('tk-f-prompt'));
        eq(count('task-save'), 1, 'nicht doppelt');
        host('task-saved', { taskId: B });
        eq([formEl.hidden, head.getAttribute('inert'), bodyEl.getAttribute('inert')], [true, null, null], 'geschlossen, Hintergrund frei');
        eq(banners.textContent.includes('Aufgabe „Neue Prüfung“ gespeichert.'), true, 'Hinweis');
        stateMsg([task(A, 'Erste'), task(B, 'Neue Prüfung')]);
        eq([rowEl('t:' + B).getAttribute('aria-selected'), document.activeElement === rowEl('t:' + B)], ['true', true], 'neue Aufgabe gewählt');
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void Lokale_Pruefung_und_Fehler_des_Hosts_am_Feld() => Check("""
        openForm();
        stateMsg([task(A, 'Erste')]);
        newButton.click();
        ctrlEnter($('tk-f-name'));
        eq(count('task-save'), 0, 'erst die lokale Prüfung');
        eq([errorOf('name'), errorOf('prompt'), errorOf('folder')], [ICONS.error + ' Der Name fehlt.', ICONS.error + ' Der Auftrag fehlt.', ICONS.error + ' Der Ordner fehlt.'], 'am Feld');
        eq(ICONS.warn === ICONS.info, false, 'Warnung und Hinweis tragen verschiedene Symbole');
        eq([$('tk-f-name').getAttribute('aria-invalid'), describedBy('tk-f-name').includes('tk-f-name-error')], ['true', true], 'barrierefrei');
        eq(document.activeElement === $('tk-f-name'), true, 'Fokus auf das erste Feld mit Fehler');
        type('tk-f-name', 'Erste');
        eq([errorOf('name'), $('tk-f-name').getAttribute('aria-invalid'), describedBy('tk-f-name').includes('tk-f-name-error')], [null, null, false],
           'Eingabe nimmt den Fehler weg');
        type('tk-f-prompt', 'hallo');
        type('tk-f-folder', 'C:\\p');
        type('tk-f-allowedTools', 'Read, Write');
        ctrlEnter($('tk-f-name'));
        eq([count('task-save'), errorOf('prompt')], [0, ICONS.error + ' Der Auftrag braucht mindestens zwei Wörter (ein einzelnes Wort könnte Claude als eigenen Befehl verstehen).'],
           'zwei Wörter (R3-6)');
        eq(errorOf('allowedTools').startsWith(ICONS.error + ' Die Regel „Read, Write“ enthält ein Komma'), true, 'Komma (PA5)');
        eq(document.activeElement === $('tk-f-prompt'), true, 'Fokus auf den Auftrag');
        type('tk-f-prompt', 'Prüfe die Lage.');
        type('tk-f-allowedTools', 'WebSearch\nBash(git log *)');
        ctrlEnter($('tk-f-prompt'));
        eq(last('task-save').task.allowedTools, ['WebSearch', 'Bash(git log *)'], 'gesendet');
        host('task-save-errors', { errors: { _: 'Aufgaben-Datei gerade belegt – bitte erneut speichern', name: 'Eine Aufgabe dieses Namens gibt es schon.',
          schedule: 'Zwischen zwei Terminen muss mindestens 1 Stunde liegen (09:00 und 09:30).' } });
        eq([formEl.hidden, errorOf('name'), errorOf('schedule')], [false, ICONS.error + ' Eine Aufgabe dieses Namens gibt es schon.',
           ICONS.error + ' Zwischen zwei Terminen muss mindestens 1 Stunde liegen (09:00 und 09:30).'], 'Fehler des Hosts am Feld');
        eq([$('tk-f-notice').hidden, $('tk-f-notice').textContent], [false, ICONS.error + ' Aufgaben-Datei gerade belegt – bitte erneut speichern'], '„_“ oben');
        eq($('tk-f-kind').getAttribute('aria-invalid'), 'true', 'Takt markiert');
        eq([$('tk-f-save').getAttribute('aria-disabled'), $('tk-f-save').textContent], [null, 'Speichern'], 'wieder bereit');
        eq(document.activeElement === $('tk-f-name'), true, 'Fokus auf den Namen');
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void Speichern_mit_Fehler_im_Takt_markiert_das_betroffene_Feld() => Check("""
        openForm();
        stateMsg([task(A, 'Erste')]);
        newButton.click();
        fill();
        choose('tk-f-kind', 'everyHours');
        type('tk-f-startTime', '');
        ctrlEnter($('tk-f-name'));
        eq([count('task-save'), errorOf('schedule')], [0, ICONS.error + ' Die Startzeit fehlt.'], 'lokal geprüft');
        eq([$('tk-f-startTime').getAttribute('aria-invalid'), $('tk-f-kind').getAttribute('aria-invalid'), document.activeElement === $('tk-f-startTime')],
           ['true', null, true], 'Startzeit markiert und fokussiert');
        type('tk-f-startTime', '07:30');
        eq([$('tk-f-startTime').getAttribute('aria-invalid'), errorOf('schedule')], [null, null], 'Eingabe nimmt Fehler und Markierung weg');
        ctrlEnter($('tk-f-name'));
        eq(last('task-save').task.schedule, { kind: 'everyHours', interval: 4, startDate: '2026-10-21', startTime: '07:30' }, 'dann gespeichert');
        noLogs();
        """);

    [Fact]
    public void Takt_wechseln_und_Vorschau_entprellt() => Check("""
        openForm();
        stateMsg([task(A, 'Erste')]);
        newButton.click();
        eq([shown('tk-f-times'), shown('tk-f-interval'), shown('tk-f-days'), shown('tk-f-cron')], [true, false, false, false], 'täglich: nur Uhrzeiten');
        const before = count('task-preview');
        choose('tk-f-kind', 'everyHours');
        eq([$('tk-f-interval').value, $('tk-f-startTime').value, $('tk-f-startDate').value], ['4', '08:00', '2026-10-21'], 'Standards der Art');
        eq([shown('tk-f-interval'), shown('tk-f-startTime'), shown('tk-f-startDate'), shown('tk-f-times')], [true, true, true, false], 'Felder der Art');
        eq($('tk-f-interval-label').textContent, 'Abstand in Stunden (1–24)', 'Beschriftung');
        eq(last('task-preview').schedule, { kind: 'everyHours', interval: 4, startDate: '2026-10-21', startTime: '08:00' }, 'Wechsel fragt sofort');
        eq(count('task-preview'), before + 1, 'eine Anfrage');
        type('tk-f-interval', '6');
        advance(100);
        type('tk-f-interval', '8');
        advance(299);
        eq(count('task-preview'), before + 1, 'noch nicht (entprellt)');
        advance(1);
        eq([count('task-preview'), last('task-preview').schedule.interval], [before + 2, 8], 'nach 300 ms die letzte Eingabe');
        type('tk-f-interval', '3');
        advance(300);
        // Der Host beantwortet jede Anfrage in ihrer Reihenfolge; nur die Antwort auf die letzte zählt.
        host('task-preview-result', { next: [], describe: 'täglich um 09:00', error: null });
        host('task-preview-result', { next: [], describe: 'alle 4 Stunden ab 08:00', error: null });
        host('task-preview-result', { next: [], describe: 'alle 8 Stunden ab 08:00', error: null });
        eq(text(formEl, 'tk-fpreview__describe'), '', 'Antworten auf ältere Anfragen zählen nicht');
        host('task-preview-result', { next: ['2026-10-21T16:00:00+02:00'], describe: 'alle 3 Stunden ab 08:00', error: null });
        eq([text(formEl, 'tk-fpreview__describe'), text(formEl, 'tk-fpreview__next')], ['alle 3 Stunden ab 08:00', 'Nächste Termine: heute 16:00'],
           'Antwort auf die letzte');
        const asked = count('task-preview');
        type('tk-f-interval', '30');
        advance(300);
        eq([count('task-preview'), errorOf('schedule')], [asked,ICONS.error + ' Bei „alle n Stunden“ muss n zwischen 1 und 24 liegen.'], 'lokal geprüft, nichts gesendet');
        eq([$('tk-f-interval').getAttribute('aria-invalid'), $('tk-f-kind').getAttribute('aria-invalid'), describedBy('tk-f-interval').includes('tk-f-preview')],
           ['true', null, true], 'das falsche Feld ist markiert, nicht die Art');
        type('tk-f-interval', '3');
        eq($('tk-f-interval').getAttribute('aria-invalid'), null, 'Eingabe nimmt die Markierung weg');
        type('tk-f-interval', '30');
        advance(300);
        choose('tk-f-kind', 'weekdays');
        eq(['1', '2', '3', '4', '5', '6', '0'].map(d => $('tk-f-day-' + d).checked), [true, true, true, true, true, false, false], 'werktags vorgewählt');
        tick('tk-f-day-1', false);
        tick('tk-f-day-6', true);
        $('tk-f-workdays').click();
        eq(['1', '2', '3', '4', '5', '6', '0'].map(d => $('tk-f-day-' + d).checked), [true, true, true, true, true, false, false], 'Kurzwahl werktags');
        advance(300);
        eq(last('task-preview').schedule, { kind: 'weekdays', interval: 1, times: ['09:00'], days: [1, 2, 3, 4, 5] }, 'Wochentage');
        type('tk-f-times', '09:00, 15:00');
        advance(300);
        eq(last('task-preview').schedule.times, ['09:00', '15:00'], 'mehrere Uhrzeiten');
        host('task-preview-result', { next: [], describe: 'Mo–Fr um 09:00', error: null });
        host('task-preview-result', { next: [], describe: 'Mo–Fr um 09:00', error: null });
        host('task-preview-result', { next: [], describe: null, error: 'Zwischen zwei Terminen muss mindestens 1 Stunde liegen (09:00 und 09:30).' });
        eq(errorOf('schedule'), ICONS.error + ' Zwischen zwei Terminen muss mindestens 1 Stunde liegen (09:00 und 09:30).', 'Fehler des Hosts in der Vorschau');
        choose('tk-f-kind', 'manual');
        eq([text(formEl, 'tk-fpreview__note'), errorOf('schedule')], ['Keine Termine – Läufe nur über „Jetzt starten“.', null], 'nur von Hand');
        choose('tk-f-kind', 'cron');
        eq(shown('tk-f-cron'), true, 'Cron-Feld');
        noLogs();
        """);

    [Fact]
    public void Aendern_fuellt_alle_Felder_und_schickt_die_Kennung() => Check("""
        focusEvents = true;
        openForm();
        stateMsg([task(A, 'Erste', [], { schedule: { kind: 'weekdays', interval: 1, times: ['08:00'], days: [1, 2, 3, 4, 5] }, model: 'm-1',
          allowedTools: ['WebSearch'], maxBudgetUsd: 2, toastOnDone: true, approval: 'inherit' })]);
        editButton.focus();
        editButton.click();
        eq($('tk-f-title').textContent, 'Aufgabe „Erste“ bearbeiten', 'Titel mit Namen');
        eq([$('tk-f-name').value, $('tk-f-prompt').value, $('tk-f-folder').value, $('tk-f-kind').value, $('tk-f-times').value, $('tk-f-model').value,
            $('tk-f-allowedTools').value, $('tk-f-maxBudgetUsd').value, $('tk-f-toastOnDone').checked, $('tk-f-active').checked],
           ['Erste', 'Prüfe die Lage.', 'C:\\p', 'weekdays', '08:00', 'm-1', 'WebSearch', '2', true, true], 'Felder aus tasks-state');
        eq(['1', '2', '3', '4', '5', '6', '0'].map(d => $('tk-f-day-' + d).checked), [true, true, true, true, true, false, false], 'Wochentage');
        eq($('tk-f-inherited').textContent, 'bei dir: Nachfragen (nichts eingetragen)', 'geerbter Modus neben „Wie deine Sitzungen“');
        press($('tk-f-name'), 'Escape');
        eq([formEl.hidden, document.activeElement === editButton], [true, true], 'unverändert: Esc schließt ohne Rückfrage, Fokus zurück');
        editButton.click();
        type('tk-f-name', 'Erste neu');
        $('tk-f-approval-acceptEdits').checked = true;
        $('tk-f-approval-inherit').checked = false;
        $('tk-f-approval-acceptEdits').fire('change');
        $('tk-f-save').click();
        const saved = last('task-save').task;
        eq([saved.id, saved.name, saved.approval, saved.maxBudgetUsd, saved.toastOnDone], [A, 'Erste neu', 'acceptEdits', 2, true], 'mit Kennung');
        eq(saved.schedule, { kind: 'weekdays', interval: 1, times: ['08:00'], days: [1, 2, 3, 4, 5] }, 'Takt unverändert');
        host('task-save-errors', { errors: { approval: 'unbekannt' } });
        eq([errorOf('approval'), $('tk-f-approval-acceptEdits').getAttribute('aria-invalid')], [ICONS.error + ' unbekannt', 'true'], 'Fehler am Freigabemodus');
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void Esc_bricht_ab_mit_Rueckfrage_nur_bei_Aenderung() => Check("""
        focusEvents = true;
        openForm();
        stateMsg([task(A, 'Erste')]);
        newButton.focus();
        newButton.click();
        type('tk-f-name', 'x');
        press($('tk-f-name'), 'Escape');
        eq([formEl.hidden, $('tk-f-discard').hidden, document.activeElement === $('tk-f-discard-no')], [false, false, true],
           'Rückfrage, Fokus auf „Weiter bearbeiten“');
        eq([$('tk-f-discard').getAttribute('role'), $('tk-f-discard-title').textContent], ['alertdialog', 'Änderungen verwerfen?'], 'eigene Rückfrage');
        press($('tk-f-discard-no'), 'Tab');
        eq(document.activeElement === $('tk-f-discard-yes'), true, 'Tab bleibt in der Rückfrage');
        press($('tk-f-discard-yes'), 'Escape');
        eq([$('tk-f-discard').hidden, formEl.hidden, document.activeElement === $('tk-f-name')], [true, false, true], 'Esc: weiter bearbeiten');
        $('tk-f-cancel').click();
        eq($('tk-f-discard').hidden, false, 'auch „Abbrechen“ fragt');
        $('tk-f-discard-yes').click();
        eq([formEl.hidden, count('task-save'), document.activeElement === newButton], [true, 0, true], 'verworfen, Fokus zurück');
        newButton.click();
        eq($('tk-f-name').value, '', 'neues Formular leer');
        noLogs();
        """);

    [Fact]
    public void Fokusfalle_Enter_und_Tasten_der_Seite() => Check("""
        focusEvents = true;
        openForm();
        stateMsg([task(A, 'Erste', [run(R1)])]);
        newButton.click();
        const name = $('tk-f-name');
        const cancel = $('tk-f-save'); // der letzte Knopf (seit UX Teil 4 steht „Abbrechen“ davor)
        cancel.focus();
        press(cancel, 'Tab');
        eq(document.activeElement === name, true, 'Tab am Ende → erstes Feld');
        press(name, 'Tab', { shiftKey: true });
        eq(document.activeElement === cancel, true, 'Umschalt+Tab am Anfang → letzter Knopf');
        stopButton.focus();
        eq(document.activeElement === cancel, true, 'Fokus außerhalb kehrt zurück');
        eq(byClass($('tk-f-panel'), 'tk-ffield__hint')[0].fire('mousedown').prevented, true, 'Druck auf Text bewegt den Fokus nicht');
        eq(name.fire('mousedown').prevented, false, 'Druck ins Feld wie gewohnt');
        fill();
        press(name, 'Enter');
        eq(count('task-save'), 0, 'Enter im einzeiligen Feld speichert nicht');
        press(name, 'Delete');
        press(name, 'Enter', { ctrlKey: true, repeat: true });
        eq([confirmEl.hidden, count('task-run-now'), count('task-save')], [true, 0, 0], 'keine Taste der Seite, gehaltenes Strg+Enter nicht');
        host('task-select', { taskId: A, runId: R1 });
        eq(formEl.contains(document.activeElement), true, 'Ziel eines Toasts nimmt dem Formular den Fokus nicht');
        press(name, 'F4', { altKey: true, keyCode: 115 });
        eq(last('command'), { type: 'command', name: 'close' }, 'Alt+F4 schließt das Fenster');
        noLogs();
        """);

    [Fact]
    public void Erlauben_wird_gesperrt_wenn_bitte_pruefen_bei_offenem_Formular_kommt() => Check("""
        openForm();
        stateMsg([task(A, 'Erste', [run(R1, { state: 'toolDenied' })], { allowedTools: ['Read'] })]);
        rowEl(`r:${A}:${R1}`).click();
        detailMsg(A, R1, { state: 'toolDenied', denials: [{ tool: 'WebFetch', detail: 'example.com', suggestion: 'WebFetch(domain:example.com)' }] });
        buttonIn(detailEl, 'Erlauben und erneut starten …').click();
        eq([$('tk-a-notice').hidden, $('tk-a-lock').hidden, $('tk-a-apply').getAttribute('aria-disabled')], [true, true, null], 'zunächst frei');
        const LOCK = 'Erst prüfen und aktivieren – Claude hat den Auftrag geändert.';
        const reviewed = () => stateMsg([task(A, 'Erste', [run(R1, { state: 'toolDenied' })], { allowedTools: ['Read'], claudeChangedAt: '2026-10-21T12:05:12+02:00', needsReview: true })]);
        reviewed();
        eq($('tk-a-lock').textContent, ICONS.warn + ' ' + LOCK, 'Grund sofort im Formular');
        eq([$('tk-a-apply').getAttribute('aria-disabled'), $('tk-a-apply').getAttribute('title'), $('tk-a-lock').getAttribute('role')],
           ['true', LOCK, 'alert'], 'Übernehmen gesperrt mit Grund (Ruling R-F4)');
        // Ein weiterer Stand mit demselben Vermerk legt den Satz nicht neu in die Alert-Region.
        const sentence = $('tk-a-lock').childNodes[0];
        reviewed();
        eq($('tk-a-lock').childNodes[0] === sentence, true, 'nur beim Wechsel gesetzt');
        // Ein wartender Vorschlag und das Tippen verdrängen den Grund nicht.
        host('task-prefill', { task: task(B, 'Vorschlag'), note: null });
        eq($('tk-a-notice').textContent.startsWith(ICONS.info + ' Ein Vorschlag von Claude wartet'), true, 'Vorschlag wartet daneben');
        type('tk-a-rule-0', 'WebFetch(domain:example.org)');
        eq([$('tk-a-lock').hidden, $('tk-a-lock').textContent], [false, ICONS.warn + ' ' + LOCK], 'Grund bleibt beim Tippen');
        $('tk-a-apply').click();
        ctrlEnter($('tk-a-rule-0'));
        eq([count('task-allow'), formEl.hidden], [0, false], 'nichts gesendet, Formular bleibt (kein widersprüchlicher Hinweis)');
        // Geht der Vermerk (Fortsetzen, auch in einem anderen Cockpit), ist „Übernehmen“ wieder frei.
        stateMsg([task(A, 'Erste', [run(R1, { state: 'toolDenied' })], { allowedTools: ['Read'] })]);
        eq([$('tk-a-lock').hidden, $('tk-a-lock').textContent, $('tk-a-apply').getAttribute('aria-disabled'), $('tk-a-apply').getAttribute('title')],
           [true, '', null, null], 'wieder frei');
        $('tk-a-apply').click();
        eq(last('task-allow'), { type: 'task-allow', taskId: A, rules: ['WebFetch(domain:example.org)'], runId: R1 }, 'danach gesendet');
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void Erlauben_zeigt_Vorschlaege_bearbeitbar_und_sendet_erst_auf_Uebernehmen() => Check("""
        focusEvents = true;
        openForm();
        stateMsg([task(A, 'Erste', [run(R1, { state: 'toolDenied' })], { allowedTools: ['Read'] })]);
        rowEl(`r:${A}:${R1}`).click();
        detailMsg(A, R1, { state: 'toolDenied', denials: [
          { tool: 'WebFetch', detail: 'example.com', suggestion: 'WebFetch(domain:example.com)' },
          { tool: 'Bash', detail: 'git', suggestion: 'Bash(git *)' },
          { tool: 'Read', detail: null, suggestion: 'Read' }] });
        buttonIn(detailEl, 'Erlauben und erneut starten …').click();
        eq([formEl.hidden, shown('tk-a-panel'), shown('tk-f-panel')], [false, true, false], 'eigener Bereich');
        eq([$('tk-a-title').textContent, $('tk-a-task').textContent], ['Erlauben und erneut starten', 'Aufgabe „Erste“'], 'Kopf');
        eq([0, 1, 2].map(i => [$('tk-a-rule-' + i).value, $('tk-a-take-' + i).checked]),
           [['WebFetch(domain:example.com)', true], ['Bash(git *)', true], ['Read', false]], 'Vorschläge bearbeitbar, schon erlaubte nicht gewählt');
        eq([0, 1, 2].map(i => $('tk-a-rule-' + i + '-from').textContent),
           ['abgelehnt: WebFetch · example.com', 'abgelehnt: Bash · git', 'abgelehnt: Read · schon erlaubt'], 'Herkunft');
        eq($('tk-a-known').textContent, 'Schon erlaubt: Read', 'vorhandene Regeln');
        eq(document.activeElement === $('tk-a-rule-0'), true, 'Fokus in der ersten Regel');
        eq(count('task-allow'), 0, 'nichts ohne Klick');
        type('tk-a-rule-1', 'Bash(git log *), Read');
        ctrlEnter($('tk-a-rule-1'));
        eq([count('task-allow'), $('tk-a-rule-1-error').textContent.startsWith(ICONS.error + ' Die Regel „Bash(git log *), Read“ enthält ein Komma'),
            $('tk-a-rule-1').getAttribute('aria-invalid')], [0, true, 'true'], 'Fehler an der Regel');
        type('tk-a-rule-1', 'Bash(git log *)');
        tick('tk-a-take-0', false);
        $('tk-a-add').click();
        eq([$('tk-a-rule-3').value, $('tk-a-take-3').checked, document.activeElement === $('tk-a-rule-3')], ['', true, true], 'weitere Regel');
        type('tk-a-rule-3', 'WebSearch');
        $('tk-a-apply').click();
        eq(last('task-allow'), { type: 'task-allow', taskId: A, rules: ['Bash(git log *)', 'WebSearch'], runId: R1 }, 'erst auf „Übernehmen“, mit dem Lauf (R-T9A-1)');
        eq([formEl.hidden, banners.textContent.includes('„Erlauben und erneut starten“ für „Erste“ angefordert.')], [true, true], 'geschlossen, Hinweis');
        buttonIn(detailEl, 'Erlauben und erneut starten …').click();
        tick('tk-a-take-0', false);
        tick('tk-a-take-1', false);
        $('tk-a-apply').click();
        eq([count('task-allow'), $('tk-a-notice').textContent], [1, ICONS.warn + ' Keine Regel gewählt – setze bei mindestens einer Regel den Haken „übernehmen“.'],
           'ohne gewählte Regel');
        press($('tk-a-rule-0'), 'Escape');
        eq($('tk-f-discard').hidden, false, 'geändert: Rückfrage');
        $('tk-f-discard-yes').click();
        eq([formEl.hidden, count('task-allow')], [true, 1], 'verworfen');
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void Vorbefuellen_mit_task_prefill_und_Warteschlange() => Check("""
        openForm();
        stateMsg([task(A, 'Erste')]);
        const prefill = { id: null, name: 'Mails prüfen', prompt: 'Prüfe die Mails bitte.', folder: 'C:\\p',
          schedule: { kind: 'everyHours', interval: 4, startDate: '2026-10-21', startTime: '08:00' }, model: 'm-2', effort: null,
          approval: 'inherit', allowedTools: [], maxBudgetUsd: null, maxMinutes: 30, toastOnDone: false, active: true };
        newButton.click();
        type('tk-f-name', 'Halb fertig');
        host('task-prefill', { task: prefill });
        eq([$('tk-f-title').textContent, $('tk-f-name').value], ['Neue Aufgabe', 'Halb fertig'], 'offenes Formular bleibt');
        eq($('tk-f-notice').textContent.includes('Ein Vorschlag von Claude wartet'), true, 'Hinweis auf den Vorschlag');
        press($('tk-f-name'), 'Escape');
        $('tk-f-discard-yes').click();
        eq([formEl.hidden, $('tk-f-title').textContent], [false, 'Neue Aufgabe aus Claudes Planung'], 'danach der Vorschlag');
        eq([$('tk-f-name').value, $('tk-f-kind').value, $('tk-f-interval').value, $('tk-f-startTime').value, $('tk-f-model').value],
           ['Mails prüfen', 'everyHours', '4', '08:00', 'm-2'], 'vorbefüllt');
        eq([shown('tk-f-intro'), $('tk-f-intro').textContent.includes('Claude führt die Planung in dieser Sitzung weiter aus, bis du sie dort beendest')],
           [true, true], 'Satz aus Entwurf 5.9');
        host('task-prefill', { task: prefill, note: 'Claude plant öfter als stündlich; das Cockpit läuft höchstens jede Stunde.' });
        press($('tk-f-name'), 'Escape');
        eq([formEl.hidden, $('tk-f-intro').textContent.includes('höchstens jede Stunde')], [false, true], 'unverändert: der nächste Vorschlag mit Hinweis');
        ctrlEnter($('tk-f-name'));
        eq([last('task-save').task.id, last('task-save').task.schedule], [null, { kind: 'everyHours', interval: 4, startDate: '2026-10-21', startTime: '08:00' }],
           'neu gespeichert');
        host('task-prefill', { task: 'kaputt' });
        noLogs();
        """);

    [Fact]
    public void Ordner_des_Cockpits_Vorschlaege_geerbter_Modus_und_Frist_der_Vorschau() => Check("""
        openForm();
        stateMsg([task(A, 'Erste', [], { model: 'modell-a', effort: 'hoch' })],
          { cockpitFolder: 'C:\\Arbeit\\X', suggestions: { models: ['haiku', 'modell-a'], efforts: ['low', 'hoch'] } });
        newButton.click();
        eq($('tk-f-folder').value, 'C:\\Arbeit\\X', 'R11-1: Ordner des Cockpits');
        eq(last('task-preview').folder, 'C:\\Arbeit\\X', 'R11-2: Vorschau mit Ordner');
        const chips = id => walk($(id), n => n.tagName === 'BUTTON').map(n => n.textContent);
        eq(chips('tk-f-model-chips'), ['haiku', 'modell-a'], 'R11-5: Modelle, ohne Doppel');
        eq(chips('tk-f-effort-chips'), ['low', 'hoch'], 'R11-5: Effort');
        eq($('tk-f-inherited').textContent, 'was bei dir gilt, zeigt die Aufgabe nach dem Speichern', 'vor der Antwort der Ersatzsatz');
        host('task-preview-result', { next: [], describe: 'täglich um 09:00', error: null, inheritedMode: 'bei dir: Nachfragen (nichts eingetragen)' });
        eq($('tk-f-inherited').textContent, 'bei dir: Nachfragen (nichts eingetragen)', 'R11-2: geerbter Modus aus der Antwort');
        stateMsg([task(A, 'Erste', [], { folder: 'C:\\Arbeit\\X', inheritedMode: 'bei dir: Auto' })], { cockpitFolder: 'C:\\Arbeit\\X' });
        eq($('tk-f-inherited').textContent, 'bei dir: Nachfragen (nichts eingetragen)', 'Antwort des Hosts geht vor');
        type('tk-f-folder', 'C:\\Arbeit\\Y');
        eq($('tk-f-inherited').textContent, 'was bei dir gilt, zeigt die Aufgabe nach dem Speichern', 'anderer Ordner: Antwort gilt nicht mehr');
        advance(300);
        eq(last('task-preview').folder, 'C:\\Arbeit\\Y', 'Ordneränderung fragt neu');
        host('task-preview-result', { next: [], describe: 'täglich um 09:00', error: null, inheritedMode: null });
        stateMsg([task(A, 'Erste', [], { folder: 'C:\\Arbeit\\Y', inheritedMode: 'bei dir: Auto' })], { cockpitFolder: 'C:\\Arbeit\\X' });
        eq($('tk-f-inherited').textContent, 'bei dir: Auto', 'K3: neuer Stand aktualisiert den Text');
        // K1: ohne Antwort setzt die Frist die Zähler zurück; die nächste Antwort wird wieder angezeigt
        type('tk-f-interval', '1');
        $('tk-f-kind').value = 'daily'; $('tk-f-kind').fire('change');
        advance(10000);
        $('tk-f-kind').value = 'everyHours'; $('tk-f-kind').fire('change');
        host('task-preview-result', { next: [], describe: 'alle 1 Stunden', error: null });
        eq(text(formEl, 'tk-fpreview__describe'), 'alle 1 Stunden', 'K1: nach der Frist zählt die Antwort wieder');
        """);

    [Fact]
    public void Ohne_Antwort_wird_Speichern_wieder_frei() => Check("""
        openForm();
        stateMsg([task(A, 'Erste')]);
        newButton.click();
        fill();
        ctrlEnter($('tk-f-name'));
        eq($('tk-f-save').getAttribute('aria-disabled'), 'true', 'wartet');
        advance(10000);
        eq([$('tk-f-save').getAttribute('aria-disabled'), $('tk-f-notice').textContent],
           [null, ICONS.warn + ' Keine Antwort vom Cockpit – bitte erneut speichern.'], 'nach 10 s wieder frei');
        $('tk-f-cancel').click();
        $('tk-f-discard-yes').click();
        host('task-saved', { taskId: B });
        eq(banners.textContent.includes('Aufgabe „Neue Prüfung“ gespeichert.'), true, 'späte Antwort: Hinweis');
        noLogs();
        """);

    [Fact]
    public void Oeffnen_schliesst_eine_offene_Loesch_Rueckfrage() => Check("""
        openForm();
        stateMsg([task(A, 'Erste')]);
        const prefill = { id: null, name: 'Mails prüfen', prompt: 'Prüfe die Mails bitte.', folder: 'C:\\p',
          schedule: { kind: 'daily', interval: 1, times: ['09:00'] }, model: null, effort: null,
          approval: 'inherit', allowedTools: [], maxBudgetUsd: null, maxMinutes: 30, toastOnDone: false, active: true };
        press(rowEl('t:' + A), 'Delete');
        eq(confirmEl.hidden, false, 'Rückfrage offen');
        host('task-prefill', { task: prefill });
        eq([confirmEl.hidden, formEl.hidden, $('tk-f-name').value, document.activeElement === $('tk-f-name')], [true, false, 'Mails prüfen', true],
           'Rückfrage zu, Formular offen, Fokus im Namen');
        eq(count('task-delete'), 0, 'nichts gelöscht');
        press($('tk-f-name'), 'Escape');
        $('tk-f-discard-yes').click();
        press(rowEl('t:' + A), 'Delete');
        eq(confirmEl.hidden, false, 'Rückfrage wieder offen');
        newButton.click();
        eq([confirmEl.hidden, formEl.hidden], [true, false], 'auch „+ Neue Aufgabe“ schließt sie');
        """);

    [Fact]
    public void Erlauben_nimmt_den_aktuellen_Stand_der_Aufgabe() => Check("""
        openForm();
        stateMsg([task(A, 'Erste', [run(R1, { state: 'toolDenied' })], { allowedTools: [] })]);
        rowEl(`r:${A}:${R1}`).click();
        detailMsg(A, R1, { state: 'toolDenied', denials: [{ tool: 'WebFetch', detail: 'example.com', suggestion: 'WebFetch(domain:example.com)' }] });
        const button = buttonIn(detailEl, 'Erlauben und erneut starten …');
        stateMsg([task(A, 'Umbenannt', [run(R1, { state: 'toolDenied' })], { allowedTools: ['WebFetch(domain:example.com)'] })]);
        button.click();
        eq([$('tk-a-task').textContent, $('tk-a-known').textContent, $('tk-a-take-0').checked],
           ['Aufgabe „Umbenannt“', 'Schon erlaubt: WebFetch(domain:example.com)', false], 'Stand beim Klick, nicht beim Aufbau');
        """);

    [Fact]
    public void Antwort_auf_Speichern_gilt_nur_dem_Formular_das_gespeichert_hat() => Check("""
        openForm();
        stateMsg([task(A, 'Erste')]);
        newButton.click();
        fill();
        ctrlEnter($('tk-f-name'));
        eq(count('task-save'), 1, 'A gesendet');
        $('tk-f-cancel').click();
        $('tk-f-discard-yes').click();
        newButton.click();
        type('tk-f-name', 'Zweite Prüfung'); type('tk-f-prompt', 'Prüfe die Lage bitte.'); type('tk-f-folder', 'C:\\p');
        ctrlEnter($('tk-f-name'));
        eq(count('task-save'), 2, 'B gesendet');
        host('task-saved', { taskId: B });
        eq(formEl.hidden, false, 'die Antwort auf das Speichern von A schließt das Formular von B nicht');
        eq(banners.textContent.includes('Aufgabe „Neue Prüfung“ gespeichert.'), true, 'Hinweis für A');
        host('task-save-errors', { errors: { schedule: 'Zwischen zwei Terminen muss mindestens 1 Stunde liegen.' } });
        eq([formEl.hidden, errorOf('schedule')], [false, ICONS.error + ' Zwischen zwei Terminen muss mindestens 1 Stunde liegen.'], 'Fehler von B am Feld von B');
        """);

    [Fact]
    public void Erlauben_rollt_die_Regel_mit_dem_Fokus_ins_Bild() => Check("""
        openForm();
        stateMsg([task(A, 'Erste', [run(R1, { state: 'toolDenied' })])]);
        rowEl(`r:${A}:${R1}`).click();
        detailMsg(A, R1, { state: 'toolDenied', denials: [0, 1, 2, 3].map(i => ({ tool: 'T' + i, detail: null, suggestion: 'Tool' + i })) });
        buttonIn(detailEl, 'Erlauben und erneut starten …').click();
        type('tk-a-rule-2', 'Bad, Regel');
        const allowScroller = walk($('tk-a-panel'), n => n.className === 'tk-fbody')[0];
        const ruleLi = $('tk-a-rule-2').parentNode;
        allowScroller.rect = { left: 0, right: 400, top: 100, bottom: 300, width: 400, height: 200 };
        allowScroller.clientHeight = 200; allowScroller.scrollHeight = 1000; allowScroller.scrollTop = 500;
        ruleLi.rect = { left: 0, right: 400, top: -300, bottom: -260, width: 400, height: 40 }; // liegt über dem sichtbaren Bereich
        ctrlEnter($('tk-a-rule-2'));
        eq(document.activeElement === $('tk-a-rule-2'), true, 'Fokus in der fehlerhaften Regel');
        eq(allowScroller.scrollTop < 500, true, 'Regel ins Bild gerollt');
        """);

    // Das Formular des Fensters hat ohne Option das Aussehen der Zentrale – vier Gruppen, Fehler vor dem
    // Hinweis, gewählter Chip, „Abbrechen“ vor „Speichern“, Symbole über icon(), „bearbeiten“ und „Weitere Regel“ ohne „+“.
    [Fact]
    public void Formular_hat_ohne_Optionen_das_Aussehen_der_Zentrale() => Check("""
        openForm();
        stateMsg([task(A, 'Erste', [], { folder: 'C:\\Projekte\\A', model: 'm-1' })]);
        newButton.click();
        const groups = byClass($('tk-f-panel'), 'tk-fgroup');
        const fieldsIn = root => walk(root, n => 'field' in n.dataset).map(n => n.dataset.field);
        eq(groups.map(g => [text(g, 'tk-fgroup__title'), fieldsIn(g)]), FORM_GROUPS.map(g => [g.title, g.fields]), 'vier Gruppen mit allen Feldern');
        eq(groups.map(g => g.getAttribute('role')), ['group', 'group', 'group', 'group'], 'Gruppen mit Rolle');
        eq($('tk-f-prompt').parentNode.children.map(n => n.id || n.tagName), ['LABEL', 'tk-f-prompt', 'tk-f-prompt-error', 'tk-f-prompt-hint'],
           'Fehler direkt unter dem Feld, vor dem Hinweis');
        eq(walk($('tk-f-panel'), n => n.tagName === 'FOOTER')[0].children.map(b => b.id), ['tk-f-cancel', 'tk-f-save'], '„Abbrechen“ vor „Speichern“');
        eq(walk($('tk-f-folder-chips'), n => n.tagName === 'BUTTON').map(b => b.getAttribute('aria-pressed')), ['false'], 'Chip ohne Wert nicht gewählt');
        walk($('tk-f-folder-chips'), n => n.tagName === 'BUTTON')[0].click();
        eq(walk($('tk-f-folder-chips'), n => n.tagName === 'BUTTON').map(b => b.getAttribute('aria-pressed')), ['true'], 'Chip mit dem Wert im Feld gewählt');
        ctrlEnter($('tk-f-name'));
        eq(describedBy('tk-f-name')[0], 'tk-f-name-error', 'aria-describedby nennt den Fehler zuerst');
        const mark = walk($('tk-f-name-error'), n => n.className === 'wb-icon');
        eq([plainWords(errorOf('name')), mark.length, mark[0].textContent, mark[0].getAttribute('aria-hidden')],
           ['Der Name fehlt.', 1, ICONS.error, 'true'], 'Fehler: Wörter, davor das Symbol aus ICONS');
        const warn = walk($('tk-f-folder-hint'), n => n.className === 'wb-icon');
        eq([warn.length, warn[0].textContent], [1, ICONS.warn], 'Warnung am Ordner mit Symbol');
        eq(walk($('tk-f-panel'), n => n.className === 'tk-fselect-wrap').length, 0, 'ohne Option selectIcon kein Rahmen um die Auswahl');
        """);

    [Fact]
    public void Quelltext_ohne_innerHTML_und_scrollIntoView()
    {
        // Regeln des Bereichs: Inhalte aus dem Host (Namen, Aufträge, Regeln, Fehlertexte) nie über innerHTML, nur Text und
        // Knoten aus el(); Bildlauf nur über scrollWithin (dom.js); keine Dialoge des Browsers.
        var files = Directory.GetFiles(JsModule.Root, "task-form*.js").Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["task-form-model.js", "task-form.js"], files);
        foreach (var file in files)
        {
            var source = Regex.Replace(File.ReadAllText(Path.Combine(JsModule.Root, file!)), @"/\*.*?\*/", "", RegexOptions.Singleline);
            var code = Regex.Replace(source, @"^\s*//.*$", "", RegexOptions.Multiline);
            Assert.DoesNotMatch(@"\binnerHTML\b|\bouterHTML\b|insertAdjacentHTML|document\.write|scrollIntoView|\bconfirm\(|\balert\(|\bprompt\(", code);
            Assert.DoesNotContain("bypassPermissions", code, StringComparison.Ordinal);
        }
    }
}
