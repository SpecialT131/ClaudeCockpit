// code-colors.js – Syntaxfarben für Codeblöcke als Daten
// Zweck: Aus der Info-Zeichenkette eines Codeblocks die Sprache bestimmen (languageOf), prüfen, ob Färben erlaubt ist
//        und Prism.tokenize zu flachen Läufen { text, cls } abflachen (colorRuns). Die Läufe
//        baut markdown-dom.js später als Text-Spans mit Klassen tok-*; hier entsteht nie Markup.
// Stand: 2026-11-07

export const CODE_MAX_LINE_CHARS = 1000;
export const CODE_MAX_LINES = 2500;
export const CODE_MAX_CHARS = 100000;

/** Erstes Wort der Info-Zeichenkette (klein) → Grammatik-Schlüssel von Prism. */
const ALIASES = new Map();
for (const [lang, names] of [
  ['javascript', ['js', 'javascript', 'mjs', 'cjs']],
  ['typescript', ['ts', 'typescript', 'tsx']],
  ['json', ['json', 'jsonc']],
  ['csharp', ['cs', 'csharp', 'c#']],
  ['powershell', ['ps1', 'powershell', 'pwsh', 'ps']],
  ['bash', ['sh', 'bash', 'shell', 'zsh', 'console']],
  ['python', ['py', 'python']],
  ['markup', ['html', 'xml', 'xaml', 'svg', 'markup', 'csproj']],
  ['css', ['css']],
  ['yaml', ['yaml', 'yml']],
  ['sql', ['sql']],
  ['diff', ['diff', 'patch']],
]) for (const name of names) ALIASES.set(name, lang);

/** Sprache für eine Info-Zeichenkette: Grammatik-Schlüssel, `'diff'` oder `null` (keine Farben). */
export function languageOf(info) {
  if (typeof info !== 'string') return null;
  const first = info.trim().split(/\s+/)[0].toLowerCase();
  return ALIASES.get(first) ?? null;
}

/** Darf der Code gefärbt werden? Höchstens 100 000 Zeichen, 2 500 Zeilen, 1 000 Zeichen je Zeile. */
export function canColor(code) {
  if (typeof code !== 'string' || code.length > CODE_MAX_CHARS) return false;
  let lines = 1;
  let lineStart = 0;
  for (let i = 0; i < code.length; i++) {
    if (code.charCodeAt(i) !== 10) continue;
    if (i - lineStart > CODE_MAX_LINE_CHARS) return false;
    lineStart = i + 1;
    if (++lines > CODE_MAX_LINES) return false;
  }
  return code.length - lineStart <= CODE_MAX_LINE_CHARS;
}

/** Läuft eines Tokens: innerster Typ plus Aliase als tok-Klassen. */
function classOf(token) {
  const names = [token.type];
  if (Array.isArray(token.alias)) names.push(...token.alias);
  else if (token.alias) names.push(token.alias);
  return names.map(name => 'tok-' + name).join(' ');
}

function flatten(stream, inherited, out) {
  for (const item of stream) {
    if (typeof item === 'string') {
      if (item !== '') out.push({ text: item, cls: inherited });
    } else if (Array.isArray(item.content)) {
      flatten(item.content, classOf(item), out);
    } else if (typeof item.content === 'string') {
      if (item.content !== '') out.push({ text: item.content, cls: classOf(item) });
    } else {
      flatten([item.content], classOf(item), out);
    }
  }
}

/** Läufe { text, cls } für `code` in `lang`; die Texte ergeben zusammen `code`. Wirft nie. */
export function colorRuns(prism, code, lang) {
  try {
    const grammar = prism?.languages?.[lang];
    if (!grammar || typeof grammar !== 'object' || typeof prism.tokenize !== 'function') return [{ text: code, cls: null }];
    const runs = [];
    flatten(prism.tokenize(code, grammar), null, runs);
    if (runs.map(run => run.text).join('') !== code) return [{ text: code, cls: null }];
    return runs.length > 0 ? runs : [{ text: code, cls: null }];
  } catch {
    return [{ text: code, cls: null }];
  }
}
