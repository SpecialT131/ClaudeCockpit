// markdown-dom.js – Markdown aus Agententexten als DOM über eine Positivliste
// Zweck: Texte der Agenten (Auftrag, Text-Schritte, Ergebnis) für die Detailansicht in Haupt- und Agentenseite
//        aufbereiten, ohne dass etwas aus dem Text Markup wird: markdown-it (Optionen wie die Vorschau,
//        MARKDOWN_OPTIONS aus markdown-render.js) liefert Tokens, dieses Modul baut daraus Knoten mit el() aus dom.js.
//        Anders als markdown-render.js (HTML-Text für den Sandbox-Rahmen) entsteht hier nie HTML-Text – die Hauptseite
//        hält die Bridge zu Claudes Terminal.
// Stand: 2026-11-17

import { el } from './dom.js';
import { pathKey, splitHref } from './file-kinds.js';
import { diffLineView } from './detail-format.js';
import { canColor, colorRuns, languageOf } from './code-colors.js';
import { MARKDOWN_OPTIONS } from './markdown-render.js';

/** Längere Texte bereitet render nicht auf; der Aufrufer zeigt Rohtext mit Hinweis. */
export const MARKDOWN_TEXT_MAX = 100000;

const PENDING = 'md-code--pending';
/**
 * Ziehschwelle in px: Weiter als so viel zwischen Drücken und click auf einem Link war ein Ziehen, kein Klick –
 * wie die Ziehschwelle von Windows. Fest, nicht vom System gelesen (die Seite kennt es nicht).
 */
const DRAG_PX = 4;
const TASK = /^\[([ xX])\] /;
const START = /^\d{1,9}$/;
const ALIGN = /^text-align:(left|center|right)$/;
const CODE_LINE = /^(.+?)(?::|#L)([1-9]\d{0,7})$/;
const FRAGMENT_LINE = /^L([1-9]\d{0,7})(?:-L?\d{1,8})?$/;
const LEADING_DOT = /^\.[\\/]/;
const HEADING_LEVELS = new Map([['h1', '4'], ['h2', '5']]);

const asText = value => (typeof value === 'string' ? value : '');

/** Zeilenenden und NUL wie markdown-it (normalize), damit token.map auf dieselben Zeilen zeigt. */
const normalize = text => text.replace(/\r\n?/g, '\n').replace(/\0/g, '�');

const firstLine = text => {
  const end = text.indexOf('\n');
  return end < 0 ? text : text.slice(0, end);
};

/** Wert eines Attributs eines Tokens als Text (Zahlen wie start als Text), sonst null. */
function attrOf(token, name) {
  const pair = Array.isArray(token.attrs) ? token.attrs.find(attr => Array.isArray(attr) && attr[0] === name) : null;
  if (!pair) return null;
  if (typeof pair[1] === 'string') return pair[1];
  return typeof pair[1] === 'number' && Number.isFinite(pair[1]) ? String(pair[1]) : null;
}

/** Eigener Titel eines Links oder Bilds in einer Zeile über dem Ziel. */
const withOwn = (own, target) => (own ? `${own}\n${target}` : target);

/** Zeile aus einem Fragment #L<n> bzw. #L<n>-L<m>, sonst null. */
function lineOfFragment(fragment) {
  const match = FRAGMENT_LINE.exec(asText(fragment));
  return match ? Number(match[1]) : null;
}

/** Ziel als Text für den title: web und Rest wie geschrieben, file entschlüsselt mit #…, Sprungmarke mit #. */
function targetTitle(parsed, raw) {
  if (parsed.kind === 'file') return parsed.fragment ? `${parsed.target}#${parsed.fragment}` : parsed.target;
  if (parsed.kind === 'anchor') return `#${parsed.fragment}`;
  return raw;
}

/** Klartext von Inline-Tokens (Titel, Alternativtext): Text, Code, Bilder; Umbrüche als \n. */
function plainInline(tokens) {
  let out = '';
  for (const token of Array.isArray(tokens) ? tokens : []) {
    if (token.type === 'image') out += plainInline(token.children);
    else if (token.type === 'softbreak' || token.type === 'hardbreak') out += '\n';
    else if (token.nesting === 0 && typeof token.content === 'string') out += token.content;
  }
  return out;
}

/**
 * Aufgaben: „[ ] “/„[x] “/„[X] “ am Anfang des ersten Absatzes eines Listenpunkts wird ☐/☑ (Text), der Listenpunkt
 * bekommt meta.cockpitTask. Ändert nur frisch geparste Tokens.
 */
function markTasks(tokens) {
  for (let i = 0; i + 2 < tokens.length; i++) {
    if (tokens[i].type !== 'list_item_open' || tokens[i + 1].type !== 'paragraph_open' || tokens[i + 2].type !== 'inline') continue;
    const children = tokens[i + 2].children;
    const first = Array.isArray(children) ? children[0] : null;
    const match = first && first.type === 'text' ? TASK.exec(first.content) : null;
    if (!match) continue;
    first.content = (match[1] === ' ' ? '☐' : '☑') + first.content.slice(3);
    tokens[i].meta = { ...(tokens[i].meta ?? {}), cockpitTask: true };
  }
}

/** Absatz aus Zeilen, getrennt durch br (eingebettetes HTML, Rest über MAX_NESTING). */
function linesParagraph(lines) {
  const node = el('p');
  lines.forEach((line, index) => {
    if (index > 0) node.append(el('br'));
    if (line !== '') node.append(line);
  });
  return node;
}

/** Zeile eines diff-Blocks → { text, cls } über diffLineView; der Text bleibt, wie er war. */
function diffLine(line) {
  const op = line.charAt(0);
  if (op === '+' || op === '-' || op === ' ') return diffLineView({ op, text: line.slice(1) });
  if (op === '@') return diffLineView({ op, text: line });
  return { text: line, cls: 'ctx' };
}

const hasGrammar = (prism, lang) =>
  !!prism && typeof prism.tokenize === 'function' && !!prism.languages && typeof prism.languages[lang] === 'object'
  && prism.languages[lang] !== null;

const defaultNow = () => (typeof performance !== 'undefined' && typeof performance.now === 'function'
  ? performance.now() : Date.now());

/** Schlüssel (pathKey von relPath und path) → Eintrag; erst beim ersten Nachschlagen gebaut. */
function fileLookup(files) {
  let map = null;
  return key => {
    if (map === null) {
      map = new Map();
      for (const entry of files) {
        if (!entry || typeof entry !== 'object') continue;
        for (const name of [entry.relPath, entry.path]) {
          if (typeof name === 'string' && name !== '' && !map.has(pathKey(name))) map.set(pathKey(name), entry);
        }
      }
    }
    return map.get(key) ?? null;
  };
}

/**
 * Kandidaten einer Dateiangabe in Code: erst mit Zeile (`:<n>`, `#L<n>` abgetrennt), dann der ganze Inhalt; je
 * { key: pathKey, line, path } ohne „./“ am Anfang, leere Pfade fallen weg.
 */
function codeCandidates(content) {
  const match = CODE_LINE.exec(content);
  const out = [];
  for (const [written, line] of match ? [[match[1], Number(match[2])], [content, null]] : [[content, null]]) {
    const path = written.replace(LEADING_DOT, '');
    if (path !== '') out.push({ key: pathKey(path), line, path });
  }
  return out;
}

/** Erster Kandidat, den lookup kennt → { target, line } oder null. */
function matchCode(candidates, lookup) {
  for (const candidate of Array.isArray(candidates) ? candidates : []) {
    const entry = candidate ? lookup(candidate.key) : null;
    if (!entry) continue;
    return { target: typeof entry.path === 'string' && entry.path !== '' ? entry.path : candidate.path, line: candidate.line };
  }
  return null;
}

/**
 * Ziele der Dateiangaben in Code für eine Dateiliste: je Angabe aus render(…, { codes })
 * „Ziel + Zeile“ oder leer. Gleiche Zeichenkette für zwei Listen = derselbe Text verlinkt gleich; detail-markdown.js
 * bereitet einen Text deshalb nur neu auf, wenn sich das ändert.
 * @param {object[] | null | undefined} files detail.files ({ path, relPath })
 * @returns {(codes: object[][] | null | undefined) => string}
 */
export function createCodeTargets(files) {
  const lookup = fileLookup(Array.isArray(files) ? files : []);
  return codes => (Array.isArray(codes) ? codes : []).map(candidates => {
    const hit = matchCode(candidates, lookup);
    return hit ? `${hit.target}\u0001${hit.line ?? ''}` : '';
  }).join('\u0000');
}

/**
 * Liegt eine Auswahl (nicht nur eine Einfügemarke) ganz oder teilweise in node? Dann markiert der Nutzer, und ein Klick
 * öffnet nicht. Ohne Auswahl-API (Tests ohne getSelection) nein.
 */
function selectedWithin(node) {
  const doc = node.ownerDocument || (typeof document !== 'undefined' ? document : null);
  const selection = doc && typeof doc.getSelection === 'function' ? doc.getSelection() : null;
  if (!selection || selection.isCollapsed !== false) return false;
  return typeof selection.containsNode === 'function' ? selection.containsNode(node, true) === true : false;
}

function cell(tag, token) {
  const match = ALIGN.exec(attrOf(token, 'style') ?? '');
  return el(tag, match ? { className: `align-${match[1]}` } : null);
}

/**
 * Erzeuger der Blockelemente je Typ (ohne _open/_close); paragraph ohne hidden. Maps statt Objekte: ein Typ wie
 * „constructor“ träfe sonst Object.prototype.
 */
const BLOCKS = new Map([
  ['paragraph', () => el('p')],
  ['heading', token => el('div', {
    className: 'md-h', attrs: { role: 'heading', 'aria-level': HEADING_LEVELS.get(token.tag) ?? '6' },
  })],
  ['blockquote', () => el('blockquote')],
  ['bullet_list', () => el('ul')],
  ['ordered_list', token => {
    const start = attrOf(token, 'start');
    return el('ol', start !== null && START.test(start) && Number(start) > 0 ? { attrs: { start } } : null);
  }],
  ['list_item', token => el('li', token.meta && token.meta.cockpitTask === true ? { className: 'md-task' } : null)],
  ['table', () => el('table', { className: 'md-table' })],
  ['thead', () => el('thead')],
  ['tbody', () => el('tbody')],
  ['tr', () => el('tr')],
  ['th', token => cell('th', token)],
  ['td', token => cell('td', token)],
]);

/** Inline-Paare (Typ ohne _open/_close) → Element. */
const INLINE = new Map([['strong', 'strong'], ['em', 'em'], ['s', 's']]);

/** Behälter, deren Inhalt markdown-it über MAX_NESTING verwirft (sie rufen den Block-Parser für ihren Inhalt). */
const NESTING_CONTAINERS = new Set(['blockquote', 'list_item']);

/**
 * @param {Function} markdownit Fabrik von markdown-it (window.markdownit bzw. global in Jint)
 * @param {{ prism?: object | null, onLink?: Function, onError?: Function, webSchemes?: string[] | null }} [options]
 */
export function createMarkdownDom(markdownit, { prism = null, onLink, onError, webSchemes = null } = {}) {
  // webSchemes (z. B. ['http', 'https']): nur diese Web-Schemata werden Links, andere (mailto:) stehen als Text (span.md-nolink).
  const webAllowed = target => !Array.isArray(webSchemes) || webSchemes.includes(String(target).split(':')[0].toLowerCase());
  const md = markdownit({ ...MARKDOWN_OPTIONS });
  const maxNesting = MARKDOWN_OPTIONS.maxNesting;

  /** Fehler an onError: nur der Typ und der Ort, nie Inhalte. */
  const report = (error, where) => {
    if (typeof onError !== 'function') return;
    try {
      onError(error && typeof error.name === 'string' && error.name !== '' ? error.name : typeof error, where);
    } catch {
      // Ein Fehler im Protokollweg darf das Aufbereiten nicht stören.
    }
  };

  const callLink = (info, ev) => {
    if (typeof onLink === 'function') onLink({ ...info }, ev);
  };

  /**
   * a.md-link ohne href: Klick und Enter (ohne Strg, Alt, Windows-Taste, IME, Wiederholung) rufen onLink – wie ein
   * nativer Link, nicht die Leertaste. Ein Klick nur mit detail ≤ 1 und ohne Auswahl im Link.
   */
  function linkNode(info, title, ...children) {
    const attrs = { role: 'link', tabindex: '0' };
    if (title) attrs.title = title;
    let pressed = null; // Lage des letzten Drückens der linken Maustaste auf dem Link, bis zum nächsten click
    const node = el('a', {
      className: `md-link md-link--${info.kind}`,
      attrs,
      on: {
        mousedown: ev => {
          pressed = ev && ev.button === 0 && Number.isFinite(ev.clientX) && Number.isFinite(ev.clientY)
            ? { x: ev.clientX, y: ev.clientY } : null;
        },
        click: ev => {
          const from = pressed;
          pressed = null;
          if (ev && Number(ev.detail) > 1) return;
          if (from && ev && (Math.abs(ev.clientX - from.x) > DRAG_PX || Math.abs(ev.clientY - from.y) > DRAG_PX)) return;
          if (selectedWithin(node)) return;
          callLink(info, ev);
        },
        keydown: ev => {
          if (ev.key !== 'Enter' || ev.ctrlKey || ev.altKey || ev.metaKey || ev.isComposing) return;
          ev.preventDefault();
          if (!ev.repeat) callLink(info, ev);
        },
      },
    }, ...children);
    return node;
  }

  /** Öffnendes Link-Token → a.md-link (web, file) oder span.md-nolink. */
  function linkOpen(token) {
    const href = asText(attrOf(token, 'href'));
    const parsed = splitHref(href);
    const title = withOwn(attrOf(token, 'title'), targetTitle(parsed, href));
    if (parsed.kind === 'web' && webAllowed(parsed.target)) return linkNode({ kind: 'web', target: parsed.target, line: null }, title);
    if (parsed.kind === 'file') {
      return linkNode({ kind: 'file', target: parsed.target, line: lineOfFragment(parsed.fragment) }, title);
    }
    return el('span', { className: 'md-nolink', attrs: title ? { title } : null });
  }

  function image(token) {
    const src = asText(attrOf(token, 'src'));
    const title = withOwn(attrOf(token, 'title'), targetTitle(splitHref(src), src));
    const alt = plainInline(token.children).replace(/\n/g, ' ');
    return el('span', { className: 'md-img', text: alt ? `🖼 ${alt}` : '🖼', attrs: title ? { title } : null });
  }

  /**
   * Dateiangabe eines Workfiles → Datei-Link mit Zeile. Die Kandidaten jeder Angabe außerhalb eines
   * Links gehen nach ctx.codes, auch ohne Dateien.
   */
  function inlineCode(content, ctx, insideLink) {
    const code = el('code', { className: 'md-inline', text: content });
    if (insideLink || content === '') return code;
    const candidates = codeCandidates(content);
    if (ctx.codes !== null && candidates.length > 0) ctx.codes.push(candidates);
    const hit = ctx.files.length === 0 ? null : matchCode(candidates, ctx.lookup);
    if (!hit) return code;
    return linkNode({ kind: 'file', target: hit.target, line: hit.line },
      hit.line === null ? hit.target : `${hit.target}:${hit.line}`, code);
  }

  function codeBlock(token) {
    const raw = asText(token.content);
    const text = raw.endsWith('\n') ? raw.slice(0, -1) : raw;
    const lang = token.type === 'fence' ? languageOf(token.info) : null;
    const colorable = lang !== null && canColor(text);
    const pending = colorable && lang !== 'diff' && hasGrammar(prism, lang);
    const code = el('code');
    if (colorable && lang === 'diff') {
      const lines = text.split('\n');
      lines.forEach((line, index) => {
        const view = diffLine(line);
        code.append(el('span', { className: view.cls, text: index < lines.length - 1 ? `${view.text}\n` : view.text }));
      });
    } else if (text !== '') {
      code.append(text);
    }
    return el('pre', {
      className: pending ? `md-code ${PENDING}` : 'md-code',
      attrs: { tabindex: '0' },
      dataset: lang !== null ? { lang } : null,
    }, code);
  }

  /** Inline-Tokens in parent; Paare über einen eigenen Stapel, Unbekanntes als Text. */
  function appendInline(parent, children, ctx) {
    const stack = [{ type: null, node: parent }];
    let links = 0;
    for (const token of Array.isArray(children) ? children : []) {
      const top = stack[stack.length - 1].node;
      const type = asText(token.type);
      if (type === 'text') top.append(asText(token.content));
      else if (type === 'softbreak') top.append('\n');
      else if (type === 'hardbreak') top.append(el('br'));
      else if (type === 'code_inline') top.append(inlineCode(asText(token.content), ctx, links > 0));
      else if (type === 'image') top.append(image(token));
      else if (type === 'link_open' && token.nesting === 1) {
        const node = linkOpen(token);
        top.append(node);
        stack.push({ type: 'link', node });
        links++;
      } else if (token.nesting === 1 && type.endsWith('_open') && INLINE.has(type.slice(0, -5))) {
        const node = el(INLINE.get(type.slice(0, -5)));
        top.append(node);
        stack.push({ type: type.slice(0, -5), node });
      } else if (token.nesting === -1 && type.endsWith('_close')) {
        const base = type.slice(0, -6);
        if (stack.length > 1 && stack[stack.length - 1].type === base) {
          stack.pop();
          if (base === 'link') links--;
        }
      } else if (typeof token.content === 'string' && token.content !== '') {
        top.append(token.content);
      }
    }
  }

  /** Quellzeilen eines Behälters, dessen Inhalt markdown-it über MAX_NESTING verworfen hat, als Text. */
  function appendRest(node, map, ctx) {
    if (!Array.isArray(map) || !Number.isInteger(map[0]) || !Number.isInteger(map[1])) return;
    ctx.lines ??= normalize(ctx.source).split('\n');
    const rest = ctx.lines.slice(map[0], map[1]);
    if (rest.join('').trim() !== '') node.append(linesParagraph(rest));
  }

  /** Block-Tokens → Knoten unter div.md (Stapel öffnender Tokens; schließende nur zum passenden offenen). */
  function build(tokens, ctx) {
    const root = el('div', { className: 'md' });
    const stack = [{ type: null, node: root }];
    for (let i = 0; i < tokens.length; i++) {
      const token = tokens[i];
      const type = asText(token.type);
      const top = stack[stack.length - 1].node;
      if (type === 'inline') {
        appendInline(top, token.children, ctx);
      } else if (type === 'fence' || type === 'code_block') {
        top.append(codeBlock(token));
      } else if (type === 'hr' && token.nesting === 0) {
        top.append(el('hr'));
      } else if (token.nesting === 1 && type.endsWith('_open') && BLOCKS.has(type.slice(0, -5))) {
        const base = type.slice(0, -5);
        const hidden = base === 'paragraph' && token.hidden === true;
        const node = hidden ? top : BLOCKS.get(base)(token);
        if (!hidden) top.append(node);
        stack.push({ type: base, node });
        if (NESTING_CONTAINERS.has(base) && token.level + 1 >= maxNesting && tokens[i + 1]
          && tokens[i + 1].type === `${base}_close`) appendRest(node, token.map, ctx);
      } else if (token.nesting === -1 && type.endsWith('_close')) {
        if (stack.length > 1 && stack[stack.length - 1].type === type.slice(0, -6)) stack.pop();
      } else if (typeof token.content === 'string' && token.content.trim() !== '') {
        top.append(linesParagraph(token.content.replace(/\n+$/, '').split('\n')));
      }
    }
    return root;
  }

  /** Klartext des ersten Blocks; Tabellen: Kopfzeile mit „ | “. */
  function titleOf(tokens) {
    for (let i = 0; i < tokens.length; i++) {
      const token = tokens[i];
      if (token.type === 'inline') return plainInline(token.children);
      if (token.type === 'fence' || token.type === 'code_block' || token.type === 'html_block') return asText(token.content);
      if (token.type === 'table_open') {
        const cells = [];
        for (let j = i + 1; j < tokens.length && tokens[j].type !== 'tr_close'; j++) {
          if (tokens[j].type === 'inline') cells.push(plainInline(tokens[j].children));
        }
        return cells.join(' | ');
      }
    }
    return '';
  }

  function colorBlock(pre) {
    try {
      const code = pre.querySelector('code');
      if (!code) return;
      const runs = colorRuns(prism, code.textContent, pre.dataset.lang);
      // Einzeln anhängen statt replaceChildren(...runs): ein Block bis 100 000 Zeichen kann zehntausende Läufe haben
      // (Grenze der Argumente beim Spread).
      code.replaceChildren();
      for (const run of runs) code.append(run.cls ? el('span', { className: run.cls, text: run.text }) : run.text);
    } catch (error) {
      report(error, 'color');
    } finally {
      pre.className = pre.className.split(' ').filter(name => name !== PENDING).join(' ');
    }
  }

  return {
    render(text, options = {}) {
      const source = typeof text === 'string' ? text : '';
      if (source.length > MARKDOWN_TEXT_MAX) return null;
      try {
        const tokens = md.parse(source, {});
        markTasks(tokens);
        // Optionen erst hier lesen: render(text, null) bereitet auf wie ohne Angabe, statt zu werfen.
        const files = options && typeof options === 'object' ? options.files : null;
        const codes = options && typeof options === 'object' && Array.isArray(options.codes) ? options.codes : null;
        const list = Array.isArray(files) ? files : [];
        return build(tokens, { files: list, lookup: fileLookup(list), codes, source, lines: null });
      } catch (error) {
        report(error, 'render');
        return null;
      }
    },

    plainTitle(text) {
      const source = normalize(typeof text === 'string' ? text : '').replace(/^(?:[ \t]*\n)+/, '');
      const raw = firstLine(source).trim();
      // Nur der erste Block (bis zur ersten Leerzeile) geht durch markdown-it: lange Texte kosten den Titel nichts.
      const blank = /\n[ \t]*\n/.exec(source);
      const head = blank ? source.slice(0, blank.index) : source;
      if (head === '' || head.length > MARKDOWN_TEXT_MAX) return raw;
      try {
        const tokens = md.parse(head, {});
        markTasks(tokens);
        const title = firstLine(titleOf(tokens)).trim();
        return title !== '' ? title : raw;
      } catch (error) {
        report(error, 'title');
        return raw;
      }
    },

    colorPending(root, budgetMs, now = defaultNow) {
      if (!root || typeof root.querySelectorAll !== 'function') return false;
      const budget = Number.isFinite(budgetMs) && budgetMs > 0 ? budgetMs : 0;
      const blocks = Array.from(root.querySelectorAll(`pre.${PENDING}`));
      const started = now();
      for (let i = 0; i < blocks.length; i++) {
        if (!blocks[i].isConnected) continue;
        colorBlock(blocks[i]);
        if (now() - started >= budget) return blocks.slice(i + 1).some(pre => pre.isConnected);
      }
      return false;
    },
  };
}
