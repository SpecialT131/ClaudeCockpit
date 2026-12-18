// CentralCommandsTests.cs – Befehle der registrierten Fensternachricht zwischen Zentrale und Cockpits (CentralCommands)
// Zweck: Name der Nachricht, feste Codes
//        im wParam (nur bekannte Codes werden erkannt, nichts sonst), Rundweg Code ↔ Befehl und die Prüfung „annehmen?“ –
//        front nur im Cockpit, close nur bei beendetem Claude (ended), central-show und central-pick-folder nur in der Zentrale.
//        die Codes Frame = 3, Release = 4, Detach = 5 (nur Cockpit, jeder Zustand) und
//        CentralFrameMe = 12 (nur Zentrale) und die Prüfung des lParam je Code (AcceptsLParam): Frame nur mit einem Rechteck,
//        das FrameLayout.TryDecodeRect annimmt, CentralFrameMe nur mit einer Prozessnummer 1 bis int.MaxValue, alle übrigen nur 0.
//        FrameStay = 6 (legen ohne die Z-Reihenfolge zu ändern) wie Frame.
// Stand: 2026-12-17
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralCommandsTests
{
    [Fact]
    public void Name_der_Nachricht_und_Codes_sind_fest()
    {
        Assert.Equal("ClaudeCockpit.Central.v1", CentralCommands.MessageName);
        // Die Codes sind Teil des Vertrags zwischen Prozessen verschiedener Fassungen: nie umnummerieren.
        Assert.Equal(1, (int)CentralCommand.Front);
        Assert.Equal(2, (int)CentralCommand.Close);
        Assert.Equal(10, (int)CentralCommand.CentralShow);
        Assert.Equal(11, (int)CentralCommand.CentralPickFolder);
        Assert.Equal(["Front", "Close", "Frame", "Release", "Detach", "FrameStay", "UpdateClose", "CentralShow", "CentralPickFolder", "CentralFrameMe", "CentralShowArtifact", "CentralArtifactSignOut", "CentralUpdateClose"],
                     Enum.GetNames<CentralCommand>());
    }

    [Fact]
    public void Codes_7a2_sind_fest()
    {
        // neue Befehle bekommen neue Codes, die alten bleiben.
        Assert.Equal(3, (int)CentralCommand.Frame);
        Assert.Equal(4, (int)CentralCommand.Release);
        Assert.Equal(5, (int)CentralCommand.Detach);
        Assert.Equal(6, (int)CentralCommand.FrameStay);
        Assert.Equal(12, (int)CentralCommand.CentralFrameMe);
        Assert.Equal((nint)3, CentralCommands.Encode(CentralCommand.Frame));
        Assert.Equal((nint)4, CentralCommands.Encode(CentralCommand.Release));
        Assert.Equal((nint)5, CentralCommands.Encode(CentralCommand.Detach));
        Assert.Equal((nint)6, CentralCommands.Encode(CentralCommand.FrameStay));
        Assert.Equal((nint)12, CentralCommands.Encode(CentralCommand.CentralFrameMe));
        // „Mehrere Artefakte“: neue Codes 13 und 14.
        Assert.Equal(13, (int)CentralCommand.CentralShowArtifact);
        Assert.Equal(14, (int)CentralCommand.CentralArtifactSignOut);
        Assert.Equal((nint)13, CentralCommands.Encode(CentralCommand.CentralShowArtifact));
        Assert.Equal((nint)14, CentralCommands.Encode(CentralCommand.CentralArtifactSignOut));
    }

    [Fact]
    public void Update_Schliessen_Codes_7_und_15_sind_fest()
    {
        // neue Befehle bekommen neue Codes; 7 an Cockpits, 15 an die Zentrale.
        Assert.Equal(7, (int)CentralCommand.UpdateClose);
        Assert.Equal(15, (int)CentralCommand.CentralUpdateClose);
        Assert.Equal((nint)7, CentralCommands.Encode(CentralCommand.UpdateClose));
        Assert.Equal((nint)15, CentralCommands.Encode(CentralCommand.CentralUpdateClose));
        Assert.True(CentralCommands.TryDecode(7, out var cockpit));
        Assert.Equal(CentralCommand.UpdateClose, cockpit);
        Assert.True(CentralCommands.TryDecode(15, out var central));
        Assert.Equal(CentralCommand.CentralUpdateClose, central);
    }

    [Fact]
    public void Update_Schliessen_Accept_Matrix()
    {
        // UpdateClose: nur im Cockpit und in jedem Zustand (auch bei laufendem Claude), nie in der Zentrale.
        foreach (var state in new[] { CockpitStates.Waiting, CockpitStates.Working, CockpitStates.Done, CockpitStates.Idle, CockpitStates.Ended, "unbekannt", "", null! })
        {
            Assert.True(CentralCommands.Accept(CentralCommand.UpdateClose, false, state), state);
            Assert.False(CentralCommands.Accept(CentralCommand.UpdateClose, true, state), state);
            // CentralUpdateClose: nur in der Zentrale.
            Assert.True(CentralCommands.Accept(CentralCommand.CentralUpdateClose, true, state), state);
            Assert.False(CentralCommands.Accept(CentralCommand.CentralUpdateClose, false, state), state);
        }
    }

    [Fact]
    public void TryDecode_nur_bekannte_Codes()
    {
        foreach (var command in Enum.GetValues<CentralCommand>())
        {
            Assert.True(CentralCommands.TryDecode((nint)(int)command, out var decoded), command.ToString());
            Assert.Equal(command, decoded);
            // Rundweg über die Kodierung des Senders.
            Assert.True(CentralCommands.TryDecode(CentralCommands.Encode(command), out var back));
            Assert.Equal(command, back);
        }
        // Werte außerhalb von int (64 Bit): unterhalb hätten sie denselben Code, gelten aber nicht.
        long aboveInt = (1L << 32) | 1, aboveFrame = (1L << 32) | 3, lowest = long.MinValue;
        foreach (var bad in new nint[] { 0, -1, 8, 9, 16, 255, 257, int.MaxValue, int.MinValue, (nint)aboveInt, (nint)aboveFrame, (nint)lowest })
        {
            Assert.False(CentralCommands.TryDecode(bad, out var cmd), bad.ToString());
            Assert.Equal(default, cmd);
        }
    }

    [Fact]
    public void Encode_nur_bekannte_Befehle()
    {
        Assert.Equal((nint)1, CentralCommands.Encode(CentralCommand.Front));
        Assert.Equal((nint)11, CentralCommands.Encode(CentralCommand.CentralPickFolder));
        Assert.Throws<ArgumentOutOfRangeException>(() => CentralCommands.Encode((CentralCommand)8));
        Assert.Throws<ArgumentOutOfRangeException>(() => CentralCommands.Encode(default));
    }

    [Fact]
    public void Accept_close_nur_bei_ended_und_Zentralbefehle_nur_in_der_Zentrale()
    {
        // Die Werte aus dem Auftrag.
        Assert.False(CentralCommands.Accept(CentralCommand.Close, false, "working"));
        Assert.True(CentralCommands.Accept(CentralCommand.Close, false, "ended"));
        Assert.False(CentralCommands.Accept(CentralCommand.CentralShow, false, "idle"));

        // front: in jedem Zustand eines Cockpits (holt nur nach vorn), nie in der Zentrale.
        foreach (var state in new[] { CockpitStates.Waiting, CockpitStates.Working, CockpitStates.Done, CockpitStates.Idle, CockpitStates.Ended, "unbekannt", "" })
        {
            Assert.True(CentralCommands.Accept(CentralCommand.Front, false, state), state);
            Assert.False(CentralCommands.Accept(CentralCommand.Front, true, state), state);
        }

        // close: nur genau ended (ordinal), nur im Cockpit; schließt nie ein laufendes Claude.
        foreach (var state in new[] { CockpitStates.Waiting, CockpitStates.Working, CockpitStates.Done, CockpitStates.Idle, "Ended", "ended ", "", "unbekannt" })
            Assert.False(CentralCommands.Accept(CentralCommand.Close, false, state), state);
        Assert.False(CentralCommands.Accept(CentralCommand.Close, true, CockpitStates.Ended));
        Assert.False(CentralCommands.Accept(CentralCommand.Close, false, null!));   // wirft nie (WndProc), null = nicht beendet

        // central-show und central-pick-folder: nur die Zentrale, unabhängig vom Zustand.
        foreach (var command in new[] { CentralCommand.CentralShow, CentralCommand.CentralPickFolder, CentralCommand.CentralShowArtifact, CentralCommand.CentralArtifactSignOut })
        {
            Assert.True(CentralCommands.Accept(command, true, ""));
            Assert.True(CentralCommands.Accept(command, true, CockpitStates.Ended));
            Assert.False(CentralCommands.Accept(command, false, CockpitStates.Ended));
            Assert.False(CentralCommands.Accept(command, false, CockpitStates.Idle));
        }

        // Unbekannte Werte des enum (etwa aus einer Rechnung) nimmt niemand an.
        Assert.False(CentralCommands.Accept((CentralCommand)8, false, CockpitStates.Ended));
        Assert.False(CentralCommands.Accept((CentralCommand)8, true, CockpitStates.Ended));
        Assert.False(CentralCommands.Accept(default, false, CockpitStates.Ended));
    }

    [Fact]
    public void Rahmenbefehle_nur_im_Cockpit_in_jedem_Zustand()
    {
        // in den Rahmen legen, lösen und „gelöst“ ohne Bewegung gelten in jedem Zustand eines Cockpits, auch
        // bei beendetem Claude (die Ende-Anzeige kann im Rahmen stehen); nie in der Zentrale. null wirft nicht.
        foreach (var command in new[] { CentralCommand.Frame, CentralCommand.Release, CentralCommand.Detach, CentralCommand.FrameStay })
        {
            foreach (var state in new[] { CockpitStates.Waiting, CockpitStates.Working, CockpitStates.Done, CockpitStates.Idle, CockpitStates.Ended, "unbekannt", "", null! })
            {
                Assert.True(CentralCommands.Accept(command, false, state), command + "/" + state);
                Assert.False(CentralCommands.Accept(command, true, state), command + "/" + state);
            }
        }
    }

    [Fact]
    public void Frame_nur_mit_gueltigem_Rechteck_im_lParam()
    {
        foreach (var command in new[] { CentralCommand.Frame, CentralCommand.FrameStay })
        {
            foreach (var rect in new[] { new PixelRect(-1920, 0, 0, 1040), new PixelRect(0, 0, 1, 1), new PixelRect(2560, -200, 4480, 880),
                                         new PixelRect(-32768, -32768, -1, -1), new PixelRect(0, 0, 32767, 32767) })
                Assert.True(CentralCommands.AcceptsLParam(command, FrameLayout.EncodeRect(rect)), command + "/" + rect);

            // Kein Rechteck: 0, Breite oder Höhe 0 oder negativ (Bits 32–47 bzw. 48–63).
            long width100 = 100L << 32, height100 = 100L << 48;
            long widthMinus1 = 0xFFFFL << 32, heightMinus1 = unchecked((long)0xFFFF_0000_0000_0000UL);
            foreach (var bad in new nint[] { 0, (nint)width100, (nint)height100, (nint)(widthMinus1 | height100), (nint)(width100 | heightMinus1),
                                             (nint)(0x8000L << 32 | height100), 1, -1 })
                Assert.False(CentralCommands.AcceptsLParam(command, bad), command + "/" + bad);
        }
    }

    [Fact]
    public void Front_und_Close_weiter_nur_mit_lParam_0()
    {
        // Alle Befehle ohne Daten nehmen nur lParam 0 an – wie bisher im Empfänger.
        var rect = FrameLayout.EncodeRect(new PixelRect(0, 0, 800, 600));
        long lowest = long.MinValue, highest = long.MaxValue;   // über Variablen: die App ist nur win-x64 (64-Bit-lParam)
        foreach (var command in new[] { CentralCommand.Front, CentralCommand.Close, CentralCommand.Release, CentralCommand.Detach,
                                        CentralCommand.CentralShow, CentralCommand.CentralPickFolder, CentralCommand.CentralShowArtifact, CentralCommand.CentralArtifactSignOut,
                                        CentralCommand.UpdateClose, CentralCommand.CentralUpdateClose })
        {
            Assert.True(CentralCommands.AcceptsLParam(command, 0), command.ToString());
            foreach (var bad in new nint[] { 1, -1, 4711, rect, int.MaxValue, (nint)lowest, (nint)highest })
                Assert.False(CentralCommands.AcceptsLParam(command, bad), command + "/" + bad);
        }

        // Unbekannte Werte des enum: nie, auch nicht mit 0.
        Assert.False(CentralCommands.AcceptsLParam((CentralCommand)8, 0));
        Assert.False(CentralCommands.AcceptsLParam(default, 0));
    }

    [Fact]
    public void FrameMe_nur_in_der_Zentrale_und_mit_pid()
    {
        // „Leg mich in den Rahmen“ (Cockpit → Zentrale): nur die Zentrale, in jedem Zustand.
        foreach (var state in new[] { "", CockpitStates.Idle, CockpitStates.Ended, null! })
        {
            Assert.True(CentralCommands.Accept(CentralCommand.CentralFrameMe, true, state));
            Assert.False(CentralCommands.Accept(CentralCommand.CentralFrameMe, false, state));
        }

        // lParam = Prozessnummer des Cockpits: 1 bis int.MaxValue (über Variablen: die App ist nur win-x64, 64-Bit-lParam).
        long aboveInt = 1L + int.MaxValue, lowest = long.MinValue, highest = long.MaxValue;
        foreach (var pid in new nint[] { 1, 4711, int.MaxValue })
            Assert.True(CentralCommands.AcceptsLParam(CentralCommand.CentralFrameMe, pid), pid.ToString());
        foreach (var bad in new nint[] { 0, -1, int.MinValue, (nint)aboveInt, (nint)lowest, (nint)highest })
            Assert.False(CentralCommands.AcceptsLParam(CentralCommand.CentralFrameMe, bad), bad.ToString());
    }
}
