// pointer-focus.js – Schaltflächen des Cockpits nehmen dem Terminal mit der Maus den Fokus nicht
// Zweck: Ein Mausklick auf „⧉“, Anheften, „Agenten“ usw. setzte im Browser den Fokus auf den Knopf, und dort blieb er
//        auch nach einem Fensterwechsel (die Regel „focus lässt den Fokus auf einem Bedienelement“, main.js) – Tasten
//        erreichten Claude nicht mehr. Jetzt wirkt der Klick, der Fokus bleibt, wo er war: im Terminal, im Suchfeld, in
//        der Seitenleiste bei Bedienung mit der Tastatur. Muster wie beim Griff der Seitenleiste (sidebar.js) und in
//        Windows Terminal (Knöpfe der Titelleiste nehmen dem Terminal den Fokus nicht).
// Stand: 2026-10-30

/** Wert von data-pointer-focus, der einen Bereich ausnimmt (Klick setzt den Fokus wie üblich). */
export const POINTER_FOCUS_TAKE = 'take';

/**
 * Der Knopf, dessen Mausdruck den Fokus nicht bewegen soll, oder null (kein Knopf, deaktiviert, Ausnahme).
 * @param {Element | null | undefined} target Ziel des mousedown (auch ein Symbol im Knopf)
 */
export function pointerFocusButton(target) {
  let button = null;
  for (let node = target; node; node = node.parentElement) {
    if (node.dataset && node.dataset.pointerFocus === POINTER_FOCUS_TAKE) return null;
    if (button === null && node.tagName === 'BUTTON') button = node;
  }
  return button !== null && !button.disabled ? button : null;
}

/**
 * Liegt der Fokus „nirgends“ (Tasten gingen ins Leere)?
 * @param {{ activeElement: Element | null, body: Element | null, documentElement: Element | null }} doc
 */
export function focusIsNowhere(doc) {
  const active = doc.activeElement;
  if (!active || active === doc.body || active === doc.documentElement) return true;
  if (active.isConnected === false) return true;
  return typeof active.getClientRects === 'function' && active.getClientRects().length === 0;
}

/**
 * Hängt den Wächter an das Dokument.
 * @param {Document} doc
 * @param {{ onFocusLost?: () => void }} [handlers] onFocusLost: Fokus nach einem Mausklick im Nichts
 */
export function installPointerFocusGuard(doc, { onFocusLost } = {}) {
  let pressed = false; // letzter mousedown traf einen Knopf ohne Fokuswechsel

  doc.addEventListener('mousedown', ev => {
    pressed = pointerFocusButton(ev.target) !== null;
    if (pressed) ev.preventDefault();
  }, true);

  doc.addEventListener('click', ev => {
    const afterPress = pressed;
    pressed = false;
    if (!afterPress || !(ev.detail >= 1)) return;
    if (focusIsNowhere(doc) && onFocusLost) onFocusLost();
  });
}
