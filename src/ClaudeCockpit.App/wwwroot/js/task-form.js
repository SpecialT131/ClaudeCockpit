// task-form.js – Formular des Fensters „Aufgaben“ und „Erlauben und erneut starten“
// Stand: 2026-11-30

import { el, onPress, setText, setAttr, dropAttr, setHidden, setData, scrollWithin } from './dom.js';
import { windowKeyAction } from './cockpit-keys.js';
import { icon } from './icons.js';
import {
  APPROVAL_CHOICES, SCHEDULE_KINDS, WEEKDAY_CHOICES, daysShortcut, draftFromTask, draftKey, emptyDraft, inheritedFor, intervalOf,
  kindFields, previewView, rulesFromDenials, scheduleCheck, scheduleFromFields, switchKind, taskFromDraft, todayText, validateLocal,
  validateRule, valueSuggestions,
} from './task-form-model.js';

/** Wartezeit nach der letzten Eingabe am Takt, bevor die Vorschau angefragt wird (ms). */
export const FORM_PREVIEW_DELAY_MS = 300;

/** So lange wartet „Speichert …“ auf task-saved bzw. task-save-errors (ms). */
export const FORM_SAVE_TIMEOUT_MS = 10000;

const FIELD_ORDER = ['name', 'prompt', 'folder', 'schedule', 'model', 'effort', 'approval', 'allowedTools', 'maxBudgetUsd', 'maxMinutes',
  'toastOnDone', 'active'];
const INTERACTIVE = new Set(['BUTTON', 'INPUT', 'TEXTAREA', 'SELECT', 'OPTION', 'LABEL', 'A', 'SUMMARY']);
const PREFILL_NOTE = 'Claude führt die Planung in dieser Sitzung weiter aus, bis du sie dort beendest (z. B. ‚beende den Loop‘) – sonst läuft beides.';
const PREFILL_WAITING = 'Ein Vorschlag von Claude wartet („Als Aufgabe behalten“) – er öffnet sich, sobald du dieses Formular speicherst oder abbrichst.';
const NO_ANSWER = 'Keine Antwort vom Cockpit – bitte erneut speichern.';
const REVIEW_LOCK = 'Erst prüfen und aktivieren – Claude hat den Auftrag geändert.';
const NO_RULE ='Keine Regel gewählt – setze bei mindestens einer Regel den Haken „übernehmen“.';
const INHERITED_NO_FOLDER = 'bei dir: unbekannt, bis ein Ordner eingetragen ist';
const INHERITED_LATER = 'was bei dir gilt, zeigt die Aufgabe nach dem Speichern';

const PROMPT_HINT = 'Text an Claude wie eine Eingabe im Terminal (auch /skill-name); mindestens zwei Wörter, höchstens 8000 Zeichen.';

/** Vier Gruppen der Felder: so steht das Formular im Fenster und in der Zentrale. */
export const FORM_GROUPS = Object.freeze([
  Object.freeze({ title: 'Aufgabe', fields: Object.freeze(['name', 'prompt', 'folder']) }),
  Object.freeze({ title: 'Takt', fields: Object.freeze(['schedule']) }),
  Object.freeze({ title: 'Claude', fields: Object.freeze(['model', 'effort', 'approval', 'allowedTools']) }),
  Object.freeze({ title: 'Grenzen und Meldungen', fields: Object.freeze(['maxBudgetUsd', 'maxMinutes', 'toastOnDone', 'active']) }),
]);

const str = v => (typeof v === 'string' ? v : '');

/** Satz über den Regeln von „Erlauben …“ im Fenster (texts.allowIntro ersetzt ihn). */
const ALLOW_INTRO = 'Claude hat diese Werkzeuge abgelehnt. Prüfe die vorgeschlagenen Regeln und passe sie an – '
  + 'erst „Übernehmen und erneut starten“ trägt die gewählten bei „Erlaubte Werkzeuge“ der Aufgabe ein und reiht einen neuen Lauf ein.';
const textOr = (value, fallback) => (typeof value === 'string' && value !== '' ? value : fallback);

/** Aussehen und Wortlaut: Standard = das Fenster „Aufgaben“. */
function lookOf(look) {
  const l = look && typeof look === 'object' ? look : {};
  const keys = l.keysText && typeof l.keysText === 'object' ? l.keysText : { save: l.keysText };
  const words = l.texts && typeof l.texts === 'object' ? l.texts : {};
  return {
    prefix: textOr(l.classPrefix, 'tk-'),
    button: textOr(l.buttonClass, 'button'),
    chip: textOr(l.chipClass, 'button'), // Chips der Vorschläge
    textButton: textOr(l.textButtonClass, 'button'), // „werktags“, „Weitere Regel“ (Zentrale wb-linkbtn)
    confirmClass: textOr(l.confirmClass, ''),
    keysSave: textOr(keys.save, 'Strg+Enter speichert · Esc bricht ab'),
    keysAllow: textOr(keys.allow, 'Strg+Enter übernimmt · Esc bricht ab'),
    lineHint: textOr(l.lineHint, 'Enter beginnt eine neue Zeile.'),
    reviewLock: textOr(l.reviewLock, REVIEW_LOCK),
    editTitle: name => `Aufgabe „${name}“ bearbeiten`,
    addRule: textOr(words.addRule, 'Weitere Regel'),
    folderLabel: textOr(words.folderLabel, 'Ordner anderer Aufgaben:'), // Vorsatz der Ordner-Chips
    ruleFrom: typeof words.ruleFrom === 'function' ? words.ruleFrom : null,
    selectIcon: l.selectIcon === true, // Fenster „Aufgaben“: ein Pfeil hinter den zwei Auswahlfeldern
    allowIntro: textOr(words.allowIntro, ALLOW_INTRO), // Satz über den Regeln von „Erlauben …“
  };
}

/**
 * @param {{ send: Function, on: Function, doc?: Document, container: HTMLElement, notice?: Function, state?: Function,
 *   selectTask?: Function, focusHome?: Function, now?: () => number, inline?: boolean, inertTargets?: () => Element[],
 *   look?: object, folderChips?: (state: object) => { label: string, folder: string }[] }} api
 */
export function createTaskForm(api) {
  const doc = api.doc ?? document;
  const container = api.container;
  const send = (type, fields) => api.send(type, fields);
  const now = typeof api.now === 'function' ? api.now : () => Date.now();
  const today = () => todayText(now());
  const notice = text => { if (typeof api.notice === 'function') api.notice(text); };
  const tasksOf = () => {
    const state = typeof api.state === 'function' ? api.state() : null;
    return state && Array.isArray(state.tasks) ? state.tasks : [];
  };
  const stateOf = () => (typeof api.state === 'function' ? api.state() : null) || {};
  const cockpitFolderOf = () => (typeof stateOf().cockpitFolder === 'string' ? stateOf().cockpitFolder : '');
  const suggestionsOf = () => {
    const s = stateOf().suggestions;
    return { models: s && Array.isArray(s.models) ? s.models : [], efforts: s && Array.isArray(s.efforts) ? s.efforts : [] };
  };

  // Optionen; ohne sie das Formular wie im Fenster „Aufgaben“, in der Gestaltung der Zentrale.
  const look = lookOf(api.look);
  const inline = api.inline === true; // Fläche im Bereich statt Dialog über der Seite
  /** Klassen: „tk-…“ mit dem Präfix von look, „button“ und „button--primary“ mit look.buttonClass. */
  const cx = names => String(names).split(' ').filter(Boolean).map(name => {
    if (name === 'button') return look.button;
    if (name === 'button--primary') return `${look.button}--primary`;
    return name.startsWith('tk-') ? `${look.prefix}${name.slice(3)}` : name;
  }).join(' ');
  /** Symbol der Hinweise und Fehler: span.wb-icon mit aria-hidden aus icon(). */
  const symbol = name => icon(name);
  const toneSymbol = tone => (tone === 'info' ? 'info' : tone === 'error' ? 'error' : 'warn');
  /** look.selectIcon: die Auswahl in span.tk-fselect-wrap, dahinter der Pfeil (nur Fenster „Aufgaben“; sonst die Auswahl selbst). */
  const selectBox = select => (look.selectIcon
    ? el('span', { className: cx('tk-fselect-wrap') }, select, icon('chevronDown', { size: 'small' }))
    : select);

  let mode = null; // 'form' | 'allow' | null
  let formSeq = 0;
  let currentId = null;
  let initialKey = '';
  let returnTo = null;
  let lastFocused = null;
  let pendingPrefill = null;
  // Gesendete, noch unbeantwortete Speichern-Aufträge, ältester zuerst (der Host antwortet je Auftrag genau einmal und in
  // Folge); jeder trägt Namen und Nummer des Formulars, das ihn gesendet hat.
  const saves = []; // [{ name, form }]
  let saveBusy = false;
  let saveTimer = null;
  let previewTimer = null;
  let previewSent = 0;
  let previewGot = 0;
  let previewWant = -1;
  let previewKind = null;
  let previewWait = null;
  let previewFolder = '';
  let previewInherited = null; // { folder, text } aus task-preview-result
  let inerted = [];
  let allowTask = null;
  let allowRows = [];
  let allowInitial = '';
  let allowLocked = false; // „bitte prüfen“ sperrt das offene „Erlauben …“
  let discardReturn = null;
  let scheduleMarked = []; // Steuerelemente des Takts mit Fehler (markSchedule)

  // ---------- Bausteine ----------

  const slots = new Map(); // Feld → { controls, errorEl, wrap, inside }
  const baseDescribedBy = new Map(); // Steuerelement → Ids der Hinweise

  function button(text, id, primary = false) {
    return el('button', { className: cx(primary ? 'button button--primary' : 'button'), text, attrs: { type: 'button', id } });
  }

  function hint(id, text, tone = null) {
    return el('p', { className: cx('tk-ffield__hint'), attrs: { id }, dataset: tone ? { tone } : undefined },
      tone === 'warn' ? symbol('warn') : null, tone === 'warn' ? ' ' : null, text);
  }

  function errorSlot(id) {
    const node = el('p', { className: cx('tk-ffield__error'), attrs: { id } });
    node.hidden = true;
    return node;
  }

  function describe(control, withError, errorId) {
    const ids = [...(baseDescribedBy.get(control) ?? [])];
    if (withError && errorId) {
      ids.unshift(errorId); // der Fehler zuerst, wie er unter dem Feld steht
    }
    if (ids.length > 0) setAttr(control, 'aria-describedby', ids.join(' '));
    else dropAttr(control, 'aria-describedby');
  }

  function register(key, controls, errorEl, wrap, { inside = false } = {}) {
    slots.set(key, { controls, errorEl, wrap, inside });
    for (const control of controls) describe(control, false, errorEl.id);
  }

  function label(text, id, forId) {
    return el('label', { className: cx('tk-ffield__label'), text, attrs: id ? { id, for: forId } : { for: forId } });
  }

  function input(id, { type = 'text', mono = false, inputmode = null, spellcheck = false, cls = '' } = {}) {
    const attrs = { id, type, autocomplete: 'off' };
    if (!spellcheck) attrs.spellcheck = 'false';
    if (inputmode) attrs.inputmode = inputmode;
    return el('input', { className: cx(`tk-finput${mono ? ' tk-finput--mono' : ''}${cls ? ` ${cls}` : ''}`), attrs });
  }

  /** Feld mit Beschriftung, Steuerelement, Hinweisen, Zusatz (Vorschläge) und Platz für den Fehler. */
  function field(key, labelText, control, { hints = [], extra = [], wide = false } = {}) {
    const id = control.getAttribute('id');
    const hintEls = hints.map((h, i) => hint(`${id}-hint${i === 0 ? '' : i + 1}`, h.text, h.tone ?? null));
    baseDescribedBy.set(control, hintEls.map(h => h.getAttribute('id')));
    const errorEl = errorSlot(`${id}-error`);
    const wrap = el('div', { className: cx(`tk-ffield${wide ? ' tk-ffield--wide' : ''}`), dataset: { field: key } },
      label(labelText, null, id), control, errorEl, ...hintEls, ...extra);
    register(key, [control], errorEl, wrap);
    return wrap;
  }

  function checkField(key, labelText, hintText) {
    const id = `tk-f-${key}`;
    const box = el('input', { attrs: { type: 'checkbox', id } });
    const hintEl = hint(`${id}-hint`, hintText);
    baseDescribedBy.set(box, [`${id}-hint`]);
    const errorEl = errorSlot(`${id}-error`);
    const wrap = el('div', { className: cx('tk-ffield tk-ffield--check'), dataset: { field: key } },
      el('label', { className: cx('tk-fcheck'), attrs: { for: id } }, box, el('span', { text: labelText })), errorEl, hintEl);
    register(key, [box], errorEl, wrap);
    return { wrap, box };
  }

  function chipsBox(id) {
    const box = el('div', { className: cx('tk-fchips'), attrs: { id } });
    box.hidden = true;
    return box;
  }

  // ---------- Formular ----------

  const formTitle = el('h2', { className: cx('tk-fhead__title'), attrs: { id: 'tk-f-title' } });
  const formNotice = el('p', { className: cx('tk-fnotice'), attrs: { id: 'tk-f-notice', role: 'alert' } });
  formNotice.hidden = true;
  const formIntro = el('p', { className: cx('tk-fintro'), attrs: { id: 'tk-f-intro' } });
  formIntro.hidden = true;

  const nameInput = input('tk-f-name', { spellcheck: true });
  const promptInput = el('textarea', { className: cx('tk-ftext'), attrs: { id: 'tk-f-prompt', rows: '6' } });
  const folderInput = input('tk-f-folder', { mono: true });
  const folderChips = chipsBox('tk-f-folder-chips');
  const modelInput = input('tk-f-model', { mono: true });
  const modelChips = chipsBox('tk-f-model-chips');
  const effortInput = input('tk-f-effort', { mono: true });
  const effortChips = chipsBox('tk-f-effort-chips');
  const toolsInput = el('textarea', { className: cx('tk-ftext tk-ftext--mono'), attrs: { id: 'tk-f-allowedTools', rows: '3', spellcheck: 'false' } });
  const budgetInput = input('tk-f-maxBudgetUsd', { inputmode: 'decimal', cls: 'tk-finput--short' });
  const minutesInput = input('tk-f-maxMinutes', { inputmode: 'numeric', cls: 'tk-finput--short' });

  // Takt: Art, dann nur die Felder der Art; darunter die Vorschau, die auch Fehler des Takts zeigt.
  const kindSelect = el('select', { className: cx('tk-fselect'), attrs: { id: 'tk-f-kind' } },
    ...SCHEDULE_KINDS.map(kind => el('option', { text: kind.label, attrs: { value: kind.value } })));
  const intervalLabel = label('', 'tk-f-interval-label', 'tk-f-interval');
  const intervalInput = input('tk-f-interval', { inputmode: 'numeric', cls: 'tk-finput--short' });
  const startTimeInput = input('tk-f-startTime', { type: 'time' });
  const timesInput = input('tk-f-times', { mono: true });
  const dayOfMonthSelect = el('select', { className: cx('tk-fselect'), attrs: { id: 'tk-f-dayOfMonth' } },
    ...Array.from({ length: 31 }, (_, i) => el('option', { text: `${i + 1}.`, attrs: { value: String(i + 1) } })),
    el('option', { text: 'letzter Tag', attrs: { value: 'last' } }));
  const startDateLabel = label('', 'tk-f-startDate-label', 'tk-f-startDate');
  const startDateInput = input('tk-f-startDate', { type: 'date' });
  const onceDateInput = input('tk-f-onceDate', { type: 'date' });
  const onceTimeInput = input('tk-f-onceTime', { type: 'time' });
  const cronInput = input('tk-f-cron', { mono: true });
  const dayBoxes = new Map();
  const workdaysButton = el('button', { className: `${look.textButton} ${cx('tk-fsmall')}`, text: 'werktags', attrs: { type: 'button', id: 'tk-f-workdays',
    title: 'Montag bis Freitag wählen' } });

  const sub = (uses, ...children) => el('div', { className: cx('tk-ffield tk-ffield--sub'), dataset: { uses } }, ...children);
  const subHint = (id, text, control) => {
    baseDescribedBy.set(control, [id]);
    describe(control, false, null);
    return hint(id, text);
  };
  const subs = [
    { name: 'interval', wrap: sub('interval', intervalLabel, intervalInput) },
    { name: 'startTime', wrap: sub('startTime', label('ab Uhrzeit', null, 'tk-f-startTime'), startTimeInput) },
    { name: 'times', wrap: sub('times', label('Uhrzeit(en)', null, 'tk-f-times'), timesInput,
      subHint('tk-f-times-hint', 'eine oder mehrere, z. B. 09:00 oder 09:00, 15:00', timesInput)) },
    { name: 'dayOfMonth', wrap: sub('dayOfMonth', label('Tag im Monat', null, 'tk-f-dayOfMonth'), selectBox(dayOfMonthSelect),
      subHint('tk-f-dayOfMonth-hint', 'Fehlt der Tag in einem Monat, gilt der letzte.', dayOfMonthSelect)) },
    { name: 'startDate', wrap: sub('startDate', startDateLabel, startDateInput) },
    { name: 'onceDate', wrap: sub('onceDate', label('Datum', null, 'tk-f-onceDate'), onceDateInput) },
    { name: 'onceTime', wrap: sub('onceTime', label('Uhrzeit', null, 'tk-f-onceTime'), onceTimeInput) },
    { name: 'cron', wrap: sub('cron', label('Cron-Ausdruck', null, 'tk-f-cron'), cronInput,
      subHint('tk-f-cron-hint', '5 Felder: Minute Stunde Tag Monat Wochentag (0 und 7 = Sonntag), z. B. 0 15 * * 1-5; zwischen zwei Terminen mindestens 1 Stunde.', cronInput)) },
  ];
  const daysSet = el('fieldset', { className: cx('tk-fdays'), attrs: { id: 'tk-f-days' }, dataset: { uses: 'days' } },
    el('legend', { className: cx('tk-ffield__label'), text: 'Wochentage' }),
    ...WEEKDAY_CHOICES.map(day => {
      const box = el('input', { attrs: { type: 'checkbox', id: `tk-f-day-${day.value}`, 'aria-label': day.label } });
      dayBoxes.set(day.value, box);
      return el('label', { className: cx('tk-fday'), attrs: { for: `tk-f-day-${day.value}`, title: day.label } }, box, el('span', { text: day.short }));
    }),
    workdaysButton);
  subs.push({ name: 'days', wrap: daysSet });

  const previewDescribe = el('p', { className: cx('tk-fpreview__describe') });
  const previewNext = el('p', { className: cx('tk-fpreview__next') });
  const previewNote = el('p', { className: cx('tk-fpreview__note') });
  const scheduleError = errorSlot('tk-f-schedule-error');
  const previewEl = el('div', { className: cx('tk-fpreview'), attrs: { id: 'tk-f-preview', role: 'status', 'aria-live': 'polite' } },
    previewDescribe, previewNext, previewNote, scheduleError);
  baseDescribedBy.set(kindSelect, ['tk-f-preview']);
  const scheduleSet = el('fieldset', { className: cx('tk-ffield tk-ffield--wide tk-fsched'), attrs: { id: 'tk-f-schedule' }, dataset: { field: 'schedule' } },
    el('legend', { className: cx('tk-ffield__label'), text: 'Takt' }),
    el('div', { className: cx('tk-fsched__row') },
      el('div', { className: cx('tk-ffield tk-ffield--sub') }, label('Art', null, 'tk-f-kind'), selectBox(kindSelect)),
      ...subs.filter(s => s.name !== 'days').map(s => s.wrap)),
    daysSet,
    previewEl);
  register('schedule', [kindSelect], scheduleError, scheduleSet, { inside: true });

  // Freigabemodus: nur die vier Modi des Entwurfs, nie bypassPermissions.
  const approvalRadios = new Map();
  const inheritedEl = el('span', { className: cx('tk-fchoice__mode'), attrs: { id: 'tk-f-inherited' } });
  const approvalError = errorSlot('tk-f-approval-error');
  const approvalSet = el('fieldset', { className: cx('tk-ffield tk-ffield--wide tk-fchoices'), attrs: { id: 'tk-f-approval' }, dataset: { field: 'approval' } },
    el('legend', { className: cx('tk-ffield__label'), text: 'Freigabemodus' }),
    ...APPROVAL_CHOICES.map(choice => {
      const id = `tk-f-approval-${choice.value}`;
      const radio = el('input', { attrs: { type: 'radio', name: 'tk-f-approval', id, value: choice.value } });
      approvalRadios.set(choice.value, radio);
      baseDescribedBy.set(radio, [`${id}-hint`]);
      const desc = el('span', { className: cx('tk-fchoice__hint'), attrs: { id: `${id}-hint` } },
        choice.value === 'inherit' ? inheritedEl : null, choice.value === 'inherit' ? ' · ' : null, choice.hint);
      return el('label', { className: cx('tk-fchoice'), attrs: { for: id } }, radio,
        el('span', { className: cx('tk-fchoice__text') }, el('span', { className: cx('tk-fchoice__label'), text: choice.label }), desc));
    }),
    approvalError);
  register('approval', [...approvalRadios.values()], approvalError, approvalSet);

  const toast = checkField('toastOnDone', 'Toast auch bei „fertig“', 'Sonst meldet sich ein Lauf nur, wenn etwas nicht geklappt hat.');
  const active = checkField('active', 'Aktiv', 'Aus = pausiert: keine Läufe und kein Nachholen.');

  const saveButton = button('Speichern', 'tk-f-save', true);
  const cancelButton = button('Abbrechen', 'tk-f-cancel');
  // Die Felder in der Folge FIELD_ORDER, in den vier Gruppen von FORM_GROUPS.
  const wraps = {
    name: field('name', 'Name', nameInput, { wide: true }),
    prompt: field('prompt', 'Auftrag', promptInput, { wide: true, hints: [{ text: `${PROMPT_HINT} ${look.lineHint}` }] }),
    folder: field('folder', 'Ordner', folderInput, { wide: true, extra: [folderChips], hints: [
      { text: 'Läufe vertrauen diesem Ordner ohne Nachfrage.', tone: 'warn' },
      { text: 'Lokaler Pfad mit Laufwerksbuchstaben, z. B. C:\\Projekte\\Beispiel.' }] }),
    schedule: scheduleSet,
    model: field('model', 'Modell', modelInput, { extra: [modelChips], hints: [{ text: 'Leer = Claudes Standard; sonst ein Wert für --model.' }] }),
    effort: field('effort', 'Effort', effortInput, { extra: [effortChips], hints: [{ text: 'Leer = dein Standard; sonst ein Wert für --effort.' }] }),
    approval: approvalSet,
    allowedTools: field('allowedTools', 'Erlaubte Werkzeuge', toolsInput, { wide: true, hints: [{ text: 'Eine Regel je Zeile für --allowedTools, z. B. '
      + 'WebSearch, WebFetch(domain:example.com) oder Bash(git log *). Leer = nur, was keiner Freigabe bedarf oder in deinen '
      + 'Einstellungen erlaubt ist.' }] }),
    maxBudgetUsd: field('maxBudgetUsd', 'Höchstkosten je Lauf ($)', budgetInput, { hints: [{ text: 'Leer = keine Grenze; z. B. 1,50. Claude beendet '
      + 'den Lauf, wenn die Kosten den Betrag erreichen.' }] }),
    maxMinutes: field('maxMinutes', 'Höchstdauer (Minuten)', minutesInput, { hints: [{ text: '5–240; danach beendet das Cockpit den Lauf.' }] }),
    toastOnDone: toast.wrap,
    active: active.wrap,
  };

  /** Inhalt des Formulars: die Gruppen aus FORM_GROUPS (kein Feld geht verloren; Rest in einem Raster). */
  function formContent() {
    const placed = new Set();
    const groups = FORM_GROUPS.map((group, i) => {
      const keys = (Array.isArray(group.fields) ? group.fields : []).filter(key => FIELD_ORDER.includes(key) && !placed.has(key));
      for (const key of keys) placed.add(key);
      const titleId = `tk-f-group-${i}`;
      return el('div', { className: cx('tk-fgroup'), attrs: { role: 'group', 'aria-labelledby': titleId } },
        el('h3', { className: cx('tk-fgroup__title'), text: str(group.title), attrs: { id: titleId } }),
        el('div', { className: cx('tk-fgrid') }, ...keys.map(key => wraps[key])));
    });
    const rest = FIELD_ORDER.filter(key => !placed.has(key));
    return [formIntro, ...groups, rest.length > 0 ? el('div', { className: cx('tk-fgrid') }, ...rest.map(key => wraps[key])) : null];
  }

  /** Rolle der Flächen: Dialog über der Seite (Fenster) oder Fläche im Bereich. */
  const panelAttrs = (id, more) => ({ id, ...(inline ? { role: 'region' } : { role: 'dialog', 'aria-modal': 'true' }), ...more, tabindex: '-1' });

  const formBody = el('div', { className: cx('tk-fbody'), attrs: { id: 'tk-f-body' } }, ...formContent());
  const formPanel = el('div', { className: cx('tk-fpanel'), attrs: panelAttrs('tk-f-panel', { 'aria-labelledby': 'tk-f-title' }) },
    el('header', { className: cx('tk-fhead') }, formTitle, el('p', { className: cx('tk-fhead__keys'), text: look.keysSave })),
    formNotice,
    formBody,
    el('footer', { className: cx('tk-ffoot') }, cancelButton, saveButton));
  formPanel.hidden = true;

  // ---------- „Erlauben und erneut starten“ ----------

  const allowNotice = el('p', { className: cx('tk-fnotice'), attrs: { id: 'tk-a-notice', role: 'alert' } });
  allowNotice.hidden = true;
  // Eigener Platz für den Grund der Sperre: Er bleibt beim Tippen stehen und verdrängt keinen anderen Hinweis.
  const allowLockEl = el('p', { className: cx('tk-fnotice'), attrs: { id: 'tk-a-lock', role: 'alert' } });
  allowLockEl.hidden = true;
  const allowTaskEl = el('p', { className: cx('tk-fsub'), attrs: { id: 'tk-a-task' } });
  const allowRowsEl = el('ul', { className: cx('tk-arules'), attrs: { id: 'tk-a-rules', 'aria-label': 'Vorgeschlagene Regeln' } });
  const allowKnown = el('p', { className: cx('tk-ffield__hint'), attrs: { id: 'tk-a-known' } });
  const addButton = el('button', { className: `${look.textButton} ${cx('tk-fsmall')}`, text: look.addRule, attrs: { type: 'button', id: 'tk-a-add' } });
  const applyButton = button('Übernehmen und erneut starten', 'tk-a-apply', true);
  const allowCancel = button('Abbrechen', 'tk-a-cancel');
  const allowBody = el('div', { className: cx('tk-fbody') },
    el('div', { className: cx('tk-fgrid tk-fgrid--single') },
      allowTaskEl,
      el('p', { className: cx('tk-fintro'), text: look.allowIntro }),
      hint('tk-a-breadth', 'Ein Werkzeugname allein erlaubt das ganze Werkzeug; Bash(git *) erlaubt jeden Befehl, der mit git beginnt. '
        + 'Enger wird eine Regel mit mehr Text in der Klammer, z. B. Bash(git log *).', 'warn'),
      allowRowsEl,
      el('p', { className: cx('tk-inline') }, addButton),
      allowKnown));
  const allowPanel = el('div', { className: cx('tk-fpanel'), attrs: panelAttrs('tk-a-panel', { 'aria-labelledby': 'tk-a-title', 'aria-describedby': 'tk-a-task' }) },
    el('header', { className: cx('tk-fhead') }, el('h2', { className: cx('tk-fhead__title'), text: 'Erlauben und erneut starten', attrs: { id: 'tk-a-title' } }),
      el('p', { className: cx('tk-fhead__keys'), text: look.keysAllow })),
    allowLockEl,
    allowNotice,
    allowBody,
    el('footer', { className: cx('tk-ffoot') }, allowCancel, applyButton));
  allowPanel.hidden = true;

  // ---------- Rückfrage „Änderungen verwerfen?“ ----------

  const discardYes = button('Verwerfen', 'tk-f-discard-yes');
  const discardNo = button('Weiter bearbeiten', 'tk-f-discard-no', true);
  const discardEl = el('div', { className: cx('tk-fconfirm'), attrs: { id: 'tk-f-discard', role: 'alertdialog', 'aria-modal': 'true',
    'aria-labelledby': 'tk-f-discard-title', 'aria-describedby': 'tk-f-discard-text' } },
    el('div', { className: cx('tk-confirm__box') + (look.confirmClass ? ` ${look.confirmClass}` : '') }, // look.confirmClass: Glas der Zentrale
      el('h2', { className: cx('tk-confirm__title'), text: 'Änderungen verwerfen?', attrs: { id: 'tk-f-discard-title' } }),
      el('p', { className: cx('tk-confirm__text'), text: 'Deine Eingaben in diesem Formular gehen verloren.', attrs: { id: 'tk-f-discard-text' } }),
      el('div', { className: cx('tk-confirm__buttons') }, discardYes, discardNo)));
  discardEl.hidden = true;

  container.replaceChildren(formPanel, allowPanel, discardEl);

  // ---------- Fehler und Hinweise ----------

  function showError(key, message) {
    const slot = slots.get(key);
    if (!slot) return false;
    slot.errorEl.replaceChildren(symbol('error'), ` ${message}`);
    setHidden(slot.errorEl, false);
    for (const control of slot.controls) {
      setAttr(control, 'aria-invalid', 'true');
      describe(control, !slot.inside, slot.errorEl.getAttribute('id'));
    }
    return true;
  }

  /** Steuerelemente eines Felds des Takts (scheduleCheck.field). */
  function scheduleControlsOf(field) {
    switch (field) {
      case 'interval': return [intervalInput];
      case 'startTime': return [startTimeInput];
      case 'times': return [timesInput];
      case 'days': return [...dayBoxes.values()];
      case 'dayOfMonth': return [dayOfMonthSelect];
      case 'startDate': return [startDateInput];
      case 'onceDate': return [onceDateInput];
      case 'onceTime': return [onceTimeInput];
      case 'cron': return [cronInput];
      default: return [];
    }
  }

  function unmarkSchedule() {
    for (const control of scheduleMarked) {
      dropAttr(control, 'aria-invalid');
      describe(control, false, null);
    }
    scheduleMarked = [];
  }

  /** Fehler des Takts an seinem Feld markieren statt an der Art (der Satz steht in der Vorschau). */
  function markSchedule(field) {
    unmarkSchedule();
    const controls = scheduleControlsOf(field);
    if (controls.length === 0) return;
    dropAttr(kindSelect, 'aria-invalid');
    describe(kindSelect, false, null);
    for (const control of controls) {
      setAttr(control, 'aria-invalid', 'true');
      setAttr(control, 'aria-describedby', [...(baseDescribedBy.get(control) ?? []), 'tk-f-preview'].join(' '));
    }
    scheduleMarked = controls;
  }

  function clearError(key) {
    if (key === 'schedule') unmarkSchedule();
    const slot = slots.get(key);
    if (!slot || slot.errorEl.hidden) return;
    setHidden(slot.errorEl, true);
    slot.errorEl.replaceChildren();
    for (const control of slot.controls) {
      dropAttr(control, 'aria-invalid');
      describe(control, false, slot.errorEl.getAttribute('id'));
    }
  }

  function clearAllErrors() {
    for (const key of slots.keys()) clearError(key);
  }

  function showNotice(node, text, tone) {
    node.replaceChildren(symbol(toneSymbol(tone)), ` ${text}`);
    setData(node, 'tone', tone);
    setAttr(node, 'role', tone === 'info' ? 'status' : 'alert');
    setHidden(node, false);
  }

  function hideNotice(node) {
    setHidden(node, true);
    node.replaceChildren();
  }

  function focusNode(node) {
    if (node && typeof node.focus === 'function') node.focus({ preventScroll: true });
  }

  function focusField(key) {
    const slot = slots.get(key);
    if (!slot) return;
    let control = slot.controls[0];
    if (key === 'approval') control = slot.controls.find(c => c.checked === true) ?? control;
    if (key === 'schedule' && scheduleMarked.length > 0) control = scheduleMarked[0];
    scrollWithin(formBody, slot.wrap, { block: 'nearest' });
    focusNode(control);
  }

  /**
   * Fehler je Feld (lokal oder vom Host); „_“ und unbekannte Felder oben; Fokus auf das erste Feld mit Fehler.
   * scheduleField: Feld des Takts aus der lokalen Prüfung (scheduleCheck); ein Fehler des Hosts markiert die Art.
   */
  function showErrors(errors, scheduleField = null) {
    clearAllErrors();
    hideNotice(formNotice);
    const extra = [];
    for (const [key, message] of Object.entries(errors && typeof errors === 'object' ? errors : {})) {
      if (typeof message !== 'string' || message === '') continue;
      if (!showError(key, message)) extra.push(key === '_' ? message : `${key}: ${message}`);
    }
    if (scheduleField && !scheduleError.hidden) markSchedule(scheduleField);
    if (extra.length > 0) showNotice(formNotice, extra.join(' · '), 'error');
    const first = FIELD_ORDER.find(key => slots.has(key) && !slots.get(key).errorEl.hidden);
    if (first) focusField(first);
  }

  // ---------- Werte lesen und schreiben ----------

  function readSchedule() {
    return {
      kind: kindSelect.value,
      interval: intervalInput.value,
      times: timesInput.value,
      startTime: startTimeInput.value,
      startDate: startDateInput.value,
      days: WEEKDAY_CHOICES.filter(day => dayBoxes.get(day.value).checked === true).map(day => day.value),
      dayOfMonth: dayOfMonthSelect.value,
      onceDate: onceDateInput.value,
      onceTime: onceTimeInput.value,
      cron: cronInput.value,
    };
  }

  function checkedApproval() {
    for (const [value, radio] of approvalRadios) if (radio.checked === true) return value;
    return '';
  }

  function readDraft() {
    return {
      id: currentId,
      name: nameInput.value,
      prompt: promptInput.value,
      folder: folderInput.value,
      schedule: readSchedule(),
      model: modelInput.value,
      effort: effortInput.value,
      approval: checkedApproval(),
      allowedTools: toolsInput.value,
      maxBudgetUsd: budgetInput.value,
      maxMinutes: minutesInput.value,
      toastOnDone: toast.box.checked === true,
      active: active.box.checked === true,
    };
  }

  function updateKindView(kind) {
    const uses = kindFields(kind);
    for (const s of subs) setHidden(s.wrap, !uses.includes(s.name));
    const range = intervalOf(kind);
    setText(intervalLabel, range ? range.label : '');
    setText(startDateLabel, kind === 'everyHours' ? 'ab Datum (leer = heute)' : 'Startdatum (leer = heute)');
  }

  function writeSchedule(s) {
    kindSelect.value = s.kind;
    intervalInput.value = str(s.interval);
    timesInput.value = str(s.times);
    startTimeInput.value = str(s.startTime);
    startDateInput.value = str(s.startDate);
    const days = new Set(Array.isArray(s.days) ? s.days : []);
    for (const [value, box] of dayBoxes) box.checked = days.has(value);
    dayOfMonthSelect.value = str(s.dayOfMonth) || '1';
    onceDateInput.value = str(s.onceDate);
    onceTimeInput.value = str(s.onceTime);
    cronInput.value = str(s.cron);
    updateKindView(s.kind);
  }

  function writeDraft(d) {
    nameInput.value = d.name;
    promptInput.value = d.prompt;
    folderInput.value = d.folder;
    writeSchedule(d.schedule);
    modelInput.value = d.model;
    effortInput.value = d.effort;
    for (const [value, radio] of approvalRadios) radio.checked = value === d.approval;
    toolsInput.value = d.allowedTools;
    budgetInput.value = d.maxBudgetUsd;
    minutesInput.value = d.maxMinutes;
    toast.box.checked = d.toastOnDone === true;
    active.box.checked = d.active !== false;
  }

  function updateInherited() {
    const folder = folderInput.value.trim();
    const fromHost = previewInherited && previewInherited.folder === folder ? previewInherited.text : null;
    setText(inheritedEl, folder === '' ? INHERITED_NO_FOLDER : fromHost ?? inheritedFor(tasksOf(), folder) ?? INHERITED_LATER);
  }

  /**
   * Ordner-Vorschläge: api.folderChips(state) → [{ label, folder }] (Zentrale: Projekte des Bands, dann Ordner anderer
   * Aufgaben) ersetzt die Ordner anderer Aufgaben; ohne Ordner kein Chip, ohne Beschriftung der Ordner.
   */
  function folderOffer(tasks) {
    if (typeof api.folderChips !== 'function') return valueSuggestions(tasks, 'folder', 5);
    const offer = api.folderChips(stateOf());
    return (Array.isArray(offer) ? offer : [])
      .filter(item => item && typeof item.folder === 'string' && item.folder !== '')
      .map(item => ({ label: typeof item.label === 'string' && item.label !== '' ? item.label : item.folder, value: item.folder }));
  }

  const chipSets = new Map(); // Feld → { control, chips: [{ chip, value }] }
  const sameValue = (key, a, b) => {
    const norm = v => {
      const t = String(v ?? '').trim();
      return key === 'folder' ? t.replace(/\//g, '\\').replace(/\\+$/, '').toLowerCase() : t;
    };
    return norm(a) !== '' && norm(a) === norm(b);
  };

  /** aria-pressed der Chips eines Felds nach seinem Wert (beim Öffnen, Tippen und Übernehmen). */
  function markChips(key) {
    const set = chipSets.get(key);
    if (!set) return;
    for (const { chip, value } of set.chips) setAttr(chip, 'aria-pressed', String(sameValue(key, set.control.value, value)));
  }

  /** Vorschläge als Chips; values = Werte (Text) oder { label, value } (api.folderChips: Projektname, Ordner). */
  function fillChips(box, values, control, key, title) {
    const made = [];
    const nodes = values.map(item => {
      const value = typeof item === 'string' ? item : item.value;
      const shown = typeof item === 'string' ? item : item.label;
      const chip = el('button', { className: `${look.chip} ${cx('tk-fchip')}`, text: shown, attrs: { type: 'button', title: `„${value}“ übernehmen` } });
      onPress(chip, () => {
        control.value = value;
        fieldChanged(key);
        focusNode(control);
      });
      made.push({ chip, value });
      return chip;
    });
    box.replaceChildren(...(nodes.length > 0 ? [el('span', { className: cx('tk-fchips__label'), text: title }), ...nodes] : []));
    setHidden(box, nodes.length === 0);
    chipSets.set(key, { control, chips: made });
    markChips(key);
  }

  // ---------- Vorschau ----------

  /** Vorschau zeigen; field = Feld des Takts bei einem Fehler der lokalen Prüfung (sonst markiert der Fehler die Art). */
  function renderPreview(view, field = null) {
    const error = view && typeof view.error === 'string' && view.error !== '' ? view.error : null;
    const describeText = error ? '' : str(view && view.describe);
    const nextText = !error && view && Array.isArray(view.next) && view.next.length > 0 ? `Nächste Termine: ${view.next.join(' · ')}` : '';
    const noteText = !error && view ? str(view.note) : '';
    setText(previewDescribe, describeText);
    setHidden(previewDescribe, describeText === '');
    setText(previewNext, nextText);
    setHidden(previewNext, nextText === '');
    setText(previewNote, noteText);
    setHidden(previewNote, noteText === '');
    if (!error) {
      clearError('schedule');
      return;
    }
    unmarkSchedule();
    showError('schedule', error);
    if (field) markSchedule(field);
  }

  function runPreview() {
    previewTimer = null;
    if (mode !== 'form') return;
    const fields = readSchedule();
    const problem = scheduleCheck(fields);
    if (problem !== null) {
      previewWant = -1;
      renderPreview({ error: problem.text }, problem.field);
      return;
    }
    if (fields.kind === 'manual') {
      previewWant = -1;
      renderPreview(previewView({ next: [], describe: null, error: null }, now(), 'manual'));
      return;
    }
    previewSent += 1;
    previewWant = previewSent;
    previewKind = fields.kind;
    previewFolder = folderInput.value.trim();
    send('task-preview', { schedule: scheduleFromFields(fields, today()), folder: previewFolder });
    stopPreviewWait();
    previewWait = setTimeout(() => {
      previewWait = null;
      // Keine Antwort: Zähler zurücksetzen, sonst blieben alle späteren Antworten „zu alt“.
      previewSent = 0;
      previewGot = 0;
      previewWant = -1;
    }, FORM_SAVE_TIMEOUT_MS);
  }

  function stopPreviewWait() {
    if (previewWait !== null) clearTimeout(previewWait);
    previewWait = null;
  }

  function requestPreview(immediate) {
    if (previewTimer !== null) clearTimeout(previewTimer);
    previewTimer = null;
    if (immediate) runPreview();
    else previewTimer = setTimeout(runPreview, FORM_PREVIEW_DELAY_MS);
  }

  // ---------- Eingaben ----------

  function fieldChanged(key) {
    clearError(key);
    markChips(key);
    if (key === 'folder') {
      updateInherited();
      requestPreview(false); // die Antwort trägt den geerbten Modus dieses Ordners
    }
    if (key === 'schedule') requestPreview(false);
  }

  function edited(target) {
    const wrap = target && typeof target.closest === 'function' ? target.closest('[data-field]') : null;
    const key = wrap && wrap.dataset ? wrap.dataset.field : null;
    if (mode === 'form' && key) fieldChanged(key);
  }

  function kindChanged() {
    if (mode !== 'form') return;
    writeSchedule(switchKind(readSchedule(), kindSelect.value, today()));
    clearError('schedule');
    requestPreview(true);
  }

  formPanel.addEventListener('input', ev => { if (ev.target !== kindSelect) edited(ev.target); });
  formPanel.addEventListener('change', ev => {
    if (ev.target === kindSelect) kindChanged();
    else edited(ev.target);
  });
  onPress(workdaysButton, () => {
    const days = new Set(daysShortcut('werktags'));
    for (const [value, box] of dayBoxes) box.checked = days.has(value);
    fieldChanged('schedule');
  });

  // ---------- Speichern ----------

  function setBusy(on) {
    saveBusy = on;
    if (on) setAttr(saveButton, 'aria-disabled', 'true');
    else dropAttr(saveButton, 'aria-disabled');
    setText(saveButton, on ? 'Speichert …' : 'Speichern');
  }

  function stopSaveTimer() {
    if (saveTimer !== null) clearTimeout(saveTimer);
    saveTimer = null;
  }

  function submit() {
    if (mode !== 'form' || saveBusy) return;
    const draft = readDraft();
    const errors = validateLocal(draft);
    if (Object.keys(errors).length > 0) {
      const check = errors.schedule ? scheduleCheck(draft.schedule) : null;
      showErrors(errors, check ? check.field : null);
      return;
    }
    clearAllErrors();
    hideNotice(formNotice);
    const task = taskFromDraft(draft, today());
    saves.push({ name: task.name, form: formSeq });
    setBusy(true);
    send('task-save', { task });
    stopSaveTimer();
    saveTimer = setTimeout(() => {
      saveTimer = null;
      if (saves.length === 0) return;
      setBusy(false); // eine späte Antwort zählt noch (der Auftrag bleibt in saves)
      if (mode === 'form' && saves[saves.length - 1].form === formSeq) showNotice(formNotice, NO_ANSWER, 'warn');
    }, FORM_SAVE_TIMEOUT_MS);
  }

  /** Nimmt die Antwort auf den ältesten offenen Auftrag; ohne Auftrag null. */
  function takeSave() {
    const entry = saves.shift() ?? null;
    if (!entry) return null;
    if (saves.length === 0) {
      stopSaveTimer();
      setBusy(false);
    }
    return entry;
  }

  api.on('task-saved', message => {
    const entry = takeSave();
    if (!entry) return;
    const { name, form } = entry;
    if (mode === 'form' && form === formSeq) close({ refocus: false });
    if (message && typeof message.taskId === 'string' && message.taskId !== '' && typeof api.selectTask === 'function') api.selectTask(message.taskId);
    notice(`Aufgabe „${name}“ gespeichert.`);
  });

  api.on('task-save-errors', message => {
    const entry = takeSave();
    if (!entry) return;
    const { name, form } = entry;
    const errors = message && message.errors && typeof message.errors === 'object' ? message.errors : {};
    if (mode === 'form' && form === formSeq) {
      showErrors(errors);
      return;
    }
    const first = Object.values(errors).find(text => typeof text === 'string' && text !== '');
    notice(`Aufgabe „${name}“ nicht gespeichert${first ? `: ${first}` : '.'}`);
  });

  api.on('tasks-state', () => {
    if (mode === 'form') updateInherited(); // neuer Stand, neuer Text
    if (mode === 'allow') lockIfReview(); // „bitte prüfen“ kam oder ging bei offenem Formular
  });

  api.on('task-preview-result', message => {
    previewGot = Math.min(previewGot + 1, previewSent);
    if (mode !== 'form' || previewGot !== previewWant) return;
    stopPreviewWait();
    previewInherited = message && typeof message.inheritedMode === 'string' && message.inheritedMode !== ''
      ? { folder: previewFolder, text: message.inheritedMode } : null;
    updateInherited();
    renderPreview(previewView(message, now(), previewKind));
  });

  api.on('task-prefill', message => {
    if (!message || !message.task || typeof message.task !== 'object' || Array.isArray(message.task)) return;
    open({ mode: 'prefill', task: message.task, note: typeof message.note === 'string' ? message.note : null });
  });

  onPress(saveButton, () => submit());
  onPress(cancelButton, () => requestClose());

  // ---------- Erlauben und erneut starten ----------

  function clearRowError(row) {
    if (row.err.hidden) return;
    setHidden(row.err, true);
    row.err.replaceChildren();
    dropAttr(row.input, 'aria-invalid');
    setAttr(row.input, 'aria-describedby', row.from.getAttribute('id'));
  }

  function showRowError(row, message) {
    row.err.replaceChildren(symbol('error'), ` ${message}`);
    setHidden(row.err, false);
    setAttr(row.input, 'aria-invalid', 'true');
    setAttr(row.input, 'aria-describedby', `${row.from.getAttribute('id')} ${row.err.getAttribute('id')}`);
  }

  function addAllowRow(item) {
    const i = allowRows.length;
    const take = el('input', { attrs: { type: 'checkbox', id: `tk-a-take-${i}`, 'aria-label': `Regel ${i + 1} übernehmen` } });
    take.checked = item.take === true;
    const ruleInput = input(`tk-a-rule-${i}`, { mono: true });
    setAttr(ruleInput, 'aria-label', `Regel ${i + 1}`);
    ruleInput.value = item.rule;
    const fromText = look.ruleFrom && item.from.length > 0 ? str(look.ruleFrom(item)) // Zentrale: „aus: ‹Werkzeug›“
      : item.from.length > 0 ? `abgelehnt: ${item.from.join('; ')}${item.known ? ' · schon erlaubt' : ''}`
        : item.known ? 'schon erlaubt' : 'von dir ergänzt';
    const from = el('p', { className: cx('tk-arule__from'), text: fromText, attrs: { id: `tk-a-rule-${i}-from` } });
    const err = errorSlot(`tk-a-rule-${i}-error`);
    setAttr(ruleInput, 'aria-describedby', from.getAttribute('id'));
    const li = el('li', { className: cx('tk-arule') },
      el('label', { className: cx('tk-fcheck tk-arule__take'), attrs: { for: `tk-a-take-${i}` } }, take, el('span', { text: 'übernehmen' })),
      ruleInput, from, err);
    allowRowsEl.append(li);
    const row = { take, input: ruleInput, from, err, li };
    allowRows.push(row);
    return row;
  }

  /** Regel mit dem Fokus ins Bild rollen. */
  function focusRule(row) {
    scrollWithin(allowBody, row.li, { block: 'nearest' });
    focusNode(row.input);
  }

  const allowKey = () => JSON.stringify(allowRows.map(row => [row.take.checked === true, row.input.value]));

  /** Sperre des offenen „Erlauben …“ an- bzw. abschalten – nur beim Wechsel: Grund im eigenen Platz,
   * „Übernehmen und erneut starten“ aria-disabled mit dem Grund als Titel. */
  function setAllowLock(on) {
    if (allowLocked === on) return;
    allowLocked = on;
    if (on) {
      showNotice(allowLockEl, look.reviewLock, 'warn');
      setAttr(applyButton, 'aria-disabled', 'true');
      setAttr(applyButton, 'title', look.reviewLock);
    } else {
      hideNotice(allowLockEl);
      dropAttr(applyButton, 'aria-disabled');
      dropAttr(applyButton, 'title');
    }
  }

  // Trägt die Aufgabe inzwischen „bitte prüfen“, ist „Erlauben …“ gesperrt – nur der Grund bleibt;
  // geht der Vermerk (Fortsetzen, auch in einem anderen Cockpit), wird es wieder frei. Rückgabe: gesperrt?
  function lockIfReview() {
    if (mode !== 'allow' || !allowTask) return false;
    const task = tasksOf().find(t => t && t.id === allowTask.id);
    setAllowLock(!!task && task.needsReview === true);
    return allowLocked;
  }

  function submitAllow() {
    if (mode !== 'allow' || !allowTask) return;
    if (lockIfReview()) return;
    hideNotice(allowNotice);
    for (const row of allowRows) clearRowError(row);
    const chosen = allowRows.filter(row => row.take.checked === true && row.input.value.trim() !== '');
    if (chosen.length === 0) {
      showNotice(allowNotice, NO_RULE, 'warn');
      return;
    }
    let firstBad = null;
    for (const row of chosen) {
      const problem = validateRule(row.input.value.trim());
      if (problem === null) continue;
      showRowError(row, problem);
      firstBad = firstBad ?? row;
    }
    if (firstBad) {
      focusRule(firstBad);
      return;
    }
    const rules = [...new Set(chosen.map(row => row.input.value.trim()))];
    // Der Host hängt die gewählten Regeln an die schon erlaubten an und lässt höchstens 100 zu.
    const known = Array.isArray(allowTask.allowedTools) ? allowTask.allowedTools : [];
    if (new Set([...known, ...rules]).size > 100) {
      showNotice(allowNotice, 'Höchstens 100 Regeln.', 'warn');
      return;
    }
    const { id, name, runId } = allowTask;
    // mit dem Lauf, dessen Ablehnungen hier stehen – ohne ihn lehnt der Host bei „von Claude“ ab.
    send('task-allow', runId ? { taskId: id, rules, runId } : { taskId: id, rules });
    close();
    notice(`„Erlauben und erneut starten“ für „${name}“ angefordert.`);
  }

  allowPanel.addEventListener('input', ev => {
    const row = allowRows.find(r => r.input === ev.target || r.take === ev.target);
    if (row) clearRowError(row);
    hideNotice(allowNotice);
  });
  allowPanel.addEventListener('change', ev => {
    const row = allowRows.find(r => r.input === ev.target || r.take === ev.target);
    if (row) clearRowError(row);
  });
  onPress(addButton, () => focusRule(addAllowRow({ rule: '', from: [], known: false, take: true })));
  onPress(applyButton, () => submitAllow());
  onPress(allowCancel, () => requestClose());

  // ---------- Öffnen und Schließen ----------

  const activePanel = () => (mode === 'allow' ? allowPanel : formPanel);

  /**
   * Hintergrund sperren: die Geschwister des Platzes (Fenster) oder api.inertTargets() (Zentrale; zusätzlich gedimmt über
   * data-form-dim). Nie der Platz selbst oder ein Element, das ihn enthält; schon Gesperrtes bleibt beim Schließen gesperrt.
   */
  function setBackgroundInert(on) {
    if (!on) {
      for (const node of inerted) {
        dropAttr(node, 'inert');
        if (node.dataset && node.dataset.formDim !== undefined) delete node.dataset.formDim;
      }
      inerted = [];
      return;
    }
    const targets = typeof api.inertTargets === 'function';
    const parent = container.parentNode;
    const list = targets ? api.inertTargets() : parent && parent.children ? [...parent.children] : [];
    for (const node of Array.isArray(list) ? list : []) {
      if (!node || typeof node.setAttribute !== 'function') continue;
      if (node === container || node.contains(container) || node.hasAttribute('inert')) continue;
      setAttr(node, 'inert', '');
      if (targets) setData(node, 'formDim', 'true');
      inerted.push(node);
    }
  }

  function show(panel) {
    setHidden(formPanel, panel !== formPanel);
    setHidden(allowPanel, panel !== allowPanel);
    setHidden(discardEl, true);
    setHidden(container, false);
    setBackgroundInert(true);
    lastFocused = null;
  }

  function openForm(request) {
    const tasks = tasksOf();
    let draft;
    let title;
    let intro = '';
    if (request.mode === 'edit' && request.task && typeof request.task === 'object') {
      draft = draftFromTask(request.task);
      title = look.editTitle(str(request.task.name));
    } else if (request.mode === 'prefill' && request.task && typeof request.task === 'object') {
      draft = draftFromTask({ ...request.task, id: null });
      title = 'Neue Aufgabe aus Claudes Planung';
      intro = [PREFILL_NOTE, str(request.note)].filter(Boolean).join(' ');
    } else {
      // Ordner dieses Cockpits, leer in der Zentrale; request.folder (Zentrale: Ordner des Umfangs) geht vor.
      draft = emptyDraft(typeof request.folder === 'string' && request.folder !== '' ? request.folder : cockpitFolderOf());
      title = 'Neue Aufgabe';
    }
    formSeq += 1;
    currentId = draft.id;
    mode = 'form';
    setText(formTitle, title);
    setText(formIntro, intro);
    setHidden(formIntro, intro === '');
    clearAllErrors();
    hideNotice(formNotice);
    setBusy(false);
    fillChips(folderChips, folderOffer(tasks), folderInput, 'folder', look.folderLabel);
    const hostSuggestions = suggestionsOf();
    fillChips(modelChips, valueSuggestions(tasks, 'model', 20, hostSuggestions.models), modelInput, 'model', 'Vorschläge:');
    fillChips(effortChips, valueSuggestions(tasks, 'effort', 20, hostSuggestions.efforts), effortInput, 'effort', 'Vorschläge:');
    previewInherited = null;
    previewSent = 0;
    previewGot = 0;
    writeDraft(draft);
    for (const key of chipSets.keys()) markChips(key);
    updateInherited();
    initialKey = draftKey(readDraft());
    previewWant = -1;
    renderPreview({ describe: '', next: [], note: null });
    show(formPanel);
    formBody.scrollTop = 0;
    requestPreview(true);
    focusNode(nameInput);
  }

  function openAllow(task, detail) {
    if (!task || typeof task.id !== 'string') return;
    const existing = Array.isArray(task.allowedTools) ? task.allowedTools.filter(rule => typeof rule === 'string') : [];
    const items = rulesFromDenials(detail && detail.denials, existing);
    mode = 'allow';
    const runId = detail && typeof detail.runId === 'string' && detail.runId !== '' ? detail.runId : null;
    allowTask = { id: task.id, name: str(task.name), allowedTools: existing, runId };
    setText(allowTaskEl, `Aufgabe „${allowTask.name}“`);
    allowRowsEl.replaceChildren();
    allowRows = [];
    for (const item of items) addAllowRow(item);
    if (allowRows.length === 0) addAllowRow({ rule: '', from: [], known: false, take: true });
    setText(allowKnown, existing.length > 0 ? `Schon erlaubt: ${existing.join(', ')}` : '');
    setHidden(allowKnown, existing.length === 0);
    hideNotice(allowNotice);
    setAllowLock(false);
    lockIfReview();
    allowInitial = allowKey();
    show(allowPanel);
    focusNode(allowRows[0].input);
  }

  function open(request) {
    if (!request || typeof request !== 'object') return;
    if (mode !== null) {
      if (request.mode === 'prefill') {
        pendingPrefill = request;
        showNotice(mode === 'allow' ? allowNotice : formNotice, PREFILL_WAITING, 'info');
      }
      return;
    }
    // Eine offene Rückfrage der Seite (Löschen) schließt vorher, wie „Abbrechen“: Sie läge sonst als
    // toter Dialog über dem Formular, weil setBackgroundInert sie sperrt.
    if (typeof api.beforeOpen === 'function') api.beforeOpen();
    const focused = doc.activeElement;
    returnTo = focused && focused !== doc.body && !container.contains(focused) ? focused : null;
    if (request.mode === 'allow') openAllow(request.task, request.detail);
    else openForm(request);
  }

  function dirty() {
    if (mode === 'form') return draftKey(readDraft()) !== initialKey;
    if (mode === 'allow') return allowKey() !== allowInitial;
    return false;
  }

  function close({ refocus = true } = {}) {
    if (mode === null) return;
    mode = null;
    if (previewTimer !== null) clearTimeout(previewTimer);
    previewTimer = null;
    stopPreviewWait();
    previewWant = -1;
    allowTask = null;
    setHidden(discardEl, true);
    dropAttr(formPanel, 'inert');
    dropAttr(allowPanel, 'inert');
    setHidden(formPanel, true);
    setHidden(allowPanel, true);
    setHidden(container, true);
    setBackgroundInert(false);
    lastFocused = null;
    const back = returnTo;
    returnTo = null;
    if (pendingPrefill) {
      const next = pendingPrefill;
      pendingPrefill = null;
      open(next);
      returnTo = back;
      return;
    }
    // Zentrale: das Schließen melden, bevor der Fokus zurückgeht – der Bereich zeigt dann das Detail wieder,
    // sonst fände der Fokus seinen Auslöser (z. B. „Bearbeiten“) nicht. Ohne die Option unverändert.
    if (typeof api.onClosed === 'function') api.onClosed();
    if (!refocus) return;
    if (back && back.isConnected !== false && !container.contains(back) && typeof back.focus === 'function') {
      back.focus();
      if (doc.activeElement === back) return;
    }
    if (typeof api.focusHome === 'function') api.focusHome();
  }

  function requestClose() {
    if (mode === null) return;
    if (dirty()) openDiscard();
    else close();
  }

  function openDiscard() {
    if (!discardEl.hidden) return;
    discardReturn = doc.activeElement;
    setHidden(discardEl, false);
    setAttr(activePanel(), 'inert', '');
    focusNode(discardNo);
  }

  function closeDiscard(discardChanges) {
    if (discardEl.hidden) return;
    setHidden(discardEl, true);
    const panel = activePanel();
    dropAttr(panel, 'inert');
    const back = discardReturn;
    discardReturn = null;
    if (discardChanges) {
      close();
      return;
    }
    if (back && panel.contains(back)) focusNode(back);
    else focusNode(focusables(panel)[0]);
  }

  onPress(discardYes, () => closeDiscard(true));
  onPress(discardNo, () => closeDiscard(false));

  // ---------- Tasten und Fokusfalle ----------

  function hiddenOrInert(node) {
    return node.hidden === true || (typeof node.hasAttribute === 'function' && node.hasAttribute('inert'));
  }

  /** Fokussierbare Elemente in DOM-Folge (ohne verborgene und inerte Teilbäume). */
  function focusables(root) {
    const out = [];
    const walk = node => {
      for (const child of node.children ? [...node.children] : []) {
        if (hiddenOrInert(child)) continue;
        const tag = child.tagName;
        if ((tag === 'INPUT' && child.getAttribute('type') !== 'hidden') || tag === 'SELECT' || tag === 'TEXTAREA' || tag === 'BUTTON') {
          if (child.disabled !== true) out.push(child);
        } else if (child.getAttribute('tabindex') === '0') {
          out.push(child);
        }
        walk(child);
      }
    };
    walk(root);
    return out;
  }

  function trapTab(ev, root) {
    const list = focusables(root);
    if (list.length === 0) {
      ev.preventDefault();
      return;
    }
    const at = list.indexOf(doc.activeElement);
    if (ev.shiftKey && at <= 0) {
      ev.preventDefault();
      focusNode(list[list.length - 1]);
    } else if (!ev.shiftKey && (at < 0 || at === list.length - 1)) {
      ev.preventDefault();
      focusNode(list[0]);
    }
  }

  function panelKeys(panel, submitPanel) {
    panel.addEventListener('keydown', ev => {
      if (windowKeyAction(ev) === 'close') return; // Alt+F4: das Fenster schließt wie sonst
      ev.stopPropagation(); // keine Taste aus dem Formular erreicht die Seite
      if (mode === null || ev.isComposing) return;
      const bare = !ev.ctrlKey && !ev.altKey && !ev.metaKey;
      if (ev.key === 'Escape' && bare && !ev.shiftKey) {
        ev.preventDefault();
        if (!ev.repeat) requestClose();
        return;
      }
      if (ev.key === 'Enter' && ev.ctrlKey && !ev.altKey && !ev.metaKey && !ev.shiftKey) {
        ev.preventDefault();
        if (!ev.repeat) submitPanel();
        return;
      }
      if (ev.key === 'Tab' && bare) trapTab(ev, panel);
    });
  }

  panelKeys(formPanel, submit);
  panelKeys(allowPanel, submitAllow);

  discardEl.addEventListener('keydown', ev => {
    if (windowKeyAction(ev) === 'close') return;
    ev.stopPropagation();
    if (ev.isComposing) return;
    const bare = !ev.ctrlKey && !ev.altKey && !ev.metaKey;
    if (ev.key === 'Escape' && bare && !ev.shiftKey) {
      ev.preventDefault();
      if (!ev.repeat) closeDiscard(false);
      return;
    }
    if (ev.key === 'Tab' && bare) {
      ev.preventDefault();
      focusNode(doc.activeElement === discardYes ? discardNo : discardYes);
      return;
    }
    if (ev.key === 'Enter' && ev.ctrlKey) ev.preventDefault();
  });

  // Ein Druck neben Felder und Knöpfe nimmt den Fokus nicht aus dem Formular (sonst erreichte Esc es nicht mehr).
  for (const root of [formPanel, allowPanel, discardEl]) {
    root.addEventListener('mousedown', ev => {
      for (let node = ev.target; node && node !== root; node = node.parentNode) if (INTERACTIVE.has(node.tagName)) return;
      ev.preventDefault();
    });
  }

  // Fokus außerhalb kehrt zurück; Tasten bei Fokus außerhalb (z. B. auf body) bedienen das Formular.
  doc.addEventListener('focusin', ev => {
    if (mode === null) return;
    const root = discardEl.hidden ? activePanel() : discardEl;
    if (root.contains(ev.target)) {
      lastFocused = ev.target;
      return;
    }
    if (root === discardEl) focusNode(discardNo);
    else focusNode(lastFocused && root.contains(lastFocused) ? lastFocused : focusables(root)[0]);
  });

  doc.addEventListener('keydown', ev => {
    if (mode === null || ev.defaultPrevented || container.contains(ev.target)) return;
    if (windowKeyAction(ev) === 'close') return;
    if (ev.key === 'Escape' && !ev.ctrlKey && !ev.altKey && !ev.metaKey && !ev.shiftKey) {
      ev.preventDefault();
      if (!discardEl.hidden) closeDiscard(false);
      else requestClose();
      return;
    }
    if (ev.key === 'Tab' && !ev.ctrlKey && !ev.altKey && !ev.metaKey) {
      ev.preventDefault();
      const list = focusables(discardEl.hidden ? activePanel() : discardEl);
      focusNode(ev.shiftKey ? list[list.length - 1] : list[0]);
    }
  });

  return { open, isOpen: () => mode !== null };
}
