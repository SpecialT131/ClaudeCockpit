// KittyInputTests.cs – Tests für encodeKitty und kittyAltVSequence (wwwroot/js/kitty-input.js)
// Stand: 2026-10-20
using System.Text.Json;
using Jint;
using Jint.Native;

namespace ClaudeCockpit.App.JsTests;

public sealed class KittyInputTests
{
    /// <summary>ESC (der Testname „Esc“ aus dem Auftrag belegt den Namen).</summary>
    private const string E = "\u001b";

    /// <summary>Auszug des deutschen Layouts, wie navigator.keyboard.getLayoutMap() ihn liefert (code → Taste ohne Modifier).</summary>
    private const string DeLayout =
        "[['KeyY','z'],['KeyZ','y'],['KeyQ','q'],['KeyA','a'],['Slash','-'],['Minus','ß'],['Digit3','3'],['BracketLeft','ü']]";

    /// <summary>Auszug des US-Layouts für getLayoutMap().</summary>
    private const string UsLayout = "[['KeyA','a'],['Digit3','3'],['Slash','/'],['Minus','-']]";

    /// <summary>
    /// Kodiert ein nachgebautes Ereignis. <paramref name="ev"/> ist ein JS-Objektausdruck mit den Feldern, die vom
    /// Standard abweichen; <paramref name="states"/> die Namen, für die getModifierState true liefert;
    /// <paramref name="layout"/> ein Array-Ausdruck für new Map(…) oder null (keine Layout-Tabelle).
    /// </summary>
    private static JsValue EncodeRaw(string ev, bool keyDown, int flags, string? layout, string[] states)
    {
        var js = JsModule.Load("kitty-input.js");
        var evObj = js.Evaluate(
            "({ key: '', code: '', keyCode: 0, shiftKey: false, ctrlKey: false, altKey: false, metaKey: false, " +
            "repeat: false, isComposing: false, " +
            $"getModifierState: name => {JsonSerializer.Serialize(states)}.includes(name), ...({ev}) }})");
        return layout is null
            ? js.Invoke("encodeKitty", evObj, keyDown, flags)
            : js.Invoke("encodeKitty", evObj, keyDown, flags, js.Evaluate($"new Map({layout})"));
    }

    private static string Encode(string ev, int flags, bool keyDown = true, string? layout = null, params string[] states)
    {
        var result = EncodeRaw(ev, keyDown, flags, layout, states);
        Assert.True(result.IsString(), $"Erwartet eine Sequenz, erhalten: {result}");
        return result.AsString();
    }

    private static void AssertText(string ev, int flags, bool keyDown = true, string? layout = null, params string[] states)
    {
        var result = EncodeRaw(ev, keyDown, flags, layout, states);
        Assert.True(result.IsNull(), $"Erwartet null (Text/Altkodierung über win32), erhalten: {result}");
    }

    private const string Enter = "key:'Enter',code:'Enter',keyCode:13";
    private const string EscapeKey = "key:'Escape',code:'Escape',keyCode:27";
    private const string LetterA = "key:'a',code:'KeyA',keyCode:65";

    // ---- Tests aus dem Auftrag ----

    [Fact]
    public void Strg_Enter() =>
        // KKP „Disambiguate“: ctrl+key als CSI u; ENTER = 13 u; Modifier 1 + ctrl (4) = 5.
        Assert.Equal(E + "[13;5u", Encode($"{{{Enter},ctrlKey:true}}", 1));

    [Fact]
    public void Shift_Enter() =>
        // Modifier 1 + shift (1) = 2. WT: „Return, Tab, and Backspace are encoded with CSI u even if only the Shift is
        // held“ (KKP nennt Umschalt+Enter nicht ausdrücklich; Claude unterscheidet so die neue Zeile vom Abschicken).
        Assert.Equal(E + "[13;2u", Encode($"{{{Enter},shiftKey:true}}", 1));

    [Fact]
    public void Esc() =>
        // KKP: „Turning on this flag will cause the terminal to report the Esc […] keys using CSI u“; ESCAPE = 27 u,
        // ohne Modifier entfällt das Feld.
        Assert.Equal(E + "[27u", Encode($"{{{EscapeKey}}}", 1));

    [Fact]
    public void Strg_Minus() =>
        // Code der Taste = Unicode-Zeichen der unverschobenen Taste: „-“ = 45 (KKP „Key codes“).
        Assert.Equal(E + "[45;5u", Encode("{key:'-',code:'Minus',keyCode:189,ctrlKey:true}", 1));

    [Fact]
    public void Strg_Enter_losgelassen()
    {
        // Abweichung vom Auftrag (task-12-notes.md): Der Auftrag erwartet bei Flags 3 „ESC[13;5:3u“. KKP „Report event
        // types“: „The Enter, Tab and Backspace keys will not have release events unless Report all keys as escape codes
        // is also set“; WT lässt das Loslassen dort ebenso weg. Bei Flags 3 also nichts (null = win32-Weg, die ConPTY
        // macht aus einem Loslassen keine Eingabe), erst mit Flag 8 (1 + 2 + 8 = 11) das Loslassen „:3“.
        AssertText($"{{{Enter},ctrlKey:true}}", 3, keyDown: false);
        Assert.Equal(E + "[13;5:3u", Encode($"{{{Enter},ctrlKey:true}}", 11, keyDown: false));
        // Ein Buchstabe hat bei Flags 3 sein Loslassen (WT: „ReportEventTypes implies that CSI u is used for all key up
        // events“); Modifier 1 („If no modifiers are present, the modifiers field must have the value 1“), Art 3.
        Assert.Equal(E + "[97;1:3u", Encode($"{{{LetterA}}}", 3, keyDown: false));
    }

    [Fact]
    public void Buchstabe_ohne_Modifier_geht_als_Text()
    {
        // KKP: „Key events that generate text […] the text is sent directly“ – auch mit Flag 4 (nur Zusatz zu
        // Escape-Codes) und Flag 2 (Drücken eines Textes bleibt Text).
        AssertText($"{{{LetterA}}}", 1);
        AssertText($"{{{LetterA}}}", 5);
        AssertText($"{{{LetterA}}}", 3);
        // Umschalt allein erzeugt Text („A“), kein CSI u (KKP „Legacy text keys“, WT: Modifier > Umschalt).
        AssertText("{key:'A',code:'KeyA',keyCode:65,shiftKey:true}", 5);
    }

    // ---- Buchstaben mit Modifiern, Leertaste (Flag 1) ----

    [Fact]
    public void Buchstaben_mit_Modifiern()
    {
        Assert.Equal(E + "[97;5u", Encode($"{{{LetterA},ctrlKey:true}}", 1));
        Assert.Equal(E + "[97;3u", Encode($"{{{LetterA},altKey:true}}", 1));
        Assert.Equal(E + "[97;7u", Encode($"{{{LetterA},ctrlKey:true,altKey:true}}", 1));
        // KKP: „If the user presses, for example, ctrl+shift+a the escape code would be CSI 97;modifiers u. It must
        // not be CSI 65; modifiers u.“ – Chromium meldet hier ev.key = „A“.
        Assert.Equal(E + "[97;6u", Encode("{key:'A',code:'KeyA',keyCode:65,ctrlKey:true,shiftKey:true}", 1));
        Assert.Equal(E + "[97;4u", Encode("{key:'A',code:'KeyA',keyCode:65,altKey:true,shiftKey:true}", 1));
        // Strg+C ist mit Kitty keine Steuerzeichen-Taste mehr (KKP: „ctrl+c will no longer generate the SIGINT
        // signal, but instead be delivered as a CSI u escape code“).
        Assert.Equal(E + "[99;5u", Encode("{key:'c',code:'KeyC',keyCode:67,ctrlKey:true}", 1));
        Assert.Equal(E + "[32;5u", Encode("{key:' ',code:'Space',keyCode:32,ctrlKey:true}", 1));
        AssertText("{key:' ',code:'Space',keyCode:32,shiftKey:true}", 1);
    }

    [Fact]
    public void Sperrtasten_nur_bei_Funktionstasten()
    {
        // KKP: „Note that the Lock modifiers are not reported for text producing keys“; bei Funktionstasten gilt
        // „If a modifier is active […] or the lock (for caps lock/num lock) is enabled, the key event must have the bit“:
        // caps_lock 64, num_lock 128.
        Assert.Equal(E + "[97;5u", Encode("{key:'A',code:'KeyA',keyCode:65,ctrlKey:true}", 1, states: ["CapsLock", "NumLock"]));
        Assert.Equal(E + "[27;129u", Encode($"{{{EscapeKey}}}", 1, states: "NumLock"));
        Assert.Equal(E + "[13;133u", Encode($"{{{Enter},ctrlKey:true}}", 1, states: "NumLock"));
        Assert.Equal(E + "[13;66u", Encode($"{{{Enter},shiftKey:true}}", 1, states: "CapsLock"));
        // Pfeiltasten in der Form CSI 1 … D tragen die Sperrtasten nicht (WT: nur bei Funktionstasten mit CSI u).
        Assert.Equal(E + "[D", Encode("{key:'ArrowLeft',code:'ArrowLeft',keyCode:37}", 1, states: "NumLock"));
    }

    // ---- Esc, Backspace, Tab, Enter (Flag 1) ----

    [Fact]
    public void Enter_Tab_Backspace_ohne_Modifier_bleiben_klassisch()
    {
        // KKP: „The only exceptions are the Enter, Tab and Backspace keys which still generate the same bytes as in
        // legacy mode“ – 0x0d, 0x09, 0x7f (Tabelle „C0 controls“).
        Assert.Equal("\r", Encode($"{{{Enter}}}", 1));
        Assert.Equal("\t", Encode("{key:'Tab',code:'Tab',keyCode:9}", 1));
        Assert.Equal("\u007f", Encode("{key:'Backspace',code:'Backspace',keyCode:8}", 1));
    }

    [Fact]
    public void Enter_Tab_Backspace_mit_Modifier_als_CSI_u()
    {
        // KKP Funktionstasten: TAB 9 u, BACKSPACE 127 u, ENTER 13 u; mit Flag 1 und Modifier CSI u (WT, Zitat oben).
        Assert.Equal(E + "[9;2u", Encode("{key:'Tab',code:'Tab',keyCode:9,shiftKey:true}", 1));
        Assert.Equal(E + "[127;5u", Encode("{key:'Backspace',code:'Backspace',keyCode:8,ctrlKey:true}", 1));
        Assert.Equal(E + "[127;3u", Encode("{key:'Backspace',code:'Backspace',keyCode:8,altKey:true}", 1));
        Assert.Equal(E + "[13;3u", Encode($"{{{Enter},altKey:true}}", 1));
        Assert.Equal(E + "[27;5u", Encode($"{{{EscapeKey},ctrlKey:true}}", 1));
    }

    // ---- Pfeiltasten, Pos1/Ende, Einfg/Entf, Bild (Flag 1) ----

    [Fact]
    public void Pfeiltasten_und_Bewegungstasten()
    {
        // KKP: „CSI 1; modifier [~ABCDEFHPQS]“, „if no modifiers are present the parameters are omitted entirely“;
        // LEFT 1 D, UP 1 A, RIGHT 1 C, DOWN 1 B, HOME 1 H, END 1 F, INSERT 2 ~, DELETE 3 ~, PAGE_UP 5 ~, PAGE_DOWN 6 ~.
        Assert.Equal(E + "[D", Encode("{key:'ArrowLeft',code:'ArrowLeft',keyCode:37}", 1));
        Assert.Equal(E + "[1;5A", Encode("{key:'ArrowUp',code:'ArrowUp',keyCode:38,ctrlKey:true}", 1));
        Assert.Equal(E + "[1;2C", Encode("{key:'ArrowRight',code:'ArrowRight',keyCode:39,shiftKey:true}", 1));
        Assert.Equal(E + "[B", Encode("{key:'ArrowDown',code:'ArrowDown',keyCode:40}", 1));
        Assert.Equal(E + "[H", Encode("{key:'Home',code:'Home',keyCode:36}", 1));
        Assert.Equal(E + "[1;3F", Encode("{key:'End',code:'End',keyCode:35,altKey:true}", 1));
        Assert.Equal(E + "[2~", Encode("{key:'Insert',code:'Insert',keyCode:45}", 1));
        Assert.Equal(E + "[3;5~", Encode("{key:'Delete',code:'Delete',keyCode:46,ctrlKey:true}", 1));
        Assert.Equal(E + "[5~", Encode("{key:'PageUp',code:'PageUp',keyCode:33}", 1));
        Assert.Equal(E + "[6;2~", Encode("{key:'PageDown',code:'PageDown',keyCode:34,shiftKey:true}", 1));
    }

    // ---- F-Tasten (Flag 1) ----

    [Fact]
    public void F_Tasten()
    {
        // KKP: F1 „1 P“, F2 „1 Q“, F3 „13 ~“ (CSI R entfiel wegen der Cursor-Positionsmeldung), F4 „1 S“, F5 15 ~ …
        // F12 24 ~; mit Modifier „CSI 1;5P“.
        Assert.Equal(E + "[P", Encode("{key:'F1',code:'F1',keyCode:112}", 1));
        Assert.Equal(E + "[Q", Encode("{key:'F2',code:'F2',keyCode:113}", 1));
        Assert.Equal(E + "[13~", Encode("{key:'F3',code:'F3',keyCode:114}", 1));
        Assert.Equal(E + "[S", Encode("{key:'F4',code:'F4',keyCode:115}", 1));
        Assert.Equal(E + "[15~", Encode("{key:'F5',code:'F5',keyCode:116}", 1));
        Assert.Equal(E + "[24~", Encode("{key:'F12',code:'F12',keyCode:123}", 1));
        Assert.Equal(E + "[1;5P", Encode("{key:'F1',code:'F1',keyCode:112,ctrlKey:true}", 1));
        Assert.Equal(E + "[15;2~", Encode("{key:'F5',code:'F5',keyCode:116,shiftKey:true}", 1));
        // WT weicht ab: F13–F20 in der Altkodierung (F13 = CSI 25 ~), KKP nennt F13 = 57376 u. Wir folgen WT.
        Assert.Equal(E + "[25~", Encode("{key:'F13',code:'F13',keyCode:124}", 1));
    }

    [Fact]
    public void Tasten_die_WT_klassisch_oder_gar_nicht_sendet()
    {
        // WT weicht von KKP ab: Pause sendet ^Z (KKP: PAUSE 57362 u), die Menütaste und Druck senden mit Flag 1 nichts
        // (KKP: MENU 57363 u, PRINT_SCREEN 57361 u). null = win32-Weg; die ConPTY erzeugt dieselben Bytes (Altkodierung).
        Assert.Equal("\u001a", Encode("{key:'Pause',code:'Pause',keyCode:19}", 1));
        AssertText("{key:'ContextMenu',code:'ContextMenu',keyCode:93}", 1);
        AssertText("{key:'PrintScreen',code:'PrintScreen',keyCode:44}", 1);
        // Mit Flag 8 meldet auch WT sie als CSI u.
        Assert.Equal(E + "[57363u", Encode("{key:'ContextMenu',code:'ContextMenu',keyCode:93}", 8));
    }

    // ---- Ziffernblock (Flag 1) ----

    [Fact]
    public void Ziffernblock_als_eigene_Tasten()
    {
        // KKP: „all non text keypad keys will be reported as separate keys with CSI u“; KP_0 57399 … KP_ENTER 57414,
        // KP_END 57424. WT weicht ab und meldet mit Flag 1 alle Ziffernblock-Tasten so, auch die Ziffern und Zeichen,
        // die mit NumLock Text sind. NumLock an = Bit 128.
        Assert.Equal(E + "[57400;129u", Encode("{key:'1',code:'Numpad1',keyCode:97}", 1, states: "NumLock"));
        Assert.Equal(E + "[57414;129u", Encode("{key:'Enter',code:'NumpadEnter',keyCode:13}", 1, states: "NumLock"));
        Assert.Equal(E + "[57414u", Encode("{key:'Enter',code:'NumpadEnter',keyCode:13}", 1));
        // Ohne NumLock meldet Chromium VK_END für die 1 des Ziffernblocks: KP_END.
        Assert.Equal(E + "[57424u", Encode("{key:'End',code:'Numpad1',keyCode:35}", 1));
        Assert.Equal(E + "[57413;5u", Encode("{key:'+',code:'NumpadAdd',keyCode:107,ctrlKey:true}", 1));
    }

    [Fact]
    public void Alt_und_Ziffernblock_bleibt_Windows_überlassen()
    {
        // WT: „If it's a numeric keypad key, and Alt is pressed (but not Ctrl), then this is an Alt-Numpad
        // composition, and we should ignore these keys.“ null = win32-Weg (die ConPTY setzt das Zeichen zusammen).
        AssertText("{key:'1',code:'Numpad1',keyCode:97,altKey:true}", 1, states: "NumLock");
    }

    // ---- Flag 4: alternative Tasten ----

    [Fact]
    public void Alternative_Tasten_für_Umschalt_und_Buchstabe()
    {
        // KKP „Key codes“: „the terminal can send two additional Unicode codepoints, the shifted key and base layout
        // key, separated by colons“; „the shifted key must be present only if shift is also present“; „Report
        // alternate keys […] only key events represented as escape codes due to the other enhancements“.
        // WT: Die Basistaste entfällt, wenn sie dem Code der Taste gleicht.
        Assert.Equal(E + "[97:65;6u", Encode("{key:'A',code:'KeyA',keyCode:65,ctrlKey:true,shiftKey:true}", 5));
        Assert.Equal(E + "[97:65;4u", Encode("{key:'A',code:'KeyA',keyCode:65,altKey:true,shiftKey:true}", 5));
        // Mit CapsLock und Umschalt liefert Windows „a“; die verschobene Taste ist trotzdem „A“ (WT: ohne CapsLock).
        Assert.Equal(E + "[97:65;6u", Encode("{key:'a',code:'KeyA',keyCode:65,ctrlKey:true,shiftKey:true}", 5, states: "CapsLock"));
        // Umschalt allein bleibt Text (Flag 4 macht aus Text keinen Escape-Code).
        AssertText("{key:'A',code:'KeyA',keyCode:65,shiftKey:true}", 5);
        // Ohne Umschalt keine verschobene Taste, gleiche Basistaste entfällt.
        Assert.Equal(E + "[97;5u", Encode($"{{{LetterA},ctrlKey:true}}", 5));
        // US-Layout: Strg+Umschalt+3 → 3 (51) und „#“ (35).
        Assert.Equal(E + "[51:35;6u", Encode("{key:'#',code:'Digit3',keyCode:51,ctrlKey:true,shiftKey:true}", 5, layout: UsLayout));
        // Funktionstasten: keine verschobene Taste, Basistaste gleich → nur der Code (Claude: Umschalt+Enter).
        Assert.Equal(E + "[13;2u", Encode($"{{{Enter},shiftKey:true}}", 5));
        Assert.Equal(E + "[27u", Encode($"{{{EscapeKey}}}", 5));
    }

    [Fact]
    public void Alternative_Tasten_im_deutschen_Layout()
    {
        Assert.Equal(E + "[122::121;5u", Encode("{key:'z',code:'KeyY',keyCode:90,ctrlKey:true}", 5, layout: DeLayout));
        // Strg+- (deutsche Minustaste = physisch „/“ 47).
        Assert.Equal(E + "[45::47;5u", Encode("{key:'-',code:'Slash',keyCode:189,ctrlKey:true}", 5, layout: DeLayout));
        Assert.Equal(E + "[45;5u", Encode("{key:'-',code:'Slash',keyCode:189,ctrlKey:true}", 1, layout: DeLayout));
        // Strg+Umschalt+-: Code „-“ (aus der Layout-Tabelle), verschoben „_“ 95, Basistaste „/“ 47.
        Assert.Equal(E + "[45:95:47;6u", Encode("{key:'_',code:'Slash',keyCode:189,ctrlKey:true,shiftKey:true}", 5, layout: DeLayout));
        // Strg+Umschalt+3: „3“ und „§“ 167.
        Assert.Equal(E + "[51:167;6u", Encode("{key:'§',code:'Digit3',keyCode:51,ctrlKey:true,shiftKey:true}", 5, layout: DeLayout));
        // Strg+ü: Code „ü“ 252, Basistaste „[“ 91.
        Assert.Equal(E + "[252::91;5u", Encode("{key:'ü',code:'BracketLeft',keyCode:186,ctrlKey:true}", 5, layout: DeLayout));
    }

    [Fact]
    public void Ohne_Layout_Tabelle_und_mit_Umschalt_klassisch()
    {
        // Ohne getLayoutMap kennt das Cockpit die unverschobene Taste zu „_“ nicht (WT fragt dafür ToUnicodeEx).
        // Dann wie WT bei einer nicht abbildbaren Taste: Altkodierung (null = win32-Weg; Strg+Umschalt+- → 0x1F).
        AssertText("{key:'_',code:'Slash',keyCode:189,ctrlKey:true,shiftKey:true}", 5);
        // Buchstaben gehen ohne Tabelle (Kleinbuchstabe von ev.key).
        Assert.Equal(E + "[97:65;6u", Encode("{key:'A',code:'KeyA',keyCode:65,ctrlKey:true,shiftKey:true}", 5));
    }

    [Fact]
    public void Leertaste_mit_Umschalt_ohne_Layout_Tabelle()
    {
        // getLayoutMap() liefert nur „writing system keys“, die Leertaste fehlt. Sie ist in jedem Layout „ “; WT nimmt ToUnicodeEx(VK_SPACE) ohne Modifier (getKittyBaseKey).
        // Flag 1: Strg+Umschalt = 1 + 1 + 4, Alt+Umschalt = 1 + 1 + 2.
        Assert.Equal(E + "[32;6u", Encode("{key:' ',code:'Space',keyCode:32,ctrlKey:true,shiftKey:true}", 1));
        Assert.Equal(E + "[32;4u", Encode("{key:' ',code:'Space',keyCode:32,altKey:true,shiftKey:true}", 1));
        Assert.Equal(E + "[32;6u", Encode("{key:' ',code:'Space',keyCode:32,ctrlKey:true,shiftKey:true}", 1, layout: DeLayout));
        // Flag 4: WT getKittyShiftedKey (ToUnicodeEx mit Umschalt) liefert ebenfalls „ “ und lässt es nicht weg, wenn es
        // dem Code gleicht; die US-Basistaste „ “ gleicht dem Code und entfällt.
        Assert.Equal(E + "[32:32;6u", Encode("{key:' ',code:'Space',keyCode:32,ctrlKey:true,shiftKey:true}", 5));
        // Umschalt+Leertaste allein bleibt Text.
        AssertText("{key:' ',code:'Space',keyCode:32,shiftKey:true}", 5);
    }

    [Fact]
    public void Ziffernblock_Geteilt_hat_die_Basistaste_Schrägstrich()
    {
        // WT bildet die Basistaste mit MapVirtualKeyExW(scanCode, MAPVK_VSC_TO_VK_EX, US) aus dem
        // Scan-Code ohne E0 (getKittyUSBaseKey, release-1.25). Für Ziffernblock-/ ist das 0x35 → VK_OEM_2 (0xBF),
        // gemessen 2026-10-20 (Carry-Welle B) → ToUnicodeEx im US-Layout „/“ 47. KP_DIVIDE 57410 ≠ 47 → gemeldet.
        Assert.Equal(E + "[57410::47;129u", Encode("{key:'/',code:'NumpadDivide',keyCode:111}", 5, states: "NumLock"));
        Assert.Equal(E + "[57410::47u", Encode("{key:'/',code:'NumpadDivide',keyCode:111}", 5));
        Assert.Equal(E + "[57410u", Encode("{key:'/',code:'NumpadDivide',keyCode:111}", 1));
        // Die übrigen Rechenzeichen bilden auf ihre eigene VK ab (0x37 → VK_MULTIPLY usw., gemessen) → Basistaste entfällt.
        Assert.Equal(E + "[57411u", Encode("{key:'*',code:'NumpadMultiply',keyCode:106}", 5));
    }

    [Fact]
    public void Ziffernblock_mit_alternativer_Taste_wie_WT()
    {
        // WT bildet die Basistaste über den Scan-Code im US-Layout (MapVirtualKeyEx → VK_END für die 1 des
        // Ziffernblocks, gemessen 2026-10-20) und meldet sie, weil sie vom Code abweicht: KP_1 57400, KP_END 57424.
        Assert.Equal(E + "[57400::57424;129u", Encode("{key:'1',code:'Numpad1',keyCode:97}", 5, states: "NumLock"));
        Assert.Equal(E + "[57414u", Encode("{key:'Enter',code:'NumpadEnter',keyCode:13}", 5));
    }

    // ---- AltGr ----

    [Fact]
    public void AltGr_Zeichen_gehen_als_Text()
    {
        // KKP „Text as code points“: „the alt modifier is consumed by the OS itself to produce the text“; WT: AltGr
        // ist eine Ebene, kein Modifier. Strg+Alt links ergibt im deutschen Layout ebenfalls „@“ (WT: gültiges Zeichen
        // bei Strg+Alt = AltGr).
        AssertText("{key:'@',code:'KeyQ',keyCode:81,ctrlKey:true,altKey:true}", 5, layout: DeLayout, states: "AltGraph");
        AssertText("{key:'@',code:'KeyQ',keyCode:81,ctrlKey:true,altKey:true}", 5, layout: DeLayout);
        AssertText("{key:'€',code:'KeyE',keyCode:69,ctrlKey:true,altKey:true}", 1, states: "AltGraph");
        // US-Layout: Strg+Alt+Q erzeugt kein Zeichen (Chromium meldet „q“) → echtes Strg+Alt.
        Assert.Equal(E + "[113;7u", Encode("{key:'q',code:'KeyQ',keyCode:81,ctrlKey:true,altKey:true}", 1));
    }

    // ---- Wiederholung ----

    [Fact]
    public void Wiederholung_ohne_Flag_2_ist_ein_Drücken()
    {
        // KKP „Report event types“: „Normally only key press events are reported and key repeat events are treated as
        // key press events.“ (Windows-Terminal-Fehler #20499 nicht nachbauen; Diktat im Haltemodus braucht sie.)
        Assert.Equal(E + "[13;5u", Encode($"{{{Enter},ctrlKey:true,repeat:true}}", 1));
        Assert.Equal(E + "[13;5u", Encode($"{{{Enter},ctrlKey:true,repeat:true}}", 5));
        AssertText("{key:' ',code:'Space',keyCode:32,repeat:true}", 5);
        // Mit Flag 2: Art 2 (KKP: „The repeat type is 2“).
        Assert.Equal(E + "[13;5:2u", Encode($"{{{Enter},ctrlKey:true,repeat:true}}", 3));
        Assert.Equal(E + "[1;1:2D", Encode("{key:'ArrowLeft',code:'ArrowLeft',keyCode:37,repeat:true}", 3));
        // Text wiederholt sich als Text (KKP: Ereignisse mit Text sind reiner Text).
        AssertText($"{{{LetterA},repeat:true}}", 3);
    }

    // ---- Flag 2: Loslassen ----

    [Fact]
    public void Loslassen_mit_Flag_2()
    {
        // KKP: „The release type is 3“; „If no modifiers are present, the modifiers field must have the value 1“.
        Assert.Equal(E + "[27;1:3u", Encode($"{{{EscapeKey}}}", 3, keyDown: false));
        Assert.Equal(E + "[1;1:3D", Encode("{key:'ArrowLeft',code:'ArrowLeft',keyCode:37}", 3, keyDown: false));
        Assert.Equal(E + "[1;1:3P", Encode("{key:'F1',code:'F1',keyCode:112}", 3, keyDown: false));
        Assert.Equal(E + "[99;5:3u", Encode("{key:'c',code:'KeyC',keyCode:67,ctrlKey:true}", 3, keyDown: false));
        // Tab und Backspace: kein Loslassen ohne Flag 8 (KKP-Hinweis wie bei Enter); Modifier-Tasten ohne Flag 8 gar
        // nicht (KKP: „with this mode [8], events for pressing modifier keys are reported“).
        AssertText("{key:'Tab',code:'Tab',keyCode:9}", 3, keyDown: false);
        AssertText("{key:'Backspace',code:'Backspace',keyCode:8}", 3, keyDown: false);
        AssertText("{key:'Shift',code:'ShiftLeft',keyCode:16}", 3, keyDown: false);
        // Ohne Flag 2 kein Loslassen (KKP: „Normally only key press events are reported“).
        AssertText($"{{{EscapeKey}}}", 1, keyDown: false);
        AssertText($"{{{EscapeKey}}}", 5, keyDown: false);
    }

    // ---- Flag 8 und 16 ----

    [Fact]
    public void Alle_Tasten_als_Escape_Code_mit_Flag_8()
    {
        // KKP „Report all keys as escape codes“: „text will not be sent, instead only key events“, „events for
        // pressing modifier keys are reported“, „all keys are reported as escape codes, including Enter, Tab,
        // Backspace“; Sperrtasten bei allen Tasten. LEFT_SHIFT 57441, LEFT_CONTROL 57442, RIGHT_ALT 57449.
        Assert.Equal(E + "[97u", Encode($"{{{LetterA}}}", 8));
        Assert.Equal(E + "[97;2u", Encode("{key:'A',code:'KeyA',keyCode:65,shiftKey:true}", 8));
        Assert.Equal(E + "[97;65u", Encode("{key:'A',code:'KeyA',keyCode:65}", 8, states: "CapsLock"));
        Assert.Equal(E + "[13u", Encode($"{{{Enter}}}", 8));
        Assert.Equal(E + "[127u", Encode("{key:'Backspace',code:'Backspace',keyCode:8}", 8));
        // KKP „Modifiers“: Beim Drücken einer Modifier-Taste ist ihr Bit gesetzt, beim Loslassen nicht.
        Assert.Equal(E + "[57441;2u", Encode("{key:'Shift',code:'ShiftLeft',keyCode:16,shiftKey:true}", 8));
        Assert.Equal(E + "[57441;1:3u", Encode("{key:'Shift',code:'ShiftLeft',keyCode:16}", 10, keyDown: false));
        Assert.Equal(E + "[57447;2u", Encode("{key:'Shift',code:'ShiftRight',keyCode:16,shiftKey:true}", 8));
        Assert.Equal(E + "[57442;5u", Encode("{key:'Control',code:'ControlLeft',keyCode:17,ctrlKey:true}", 8));
        // Die AltGr-Taste selbst erzeugt kein Zeichen: Strg+Alt wie bei WT.
        Assert.Equal(E + "[57449;7u",
            Encode("{key:'AltGraph',code:'AltRight',keyCode:18,ctrlKey:true,altKey:true}", 8, states: "AltGraph"));
        Assert.Equal(E + "[13;1:3u", Encode($"{{{Enter}}}", 10, keyDown: false));
        // Wiederholte Modifier-Tasten meldet WT nie („Suppress modifier key events at all times“).
        AssertText("{key:'Shift',code:'ShiftLeft',keyCode:16,shiftKey:true,repeat:true}", 10);
    }

    [Fact]
    public void Text_als_Codepunkte_mit_Flag_16()
    {
        // KKP „Text as code points“: „shift+a -> CSI 97 ; 2 ; 65 u“; ohne Modifier leeres Feld („alt+a -> CSI 0 ; ;
        // 229 u“); „The associated text must not contain control codes“; WT: nicht beim Loslassen.
        Assert.Equal(E + "[97;2;65u", Encode("{key:'A',code:'KeyA',keyCode:65,shiftKey:true}", 24));
        Assert.Equal(E + "[97;;97u", Encode($"{{{LetterA}}}", 24));
        Assert.Equal(E + "[97;5u", Encode($"{{{LetterA},ctrlKey:true}}", 24));
        Assert.Equal(E + "[97;1:3u", Encode($"{{{LetterA}}}", 26, keyDown: false));
        Assert.Equal(E + "[13u", Encode($"{{{Enter}}}", 24));
    }

    // ---- Was nicht kodiert wird ----

    [Fact]
    public void Ohne_Flags_1_2_8_gilt_die_Altkodierung()
    {
        // Flags 4 und 16 allein ändern keine Taste (KKP: Flag 4 „only key events represented as escape codes due to
        // the other enhancements“, Flag 16 „undefined if used without“ Flag 8). WT kodiert dann klassisch – das macht
        // die ConPTY aus dem win32-input-mode genauso (null).
        AssertText($"{{{Enter},shiftKey:true}}", 4);
        AssertText($"{{{EscapeKey}}}", 16);
        AssertText($"{{{LetterA},ctrlKey:true}}", 20);
        AssertText($"{{{Enter},ctrlKey:true}}", 0);
        // Nur fünf Bits zählen (WT: „flags &= KittyKeyboardProtocolFlags::All“).
        AssertText($"{{{EscapeKey}}}", 32);
        Assert.Equal(E + "[27u", Encode($"{{{EscapeKey}}}", 33));
    }

    [Fact]
    public void Komposition_tote_Taste_und_Modifier_ohne_Flag_8_an_xterm_oder_win32()
    {
        // Komposition/IME und tote Tasten behandelt xterm.js (wie beim win32-Encoder); Modifier-Tasten ohne Flag 8
        // meldet KKP nicht, die ConPTY macht aus dem win32-Ereignis ebenfalls keine Eingabe.
        AssertText("{key:'a',code:'KeyA',keyCode:229,isComposing:true}", 1);
        AssertText("{key:'Process',code:'KeyA',keyCode:229}", 1);
        AssertText("{key:'Dead',code:'Backquote',keyCode:220}", 1);
        AssertText("{key:'Dead',code:'Backquote',keyCode:220}", 3, keyDown: false);
        AssertText("{key:'Shift',code:'ShiftLeft',keyCode:16,shiftKey:true}", 5);
        AssertText("{key:'Control',code:'ControlLeft',keyCode:17,ctrlKey:true}", 5);
        AssertText("{key:'Meta',code:'MetaLeft',keyCode:91,metaKey:true}", 1);
    }

    // ---- Alt+V (Bild einfügen) ----

    [Fact]
    public void Alt_V_mit_Kitty()
    {
        var js = JsModule.Load("kitty-input.js");
        // Flag 1: nur das Drücken von V mit Alt (Alt selbst und das Loslassen meldet KKP ohne Flag 2/8 nicht).
        Assert.Equal(E + "[118;3u", js.Invoke("kittyAltVSequence", 5).AsString());
        // Flag 2: dazu das Loslassen von V (Alt ist dabei noch gedrückt).
        Assert.Equal(E + "[118;3u" + E + "[118;3:3u", js.Invoke("kittyAltVSequence", 3).AsString());
        // Flag 8 (mit 2): Alt drücken, V drücken, V los, Alt los.
        Assert.Equal(E + "[57443;3u" + E + "[118;3u" + E + "[118;3:3u" + E + "[57443;1:3u",
            js.Invoke("kittyAltVSequence", 11).AsString());
        // Ohne Flag 1 oder 8 (z. B. 2 oder 4): leer – der Aufrufer schickt Alt+V über den win32-input-mode.
        Assert.Equal("", js.Invoke("kittyAltVSequence", 4).AsString());
        Assert.Equal("", js.Invoke("kittyAltVSequence", 2).AsString());
        Assert.Equal("", js.Invoke("kittyAltVSequence", 0).AsString());
    }
}
