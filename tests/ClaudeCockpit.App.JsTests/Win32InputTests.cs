// Win32InputTests.cs – Tests für encodeKey und altVSequence (wwwroot/js/win32-input.js, Sc-Tabelle scancodes.js)
// Stand: 2026-10-20
using System.Text.Json;
using Jint;
using Jint.Native;

namespace ClaudeCockpit.App.JsTests;

public sealed class Win32InputTests
{
    /// <summary>Auszug der gemessenen DE-Tabelle: Strg+ü = 27, Strg+Umschalt+Minus = 31.</summary>
    private const string DeTable = "{ ctrl: { 186: 27 }, ctrlShift: { 189: 31 } }";

    /// <summary>Auszug der gemessenen US-Tabelle: Strg+[ = 27.</summary>
    private const string UsTable = "{ ctrl: { 219: 27 }, ctrlShift: {} }";

    private const string Esc = "\u001b";

    /// <summary>
    /// Kodiert ein nachgebautes Ereignis. <paramref name="ev"/> ist ein JS-Objektausdruck mit den Feldern, die
    /// vom Standard abweichen (wie in der Tabelle); <paramref name="states"/> sind die Namen, für die
    /// getModifierState true liefert (z. B. „AltGraph“, „NumLock“). <paramref name="table"/> null = ohne Tabelle
    /// (Argument fehlt, Rückfall).
    /// </summary>
    private static JsValue EncodeRaw(string ev, bool keyDown, string? table, string[] states)
    {
        var js = JsModule.Load("win32-input.js");
        var evObj = js.Evaluate(
            "({ key: '', code: '', keyCode: 0, shiftKey: false, ctrlKey: false, altKey: false, metaKey: false, " +
            "repeat: false, isComposing: false, " +
            $"getModifierState: name => {JsonSerializer.Serialize(states)}.includes(name), ...({ev}) }})");
        return table is null
            ? js.Invoke("encodeKey", evObj, keyDown)
            : js.Invoke("encodeKey", evObj, keyDown, js.Evaluate($"({table})"));
    }

    private static string Encode(string ev, bool keyDown, string? table = null, params string[] states)
    {
        var result = EncodeRaw(ev, keyDown, table, states);
        Assert.True(result.IsString(), $"Erwartet eine Sequenz, erhalten: {result}");
        return result.AsString();
    }

    private static int ControlKeyState(string sequence) => int.Parse(sequence.TrimEnd('_').Split(';')[4]);

    [Fact]
    public void Shift_Enter() =>
        Assert.Equal(Esc + "[13;28;13;1;16;1_", Encode("{key:'Enter',code:'Enter',keyCode:13,shiftKey:true}", true));

    [Fact]
    public void Enter_losgelassen() =>
        Assert.Equal(Esc + "[13;28;13;0;0;1_", Encode("{key:'Enter',code:'Enter',keyCode:13}", false));

    [Fact]
    public void Strg_Z_auf_QWERTZ() =>
        Assert.Equal(Esc + "[90;21;26;1;8;1_", Encode("{key:'z',code:'KeyY',keyCode:90,ctrlKey:true}", true));

    [Fact]
    public void Strg_C()
    {
        Assert.Equal(Esc + "[67;46;3;1;8;1_", Encode("{key:'c',code:'KeyC',keyCode:67,ctrlKey:true}", true));
        // „null/fehlend“ (Auftrag): eine ausdrückliche null wirkt wie das fehlende Argument.
        Assert.Equal(Esc + "[67;46;3;1;8;1_", Encode("{key:'c',code:'KeyC',keyCode:67,ctrlKey:true}", true, "null"));
    }

    [Fact]
    public void Strg_eckige_Klammer_US() =>
        Assert.Equal(Esc + "[219;26;27;1;8;1_",
            Encode("{key:'[',code:'BracketLeft',keyCode:219,ctrlKey:true}", true, UsTable));

    [Fact]
    public void Strg_ü_DE() =>
        Assert.Equal(Esc + "[186;26;27;1;8;1_",
            Encode("{key:'ü',code:'BracketLeft',keyCode:186,ctrlKey:true}", true, DeTable));

    [Fact]
    public void Strg_Umschalt_Minus() =>
        // DE: Die Minustaste liegt dort, wo US „/“ hat; 31 = Ctrl+_ (Claude „Rückgängig“).
        Assert.Equal(Esc + "[189;53;31;1;24;1_",
            Encode("{key:'_',code:'Slash',keyCode:189,ctrlKey:true,shiftKey:true}", true, DeTable));

    [Fact]
    public void Mit_Tabelle_gilt_kein_Rückfall() =>
        Assert.Equal(Esc + "[13;28;0;1;8;1_", Encode("{key:'Enter',code:'Enter',keyCode:13,ctrlKey:true}", true, DeTable));

    [Fact]
    public void AltGr_Q_ergibt_At() =>
        Assert.Equal(Esc + "[81;16;64;1;9;1_",
            Encode("{key:'@',code:'KeyQ',keyCode:81,ctrlKey:true,altKey:true}", true, null, "AltGraph"));

    [Fact]
    public void Umlaut_ä() =>
        Assert.Equal(Esc + "[222;40;228;1;0;1_", Encode("{key:'ä',code:'Quote',keyCode:222}", true));

    [Fact]
    public void Pfeil_hoch_losgelassen_erweitert() =>
        Assert.Equal(Esc + "[38;72;0;0;256;1_", Encode("{key:'ArrowUp',code:'ArrowUp',keyCode:38}", false));

    [Fact]
    public void Ziffernblock_Enter_erweitert() =>
        Assert.Equal(Esc + "[13;28;13;1;256;1_", Encode("{key:'Enter',code:'NumpadEnter',keyCode:13}", true));

    [Fact]
    public void Shift_allein() =>
        Assert.Equal(Esc + "[16;42;0;1;16;1_", Encode("{key:'Shift',code:'ShiftLeft',keyCode:16,shiftKey:true}", true));

    [Fact]
    public void Backspace_Tab_Esc_Leertaste()
    {
        Assert.Equal(Esc + "[8;14;8;1;0;1_", Encode("{key:'Backspace',code:'Backspace',keyCode:8}", true));
        Assert.Equal(Esc + "[9;15;9;1;0;1_", Encode("{key:'Tab',code:'Tab',keyCode:9}", true));
        Assert.Equal(Esc + "[27;1;27;1;0;1_", Encode("{key:'Escape',code:'Escape',keyCode:27}", true));
        Assert.Equal(Esc + "[32;57;32;1;0;1_", Encode("{key:' ',code:'Space',keyCode:32}", true));
    }

    [Fact]
    public void Strg_Enter() =>
        Assert.Equal(Esc + "[13;28;10;1;8;1_", Encode("{key:'Enter',code:'Enter',keyCode:13,ctrlKey:true}", true));

    [Fact]
    public void Strg_Enter_losgelassen() =>
        Assert.Equal(Esc + "[13;28;10;0;8;1_", Encode("{key:'Enter',code:'Enter',keyCode:13,ctrlKey:true}", false));

    [Fact]
    public void Strg_Backspace() =>
        Assert.Equal(Esc + "[8;14;127;1;8;1_", Encode("{key:'Backspace',code:'Backspace',keyCode:8,ctrlKey:true}", true));

    [Fact]
    public void Strg_Tab() =>
        Assert.Equal(Esc + "[9;15;0;1;8;1_", Encode("{key:'Tab',code:'Tab',keyCode:9,ctrlKey:true}", true));

    [Fact]
    public void Strg_Umschalt_Enter() =>
        Assert.Equal(Esc + "[13;28;0;1;24;1_",
            Encode("{key:'Enter',code:'Enter',keyCode:13,ctrlKey:true,shiftKey:true}", true));

    [Fact]
    public void Strg_1() =>
        Assert.Equal(Esc + "[49;2;0;1;8;1_", Encode("{key:'1',code:'Digit1',keyCode:49,ctrlKey:true}", true));

    [Fact]
    public void Buchstabe_ohne_Strg_vor_keymap() =>
        // Kein Rückfall ohne Strg: ohne Strg gilt immer ev.key.
        Assert.Equal(Esc + "[65;30;97;1;0;1_", Encode("{key:'a',code:'KeyA',keyCode:65}", true));

    [Fact]
    public void Strg_Leertaste_und_Strg_Esc()
    {
        Assert.Equal(Esc + "[32;57;32;1;8;1_", Encode("{key:' ',code:'Space',keyCode:32,ctrlKey:true}", true));
        Assert.Equal(Esc + "[27;1;27;1;8;1_", Encode("{key:'Escape',code:'Escape',keyCode:27,ctrlKey:true}", true));
    }

    [Fact]
    public void Wiederholung_wird_kodiert()
    {
        // Diktat im Haltemodus erkennt das Halten der Leertaste an der Wiederholung.
        var repeated = Encode("{key:' ',code:'Space',keyCode:32,repeat:true}", true);
        Assert.Equal(Esc + "[32;57;32;1;0;1_", repeated);
        Assert.Equal(Encode("{key:' ',code:'Space',keyCode:32}", true), repeated);
    }

    [Fact]
    public void NumLock_im_Status()
    {
        var withNumLock = Encode("{key:'1',code:'Numpad1',keyCode:97}", true, null, "NumLock");
        Assert.Equal(Esc + "[97;79;49;1;32;1_", withNumLock);
        Assert.Equal(0x20, ControlKeyState(withNumLock) & 0x20);
        Assert.Equal(0, ControlKeyState(Encode("{key:'1',code:'Numpad1',keyCode:97}", true)) & 0x20);
    }

    [Theory]
    [InlineData("Home", 36, "\u001b[36;71;0;1;256;1_")]
    [InlineData("End", 35, "\u001b[35;79;0;1;256;1_")]
    [InlineData("Delete", 46, "\u001b[46;83;0;1;256;1_")]
    [InlineData("Insert", 45, "\u001b[45;82;0;1;256;1_")]
    [InlineData("PageUp", 33, "\u001b[33;73;0;1;256;1_")]
    [InlineData("PageDown", 34, "\u001b[34;81;0;1;256;1_")]
    [InlineData("ArrowLeft", 37, "\u001b[37;75;0;1;256;1_")]
    [InlineData("ArrowRight", 39, "\u001b[39;77;0;1;256;1_")]
    [InlineData("ArrowDown", 40, "\u001b[40;80;0;1;256;1_")]
    [InlineData("F1", 112, "\u001b[112;59;0;1;0;1_")]
    [InlineData("F10", 121, "\u001b[121;68;0;1;0;1_")]
    [InlineData("F11", 122, "\u001b[122;87;0;1;0;1_")]
    [InlineData("F12", 123, "\u001b[123;88;0;1;0;1_")]
    [InlineData("F13", 124, "\u001b[124;100;0;1;0;1_")]
    [InlineData("F20", 131, "\u001b[131;107;0;1;0;1_")]
    [InlineData("F23", 134, "\u001b[134;110;0;1;0;1_")]
    [InlineData("F24", 135, "\u001b[135;118;0;1;0;1_")]
    [InlineData("NumLock", 144, "\u001b[144;69;0;1;256;1_")]
    [InlineData("Pause", 19, "\u001b[19;69;0;1;0;1_")]
    [InlineData("ScrollLock", 145, "\u001b[145;70;0;1;0;1_")]
    [InlineData("PrintScreen", 44, "\u001b[44;55;0;1;256;1_")]
    [InlineData("NumpadDivide", 111, "\u001b[111;53;0;1;256;1_")]
    [InlineData("Numpad1", 35, "\u001b[35;79;0;1;0;1_")]
    [InlineData("NumpadEnter", 13, "\u001b[13;28;13;1;256;1_")]
    [InlineData("IntlBackslash", 226, "\u001b[226;86;0;1;0;1_")]
    [InlineData("ContextMenu", 93, "\u001b[93;93;0;1;256;1_")]
    public void Sc_Tabelle_wie_Windows(string code, int keyCode, string expected) =>
        // key ist ein Tastenname (kein Zeichen), außer bei Ziffernblock-Enter; Uc ist damit 0 bzw. 13.
        Assert.Equal(expected, Encode($"{{key:'{(code == "NumpadEnter" ? "Enter" : "Unidentified")}',code:'{code}',keyCode:{keyCode}}}", true));

    [Fact]
    public void Tote_Taste_und_IME_liefern_null()
    {
        foreach (var down in new[] { true, false })
        {
            Assert.True(EncodeRaw("{key:'Dead',code:'Equal',keyCode:221}", down, null, []).IsNull(), "tote Taste");
            Assert.True(EncodeRaw("{key:'a',code:'KeyA',keyCode:65,isComposing:true}", down, null, []).IsNull(), "Komposition");
            Assert.True(EncodeRaw("{key:'Process',code:'KeyA',keyCode:229}", down, null, []).IsNull(), "keyCode 229");
        }
    }

    [Fact]
    public void Alt_V_für_Bild_einfügen()
    {
        // Alt ↓, V ↓ (Uc 118, Cs LEFT_ALT 0x2), V ↑, Alt ↑ – Claude liest dann selbst die Zwischenablage.
        var sequence = JsModule.Load("win32-input.js").Invoke("altVSequence").AsString();
        Assert.Equal(
            Esc + "[18;56;0;1;2;1_" + Esc + "[86;47;118;1;2;1_" + Esc + "[86;47;118;0;2;1_" + Esc + "[18;56;0;0;0;1_",
            sequence);
    }


    [Fact]
    public void Windows_und_Menütaste_sind_erweitert()
    {
        Assert.Equal(Esc + "[91;91;0;1;256;1_", Encode("{key:'Meta',code:'MetaLeft',keyCode:91,metaKey:true}", true));
        Assert.Equal(Esc + "[92;92;0;1;256;1_", Encode("{key:'Meta',code:'MetaRight',keyCode:92,metaKey:true}", true));
        Assert.Equal(Esc + "[93;93;0;1;256;1_", Encode("{key:'ContextMenu',code:'ContextMenu',keyCode:93}", true));
    }

    [Fact]
    public void ScrollLock_und_Feststelltaste_im_Status()
    {
        Assert.Equal(Esc + "[65;30;97;1;64;1_", Encode("{key:'a',code:'KeyA',keyCode:65}", true, null, "ScrollLock"));
        Assert.Equal(Esc + "[65;30;65;1;128;1_", Encode("{key:'A',code:'KeyA',keyCode:65}", true, null, "CapsLock"));
    }

    [Fact]
    public void Unbekannter_code_ergibt_Sc_0()
    {
        Assert.Equal(Esc + "[175;0;0;1;0;1_", Encode("{key:'AudioVolumeUp',code:'AudioVolumeUp',keyCode:175}", true));
        Assert.Equal(Esc + "[65;0;97;1;0;1_", Encode("{key:'a',code:'',keyCode:65}", true));
        Assert.Equal(Esc + "[65;0;97;1;0;1_", Encode("{key:'a',code:'constructor',keyCode:65}", true));
    }

    [Fact]
    public void Rechte_Strg_und_Alt_melden_die_linke_Taste()
    {
        // Bekannte Grenze: Das Ereignis sagt nicht, welche Strg/Alt gehalten wird; gemeldet wird immer
        // LEFT_CTRL bzw. LEFT_ALT. Das Erweitert-Flag der rechten Taste selbst stimmt.
        Assert.Equal(Esc + "[17;29;0;1;264;1_", Encode("{key:'Control',code:'ControlRight',keyCode:17,ctrlKey:true}", true));
        Assert.Equal(Esc + "[18;56;0;1;258;1_", Encode("{key:'Alt',code:'AltRight',keyCode:18,altKey:true}", true));
    }

    [Fact]
    public void Strg_Alt_ohne_AltGr_nimmt_das_Zeichen()
    {
        // „Mit Strg+Alt“ gilt ev.key, auch mit Tabelle; Cs = LEFT_CTRL | LEFT_ALT.
        Assert.Equal(Esc + "[81;16;64;1;10;1_", Encode("{key:'@',code:'KeyQ',keyCode:81,ctrlKey:true,altKey:true}", true));
        Assert.Equal(Esc + "[186;26;252;1;10;1_",
            Encode("{key:'ü',code:'BracketLeft',keyCode:186,ctrlKey:true,altKey:true}", true, DeTable));
    }

    [Fact]
    public void Rückfall_Buchstaben_mit_und_ohne_Umschalt()
    {
        // Vk 0x41–0x5A → Vk & 0x1F, mit und ohne Umschalt (gemessen: A, C, Z in beiden Spalten).
        Assert.Equal(Esc + "[65;30;1;1;8;1_", Encode("{key:'a',code:'KeyA',keyCode:65,ctrlKey:true}", true));
        Assert.Equal(Esc + "[65;30;1;1;24;1_", Encode("{key:'A',code:'KeyA',keyCode:65,ctrlKey:true,shiftKey:true}", true));
        Assert.Equal(Esc + "[90;21;26;1;24;1_", Encode("{key:'Z',code:'KeyY',keyCode:90,ctrlKey:true,shiftKey:true}", true));
        // Grenzen: Vk 0x5B (Windows-Taste) ist kein Buchstabe, Strg+Win ergibt kein ESC.
        Assert.Equal(Esc + "[91;91;0;1;264;1_", Encode("{key:'Meta',code:'MetaLeft',keyCode:91,ctrlKey:true,metaKey:true}", true));
    }

    [Fact]
    public void Umschalt_nimmt_nur_ctrlShift()
    {
        // Strg+Umschalt+ü: ctrlShift[186] fehlt → 0, obwohl ctrl[186] = 27.
        Assert.Equal(Esc + "[186;26;0;1;24;1_",
            Encode("{key:'Ü',code:'BracketLeft',keyCode:186,ctrlKey:true,shiftKey:true}", true, DeTable));
    }

    [Fact]
    public void Surrogatpaar_ergibt_zwei_Ereignisse()
    {
        // Uc ist eine UTF-16-Einheit; ein Zeichen außerhalb der BMP wird zu zwei Sequenzen.
        Assert.Equal(Esc + "[65;30;55357;1;0;1_" + Esc + "[65;30;56832;1;0;1_",
            Encode("{key:'\\u{1F600}',code:'KeyA',keyCode:65}", true));
    }
}
