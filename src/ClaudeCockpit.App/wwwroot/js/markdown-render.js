// markdown-render.js – Markdown einer Datei als HTML-Text für den Sandbox-Rahmen der Vorschau
// Zweck: markdown-it ohne HTML
//        (html: false) mit eigenen Regeln. Ergebnis ist HTML-Text für das srcdoc des Rahmens (einzige Ausnahme von
//        „nie innerHTML“), dazu die Listen der Links, Bilder und Überschriften, mit denen markdown-view.js (Teil C)
//        Klicks, Bilder und Sprungmarken bedient. Die zweite Schicht ist der Rahmen mit sandbox="allow-same-origin"
//        ohne allow-scripts und geerbter CSP, die dritte die eigene CSP im Rahmen (FRAME_CSP, frameDocument).
//        Reines Modul ohne DOM; markdown-it kommt als Parameter (Seite: window.markdownit, Jint: dieselbe UMD-Datei;
//        Tests: MarkdownRenderTests).
// Stand: 2026-12-06

import { MARKDOWN_MAX_BYTES, splitHref } from './file-kinds.js';
import { uiLang } from './locale.js';
import { previewTexts as T } from './texts/preview.js';

/** Höchste Verschachtelung für markdown-it (Listen zählen doppelt: Liste und Listenpunkt). */
export const MAX_NESTING = 20;

/** Optionen von markdown-it für die Vorschau und für markdown-dom.js (ohne HTML, ohne linkify und Typografie). */
export const MARKDOWN_OPTIONS = Object.freeze({ html: false, linkify: false, typographer: false, maxNesting: MAX_NESTING });

/** Die Seite fragt höchstens so viele Bilder je Datei beim Host an (markdown-view.js, Teil C). */
export const MAX_IMAGES_PER_DOC = 30;

/** Formate, die der Host liefert und die Seite als Blob annimmt; kein SVG. */
export const IMAGE_MIMES = Object.freeze(['image/png', 'image/jpeg', 'image/gif', 'image/webp']);

/** Eigene CSP im Rahmen, ohne font-src: nur installierte Schriften. */
export const FRAME_CSP = "default-src 'none'; style-src 'self'; img-src blob:; base-uri 'none'; form-action 'none'";

const BLOCKED_IMAGE_TITLE = T.images.blockedTitle;

const HTML_ESCAPES = { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' };

/** Die eine Maskierung für Text und Attributwerte. */
const escapeHtml = value => String(value ?? '').replace(/[&<>"']/g, ch => HTML_ESCAPES[ch]);

/** Erlaubte Paare (Typ ohne _open/_close) mit ihren Elementen. */
const PAIRED = {
  paragraph: ['p'], heading: ['h1', 'h2', 'h3', 'h4', 'h5', 'h6'], blockquote: ['blockquote'], bullet_list: ['ul'],
  ordered_list: ['ol'], list_item: ['li'], table: ['table'], thead: ['thead'], tbody: ['tbody'], tr: ['tr'], th: ['th'],
  td: ['td'], em: ['em'], strong: ['strong'], s: ['s'], link: ['a'],
};

/** Erlaubte Einzeltoken; hr rendert markdown-it über das Element des Tokens, die übrigen über feste Regeln. */
const SINGLE = new Set(['code_block', 'fence', 'hr', 'inline', 'text', 'softbreak', 'hardbreak', 'code_inline', 'image',
  'task_checkbox']);

const ALIGN = /^text-align:(left|center|right)$/;
const TASK = /^\[([ xX])\] /;
const START = /^\d{1,9}$/;

/** Attribute, die ein erlaubtes Token behält (die Regeln unten lesen sie; gerendert wird nur, was sie ausgeben). */
function keptAttrs(token) {
  const value = name => {
    const pair = (token.attrs || []).find(attr => Array.isArray(attr) && attr[0] === name);
    return pair && typeof pair[1] === 'string' ? pair[1] : pair && typeof pair[1] === 'number' ? String(pair[1]) : null;
  };
  const keep = names => {
    const kept = names.map(name => [name, value(name)]).filter(([, v]) => v !== null);
    return kept.length > 0 ? kept : null;
  };
  switch (token.type) {
    case 'link_open': return keep(['href', 'title']);
    case 'image': return keep(['src', 'alt', 'title']);
    case 'ordered_list_open': return START.test(value('start') ?? '') ? [['start', value('start')]] : null;
    case 'th_open':
    case 'td_open': return /^align-(left|center|right)$/.test(value('class') ?? '') ? [['class', value('class')]] : null;
    case 'list_item_open': return value('class') === 'task-item' ? [['class', 'task-item']] : null;
    default: return null;
  }
}

function isAllowed(token) {
  if (SINGLE.has(token.type)) return token.nesting === 0 && (token.type !== 'hr' || token.tag === 'hr');
  const open = token.type.endsWith('_open');
  if (!open && !token.type.endsWith('_close')) return false;
  const tags = PAIRED[token.type.slice(0, open ? -5 : -6)];
  return Array.isArray(tags) && tags.includes(token.tag) && token.nesting === (open ? 1 : -1);
}

/** Sicherung: fremde Token werden Text mit ihrem content, fremde Attribute fallen weg – rekursiv über die Kinder. */
function guardTokens(tokens) {
  for (const token of tokens) {
    if (!isAllowed(token)) {
      token.type = 'text';
      token.tag = '';
      token.nesting = 0;
      token.attrs = null;
      token.children = null;
      token.content = typeof token.content === 'string' ? token.content : '';
      continue;
    }
    token.attrs = keptAttrs(token);
    if (Array.isArray(token.children)) guardTokens(token.children);
  }
}

/** Kernregel: Tabellen-Ausrichtung von style="text-align:x" auf class="align-x", jedes andere style fällt weg. */
function tableAlign(state) {
  for (const token of state.tokens) {
    if (token.type !== 'th_open' && token.type !== 'td_open') continue;
    const match = ALIGN.exec(token.attrGet('style') ?? '');
    token.attrs = match ? [['class', `align-${match[1]}`]] : null;
  }
}

/** Kernregel (nach inline, vor text_join): „[ ] “/„[x] “/„[X] “ am Anfang des ersten Absatzes eines Listenpunkts. */
function taskLists(state) {
  const tokens = state.tokens;
  for (let i = 2; i < tokens.length; i++) {
    const inline = tokens[i];
    if (inline.type !== 'inline' || tokens[i - 1].type !== 'paragraph_open' || tokens[i - 2].type !== 'list_item_open') continue;
    const first = Array.isArray(inline.children) ? inline.children[0] : null;
    const match = first && first.type === 'text' ? TASK.exec(first.content) : null;
    if (!match) continue;
    first.content = first.content.slice(3);
    const box = new state.Token('task_checkbox', 'input', 0);
    box.meta = { checked: match[1] !== ' ' };
    inline.children.unshift(box);
    tokens[i - 2].attrs = [['class', 'task-item']];
  }
}

/** Reiner Text einer Folge von Inline-Token (Überschriften, Alternativtext): Text, Code, Bilder; Umbrüche als Leerzeichen. */
function plainText(tokens) {
  let text = '';
  for (const token of Array.isArray(tokens) ? tokens : []) {
    if (token.type === 'text' || token.type === 'code_inline') text += token.content;
    else if (token.type === 'image') text += plainText(token.children);
    else if (token.type === 'softbreak' || token.type === 'hardbreak') text += ' ';
  }
  return text;
}

/** Sprungmarke aus einem Text wie GitHub: klein, nur Buchstaben, Zeichen, Ziffern, Leerzeichen, - und _; Leerzeichen → -. */
export function slugOf(text) {
  return String(text ?? '').toLowerCase().replace(/[^\p{L}\p{M}\p{N} _-]/gu, '').replace(/ /g, '-');
}

/**
 * Eindeutige Sprungmarken eines Dokuments wie GitHub (base, base-1, base-2 …; ein schon belegter Name wird
 * übersprungen). Zähler je Grundname statt Suche ab -1: jeder belegte Name wird je Grundname höchstens einmal übersprungen, zusammen also
 * höchstens zwei Abfragen von used je Überschrift. used = Menge der vergebenen Namen (has, add; Tests zählen mit).
 * @returns {(base: string) => string}
 */
export function createSlugger(used = new Set()) {
  const next = new Map(); // Grundname → nächste zu prüfende Nummer
  return base => {
    let n = next.get(base) ?? 0;
    let slug = n === 0 ? base : `${base}-${n}`;
    while (used.has(slug)) slug = `${base}-${++n}`;
    next.set(base, n + 1);
    used.add(slug);
    return slug;
  };
}

function linkTitle(link, own) {
  const target = link.kind === 'anchor' ? `#${link.fragment}` : link.fragment ? `${link.target}#${link.fragment}` : link.target;
  return own ? `${own}\n${target}` : target;
}

function installRules(md) {
  const rules = md.renderer.rules;
  md.renderer.renderAttrs = token =>
    (token.attrs || []).map(([name, value]) => ` ${name}="${escapeHtml(value)}"`).join('');

  rules.text = (tokens, idx) => escapeHtml(tokens[idx].content);
  rules.code_inline = (tokens, idx) => `<code>${escapeHtml(tokens[idx].content)}</code>`;
  rules.html_block = (tokens, idx) => escapeHtml(tokens[idx].content);
  rules.html_inline = (tokens, idx) => escapeHtml(tokens[idx].content);
  rules.fence = (tokens, idx) => `<pre class="md-code"><code>${escapeHtml(tokens[idx].content)}</code></pre>\n`;
  rules.code_block = rules.fence;
  rules.task_checkbox = (tokens, idx) =>
    `<input type="checkbox" class="task" disabled${tokens[idx].meta && tokens[idx].meta.checked ? ' checked' : ''}>`;

  rules.link_open = (tokens, idx, options, env) => {
    const token = tokens[idx];
    const link = splitHref(token.attrGet('href'));
    if (link.kind === 'none') {
      env.closers.push('</span>');
      return '<span class="md-nolink">';
    }
    const id = `L${env.links.length + 1}`;
    env.links.push({ id, kind: link.kind, target: link.target, fragment: link.fragment });
    env.closers.push('</a>');
    return `<a data-link="${id}" class="md-link md-link--${link.kind}" tabindex="0" title="${escapeHtml(linkTitle(link, token.attrGet('title')))}">`;
  };
  rules.link_close = (tokens, idx, options, env) => env.closers.pop() ?? '';

  rules.image = (tokens, idx, options, env) => {
    const token = tokens[idx];
    const alt = plainText(token.children);
    const image = splitHref(token.attrGet('src'));
    if (image.kind !== 'file') {
      return `<span class="md-img-blocked" title="${escapeHtml(BLOCKED_IMAGE_TITLE)}">${escapeHtml(alt)}</span>`;
    }
    const id = `I${env.images.length + 1}`;
    env.images.push({ id, src: image.target, alt });
    const title = token.attrGet('title');
    return `<img data-img="${id}" alt="${escapeHtml(alt)}" class="md-img"${title ? ` title="${escapeHtml(title)}"` : ''}>`;
  };

  rules.heading_open = (tokens, idx, options, env, self) => {
    const token = tokens[idx];
    const inline = tokens[idx + 1];
    const text = plainText(inline && inline.type === 'inline' ? inline.children : null);
    const id = env.slug(slugOf(text));
    env.headings.push({ id, text, level: Number(token.tag.slice(1)) });
    token.attrs = [['data-anchor', id]];
    return self.renderToken(tokens, idx, options);
  };
}

const emptyResult = tooLarge => ({ html: '', links: [], images: [], headings: [], tooLarge });

/**
 * Renderer mit den Regeln oben. markdownit = Fabrik von markdown-it (window.markdownit bzw. global in Jint).
 * render(text) → { html, links: [{ id, kind, target, fragment }], images: [{ id, src, alt }],
 *                  headings: [{ id, text, level }], tooLarge }
 * options.makeSlugger: Fabrik der Sprungmarken je render.
 */
export function createMarkdownRenderer(markdownit, { makeSlugger = createSlugger } = {}) {
  const md = markdownit({ ...MARKDOWN_OPTIONS });
  md.core.ruler.after('inline', 'cockpit_tasks', taskLists);
  md.core.ruler.push('cockpit_align', tableAlign);
  md.core.ruler.push('cockpit_guard', state => guardTokens(state.tokens));
  installRules(md);
  return {
    render(text) {
      const source = typeof text === 'string' ? text : '';
      if (source.length > MARKDOWN_MAX_BYTES) return emptyResult(true);
      const env = { links: [], images: [], headings: [], slug: makeSlugger(), closers: [] };
      const html = md.renderer.render(md.parse(source, env), md.options, env);
      return { html, links: env.links, images: env.images, headings: env.headings, tooLarge: false };
    },
  };
}

/**
 * Sprungmarke für ein Fragment (#…, entschlüsselt): genau, dann klein geschrieben, dann als slugOf; sonst null
 * (auch für ein leeres Fragment).
 */
export function anchorFor(rendered, fragment) {
  const headings = rendered && Array.isArray(rendered.headings) ? rendered.headings : null;
  if (headings === null || typeof fragment !== 'string' || fragment === '') return null;
  const ids = new Set(headings.map(heading => heading.id));
  for (const candidate of [fragment, fragment.toLowerCase(), slugOf(fragment)]) {
    if (candidate !== '' && ids.has(candidate)) return candidate;
  }
  return null;
}

/** Schemata des Terminals, die der Rahmen übernimmt (theme.js, resolveTermScheme). */
const TERM_SCHEMES = Object.freeze(['werkbank', 'windows']);

/** Dokument für das srcdoc des Rahmens: eigene CSP, Stile des Cockpits, Thema light oder sonst dark; surface „central“ oder
 *  „cockpit“; termScheme „werkbank“ oder „windows“ als data-term-scheme (Schema der Seite). */
export function frameDocument(html, theme, { surface = null, termScheme = null } = {}) {
  const mode = theme === 'light' ? 'light' : 'dark';
  const onSurface = surface === 'central' || surface === 'cockpit' ? ` data-surface="${surface}"` : '';
  const onScheme = TERM_SCHEMES.includes(termScheme) ? ` data-term-scheme="${termScheme}"` : '';
  return `<!doctype html><html lang="${uiLang()}" data-theme="${escapeHtml(mode)}"${onSurface}${onScheme}><head><meta charset="utf-8">` +
    `<meta http-equiv="Content-Security-Policy" content="${escapeHtml(FRAME_CSP)}">` +
    '<link rel="stylesheet" href="css/tokens.css"><link rel="stylesheet" href="css/preview.css"></head>' +
    `<body class="md">${typeof html === 'string' ? html : ''}</body></html>`;
}
