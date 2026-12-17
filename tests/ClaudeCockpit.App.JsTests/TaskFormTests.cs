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
//        „Erlauben …“ mit den Abschnitten „Vorschläge“ und „Breiter erlauben“ (breite nie
//        vorgewählt, ein Zähler der Ids über alle Zeilen, „Weitere Regel“ ohne eigene Überschrift darunter), Regelhinweise unter
//        den Zeilen (Symbol warn bei broad, sonst info; sie folgen dem Text der Zeile), der Satz zum Ordnerwechsel, der cd-Fall
//        nicht mehr gesperrt und die alte Form ohne broadRules/hints wie 1.4.0.
//        Zeile „Auto“ mit Warnung (fehlt bei approval 'auto'),
//        ein Bestätigungshaken je Dialog mit Sperre allow.confirmLock (fällt zurück bei neuem Breiten, „bitte prüfen“ geht
//        vor), task-rule-check entprellt und beim Übernehmen ohne vollständige Hinweise (allow.checking, genau ein neuer
//        Versuch, allow.noAnswer nach 10 s), task-allow mit approval 'auto' und allow.nothing.
// Stand: 2026-12-16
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
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "tasks-page.js", "tasks-format.js", "task-form.js", "icons.js", "bridge.js",
                "texts/task-rules.js")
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
        eq($('tk-f-inherited').textContent, 'bei dir: Nachfragen (nichts eingetragen); im Lauf wie „Nur erlaubte Werkzeuge“', 'geerbter Modus neben „Wie deine Sitzungen“');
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
        const LOCK = 'Erst „Auftrag prüfen …“ – Claude hat den Auftrag geändert.';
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
        // Task 12B (Ruling P3): Zur getippten Regel fehlt der Hinweis – erst task-rule-check, task-allow nach der Antwort.
        eq([count('task-allow'), last('task-rule-check')], [0, { type: 'task-rule-check', rules: ['WebFetch(domain:example.org)'] }], 'erst die Regelhinweise');
        host('task-rule-hints', { hints: [{ rule: 'WebFetch(domain:example.org)', codes: [], broad: false }] });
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
        // Task 12B (Ruling P3): Detail ohne hints (alte Form) – erst task-rule-check mit allen gültigen Zeilen, dann task-allow.
        eq([count('task-allow'), last('task-rule-check')],
           [0, { type: 'task-rule-check', rules: ['WebFetch(domain:example.com)', 'Bash(git log *)', 'Read', 'WebSearch'] }], 'erst die Regelhinweise');
        host('task-rule-hints', { hints: ['WebFetch(domain:example.com)', 'Bash(git log *)', 'Read', 'WebSearch'].map(rule => ({ rule, codes: [], broad: false })) });
        eq(last('task-allow'), { type: 'task-allow', taskId: A, rules: ['Bash(git log *)', 'WebSearch'], runId: R1 }, 'erst auf „Übernehmen“, mit dem Lauf (R-T9A-1)');
        eq([formEl.hidden, banners.textContent.includes('„Erlauben und erneut starten“ für „Erste“ angefordert.')], [true, true], 'geschlossen, Hinweis');
        buttonIn(detailEl, 'Erlauben und erneut starten …').click();
        tick('tk-a-take-0', false);
        tick('tk-a-take-1', false);
        $('tk-a-apply').click();
        // Task 12B (Pre-flight A5): der Satz allow.nothing nennt auch den Freigabemodus „Auto“ (ersetzt den alten Satz NO_RULE).
        eq([count('task-allow'), $('tk-a-notice').textContent], [1, ICONS.warn + ' ' + taskRulesTexts.allow.nothing], 'ohne gewählte Regel und ohne „Auto“');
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
        host('task-preview-result', { next: [], describe: 'täglich um 09:00', error: null, inheritedMode: 'bei dir: Nachfragen (nichts eingetragen); im Lauf wie „Nur erlaubte Werkzeuge“' });
        eq($('tk-f-inherited').textContent, 'bei dir: Nachfragen (nichts eingetragen); im Lauf wie „Nur erlaubte Werkzeuge“', 'R11-2: geerbter Modus aus der Antwort');
        stateMsg([task(A, 'Erste', [], { folder: 'C:\\Arbeit\\X', inheritedMode: 'bei dir: Auto' })], { cockpitFolder: 'C:\\Arbeit\\X' });
        eq($('tk-f-inherited').textContent, 'bei dir: Nachfragen (nichts eingetragen); im Lauf wie „Nur erlaubte Werkzeuge“', 'Antwort des Hosts geht vor');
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

    // ---------- Abschnitte, breite Vorschläge, Hinweise ----------

    private const string AllowRig = """
        const R = taskRulesTexts;
        const NPM = { tool: 'Bash', detail: 'npm run build', command: 'npm run build', suggestion: 'Bash(npm *)', rules: ['Bash(npm *)'],
          broadRules: ['Bash'], folderChange: false,
          hints: [{ rule: 'Bash(npm *)', codes: [], broad: false }, { rule: 'Bash', codes: ['broadShell'], broad: true }] };
        const GMAIL = { tool: 'mcp__claude_ai_Gmail__search', detail: null, suggestion: 'mcp__claude_ai_Gmail__search', rules: ['mcp__claude_ai_Gmail__search'],
          broadRules: ['mcp__claude_ai_Gmail__*'], folderChange: false,
          hints: [{ rule: 'mcp__claude_ai_Gmail__search', codes: ['connector'], broad: false },
            { rule: 'mcp__claude_ai_Gmail__*', codes: ['broadMcp', 'connector'], broad: true }] };
        const openAllowWith = (denials, f = {}, taskFields = {}) => {
          openForm();
          stateMsg([task(A, 'Erste', [run(R1, { state: 'toolDenied' })], taskFields)]);
          rowEl(`r:${A}:${R1}`).click();
          detailMsg(A, R1, { state: 'toolDenied', denials, ...f });
          buttonIn(detailEl, 'Erlauben und erneut starten …').click();
        };
        const listOf = i => $('tk-a-rule-' + i).parentNode.parentNode.id;
        const hintsOf = i => $('tk-a-rule-' + i + '-hints');
        const hintLines = i => hintsOf(i).children.map(n => [n.dataset.tone, n.textContent]);

        """;

    [Fact]
    public void Erlauben_mit_Abschnitten_und_Hinweisen() => Check(AllowRig + """
        focusEvents = true;
        openAllowWith([NPM, GMAIL]);
        eq([shown('tk-a-suggestions'), $('tk-a-suggestions').textContent, shown('tk-a-broader'), $('tk-a-broader').textContent],
           [true, R.allow.suggestions, true, R.allow.broader], 'zwei Abschnitte mit Überschrift');
        eq([$('tk-a-rules').getAttribute('aria-labelledby'), $('tk-a-broad').getAttribute('aria-labelledby')], ['tk-a-suggestions', 'tk-a-broader'],
           'jede Liste nennt ihre Überschrift');
        eq([0, 1, 2, 3].map(i => [$('tk-a-rule-' + i).value, $('tk-a-take-' + i).checked, listOf(i)]), [
          ['Bash(npm *)', true, 'tk-a-rules'], ['mcp__claude_ai_Gmail__search', true, 'tk-a-rules'],
          ['Bash', false, 'tk-a-broad'], ['mcp__claude_ai_Gmail__*', false, 'tk-a-broad']],
          'ein Zähler über alle Zeilen, Vorschläge zuerst und vorgewählt, breite nie vorgewählt');
        eq([$('tk-a-rule-4'), shown('tk-a-own')], [null, false], 'keine leere Zeile, wenn es Vorschläge gibt');
        eq([0, 2].map(i => $('tk-a-rule-' + i + '-from').textContent), ['abgelehnt: Bash · npm run build', 'abgelehnt: Bash · npm run build'],
           'Herkunft auch an der breiten Zeile');
        eq(document.activeElement === $('tk-a-rule-0'), true, 'Fokus im ersten Vorschlag');
        eq([hintsOf(0).hidden, hintLines(0)], [true, []], 'ohne Code kein Hinweis');
        eq(hintLines(1), [['info', ICONS.info + ' ' + R.hints.connector]], 'nicht breit: Symbol info');
        eq(hintLines(2), [['warn', ICONS.warn + ' ' + R.hints.broadShell]], 'breit: Symbol warn');
        eq(hintLines(3), [['warn', ICONS.warn + ' ' + R.hints.broadMcp], ['warn', ICONS.warn + ' ' + R.hints.connector]], 'Folge der Codes');
        eq([describedBy('tk-a-rule-2'), describedBy('tk-a-rule-0')], [['tk-a-rule-2-from', 'tk-a-rule-2-hints'], ['tk-a-rule-0-from']],
           'das Feld nennt seine Hinweise');
        eq(shown('tk-a-folder-note'), false, 'ohne Ordnerwechsel kein Satz');
        // Die Hinweise folgen dem Text der Zeile (je Regeltext gemerkt, Ruling P3)
        type('tk-a-rule-0', 'Bash');
        eq([hintLines(0), describedBy('tk-a-rule-0')], [[['warn', ICONS.warn + ' ' + R.hints.broadShell]], ['tk-a-rule-0-from', 'tk-a-rule-0-hints']],
           'bekannter Text: seine Hinweise');
        type('tk-a-rule-0', 'Bash(npm run *)');
        eq([hintsOf(0).hidden, hintLines(0), describedBy('tk-a-rule-0')], [true, [], ['tk-a-rule-0-from']], 'unbekannter Text: (noch) keine');
        type('tk-a-rule-0', ' Bash(npm *) ');
        eq(hintsOf(0).hidden, true, 'Leerraum am Rand zählt nicht');
        // „Weitere Regel“ ohne eigene Überschrift unter „Breiter erlauben“ (P5 a), Zähler läuft weiter
        $('tk-a-add').click();
        eq([$('tk-a-rule-4').value, $('tk-a-take-4').checked, listOf(4), shown('tk-a-own'), document.activeElement === $('tk-a-rule-4'),
            $('tk-a-rule-4-from').textContent], ['', true, 'tk-a-own', true, true, 'von dir ergänzt'], 'weitere Regel');
        eq($('tk-a-own').getAttribute('aria-labelledby'), null, 'ohne eigene Überschrift');
        const order = walk($('tk-a-panel'), n => ['tk-a-suggestions', 'tk-a-rules', 'tk-a-broader', 'tk-a-broad', 'tk-a-own', 'tk-a-add',
          'tk-a-folder-note'].includes(n.id)).map(n => n.id);
        eq(order, ['tk-a-suggestions', 'tk-a-rules', 'tk-a-broader', 'tk-a-broad', 'tk-a-own', 'tk-a-add', 'tk-a-folder-note'], 'Folge im Bereich');
        $('tk-a-apply').click();
        eq(last('task-allow'), { type: 'task-allow', taskId: A, rules: ['Bash(npm *)', 'mcp__claude_ai_Gmail__search'], runId: R1 },
           'ohne Wahl nur die engen Vorschläge (breite nie vorgewählt, leere Zeile zählt nicht)');
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void Erlauben_breite_Regel_schon_erlaubt_und_Esc_fragt_nach() => Check(AllowRig + """
        openAllowWith([NPM], {}, { allowedTools: ['Bash'] });
        eq([[$('tk-a-rule-1').value, $('tk-a-take-1').checked, listOf(1)], $('tk-a-rule-1-from').textContent],
           [['Bash', false, 'tk-a-broad'], 'abgelehnt: Bash · npm run build · schon erlaubt'], 'schon erlaubt: gekennzeichnet, nicht gewählt');
        tick('tk-a-take-1', true);
        press($('tk-a-rule-0'), 'Escape');
        eq($('tk-f-discard').hidden, false, 'Wahl einer breiten Zeile ist eine Änderung: Rückfrage');
        $('tk-f-discard-yes').click();
        eq([formEl.hidden, count('task-allow')], [true, 0], 'verworfen, nichts gesendet');
        """);

    [Fact]
    public void Erlauben_alte_Form_wie_1_4_0() => Check(AllowRig + """
        openAllowWith([{ tool: 'WebFetch', detail: 'example.com', suggestion: 'WebFetch(domain:example.com)' }, { tool: 'WebSearch', detail: null, suggestion: null }]);
        eq([0, 1].map(i => [$('tk-a-rule-' + i).value, $('tk-a-take-' + i).checked, listOf(i)]),
           [['WebFetch(domain:example.com)', true, 'tk-a-rules'], ['WebSearch', true, 'tk-a-rules']], 'Vorschläge wie 1.4.0');
        eq([$('tk-a-rule-2'), shown('tk-a-broad'), shown('tk-a-own'), shown('tk-a-folder-note')], [null, false, false, false],
           'ohne broadRules keine breiten Zeilen, ohne folderChange kein Satz');
        // Task 12B: die Zeile „Auto“ hängt an der Aufgabe, nicht an der Form des Details; die Überschrift steht ihretwegen.
        eq([shown('tk-a-broader'), shown('tk-a-auto-row'), $('tk-a-auto').checked], [true, true, false], 'Überschrift nur über der Zeile „Auto“ (nicht gewählt)');
        eq([hintsOf(0).hidden, hintsOf(1).hidden, describedBy('tk-a-rule-0')], [true, true, ['tk-a-rule-0-from']], 'ohne hints keine Hinweise');
        $('tk-a-apply').click();
        // Task 12B (Ruling P3): ohne hints erst task-rule-check, dann genau die Nachricht von 1.4.0.
        eq([count('task-allow'), last('task-rule-check')], [0, { type: 'task-rule-check', rules: ['WebFetch(domain:example.com)', 'WebSearch'] }], 'erst die Regelhinweise');
        host('task-rule-hints', { hints: [{ rule: 'WebFetch(domain:example.com)', codes: [], broad: false }, { rule: 'WebSearch', codes: [], broad: false }] });
        eq(last('task-allow'), { type: 'task-allow', taskId: A, rules: ['WebFetch(domain:example.com)', 'WebSearch'], runId: R1 }, 'Nachricht wie 1.4.0');
        """);

    [Fact]
    public void Erlauben_ohne_Vorschlag_mit_leerer_Zeile_wie_bisher() => Check(AllowRig + """
        openAllowWith([{ tool: 'Bash', detail: 'cd x && pwd', command: 'cd x && pwd', suggestion: null, rules: [], folderChange: false }]);
        eq([$('tk-a-rule-0').value, $('tk-a-take-0').checked, listOf(0), $('tk-a-rule-1')], ['', true, 'tk-a-own', null],
           'weder enge noch breite Regel: eine leere eigene Zeile');
        // Task 12B: „Breiter erlauben“ steht über der Zeile „Auto“ (die eigene Zeile gehört nach P5 a unter diese Überschrift).
        eq([shown('tk-a-suggestions'), shown('tk-a-rules'), shown('tk-a-broader'), shown('tk-a-broad'), shown('tk-a-own'), shown('tk-a-auto-row')],
           [false, false, true, false, true, true], 'keine Überschrift „Vorschläge“, „Breiter erlauben“ nur wegen „Auto“');
        eq(document.activeElement === $('tk-a-rule-0'), true, 'Fokus in der leeren Zeile');
        """);

    // der Ordnerwechsel-Fall ist nicht mehr gesperrt; der Kasten „Auftrag anpassen statt erlauben“ bleibt.
    [Fact]
    public void Ordnerwechsel_nicht_gesperrt() => Check(AllowRig + """
        const HINT = 'Der Befehl wechselt den Ordner.\nPasse den Auftrag an.';
        const cdDenial = { tool: 'Bash', detail: 'cd "C:/p/sub" && pwd', command: 'cd "C:/p/sub" && pwd', suggestion: null, rules: [], folderChange: true,
          broadRules: ['Bash'], hints: [{ rule: 'Bash', codes: ['broadShell'], broad: true }] };
        openForm();
        stateMsg([task(A, 'Erste', [run(R1, { state: 'toolDenied' })])]);
        rowEl(`r:${A}:${R1}`).click();
        detailMsg(A, R1, { state: 'toolDenied', denials: [cdDenial], folderHint: HINT });
        const allow = buttonIn(detailEl, 'Erlauben und erneut starten …');
        eq([allow.getAttribute('aria-disabled'), allow.getAttribute('title')], [null, TASK_ACTION_TEXTS.allow], '„Erlauben …“ im Detail frei');
        eq(byClass(detailEl, 'tk-hint').length, 1, 'Kasten „Auftrag anpassen statt erlauben“ bleibt im Detail');
        allow.click();
        eq([shown('tk-a-panel'), shown('tk-a-suggestions'), shown('tk-a-broader')], [true, false, true], 'nur „Breiter erlauben“');
        eq([$('tk-a-rule-0').value, $('tk-a-take-0').checked, listOf(0), $('tk-a-rule-1')], ['Bash', false, 'tk-a-broad', null], '„Bash“ nicht gewählt, keine leere Zeile');
        eq(hintLines(0), [['warn', ICONS.warn + ' ' + R.hints.broadShell]], 'Hinweis an der Zeile');
        eq([shown('tk-a-folder-note'), $('tk-a-folder-note').dataset.tone, $('tk-a-folder-note').textContent], [true, 'info', ICONS.info + ' ' + R.allow.folderNote],
           'Satz zum Ordnerwechsel');
        eq(byClass(detailEl, 'tk-hint').length, 1, 'Kasten bleibt hinter dem Bereich');
        $('tk-a-apply').click();
        eq([count('task-allow'), formEl.hidden], [0, false], 'ohne Wahl nichts gesendet');
        onlyAllowed();
        noLogs();
        """);

    // ---------- „Auto“, Haken, Sperren, task-rule-check ----------
    // Anti-Ziel „ein Klick“: keine breite Regel und kein „Auto“ ohne den Haken – auch nicht, solange ein Hinweis fehlt oder spät kommt.

    private const string ConfirmRig = """
        const NPM_NARROW = { tool: 'Bash', detail: 'npm run build', command: 'npm run build', suggestion: 'Bash(npm *)', rules: ['Bash(npm *)'],
          broadRules: [], folderChange: false, hints: [{ rule: 'Bash(npm *)', codes: [], broad: false }] };
        const WEB = { tool: 'WebFetch', detail: null, suggestion: 'WebFetch', rules: ['WebFetch'], broadRules: [], folderChange: false,
          hints: [{ rule: 'WebFetch', codes: ['broadWeb'], broad: true }] };
        const locked = () => [$('tk-a-apply').getAttribute('aria-disabled'), $('tk-a-apply').getAttribute('title')];
        const FREE = [null, null];
        const CONFIRM_LOCK = ['true', R.allow.confirmLock];
        const narrow = rule => ({ rule, codes: [], broad: false });
        const answer = hints => host('task-rule-hints', { hints });

        """;

    [Fact]
    public void Erlauben_mit_breiter_Regel_nur_nach_Haken() => Check(AllowRig + ConfirmRig + """
        focusEvents = true;
        openAllowWith([NPM]);
        eq([[$('tk-a-rule-0').value, $('tk-a-take-0').checked, listOf(0)], [$('tk-a-rule-1').value, $('tk-a-take-1').checked, listOf(1)]],
           [['Bash(npm *)', true, 'tk-a-rules'], ['Bash', false, 'tk-a-broad']], '„Bash(npm *)“ gewählt, „Bash“ unter „Breiter erlauben“ nicht');
        eq(hintLines(1), [['warn', ICONS.warn + ' ' + R.hints.broadShell]], 'Satz hints.broadShell an der breiten Zeile');
        eq([shown('tk-a-confirm-row'), $('tk-a-confirm').checked, locked(), shown('tk-a-lock')], [false, false, FREE, false], 'ohne Breites: kein Haken, frei');
        tick('tk-a-take-1', true);
        eq([shown('tk-a-confirm-row'), $('tk-a-confirm').checked, $('tk-a-confirm-row').textContent], [true, false, R.allow.confirm], 'Haken sichtbar und leer');
        eq([locked(), $('tk-a-lock').textContent, $('tk-a-lock').getAttribute('role')], [CONFIRM_LOCK, ICONS.warn + ' ' + R.allow.confirmLock, 'alert'],
           'gesperrt, Grund allow.confirmLock im Platz tk-a-lock und als Titel');
        ctrlEnter($('tk-a-rule-0'));
        eq([count('task-allow'), formEl.hidden, document.activeElement === $('tk-a-confirm')], [0, false, true], 'Strg+Enter sendet nichts, der Fokus geht zum Haken');
        $('tk-a-apply').click();
        eq(count('task-allow'), 0, 'ein Klick auf den gesperrten Knopf ebenso');
        tick('tk-a-confirm', true);
        eq([locked(), shown('tk-a-lock')], [FREE, false], 'mit Haken frei');
        $('tk-a-apply').click();
        eq(last('task-allow'), { type: 'task-allow', taskId: A, rules: ['Bash(npm *)', 'Bash'], runId: R1 }, 'beide Regeln, ohne approval (V6)');
        eq([count('task-rule-check'), formEl.hidden, banners.textContent.includes('„Erlauben und erneut starten“ für „Erste“ angefordert.')], [0, true, true],
           'alle Hinweise aus dem Detail: keine Anfrage; geschlossen, Hinweis wie bisher');
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void Auto_nur_nach_Haken_auch_ohne_Regel() => Check(AllowRig + ConfirmRig + """
        openAllowWith([NPM]);
        eq([shown('tk-a-auto-row'), $('tk-a-auto').checked, $('tk-a-auto').parentNode.textContent, $('tk-a-auto-warn').textContent,
            $('tk-a-auto-warn').dataset.tone, describedBy('tk-a-auto')],
           [true, false, R.allow.auto, ICONS.warn + ' ' + R.allow.autoWarn, 'warn', ['tk-a-auto-warn']], 'Zeile „Auto“ mit Warnung, nie vorgewählt');
        const order = walk($('tk-a-panel'), n => ['tk-a-broader', 'tk-a-broad', 'tk-a-own', 'tk-a-add', 'tk-a-folder-note', 'tk-a-auto-row', 'tk-a-confirm-row',
          'tk-a-known'].includes(n.id)).map(n => n.id);
        eq(order, ['tk-a-broader', 'tk-a-broad', 'tk-a-own', 'tk-a-add', 'tk-a-folder-note', 'tk-a-auto-row', 'tk-a-confirm-row', 'tk-a-known'],
           'Folge: „Weitere Regel“, Satz zum Ordnerwechsel, „Auto“, Haken, „Schon erlaubt“');
        tick('tk-a-take-0', false);
        tick('tk-a-auto', true);
        eq([shown('tk-a-confirm-row'), locked()], [true, CONFIRM_LOCK], '„Auto“ braucht den Haken, auch ohne Regel');
        $('tk-a-apply').click();
        eq(count('task-allow'), 0, 'gesperrt');
        tick('tk-a-confirm', true);
        $('tk-a-apply').click();
        eq(last('task-allow'), { type: 'task-allow', taskId: A, rules: [], runId: R1, approval: 'auto' }, 'ohne Regel, mit approval auto');
        eq([count('task-rule-check'), banners.textContent.includes(R.allow.requestedAuto({ name: 'Erste' }))], [0, true], 'Hinweis allow.requestedAuto');
        buttonIn(detailEl, 'Erlauben und erneut starten …').click();
        eq([$('tk-a-auto').checked, $('tk-a-confirm').checked, shown('tk-a-confirm-row'), locked()], [false, false, false, FREE], 'neu geöffnet: nichts übernommen');
        tick('tk-a-auto', true);
        tick('tk-a-confirm', true);
        ctrlEnter($('tk-a-rule-0'));
        eq(last('task-allow'), { type: 'task-allow', taskId: A, rules: ['Bash(npm *)'], runId: R1, approval: 'auto' }, 'Regeln und „Auto“');
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void Auto_fehlt_bei_auto() => Check(AllowRig + ConfirmRig + """
        openAllowWith([NPM_NARROW]);
        tick('tk-a-auto', true);
        press($('tk-a-rule-0'), 'Escape');
        eq($('tk-f-discard').hidden, false, '„Auto“ gewählt ist eine Änderung: Rückfrage (P5 b)');
        $('tk-f-discard-yes').click();
        eq(count('task-allow'), 0, 'verworfen');
        stateMsg([task(A, 'Erste', [run(R1, { state: 'toolDenied' })], { approval: 'auto' })]);
        buttonIn(detailEl, 'Erlauben und erneut starten …').click();
        eq([shown('tk-a-auto-row'), $('tk-a-auto').checked, shown('tk-a-broader'), shown('tk-a-confirm-row'), locked()], [false, false, false, false, FREE],
           'Aufgabe mit „Auto“: keine Zeile „Auto“, ohne breite Zeile keine Überschrift, kein Haken (P5 d)');
        ctrlEnter($('tk-a-rule-0'));
        eq(last('task-allow'), { type: 'task-allow', taskId: A, rules: ['Bash(npm *)'], runId: R1 }, 'sofort, ohne approval');
        detailMsg(A, R1, { state: 'toolDenied', denials: [NPM] });
        buttonIn(detailEl, 'Erlauben und erneut starten …').click();
        eq([shown('tk-a-auto-row'), shown('tk-a-broader')], [false, true], 'mit breiter Zeile: Überschrift, weiter keine Zeile „Auto“');
        tick('tk-a-take-1', true);
        eq(locked(), CONFIRM_LOCK, 'eine breite Regel braucht den Haken weiter');
        """);

    [Fact]
    public void Haken_faellt_bei_neuer_breiter_Wahl() => Check(AllowRig + ConfirmRig + """
        openAllowWith([NPM, GMAIL]);
        eq([0, 1, 2, 3].map(i => $('tk-a-rule-' + i).value), ['Bash(npm *)', 'mcp__claude_ai_Gmail__search', 'Bash', 'mcp__claude_ai_Gmail__*'], 'Zeilen');
        tick('tk-a-take-2', true);
        tick('tk-a-confirm', true);
        eq(locked(), FREE, 'Haken für „Bash“');
        tick('tk-a-auto', true);
        eq([$('tk-a-confirm').checked, locked()], [false, CONFIRM_LOCK], '„Auto“ neu gewählt: Haken wieder leer, gesperrt');
        tick('tk-a-confirm', true);
        tick('tk-a-take-3', true);
        eq([$('tk-a-confirm').checked, locked()], [false, CONFIRM_LOCK], 'neue breite Regel: Haken wieder leer');
        tick('tk-a-confirm', true);
        tick('tk-a-take-2', false);
        eq([$('tk-a-confirm').checked, locked()], [true, FREE], 'weniger Breites: Haken bleibt');
        type('tk-a-rule-0', 'Bash');
        eq([$('tk-a-confirm').checked, locked()], [false, CONFIRM_LOCK], 'eine gewählte Zeile wird zur breiten Regel „Bash“: Haken wieder leer');
        type('tk-a-rule-0', 'Bash(npm *)');
        tick('tk-a-take-3', false);
        tick('tk-a-auto', false);
        eq([shown('tk-a-confirm-row'), $('tk-a-confirm').checked, locked(), shown('tk-a-lock')], [false, false, FREE, false], 'nichts Breites: Haken weg und leer, frei');
        tick('tk-a-take-2', true);
        eq([shown('tk-a-confirm-row'), $('tk-a-confirm').checked, locked()], [true, false, CONFIRM_LOCK], 'wieder Breites: Haken leer');
        $('tk-a-apply').click();
        eq(count('task-allow'), 0, 'nichts ohne Haken');
        onlyAllowed();
        """);

    [Fact]
    public void Haken_gilt_nicht_fuer_eine_spaeter_erkannte_breite_Regel() => Check(AllowRig + ConfirmRig + """
        openAllowWith([NPM]);
        tick('tk-a-take-1', true);
        tick('tk-a-confirm', true);
        $('tk-a-add').click();
        type('tk-a-rule-2', 'Write');
        eq([shown('tk-a-confirm-row'), $('tk-a-confirm').checked, locked()], [true, true, FREE], 'ein fehlender Hinweis blendet den Haken nicht aus (kein Flackern)');
        ctrlEnter($('tk-a-rule-2'));
        eq([count('task-allow'), last('task-rule-check')], [0, { type: 'task-rule-check', rules: ['Bash(npm *)', 'Bash', 'Write'] }], 'erst die Hinweise (P3)');
        answer([narrow('Bash(npm *)'), { rule: 'Bash', codes: ['broadShell'], broad: true }, { rule: 'Write', codes: ['broadFiles'], broad: true }]);
        eq([count('task-allow'), $('tk-a-confirm').checked, locked(), hintLines(2)], [0, false, CONFIRM_LOCK, [['warn', ICONS.warn + ' ' + R.hints.broadFiles]]],
           '„Write“ ist breit: der Haken für „Bash“ gilt nicht für „Write“, nichts gesendet');
        tick('tk-a-confirm', true);
        $('tk-a-apply').click();
        eq(last('task-allow'), { type: 'task-allow', taskId: A, rules: ['Bash(npm *)', 'Bash', 'Write'], runId: R1 }, 'erst nach dem neuen Haken');
        onlyAllowed();
        """);

    [Fact]
    public void Weitere_Regel_bekommt_Hinweise_vom_Host() => Check(AllowRig + ConfirmRig + """
        openAllowWith([NPM_NARROW]);
        $('tk-a-add').click();
        type('tk-a-rule-1', 'Edit');
        advance(299);
        eq(count('task-rule-check'), 0, 'entprellt (FORM_PREVIEW_DELAY_MS)');
        advance(1);
        eq(last('task-rule-check'), { type: 'task-rule-check', rules: ['Bash(npm *)', 'Edit'] }, 'nach 300 ms alle gültigen Regeltexte der Zeilen');
        eq([hintsOf(1).hidden, shown('tk-a-confirm-row'), locked()], [true, false, FREE], 'vor der Antwort: kein Hinweis, kein Haken');
        answer([narrow('Bash(npm *)'), { rule: 'Edit', codes: ['broadFiles'], broad: true }]);
        eq([hintLines(1), describedBy('tk-a-rule-1')], [[['warn', ICONS.warn + ' ' + R.hints.broadFiles]], ['tk-a-rule-1-from', 'tk-a-rule-1-hints']],
           'Satz hints.broadFiles an der Zeile');
        eq([shown('tk-a-confirm-row'), locked()], [true, CONFIRM_LOCK], 'gesperrt bis zum Haken');
        // A9, P5 c: nur getrimmte, nicht leere, validateRule-feste Zeilen; ohne fehlenden Eintrag keine Anfrage
        $('tk-a-add').click();
        advance(300);
        eq(count('task-rule-check'), 1, 'leere Zeile: keine Anfrage');
        type('tk-a-rule-2', 'Bad, Regel');
        advance(300);
        eq(count('task-rule-check'), 1, 'ungültige Zeile: keine Anfrage (der Host verwürfe die ganze Nachricht)');
        type('tk-a-rule-2', '  WebSearch  ');
        advance(300);
        eq(last('task-rule-check'), { type: 'task-rule-check', rules: ['Bash(npm *)', 'Edit', 'WebSearch'] }, 'getrimmt');
        answer([narrow('Bash(npm *)'), { rule: 'Edit', codes: ['broadFiles'], broad: true }, narrow('WebSearch')]);
        type('tk-a-rule-2', 'Edit');
        advance(300);
        eq(count('task-rule-check'), 2, 'bekannter Text: keine Anfrage');
        tick('tk-a-confirm', true);
        ctrlEnter($('tk-a-rule-2'));
        eq(last('task-allow'), { type: 'task-allow', taskId: A, rules: ['Bash(npm *)', 'Edit'], runId: R1 }, 'je Regel einmal');
        eq(count('task-rule-check'), 2, 'alle Hinweise da: keine Anfrage beim Übernehmen');
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void Uebernehmen_wartet_auf_Hinweise() => Check(AllowRig + ConfirmRig + """
        openAllowWith([NPM_NARROW]);
        $('tk-a-add').click();
        type('tk-a-rule-1', 'WebSearch');
        ctrlEnter($('tk-a-rule-1'));
        eq([count('task-rule-check'), last('task-rule-check'), count('task-allow')], [1, { type: 'task-rule-check', rules: ['Bash(npm *)', 'WebSearch'] }, 0],
           'sofort eine Anfrage, kein task-allow');
        eq([$('tk-a-notice').textContent, $('tk-a-notice').dataset.tone, $('tk-a-notice').getAttribute('role'), formEl.hidden],
           [ICONS.info + ' ' + R.allow.checking, 'info', 'status', false], 'Satz allow.checking');
        advance(300);
        ctrlEnter($('tk-a-rule-1'));
        eq(count('task-rule-check'), 1, 'keine zweite Anfrage: die entprellte entfällt, ein zweites Strg+Enter wartet mit');
        answer([narrow('Bash(npm *)'), narrow('WebSearch')]);
        eq([count('task-allow'), last('task-allow'), formEl.hidden], [1, { type: 'task-allow', taskId: A, rules: ['Bash(npm *)', 'WebSearch'], runId: R1 }, true],
           'Antwort ohne Breites: genau ein task-allow');
        answer([narrow('WebSearch')]);
        eq(count('task-allow'), 1, 'eine weitere Antwort sendet nichts');
        // Ohne Antwort: nach 10 s allow.noAnswer, nichts gesendet
        buttonIn(detailEl, 'Erlauben und erneut starten …').click();
        $('tk-a-add').click();
        type('tk-a-rule-1', 'WebSearch');
        ctrlEnter($('tk-a-rule-1'));
        eq([count('task-rule-check'), $('tk-a-notice').textContent], [2, ICONS.info + ' ' + R.allow.checking], 'neu geöffnet: Hinweise aus dem Detail, wartet');
        advance(9999);
        eq([$('tk-a-notice').textContent, count('task-allow')], [ICONS.info + ' ' + R.allow.checking, 1], 'wartet noch');
        advance(1);
        eq([$('tk-a-notice').textContent, $('tk-a-notice').dataset.tone, count('task-allow'), formEl.hidden], [ICONS.warn + ' ' + R.allow.noAnswer, 'warn', 1, false],
           'nach 10 s allow.noAnswer, kein task-allow');
        answer([narrow('Bash(npm *)'), narrow('WebSearch')]);
        eq([count('task-allow'), formEl.hidden], [1, false], 'eine späte Antwort sendet nicht von selbst');
        ctrlEnter($('tk-a-rule-1'));
        eq([count('task-allow'), count('task-rule-check')], [2, 2], 'neuer Klick: jetzt bekannt, sofort gesendet');
        // Eine Änderung beendet das Warten; Schließen beendet die Entprellung
        buttonIn(detailEl, 'Erlauben und erneut starten …').click();
        $('tk-a-add').click();
        type('tk-a-rule-1', 'WebSearch');
        ctrlEnter($('tk-a-rule-1'));
        eq(count('task-rule-check'), 3, 'wartet wieder');
        tick('tk-a-take-0', false);
        eq($('tk-a-notice').hidden, true, 'eine Änderung beendet das Warten');
        answer([narrow('Bash(npm *)'), narrow('WebSearch')]);
        eq([count('task-allow'), formEl.hidden], [2, false], 'nichts ohne neuen Klick');
        type('tk-a-rule-1', 'Grep');
        press($('tk-a-rule-1'), 'Escape');
        $('tk-f-discard-yes').click();
        advance(300);
        eq([count('task-rule-check'), count('task-allow')], [3, 2], 'geschlossen: keine Anfrage');
        onlyAllowed();
        noLogs();
        """);

    // Hinweise je Regeltext – eine verspätete Antwort aus einer älteren Sitzung des Formulars verfälscht nichts.
    [Fact]
    public void Spaete_Antwort_aus_aelterer_Sitzung_verfaelscht_nichts() => Check(AllowRig + ConfirmRig + """
        openAllowWith([NPM_NARROW]);
        $('tk-a-add').click();
        type('tk-a-rule-1', 'WebSearch');
        advance(300);
        eq(last('task-rule-check'), { type: 'task-rule-check', rules: ['Bash(npm *)', 'WebSearch'] }, 'Sitzung 1 fragt');
        press($('tk-a-rule-1'), 'Escape');
        $('tk-f-discard-yes').click();
        buttonIn(detailEl, 'Erlauben und erneut starten …').click();
        $('tk-a-add').click();
        type('tk-a-rule-1', 'Edit');
        ctrlEnter($('tk-a-rule-1'));
        eq([count('task-rule-check'), last('task-rule-check').rules, count('task-allow')], [2, ['Bash(npm *)', 'Edit'], 0], 'Sitzung 2 fragt und wartet');
        answer([narrow('Bash(npm *)'), narrow('WebSearch')]); // die späte Antwort auf Sitzung 1, gleich lang wie die Anfrage von Sitzung 2
        eq([count('task-allow'), $('tk-a-notice').textContent, hintsOf(1).hidden, shown('tk-a-confirm-row'), locked()],
           [0, ICONS.info + ' ' + R.allow.checking, true, false, FREE], 'sie deckt „Edit“ nicht: nichts gesendet, kein falscher Hinweis, weiter warten');
        answer([narrow('Bash(npm *)'), { rule: 'Edit', codes: ['broadFiles'], broad: true }]);
        eq([count('task-allow'), hintLines(1), shown('tk-a-confirm-row'), locked(), $('tk-a-notice').hidden],
           [0, [['warn', ICONS.warn + ' ' + R.hints.broadFiles]], true, CONFIRM_LOCK, true], 'die passende Antwort: „Edit“ breit, der neue Versuch hält am Haken');
        tick('tk-a-confirm', true);
        $('tk-a-apply').click();
        eq(last('task-allow'), { type: 'task-allow', taskId: A, rules: ['Bash(npm *)', 'Edit'], runId: R1 }, 'erst mit Haken');
        onlyAllowed();
        """);

    [Fact]
    public void Enge_Vorschlaege_mit_Breit_Code_brauchen_den_Haken() => Check(AllowRig + ConfirmRig + """
        openAllowWith([WEB]);
        eq([$('tk-a-take-0').checked, listOf(0), hintLines(0)], [true, 'tk-a-rules', [['warn', ICONS.warn + ' ' + R.hints.broadWeb]]],
           'enger Vorschlag „WebFetch“ vorgewählt (F2), mit Warnung');
        eq([shown('tk-a-confirm-row'), $('tk-a-confirm').checked, locked()], [true, false, CONFIRM_LOCK], 'schon beim Öffnen gesperrt bis zum Haken');
        $('tk-a-apply').click();
        eq(count('task-allow'), 0, 'kein Erlauben mit einem Klick');
        tick('tk-a-confirm', true);
        $('tk-a-apply').click();
        eq(last('task-allow'), { type: 'task-allow', taskId: A, rules: ['WebFetch'], runId: R1 }, 'mit Haken');
        """);

    [Fact]
    public void Sperre_bei_bitte_pruefen_geht_dem_Haken_vor() => Check(AllowRig + ConfirmRig + """
        const LOCK = 'Erst „Auftrag prüfen …“ – Claude hat den Auftrag geändert.';
        openAllowWith([WEB]);
        eq(locked(), CONFIRM_LOCK, 'Haken nötig');
        stateMsg([task(A, 'Erste', [run(R1, { state: 'toolDenied' })], { claudeChangedAt: '2026-10-21T12:05:12+02:00', needsReview: true })]);
        eq([locked(), $('tk-a-lock').textContent], [['true', LOCK], ICONS.warn + ' ' + LOCK], '„bitte prüfen“ geht vor (R-F4)');
        tick('tk-a-confirm', true);
        tick('tk-a-auto', true);
        tick('tk-a-confirm', true);
        $('tk-a-apply').click();
        eq([locked(), count('task-allow')], [['true', LOCK], 0], 'der Haken hebt „bitte prüfen“ nicht auf, auch nicht mit „Auto“');
        stateMsg([task(A, 'Erste', [run(R1, { state: 'toolDenied' })])]);
        eq([locked(), shown('tk-a-lock')], [FREE, false], 'Vermerk weg, Haken gesetzt: frei');
        tick('tk-a-confirm', false);
        eq([locked(), $('tk-a-lock').textContent], [CONFIRM_LOCK, ICONS.warn + ' ' + R.allow.confirmLock], 'ohne Haken wieder allow.confirmLock');
        tick('tk-a-confirm', true);
        $('tk-a-apply').click();
        eq(last('task-allow'), { type: 'task-allow', taskId: A, rules: ['WebFetch'], runId: R1, approval: 'auto' }, 'gesendet');
        """);

    // ---------- die drei fehlenden Absicherungen ----------

    [Fact]   // task-rule-check fragt höchstens 100 Regeln (der Host verwirft sonst die ganze Nachricht), je Text einmal, gewählte zuerst
    public void Regelpruefung_fragt_hoechstens_100_Regeln() => Check(AllowRig + ConfirmRig + """
        openAllowWith([NPM_NARROW]);
        for (let i = 1; i <= 105; i += 1) {
          $('tk-a-add').click();
          type('tk-a-rule-' + i, `WebFetch(domain:d${i}.de)`);
        }
        advance(300);
        const rules = last('task-rule-check').rules;
        eq([rules.length, new Set(rules).size, rules.includes('Bash(npm *)')], [100, 100, false], 'genau 100 verschiedene, die schon bekannte Regel nicht');
        onlyAllowed();
        """);

    [Fact]   // Wechsel auf eine andere Aufgabe beim Warten: die späte Antwort der alten Aufgabe sendet und verfälscht nichts
    public void Aufgabenwechsel_beim_Warten_sendet_nichts() => Check(AllowRig + ConfirmRig + """
        openAllowWith([NPM_NARROW]);
        $('tk-a-add').click();
        type('tk-a-rule-1', 'Edit');
        ctrlEnter($('tk-a-rule-1'));
        eq([count('task-rule-check'), count('task-allow')], [1, 0], 'wartet');
        press($('tk-a-rule-1'), 'Escape');
        $('tk-f-discard-yes').click();
        stateMsg([task(A, 'Erste', [run(R1, { state: 'toolDenied' })]), task(B, 'Zweite', [run(R1, { state: 'toolDenied' })])]);
        rowEl(`r:${B}:${R1}`).click();
        detailMsg(B, R1, { state: 'toolDenied', denials: [NPM_NARROW] });
        buttonIn(detailEl, 'Erlauben und erneut starten …').click();
        answer([narrow('Bash(npm *)'), { rule: 'Edit', codes: ['broadFiles'], broad: true }]);
        eq([count('task-allow'), shown('tk-a-confirm-row'), locked(), $('tk-a-notice').hidden], [0, false, FREE, true], 'nichts gesendet, kein Warten, kein Haken der anderen Aufgabe');
        $('tk-a-apply').click();
        eq(last('task-allow'), { type: 'task-allow', taskId: B, rules: ['Bash(npm *)'], runId: R1 }, 'erst der Klick sendet, für die neue Aufgabe');
        """);

    [Fact]   // task-rule-hints bei Sperre „bitte prüfen“: auch die Antwort, auf die ein Übernehmen wartete, sendet nichts
    public void Antwort_der_Hinweise_bei_Sperre_bitte_pruefen_sendet_nichts() => Check(AllowRig + ConfirmRig + """
        const LOCK = 'Erst „Auftrag prüfen …“ – Claude hat den Auftrag geändert.';
        openAllowWith([NPM_NARROW]);
        $('tk-a-add').click();
        type('tk-a-rule-1', 'Edit');
        ctrlEnter($('tk-a-rule-1'));
        eq(count('task-allow'), 0, 'wartet auf die Hinweise');
        stateMsg([task(A, 'Erste', [run(R1, { state: 'toolDenied' })], { claudeChangedAt: '2026-10-21T12:05:12+02:00', needsReview: true })]);
        answer([narrow('Bash(npm *)'), narrow('Edit')]);
        eq([count('task-allow'), locked()], [0, ['true', LOCK]], 'die Antwort sendet nicht: „bitte prüfen“ sperrt');
        $('tk-a-apply').click();
        eq(count('task-allow'), 0, 'auch der Klick nicht');
        onlyAllowed();
        """);

    // ---------- Regelhinweise im Formular ----------
    // Die Hinweise sperren nie: Speichern, Strg+Enter und task-save bleiben wie 1.4.0.

    private const string RulesRig = """
        const R = taskRulesTexts;
        const listEl = () => $('tk-f-allowedTools-hints');
        const entries = () => (listEl().hidden ? [] : listEl().children.map(n => [n.dataset.tone, byClass(n, 'tk-frule__code')[0].textContent, n.textContent]));
        const answerRules = hints => host('task-rule-hints', { hints });
        const editWith = allowedTools => {
          openForm();
          stateMsg([task(A, 'Erste', [], { allowedTools, schedule: { kind: 'weekdays', interval: 1, times: ['08:00'], days: [1, 2, 3, 4, 5] } })]);
          editButton.click();
        };
        const checks = () => sent().filter(m => m.type === 'task-rule-check').map(m => m.rules);

        """;

    [Fact]
    public void Hinweise_je_Regel_im_Formular() => Check(RulesRig + """
        editWith(['Read(*)', 'Bash(npm *)']);
        eq(last('task-rule-check'), { type: 'task-rule-check', rules: ['Read(*)', 'Bash(npm *)'] }, 'beim Öffnen sofort, alle gültigen Zeilen');
        eq([count('task-rule-check'), entries(), listEl().getAttribute('aria-label')], [1, [], R.form.hintsLabel], 'vor der Antwort keine Hinweise, Liste benannt');
        eq(describedBy('tk-f-allowedTools').includes('tk-f-allowedTools-hints'), false, 'leer: nicht in aria-describedby');
        host('task-rule-hints', {});
        host('task-rule-hints', { hints: 'kaputt' });
        answerRules([{ rule: 'Read(*)', codes: ['workdirOnly'], broad: false }, { rule: 'Bash(npm *)', codes: [], broad: false }]);
        eq(entries(), [['info', 'Read(*)', ICONS.info + ' Read(*) ' + R.hints.workdirOnly]], 'genau ein Eintrag: Regel mit Code, Regel in code');
        eq(describedBy('tk-f-allowedTools').slice(-1), ['tk-f-allowedTools-hints'], 'aria-describedby nennt die Liste');
        type('tk-f-allowedTools', 'Read(*)\nBash(npm *)\nBash');
        advance(299);
        eq(count('task-rule-check'), 1, 'entprellt');
        advance(1);
        eq(last('task-rule-check'), { type: 'task-rule-check', rules: ['Read(*)', 'Bash(npm *)', 'Bash'] }, 'nach 300 ms neue Anfrage');
        answerRules([{ rule: 'Read(*)', codes: ['workdirOnly'], broad: false }, { rule: 'Bash(npm *)', codes: [], broad: false },
          { rule: 'Bash', codes: ['broadShell'], broad: true }]);
        eq(entries().map(e => [e[0], e[1]]), [['info', 'Read(*)'], ['warn', 'Bash']], 'breite Regel mit Symbol warn');
        eq(entries()[1][2], ICONS.warn + ' Bash ' + R.hints.broadShell, 'Satz zum Code');
        eq($('tk-f-save').getAttribute('aria-disabled'), null, 'Speichern nie gesperrt');
        ctrlEnter($('tk-f-name'));
        eq(last('task-save').task.allowedTools, ['Read(*)', 'Bash(npm *)', 'Bash'], 'Strg+Enter speichert wie heute');
        onlyAllowed();
        noLogs();
        """);

    [Fact]
    public void Nur_die_letzte_Antwort_zaehlt() => Check(RulesRig + """
        editWith(['Read(*)']);
        type('tk-f-allowedTools', 'Read(*)\nBash');
        advance(300);
        eq(checks(), [['Read(*)'], ['Read(*)', 'Bash']], 'zwei Anfragen');
        answerRules([{ rule: 'Read(*)', codes: ['workdirOnly'], broad: false }]);
        eq(entries(), [], 'die erste Antwort kommt nach der zweiten Anfrage: noch keine Hinweise');
        answerRules([{ rule: 'Read(*)', codes: ['workdirOnly'], broad: false }, { rule: 'Bash', codes: ['broadShell'], broad: true }]);
        eq(entries().map(e => e[1]), ['Read(*)', 'Bash'], 'erst mit der Antwort auf die letzte');
        """);

    [Fact]
    public void Ohne_Regeln_keine_Anfrage() => Check(RulesRig + """
        editWith([]);
        eq([count('task-rule-check'), entries()], [0, []], 'Aufgabe ohne Regeln: keine Anfrage');
        type('tk-f-allowedTools', '\n  \n');
        advance(300);
        type('tk-f-allowedTools', 'a,b\n-x\nRead Bash');
        advance(300);
        eq(count('task-rule-check'), 0, 'leere und ungültige Zeilen: keine Anfrage (der Host verwürfe alles)');
        type('tk-f-allowedTools', 'Read(*)\n\n  Read(*)  \nBash\n-x');
        advance(300);
        eq(checks(), [['Read(*)', 'Bash']], 'getrimmt, je Regel einmal, nur gültige');
        type('tk-f-allowedTools', '');
        advance(300);
        eq([count('task-rule-check'), entries()], [1, []], 'wieder leer: keine neue Anfrage');
        """);

    [Fact]
    public void Neue_Aufgabe_ohne_Regeln_keine_Anfrage() => Check(RulesRig + """
        openForm();
        stateMsg([task(A, 'Erste', [], {})]);
        newButton.click();
        advance(500);
        eq([count('task-rule-check'), entries()], [0, []], 'neue Aufgabe: keine Anfrage, keine Hinweise');
        press($('tk-f-name'), 'Escape');
        eq(formEl.hidden, true, 'schließt ohne Rückfrage');
        editButton.click();
        eq(count('task-rule-check'), 0, 'auch eine Aufgabe ohne Regeln fragt nicht');
        """);

    [Fact]
    public void Hinweise_im_Formular_enden_mit_dem_Schliessen_und_teilen_den_Speicher() => Check(RulesRig + """
        editWith(['Bash']);
        type('tk-f-allowedTools', 'Bash\nEdit');
        press($('tk-f-name'), 'Escape');
        $('tk-f-discard-yes').click();
        advance(1000);
        eq(count('task-rule-check'), 1, 'der entprellte Aufruf nach dem Schließen entfällt');
        answerRules([{ rule: 'Bash', codes: ['broadShell'], broad: true }]);
        eq(formEl.hidden, true, 'späte Antwort bei geschlossenem Bereich: nichts');
        editButton.click();
        eq(last('task-rule-check'), { type: 'task-rule-check', rules: ['Bash'] }, 'neues Öffnen fragt neu (Zwischenspeicher je Formular)');
        eq(entries(), [], 'ohne Antwort keine Hinweise aus der alten Sitzung');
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
