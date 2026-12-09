// GuideCockpitTests.cs – Tests für guide-cockpit.js (reiner Ablauf der Leistenhinweise im Sitzungs-Cockpit) und die Einbauten in Seite und Reiterleiste
// Zweck: der Chip „Claude Code im Terminal“ beim ersten
//        Hook-Ereignis, das Angebot beim ersten „Claude arbeitet“, „Zeigen“ und „Nein danke“, eine Taste oder ein Einfügen im Terminal blendet
//        eine offene Blase ungemerkt aus (die Taste ist da schon an Claude gegangen), Zurücksetzen, Abschalten; dazu Quelltext-Wächter für
//        index.html, view-tabs.js und main.js (nichts über dem Terminal, kein Fokuszug, nur die Nachrichten der Bridge).
// Stand: 2026-12-05
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed class GuideCockpitTests
{
    private static void Check(string body) => JsModule.Load("guide-hints.js", "guide-plan.js", "guide-cockpit.js").Check("""
        const fresh = () => ({ error: false, install: 'new', seen: {}, offer: { starts: 0, accepted: false } });
        const stateWith = (ids, offer) => { const s = fresh(); for (const id of ids) s.seen[id] = { v: 1, at: '2026-12-04' }; if (offer) s.offer = offer; return s; };
        const run = (flow, events) => {
          const all = [];
          for (const e of events) { const r = cockpitGuideStep(flow, e); flow = r.flow; all.push(...r.actions); }
          return { flow, actions: all };
        };
        const ready = (hooks = 'pending') => run(COCKPIT_GUIDE_START, [{ type: 'state', state: fresh(), enabled: true }, { type: 'session', hooks, notReady: null }]).flow;
        """ + body);

    [Fact]
    public void Terminal_Chip_beim_ersten_Hook_Ereignis() => Check("""
        // EA16, P8: pending → nichts; ok → Chip; ein zweites ok → nichts
        const a = run(COCKPIT_GUIDE_START, [{ type: 'state', state: fresh(), enabled: true }, { type: 'session', hooks: 'pending', notReady: null }]);
        eq(a.actions, [], 'pending: keine Aktion');
        const b = cockpitGuideStep(a.flow, { type: 'session', hooks: 'ok', notReady: null });
        eq(b.actions, ['show-terminal-chip'], 'ok zeigt den Chip');
        eq(cockpitGuideStep(b.flow, { type: 'session', hooks: 'ok', notReady: null }).actions, [], 'zweites ok: nichts');
        // schon gesehen oder ausgeschaltet: nichts
        const seen = run(COCKPIT_GUIDE_START, [{ type: 'state', state: stateWith(['cockpit.terminal']), enabled: true }, { type: 'session', hooks: 'ok' }]);
        eq(seen.actions, [], 'gesehen');
        const off = run(COCKPIT_GUIDE_START, [{ type: 'state', state: fresh(), enabled: false }, { type: 'session', hooks: 'ok' }]);
        eq(off.actions.includes('show-terminal-chip'), false, 'ausgeschaltet');
        // erst der Stand, dann der Chip (kein Chip ohne Stand des Hosts)
        const late = run(COCKPIT_GUIDE_START, [{ type: 'session', hooks: 'ok' }]);
        eq(late.actions, [], 'ohne Stand nichts');
        eq(cockpitGuideStep(late.flow, { type: 'state', state: fresh(), enabled: true }).actions, ['show-terminal-chip'], 'mit dem Stand');
        """);

    [Fact]
    public void Ohne_Hooks_nach_der_ersten_Ausgabe_und_kein_Angebot() => Check("""
        // P9: hooks off + erste Ausgabe → Chip; „Claude arbeitet“ kommt ohne Hooks nie → kein Angebot
        const f = ready('off');
        eq(run(f, []).actions, [], 'vor der Ausgabe nichts');
        const r = cockpitGuideStep(f, { type: 'first-output' });
        eq(r.actions, ['show-terminal-chip'], 'nach der ersten Ausgabe');
        // selbst eine Meldung „Claude arbeitet“ ohne Hooks bietet nichts an und merkt nichts
        const w = cockpitGuideStep(r.flow, { type: 'session', hooks: 'off', notReady: NOT_READY_WORKING });
        eq(w.actions, [], 'ohne Hooks kein Angebot, kein Merken');
        // pending und erste Ausgabe: noch kein Chip (die Hooks können noch kommen)
        const p = cockpitGuideStep(ready('pending'), { type: 'first-output' });
        eq(p.actions, [], 'pending + Ausgabe: nichts');
        eq(cockpitGuideStep(p.flow, { type: 'session', hooks: 'off' }).actions, ['show-terminal-chip'], 'dann off: Chip');
        """);

    [Fact]
    public void Claude_arbeitet_merkt_Terminal_und_fragt_Angebot() => Check("""
        // P9: erstes „Claude arbeitet“ → gesehen für cockpit.terminal, Chip weg, Angebot anfragen
        const shown = cockpitGuideStep(ready('pending'), { type: 'session', hooks: 'ok', notReady: null });
        const w = cockpitGuideStep(shown.flow, { type: 'session', hooks: 'ok', notReady: NOT_READY_WORKING });
        eq(w.actions, [{ seen: ['cockpit.terminal'] }, 'hide-terminal-chip', 'request-offer'], 'merken, Chip weg, anfragen');
        // dieselbe Meldung noch einmal (kein Wechsel): nichts
        eq(cockpitGuideStep(w.flow, { type: 'session', hooks: 'ok', notReady: NOT_READY_WORKING }).actions, [], 'kein Wechsel');
        // die Antwort des Hosts: Angebot zeigen und zählen
        const g = cockpitGuideStep(w.flow, { type: 'granted', ok: true });
        eq(g.actions, [{ show: 'offer', again: false }, { offer: 'shown' }], 'Angebot gezeigt');
        // nach einem gezeigten Angebot im selben Start kein zweites
        const idle = cockpitGuideStep(g.flow, { type: 'session', hooks: 'ok', notReady: null });
        eq(cockpitGuideStep(idle.flow, { type: 'session', hooks: 'ok', notReady: NOT_READY_WORKING }).actions, [], 'kein zweites Angebot');
        // eine Anfrage ohne Treffer (Angebot schon gesehen): nichts gezeigt, beim nächsten „Claude arbeitet“ wieder anfragen
        const w2 = cockpitGuideStep(cockpitGuideStep(w.flow, { type: 'session', hooks: 'ok', notReady: null }).flow, { type: 'session', hooks: 'ok', notReady: NOT_READY_WORKING });
        eq(w2.actions, ['request-offer'], 'Terminal schon gemerkt: nur die Anfrage');
        // Angebot mit „weiter erklären“ nach früherem „Zeigen“
        const again = run(COCKPIT_GUIDE_START, [
          { type: 'state', state: stateWith([], { starts: 1, accepted: true }), enabled: true },
          { type: 'session', hooks: 'ok', notReady: NOT_READY_WORKING }, { type: 'granted', ok: true }]);
        eq(again.actions.filter(a => a && a.show).map(a => a.again), [true], 'again nach accepted');
        // Grenze: nach drei Starts oder alles gesehen kein Angebot
        const limit = run(COCKPIT_GUIDE_START, [
          { type: 'state', state: stateWith([], { starts: 3, accepted: false }), enabled: true },
          { type: 'session', hooks: 'ok', notReady: NOT_READY_WORKING }]);
        eq(limit.actions.includes('request-offer'), false, 'Grenze 3');
        """);

    [Fact]
    public void Zeigen_und_Nein_danke() => Check("""
        // EA14: „Zeigen“ merkt die Annahme und startet die Folge; „Nein danke“ merkt das Angebot und die drei Schritte
        const f = run(COCKPIT_GUIDE_START, [{ type: 'state', state: fresh(), enabled: true }, { type: 'session', hooks: 'ok', notReady: NOT_READY_WORKING }, { type: 'granted', ok: true }]).flow;
        const z = cockpitGuideStep(f, { type: 'answer', id: 'offer-show' });
        eq(z.actions, [{ offer: 'accepted' }, 'hide-offer', 'start-series'], 'Zeigen');
        const n = cockpitGuideStep(f, { type: 'answer', id: 'offer-no' });
        eq(n.actions, [{ seen: ['cockpit.offer', 'cockpit.tools', 'cockpit.sidebar', 'cockpit.windows'] }, 'hide-offer'], 'Nein danke');
        const ok = cockpitGuideStep(ready('ok'), { type: 'answer', id: 'terminal-ok' });
        eq(ok.actions, [{ seen: ['cockpit.terminal'] }, 'hide-terminal-chip'], 'Verstanden am Terminal-Chip');
        """);

    [Fact]
    public void Taste_im_Terminal_verbirgt_ohne_zu_merken() => Check("""
        // Review Focus 1, P10: die Taste ist da schon an Claude gegangen; die Blase verschwindet ungemerkt
        const open = cockpitGuideStep(ready('ok'), { type: 'bubble', open: true }).flow;
        for (const kind of ['key', 'paste']) {
          const r = cockpitGuideStep(open, { type: 'user-input', kind });
          eq(r.actions, ['hide-bubble-soft'], kind + ' verbirgt');
          eq(r.actions.some(a => a && typeof a === 'object' && 'seen' in a), false, kind + ' merkt nichts');
          eq(r.flow.bubbleOpen, false, kind + ': Blase gilt als zu');
        }
        eq(cockpitGuideStep(open, { type: 'user-input', kind: 'mouse' }).actions, [], 'Maus: nichts');
        eq(cockpitGuideStep(ready('ok'), { type: 'user-input', kind: 'key' }).actions, [], 'ohne offene Blase nichts');
        // offene Leistenhinweise bleiben stehen (sie liegen in den Leisten und stören nicht)
        const chip = run(COCKPIT_GUIDE_START, [{ type: 'state', state: fresh(), enabled: true }, { type: 'session', hooks: 'ok' }, { type: 'user-input', kind: 'key' }]);
        eq(chip.actions, ['show-terminal-chip'], 'der Chip bleibt');
        """);

    [Fact]
    public void Zuruecksetzen_zeigt_alles_ohne_Angebot() => Check("""
        const r = cockpitGuideStep(ready('ok'), { type: 'reset' });
        eq(r.actions, ['show-terminal-chip', 'start-series-force'], 'G 10');
        // ein sichtbares Angebot weicht
        const withOffer = run(COCKPIT_GUIDE_START, [{ type: 'state', state: fresh(), enabled: true }, { type: 'session', hooks: 'ok', notReady: NOT_READY_WORKING }, { type: 'granted', ok: true }]).flow;
        eq(cockpitGuideStep(withOffer, { type: 'reset' }).actions.includes('hide-offer'), true, 'Angebot weg');
        """);

    [Fact]
    public void Abgeschaltet_raeumt_auf() => Check("""
        const f = run(COCKPIT_GUIDE_START, [{ type: 'state', state: fresh(), enabled: true }, { type: 'session', hooks: 'ok' }, { type: 'bubble', open: true }]).flow;
        const r = cockpitGuideStep(f, { type: 'state', enabled: false });
        eq(r.actions, ['hide-terminal-chip', 'hide-offer', 'hide-bubble-soft'], 'alles weg');
        eq(cockpitGuideStep(r.flow, { type: 'state', enabled: false }).actions, [], 'ein zweites Mal nichts');
        // wieder eingeschaltet: ein neuer Stand zeigt den Chip erneut, solange er nicht gemerkt ist
        eq(cockpitGuideStep(r.flow, { type: 'state', enabled: true }).actions, ['show-terminal-chip'], 'wieder an');
        """);

    [Fact]
    public void Dialog_zeigt_den_Terminal_Hinweis_erneut() => Check("""
        const f = ready('ok');
        const r = cockpitGuideStep(cockpitGuideStep(f, { type: 'answer', id: 'terminal-ok' }).flow, { type: 'force-terminal' });
        eq(r.actions, ['show-terminal-chip'], 'erneut zeigen, auch nach „Verstanden“');
        eq(r.flow.termShown, true, 'Zustand folgt');
        """);

    [Fact]
    public void Erzwungenes_Angebot_aus_dem_Dialog_zaehlt_nicht() => Check("""
        // „Zeigen“ im Dialog (Angebot schon gesehen): zeigen, aber nicht als Start zählen
        const seenOffer = stateWith(['cockpit.offer']);
        const f = run(COCKPIT_GUIDE_START, [{ type: 'state', state: seenOffer, enabled: true }]).flow;
        const r = cockpitGuideStep(f, { type: 'granted', ok: true });
        eq(r.actions, [{ show: 'offer', again: false }], 'ohne { offer: shown }');
        """);

    // ---------- Quelltext-Wächter: Seite und Reiterleiste ----------

    private static string Root => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ClaudeCockpit.App", "wwwroot"));

    private static string Read(string relative)
    {
        var path = Path.Combine(Root, relative);
        if (!File.Exists(path)) path = Path.Combine(AppContext.BaseDirectory, "wwwroot", relative);
        return File.ReadAllText(path);
    }

    [Fact]
    public void Index_hat_Chip_Platz_vor_den_Nutzungsbalken_und_Host_nach_der_Statusleiste()
    {
        var html = Read("index.html");
        var term = html.IndexOf("id=\"guide-term\"", StringComparison.Ordinal);
        var usage = html.IndexOf("id=\"usage-bars\"", StringComparison.Ordinal);
        Assert.True(term > 0 && usage > term, "Platz des Terminal-Hinweises steht in #view-tabs vor #usage-bars");
        Assert.Contains("id=\"guide-offer\"", html);
        var footerEnd = html.IndexOf("</footer>", StringComparison.Ordinal);
        var host = html.IndexOf("id=\"guide-host\"", StringComparison.Ordinal);
        Assert.True(host > footerEnd && host < html.IndexOf("id=\"model-picker\"", StringComparison.Ordinal), "Host der Blase direkt nach der Statusleiste");
        Assert.Contains("role=\"status\"", html[(host - 200)..(host + 300)]);
        // nichts der Anleitung liegt im Terminal-Feld
        var terminalHost = html.IndexOf("id=\"terminal\"", StringComparison.Ordinal);
        Assert.DoesNotContain("guide-", html[terminalHost..(terminalHost + 120)]);
    }

    [Fact]
    public void Reiterleiste_nimmt_den_Chip_bei_Tasten_und_Mausdruck_aus()
    {
        var js = Read("js/view-tabs.js");
        Assert.Matches(new Regex(@"keydown[\s\S]{0,4000}?closest\('\.usage-bars, \.wb-guide-slot'\)|closest\('\.usage-bars'\)[\s\S]{0,200}closest\('\.wb-guide-slot'\)"), js);
        Assert.Matches(new Regex(@"mousedown[\s\S]{0,600}?wb-guide-slot"), js);
        // neue Reiter kommen vor den Chip, nicht dahinter
        Assert.Contains("wb-guide-slot--term", js);
    }

    [Fact]
    public void Seite_reicht_nur_Bridge_Nachrichten_und_zieht_keinen_Fokus()
    {
        var main = Read("js/main.js");
        Assert.Contains("onUserInput", main);
        Assert.Contains("cockpitGuideStep", main);
        Assert.Matches(new Regex(@"keepFocus:\s*true"), main);
        // der Empfänger für Eingaben tut nichts außer dem Schritt: kein send, kein focus im Empfänger
        var m = Regex.Match(main, @"function onGuideTerminalInput\(kind\) \{[\s\S]*?\n\}");
        Assert.True(m.Success, "onGuideTerminalInput vorhanden");
        Assert.DoesNotContain("focus", m.Value.Replace("fokus", ""), StringComparison.Ordinal);
        Assert.DoesNotContain("bridge.send", m.Value);
        // kein innerHTML in den neuen Teilen
        Assert.DoesNotContain("innerHTML", Read("js/guide-cockpit.js"));
    }

    [Fact]
    public void Kopplung_Code_working_steht_im_Tracker()
    {
        // die Konstante der Seite und der Code des Hosts bleiben gleich
        var tracker = File.ReadAllText(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ClaudeCockpit.Core", "Agents", "AgentTracker.Attention.cs")));
        Assert.Contains("NotReadyCodes.Working", tracker);
    }

    [Fact]   // der offene Dialog zeigt nach jedem guide-state den frischen Stand
    public void Cockpit_ruft_beim_guide_state_guideDialog_refresh()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ClaudeCockpit.App", "wwwroot", "js", "main.js"));
        var js = File.ReadAllText(root);
        var from = js.IndexOf("bridge.on('guide-state'", StringComparison.Ordinal);
        Assert.True(from > 0);
        var block = js.Substring(from, js.IndexOf("\n});", from, StringComparison.Ordinal) - from);
        Assert.Contains("guideDialog.refresh()", block);
    }
}
