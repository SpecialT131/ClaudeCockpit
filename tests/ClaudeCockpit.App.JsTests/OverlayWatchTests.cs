// OverlayWatchTests.cs – Tests für overlay-watch.js
// Zweck: prüft ohne Fenster, dass changed() den Rückruf auslöst und overlaps(rect) nur bei einem offenen Teil mit schneidendem
//        Rechteck wahr ist; ein Teil, dessen Zustand oder Lage sich nicht lesen lässt, gilt als überdeckend (sicher verborgen).
//        FakeRegister – ein Schein-Register für die Verhaltenstests der Teile (ModelSwitchTests,
//        GitStatusTests, EditorChoiceTests, CloseBackgroundTests): Es steht als globalThis.testOverlays bereit, bevor die Teile
//        angelegt werden, und zählt track und changed.
//        anyOpen(except) – ist irgendein Teil offen (außer dem genannten)?
// Stand: 2026-11-19
namespace ClaudeCockpit.App.JsTests;

public sealed class OverlayWatchTests
{
    /// <summary>Schein-Register vor dem Aufbau eines Teils: parts (je track { isOpen, rect }), changes (Zahl der changed()).</summary>
    internal const string FakeRegister = """
        const ovl = {
          parts: [], changes: 0,
          track(isOpen, rect) { this.parts.push({ isOpen, rect }); return () => {}; },
          changed() { this.changes++; },
        };
        globalThis.testOverlays = ovl;

        """;

    private static void Check(string body) => JsModule.Load("overlay-watch.js").Check(body);

    [Fact]
    public void Changed_ruft_onChange() => Check("""
        let calls = 0;
        const watch = createOverlayWatch(() => { calls++; });
        watch.changed();
        watch.changed();
        eq(calls, 2, 'je changed() ein Rückruf');
        const quiet = createOverlayWatch(null);
        quiet.changed();
        eq(quiet.overlaps({ left: 0, top: 0, right: 10, bottom: 10 }), false, 'ohne Rückruf und ohne Teile: wirft nicht, nichts überdeckt');
        """);

    [Fact]
    public void Overlaps_nur_bei_offenem_Teil_mit_schneidendem_Rechteck() => Check("""
        const watch = createOverlayWatch(() => {});
        let menuOpen = false;
        let menuRect = { left: 1700, top: 600, right: 1900, bottom: 860 };
        watch.track(() => menuOpen, () => menuRect);
        const area = { left: 1300, top: 80, right: 1900, bottom: 860 };
        eq(watch.overlaps(area), false, 'Menü zu: nichts überdeckt');
        menuOpen = true;
        eq(watch.overlaps(area), true, 'Menü offen und schneidet');
        menuRect = { left: 900, top: 600, right: 1100, bottom: 860 };
        eq(watch.overlaps(area), false, 'Menü offen, aber daneben');
        const stop = watch.track(() => true, () => ({ left: 0, top: 0, right: 2000, bottom: 1000 }));
        eq(watch.overlaps(area), true, 'zweiter Teil (Dialog über der ganzen Seite)');
        stop();
        eq(watch.overlaps(area), false, 'abgemeldet zählt nicht mehr');
        watch.track(() => { throw new Error('x'); }, () => menuRect);
        eq(watch.overlaps(area), true, 'Zustand nicht lesbar: sicher überdeckt');
        """);

    // Der Diktat-Knopf startet nicht, solange ein überlagerndes Element offen ist –
    // sein eigenes Menü zählt nicht (es schließt beim Druck auf den Knopf).
    [Fact]
    public void AnyOpen_sieht_offene_Teile_ausser_dem_genannten() => Check("""
        const watch = createOverlayWatch(() => {});
        eq(watch.anyOpen(), false, 'ohne Teile');
        let a = false, b = false;
        const isA = () => a;
        watch.track(isA, () => ({}));
        const stopB = watch.track(() => b, () => ({}));
        eq(watch.anyOpen(), false, 'alle zu');
        a = true;
        eq([watch.anyOpen(), watch.anyOpen(isA)], [true, false], 'A offen; ohne A nichts');
        b = true;
        eq(watch.anyOpen(isA), true, 'B offen');
        stopB();
        eq(watch.anyOpen(isA), false, 'B abgemeldet');
        watch.track(() => { throw new Error('x'); }, () => ({}));
        eq(watch.anyOpen(isA), true, 'Zustand nicht lesbar: gilt als offen');
        """);

    [Fact]
    public void Lage_nicht_lesbar_gilt_als_ueberdeckend() => Check("""
        const watch = createOverlayWatch(() => {});
        watch.track(() => true, () => { throw new Error('x'); });
        eq(watch.overlaps({ left: 0, top: 0, right: 10, bottom: 10 }), true, 'Lage nicht lesbar: sicher überdeckt');
        const other = createOverlayWatch(() => {});
        other.track(() => false, () => { throw new Error('x'); });
        eq(other.overlaps({ left: 0, top: 0, right: 10, bottom: 10 }), false, 'zu: die Lage wird gar nicht gelesen');
        """);
}
