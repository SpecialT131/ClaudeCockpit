// CentralRollTests.cs – Tests der Rollfläche der Bereiche „Dateien“ und „Aufgaben“ der Zentrale
// Stand: 2026-11-22
namespace ClaudeCockpit.App.JsTests;

public sealed class CentralRollTests
{
    private static void Check(string body) =>
        JsModule.Load("central-roll.js").Check(AgentWindowDom.FakeDom + Rig + body);

    private const string Rig = """
        // Mausweg wie im Browser (wie CentralDom.Rig): Fokus nur, wenn mousedown nicht verhindert ist.
        const pointerClick = (target, detail = 1, button = 0) => {
          const at = { button, buttons: 1, detail, clientX: 300, clientY: 200 };
          target.fire('pointerdown', { ...at });
          const down = target.fire('mousedown', { ...at });
          const focusable = target.closest('[tabindex], button, input, a');
          if (!down.defaultPrevented && focusable && button === 0) focusable.focus();
          target.fire('pointerup', { ...at, buttons: 0 });
          target.fire('mouseup', { ...at, buttons: 0 });
          if (button === 0) target.fire('click', { ...at, buttons: 0 });
          if (button === 0 && detail === 2) target.fire('dblclick', { ...at, buttons: 0 });
        };

        """;

    [Fact]   // Fokus im Kopf rollt nur so weit wie nötig (Kopf höher als die Fläche, z. B. zwei Leisten bei Zoom 200 %)
    public void Fokus_im_Kopf_rollt_nur_so_weit_wie_noetig() => Check("""
        const box = node('div', 'box'), top = node('div', 'top'), split = node('div', 'split');
        const neu = node('button', 'neu'), field = node('input', 'field'), bare = node('button', 'bare');
        const row = node('div', 'row');
        row.setAttribute('tabindex', '-1');
        top.append(neu, field, bare);
        split.append(row);
        box.append(top, split);
        document.body.append(box);
        followFocus(box, { split, tops: [top], doc: document, defer: fn => fn() });
        box.rect = { left: 0, right: 600, top: 100, bottom: 400, width: 600, height: 300 };
        box.clientHeight = 300;
        box.scrollHeight = 900;
        // Lage in der Fläche (px ab ihrem Anfang): „Neue Aufgabe“ 16–48, Suchfeld 350–382 (unter zwei Leisten), Teilung ab 420.
        const at = (el, y0, y1) => { el.rect = () => ({ left: 0, right: 600, top: 100 + y0 - box.scrollTop, bottom: 100 + y1 - box.scrollTop, width: 600, height: y1 - y0 }); };
        at(neu, 16, 48);
        at(field, 350, 382);
        at(split, 420, 720);
        focusEvents = true;
        box.scrollTop = 200;
        field.focus();
        eq(box.scrollTop, 200, 'Suchfeld zu sehen: bleibt stehen (am Anfang läge es unter der Kante)');
        neu.focus();
        eq(box.scrollTop, 0, '„Neue Aufgabe“ ist am Anfang ganz zu sehen: an den Anfang wie bisher');
        field.focus();
        eq(box.scrollTop, 90, 'Suchfeld unter der Kante: nur so weit, dass es unten anliegt (8 px Platz für Rahmen und Fokusring)');
        row.focus();
        eq(box.scrollTop, 420, 'Fokus in der Teilung: bis zur Teilung');
        field.focus();
        eq(box.scrollTop, 342, 'Suchfeld über der Kante: nur so weit, dass es oben anliegt (8 px Platz)');
        at(field, 260, 296);
        row.focus();
        box.scrollTop = 120;
        field.focus();
        eq(box.scrollTop, 120, 'am Anfang läge der Fokusring an der Kante (296 + 8 > 300): stehen bleiben, es ist zu sehen');
        bare.focus();
        eq(box.scrollTop, 0, 'ohne Layout-Box: an den Anfang wie bisher');
        focusEvents = false;
        """);

    [Fact]   // ein Doppelklick gilt dem Element des ersten Drucks; nichts sonst wird umgelenkt
    public void Mehrfachklick_gilt_dem_ersten_Druck() => Check("""
        const box = node('div', 'box'), a = node('div', 'a', 'row'), b = node('div', 'b', 'row'), btn = node('button', 'btn');
        const inA = node('span', 'in-a');
        a.setAttribute('tabindex', '-1');
        b.setAttribute('tabindex', '-1');
        a.append(inA);
        box.append(a, b, btn);
        const outside = node('button', 'out');
        document.body.append(box, outside);
        pinMultiClick(box, { doc: document });
        const log = [];
        for (const [n, el] of [['a', a], ['b', b], ['btn', btn]]) {
          el.addEventListener('click', ev => log.push(`${n}:click:${ev.detail}:${ev.target.id}`));
          el.addEventListener('dblclick', ev => log.push(`${n}:dblclick:${ev.target.id}`));
        }
        const take = () => log.splice(0);
        focusEvents = true;
        b.fire('dblclick', { detail: 2 });
        eq(take(), ['b:dblclick:b'], 'ohne vorherigen Druck (Tastatur, synthetisch): nichts umgelenkt');
        pointerClick(inA, 1);
        eq([take(), document.activeElement === a], [['a:click:1:in-a'], true], 'erster Druck: wie immer');
        pointerClick(b, 2);
        eq([take(), document.activeElement === a], [['a:click:2:in-a', 'a:dblclick:in-a'], true],
          'zweiter Druck an anderer Stelle: click und dblclick gehen an das Ziel des ersten Drucks, b bekommt nichts, der Fokus bleibt auf a');
        pointerClick(btn, 2);
        eq(take(), ['a:click:2:in-a', 'a:dblclick:in-a'], 'auch ein Knopf unter dem zweiten Druck bekommt den Klick nicht');
        pointerClick(a, 1);
        pointerClick(a, 2);
        eq(take(), ['a:click:1:a', 'a:click:2:a', 'a:dblclick:a'], 'gleiche Stelle: nichts umgelenkt');
        pointerClick(b, 1);
        eq([take(), document.activeElement === b], [['b:click:1:b'], true], 'ein neuer erster Druck: trifft sein Ziel');
        pointerClick(outside, 1);
        take();
        pointerClick(b, 2);
        eq([take(), document.activeElement === outside], [[], true], 'erster Druck außerhalb der Fläche: der zweite trifft keine Zeile');
        pointerClick(btn, 1);
        btn.setAttribute('inert', '');
        take();
        pointerClick(b, 2);
        eq(take(), [], 'das Ziel des ersten Drucks ist jetzt inert (z. B. Kopf bei offenem Formular): nichts geht weiter');
        btn.removeAttribute('inert');
        pointerClick(inA, 1);
        a.hidden = true;
        take();
        pointerClick(b, 2);
        eq(take(), [], 'das Ziel des ersten Drucks ist verborgen: nichts geht weiter');
        a.hidden = false;
        pointerClick(b, 1);
        take();
        eq(a.fire('mousedown', { button: 2, buttons: 2, detail: 2 }).defaultPrevented, false, 'rechte Taste: nie verhindert (Kontextmenü)');
        focusEvents = false;
        """);

    [Fact]   // der erste Druck gilt nur für seine Folge – kein Umlenken ohne gesehenen verrutschten Druck, nach dem Fokus in
             // einen Rahmen (iframe), nach einem Fensterwechsel oder nach 5 s (größte Doppelklickzeit von Windows)
    public void Erster_Druck_verfaellt_mit_seiner_Folge() => Check("""
        const box = node('div', 'box'), a = node('div', 'a', 'row'), b = node('div', 'b', 'row'), frame = node('iframe', 'frame');
        a.setAttribute('tabindex', '-1');
        b.setAttribute('tabindex', '-1');
        box.append(a, b, frame);
        document.body.append(box);
        const win = { listeners: {}, addEventListener(type, fn) { (this.listeners[type] ??= []).push(fn); }, fire(type) { for (const fn of this.listeners[type] ?? []) fn({ type }); } };
        pinMultiClick(box, { doc: document, win });
        const log = [];
        for (const [n, el] of [['a', a], ['b', b]]) {
          el.addEventListener('click', ev => log.push(`${n}:click:${ev.detail}`));
          el.addEventListener('dblclick', () => log.push(`${n}:dblclick`));
        }
        const take = () => log.splice(0);
        focusEvents = true;
        pointerClick(a, 1);
        take();
        b.fire('dblclick', { detail: 2 });
        eq(take(), ['b:dblclick'], 'künstliches dblclick nach einem echten ersten Druck: bleibt bei seinem Ziel (Rauchtest, Fall B)');
        b.fire('click', { detail: 2 });
        eq(take(), ['b:click:2'], 'ebenso ein künstliches click mit Klickzahl 2');
        pointerClick(a, 1);
        frame.focus();
        take();
        pointerClick(b, 2);
        eq([take(), document.activeElement === b], [['b:click:2', 'b:dblclick'], true], 'Fokus in einen Rahmen: der erste Druck ist vergessen (Fall A)');
        pointerClick(a, 1);
        win.fire('blur');
        take();
        pointerClick(b, 2);
        eq(take(), ['b:click:2', 'b:dblclick'], 'Fensterwechsel: vergessen');
        pointerClick(a, 1);
        advance(5001);
        take();
        pointerClick(b, 2);
        eq(take(), ['b:click:2', 'b:dblclick'], 'nach 5 s gehört kein Druck mehr zur Folge');
        pointerClick(a, 1);
        advance(400);
        take();
        pointerClick(b, 2);
        eq(take(), ['a:click:2', 'a:dblclick'], 'innerhalb der Folge: weiter am ersten Druck');
        focusEvents = false;
        """);

    [Fact]   // nach dem ersten Druck nimmt kein Rahmen (iframe) den zweiten – die Fläche hält data-pin, bis die Folge vorbei
             // ist (600 ms), der Zeiger sich mehr als 4 px bewegt oder ein neuer erster Druck kommt
    public void Rahmen_nehmen_den_zweiten_Druck_nicht() => Check("""
        const box = node('div', 'box'), a = node('div', 'a', 'row');
        a.setAttribute('tabindex', '-1');
        box.append(a);
        document.body.append(box);
        pinMultiClick(box, { doc: document });
        eq(box.dataset.pin, undefined, 'Ausgang: frei');
        pointerClick(a, 1);
        eq(box.dataset.pin, 'hold', 'nach dem ersten Druck: gehalten');
        advance(599);
        eq(box.dataset.pin, 'hold', 'noch in der Folge');
        advance(1);
        eq(box.dataset.pin, undefined, 'nach 600 ms frei');
        pointerClick(a, 1);
        document.fire('pointermove', { type: 'pointermove', clientX: 303, clientY: 202 });
        eq(box.dataset.pin, 'hold', 'kleine Bewegung (Doppelklick-Rechteck): gehalten');
        document.fire('pointermove', { type: 'pointermove', clientX: 306, clientY: 200 });
        eq(box.dataset.pin, undefined, 'mehr als 4 px: frei');
        pointerClick(a, 1);
        pointerClick(a, 2);
        eq(box.dataset.pin, undefined, 'nach dem Doppelklick: frei');
        """);

    [Fact]   // die Kopie erreicht nur ein dargestelltes Ziel (nicht per CSS verborgen) und geht an die Zeile, wenn nur
             // das innere Ziel ersetzt wurde
    public void Kopie_nur_an_dargestellte_Ziele_und_an_die_Zeile() => Check("""
        const box = node('div', 'box'), a = node('div', 'a', 'row'), b = node('div', 'b', 'row'), btn = node('button', 'btn'), inA = node('span', 'in-a');
        a.setAttribute('tabindex', '-1');
        b.setAttribute('tabindex', '-1');
        a.append(inA);
        box.append(a, b, btn);
        document.body.append(box);
        pinMultiClick(box, { doc: document });
        const log = [];
        for (const [n, el] of [['a', a], ['b', b], ['btn', btn]]) {
          el.addEventListener('click', ev => log.push(`${n}:click:${ev.detail}:${ev.target.id || ev.target.className}`));
          el.addEventListener('dblclick', ev => log.push(`${n}:dblclick:${ev.target.id || ev.target.className}`));
        }
        const take = () => log.splice(0);
        focusEvents = true;
        pointerClick(btn, 1);
        btn.getClientRects = () => [];   // z. B. das Detail hinter dem offenen Formular (display: none)
        take();
        pointerClick(b, 2);
        eq(take(), [], 'Ziel per CSS verborgen (keine Layout-Box): keine Kopie');
        btn.getClientRects = () => [{ left: 0 }];
        pointerClick(btn, 1);
        take();
        pointerClick(b, 2);
        eq(take(), ['btn:click:2:btn', 'btn:dblclick:btn'], 'dargestellt: Kopie wie bisher');
        pointerClick(inA, 1);
        a.replaceChildren(node('span', null, 'neu'));
        take();
        pointerClick(b, 2);
        eq(take(), ['a:click:2:a', 'a:dblclick:a'], 'inneres Ziel ersetzt: die Kopie geht an die Zeile des ersten Drucks');
        focusEvents = false;
        """);
}
