// Program.cs
// Stand: 2026-11-16
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace ConsoleProbe;

internal static unsafe partial class Program
{
    private const int StdInputHandle = -10;
    private const int StdOutputHandle = -11;

    private const uint EnableProcessedInput = 0x0001;
    private const uint EnableLineInput = 0x0002;
    private const uint EnableEchoInput = 0x0004;
    private const uint EnableVirtualTerminalInput = 0x0200;
    private const uint EnableProcessedOutput = 0x0001;
    private const uint EnableVirtualTerminalProcessing = 0x0004;

    private const ushort KeyEvent = 0x0001;

    private const string Usage = """
        Aufruf:
          ConsoleProbe records [--count N]
          ConsoleProbe vt [--request-kitty <flags>] [--query-kitty] [--seconds S]
          ConsoleProbe emit <datei>
          ConsoleProbe ticker [--fps F] [--lines L] [--start p|s|g] [--tag T]
        """;

    private static int Main(string[] args)
    {
        try
        {
            return args switch
            {
                ["records", .. var rest] => Records(rest),
                ["vt", .. var rest] => Vt(rest),
                ["emit", var file] => Emit(file),
                ["ticker", .. var rest] => Ticker(rest),
                _ => throw new ProbeException("Unbekannte Betriebsart."),
            };
        }
        catch (Exception e) when (e is ProbeException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("ConsoleProbe: " + e.Message);
            Console.Error.WriteLine(Usage);
            return 2;
        }
    }

    // ---- records ---------------------------------------------------------------------------------------------

    private static int Records(string[] args)
    {
        int? count = null;
        for (var i = 0; i < args.Length; i++)
        {
            count = args[i] switch
            {
                "--count" => ParseInt(Value(args, ref i), "--count", 1, int.MaxValue),
                _ => throw new ProbeException($"Unbekannte Option „{args[i]}“ für records."),
            };
        }

        var input = StdHandle(StdInputHandle, "stdin");
        var oldInput = ChangeMode(input, "stdin", required: true, set: 0,
            clear: EnableProcessedInput | EnableLineInput | EnableEchoInput | EnableVirtualTerminalInput);
        try
        {
            Console.Out.WriteLine("READY");
            var buffer = stackalloc InputRecord[64];
            var seen = 0;
            while (count is null || seen < count)
            {
                if (!ReadConsoleInputW(input, buffer, 64, out var read))
                    break; // Konsole geschlossen
                for (var i = 0; i < read && (count is null || seen < count); i++)
                {
                    if (buffer[i].EventType != KeyEvent) continue;
                    Console.Out.WriteLine(Format(buffer[i]));
                    seen++;
                }
            }
        }
        finally
        {
            RestoreMode(input, oldInput);
        }
        return 0;
    }

    private static string Format(in InputRecord key) => string.Create(CultureInfo.InvariantCulture,
        $"K vk={key.VirtualKeyCode} sc={key.VirtualScanCode} uc={(int)key.UnicodeChar} " +
        $"down={(key.KeyDown != 0 ? 1 : 0)} cs=0x{key.ControlKeyState:x} rc={key.RepeatCount}");

    // ---- vt --------------------------------------------------------------------------------------------------

    private static int Vt(string[] args)
    {
        int? kittyFlags = null;
        var queryKitty = false;
        double? seconds = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--request-kitty":
                    kittyFlags = ParseInt(Value(args, ref i), "--request-kitty", 0, 31);
                    break;
                case "--query-kitty":
                    queryKitty = true;
                    break;
                case "--seconds":
                    seconds = ParseSeconds(Value(args, ref i));
                    break;
                default:
                    throw new ProbeException($"Unbekannte Option „{args[i]}“ für vt.");
            }
        }

        var input = StdHandle(StdInputHandle, "stdin");
        var output = StdHandle(StdOutputHandle, "stdout");
        var oldOutput = ChangeMode(output, "stdout", required: false,
            set: EnableProcessedOutput | EnableVirtualTerminalProcessing, clear: 0);
        try
        {
            var oldInput = ChangeMode(input, "stdin", required: true, set: EnableVirtualTerminalInput,
                clear: EnableProcessedInput | EnableLineInput | EnableEchoInput);
            try
            {
                if (kittyFlags is { } flags) Console.Out.Write(string.Create(CultureInfo.InvariantCulture, $"\e[>{flags}u"));
                if (queryKitty) Console.Out.Write("\e[?u");
                Console.Out.WriteLine("READY");

                if (seconds is { } s)
                {
                    new Thread(() => ReadLoop(input)) { IsBackground = true, Name = "ConsoleProbe: Lesen" }.Start();
                    Thread.Sleep(TimeSpan.FromSeconds(s));
                }
                else
                {
                    ReadLoop(input);
                }
            }
            finally
            {
                RestoreMode(input, oldInput);
            }
        }
        finally
        {
            RestoreMode(output, oldOutput);
        }
        return 0;
    }

    private static void ReadLoop(nint input)
    {
        var buffer = stackalloc char[256];
        var line = new StringBuilder();
        while (ReadConsoleW(input, buffer, 256, out var read, 0))
        {
            // Erfolg mit 0 Zeichen heißt Ende der Eingabe; „continue“ drehte hier im Leerlauf.
            if (read <= 0) break;
            line.Clear().Append("IN");
            for (var i = 0; i < read; i++)
                line.Append(' ').Append(((int)buffer[i]).ToString("x2", CultureInfo.InvariantCulture));
            Console.Out.WriteLine(line.ToString());
        }
    }

    // ---- emit ------------------------------------------------------------------------------------------------

    private static int Emit(string file)
    {
        var bytes = File.ReadAllBytes(file);
        var input = StdHandle(StdInputHandle, "stdin");
        var output = StdHandle(StdOutputHandle, "stdout");
        var oldOutput = ChangeMode(output, "stdout", required: false,
            set: EnableProcessedOutput | EnableVirtualTerminalProcessing, clear: 0);
        try
        {
            WriteAll(output, bytes);
            WaitForKey(input, 'q');
        }
        finally
        {
            RestoreMode(output, oldOutput);
        }
        return 0;
    }

    private static void WriteAll(nint output, byte[] bytes)
    {
        fixed (byte* start = bytes)
        {
            var offset = 0;
            while (offset < bytes.Length)
            {
                if (!WriteFile(output, start + offset, bytes.Length - offset, out var written, 0) || written <= 0)
                    throw new ProbeException($"WriteFile auf stdout ist gescheitert (Fehler {Marshal.GetLastPInvokeError()}).");
                offset += written;
            }
        }
    }

    /// <summary>Wartet auf das Drücken der Taste <paramref name="key"/>; endet auch, wenn die Konsole wegfällt.</summary>
    private static void WaitForKey(nint input, char key)
    {
        var buffer = stackalloc InputRecord[16];
        while (ReadConsoleInputW(input, buffer, 16, out var read))
        {
            for (var i = 0; i < read; i++)
            {
                if (buffer[i].EventType == KeyEvent && buffer[i].KeyDown != 0 && buffer[i].UnicodeChar == key)
                    return;
            }
        }
    }

    // ---- ticker ----------------------------------------------------------------------------------------------

    private static readonly string[] TickerWords =
    [
        "Read", "src/ClaudeCockpit.Core/Agents/AgentTracker.cs", "Edit", "Bash", "dotnet build", "Tests grün",
        "Grep", "„Teammate“", "WebGL", "ConPTY", "xterm.js", "Kachel", "Ausgabe", "Übergabe", "Größe", "Prüfung",
    ];

    private static readonly string[] TickerSpinner = ["·", "✢", "✳", "✶", "✻", "✽"];

    private static int s_tickerMode;   // 'p', 's' oder 'g'
    private static int s_tickerQuit;   // 1 = beenden

    private static int Ticker(string[] args)
    {
        var fps = 10;
        var lines = 20;
        var start = 'p';
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--fps":
                    fps = ParseInt(Value(args, ref i), "--fps", 1, 60);
                    break;
                case "--lines":
                    lines = ParseInt(Value(args, ref i), "--lines", 0, 1000);
                    break;
                case "--start":
                    var s = Value(args, ref i);
                    if (s is not ("p" or "s" or "g")) throw new ProbeException($"„--start {s}“: erlaubt sind p, s und g.");
                    start = s[0];
                    break;
                case "--tag":
                    Value(args, ref i);   // nur Markierung der Befehlszeile
                    break;
                default:
                    throw new ProbeException($"Unbekannte Option „{args[i]}“ für ticker.");
            }
        }

        var input = StdHandle(StdInputHandle, "stdin");
        var output = StdHandle(StdOutputHandle, "stdout");
        var oldOutput = ChangeMode(output, "stdout", required: true,
            set: EnableProcessedOutput | EnableVirtualTerminalProcessing, clear: 0);
        try
        {
            var oldInput = ChangeMode(input, "stdin", required: true, set: 0,
                clear: EnableProcessedInput | EnableLineInput | EnableEchoInput | EnableVirtualTerminalInput);
            try
            {
                Volatile.Write(ref s_tickerMode, start);
                new Thread(() => TickerKeys(input)) { IsBackground = true, Name = "ConsoleProbe: Tasten" }.Start();
                TickerLoop(output, fps, lines);
            }
            finally
            {
                RestoreMode(input, oldInput);
            }
        }
        finally
        {
            RestoreMode(output, oldOutput);
        }
        return 0;
    }

    private static void TickerLoop(nint output, int fps, int lines)
    {
        var text = new StringBuilder(8192);
        // Kopfzeile und zwei Zeilen Platz für die Fußzeilen, in die das erste Bild mit CSI 2 F springt.
        WriteText(output, "\e[1mticker\e[0m (P2)\r\n\r\n\r\n");
        var period = System.Diagnostics.Stopwatch.Frequency / fps;
        var next = System.Diagnostics.Stopwatch.GetTimestamp();
        var started = next;
        double lineDebt = 0;
        long frame = 0, lineNo = 0;
        while (Volatile.Read(ref s_tickerQuit) == 0)
        {
            next += period;
            var wait = next - System.Diagnostics.Stopwatch.GetTimestamp();
            if (wait > 0)
                Thread.Sleep(TimeSpan.FromSeconds((double)wait / System.Diagnostics.Stopwatch.Frequency));
            else if (-wait > System.Diagnostics.Stopwatch.Frequency)
                next = System.Diagnostics.Stopwatch.GetTimestamp();   // mehr als 1 s hinterher: nicht nachholen
            var mode = (char)Volatile.Read(ref s_tickerMode);
            if (mode == 'p') continue;

            text.Clear().Append("\e[2F\e[J");
            if (mode == 'g')
            {
                lineDebt += (double)lines / fps;
                while (lineDebt >= 1)
                {
                    lineDebt -= 1;
                    AppendTickerLine(text, ++lineNo);
                }
            }
            var seconds = (System.Diagnostics.Stopwatch.GetTimestamp() - started) / System.Diagnostics.Stopwatch.Frequency;
            var hue = (int)(frame % 6);
            text.Append(CultureInfo.InvariantCulture, $"\e[38;2;{215 - hue * 8};{119 + hue * 6};87m{TickerSpinner[hue]}\e[0m ")
                .Append(mode == 'g' ? "Arbeitet… " : "Wartet… ")
                .Append(CultureInfo.InvariantCulture, $"\e[2m({seconds} s · {lineNo} Z.)\e[0m\r\n")
                .Append("\e[2m  ⏵⏵ Prüfausgabe\e[0m\r\n");
            frame++;
            WriteText(output, text.ToString());
        }
    }

    private static void AppendTickerLine(StringBuilder text, long n)
    {
        var r = (int)(n * 37 % 200) + 55;
        var g = (int)(n * 59 % 200) + 55;
        var b = (int)(n * 83 % 200) + 55;
        text.Append(CultureInfo.InvariantCulture, $"\e[38;2;{r};{g};{b}m●\e[0m \e[1m{n,6}\e[0m \e[2m│\e[0m ");
        for (var w = 0; w < 6; w++)
        {
            var word = TickerWords[(int)((n * 7 + w * 3) % TickerWords.Length)];
            var color = 16 + (int)((n + w * 11) % 216);
            text.Append(CultureInfo.InvariantCulture, $"\e[38;5;{color}m{word}\e[0m ");
        }
        text.Append("\r\n");
    }

    /// <summary>Tasten p, s, g schalten den Modus, q beendet; endet auch, wenn die Konsole wegfällt.</summary>
    private static void TickerKeys(nint input)
    {
        var buffer = stackalloc InputRecord[16];
        while (ReadConsoleInputW(input, buffer, 16, out var read))
        {
            for (var i = 0; i < read; i++)
            {
                if (buffer[i].EventType != KeyEvent || buffer[i].KeyDown == 0) continue;
                switch (buffer[i].UnicodeChar)
                {
                    case 'p' or 's' or 'g':
                        Volatile.Write(ref s_tickerMode, buffer[i].UnicodeChar);
                        break;
                    case 'q':
                        Volatile.Write(ref s_tickerQuit, 1);
                        return;
                }
            }
        }
        Volatile.Write(ref s_tickerQuit, 1);
    }

    private static void WriteText(nint output, string text)
    {
        fixed (char* start = text)
        {
            var offset = 0;
            while (offset < text.Length)
            {
                if (!WriteConsoleW(output, start + offset, text.Length - offset, out var written, 0) || written <= 0)
                {
                    // Konsole weg (ClosePseudoConsole): leise beenden.
                    Volatile.Write(ref s_tickerQuit, 1);
                    return;
                }
                offset += written;
            }
        }
    }

    // ---- Hilfen ----------------------------------------------------------------------------------------------

    private static string Value(string[] args, ref int i)
    {
        if (i + 1 >= args.Length) throw new ProbeException($"Bei „{args[i]}“ fehlt der Wert.");
        return args[++i];
    }

    private static int ParseInt(string text, string option, int min, int max) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= min && value <= max
            ? value
            : throw new ProbeException($"„{option} {text}“: erlaubt ist eine ganze Zahl von {min} bis {max}.");

    private static double ParseSeconds(string text) =>
        double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            && value > 0 && value <= 86400
            ? value
            : throw new ProbeException($"„--seconds {text}“: erlaubt ist eine Zahl über 0 bis 86400.");

    private static nint StdHandle(int which, string name)
    {
        var handle = GetStdHandle(which);
        if (handle == 0 || handle == -1)
            throw new ProbeException($"Kein Handle für {name} (Fehler {Marshal.GetLastPInvokeError()}).");
        return handle;
    }

    /// <summary>Setzt bzw. löscht Bits im Konsolenmodus und liefert den alten Modus; <c>null</c>, wenn der Handle
    /// keine Konsole ist (z. B. umgeleitete Ausgabe) und <paramref name="required"/> falsch ist.</summary>
    private static uint? ChangeMode(nint handle, string name, bool required, uint set, uint clear)
    {
        if (!GetConsoleMode(handle, out var old))
        {
            if (!required) return null;
            throw new ProbeException($"{name} ist keine Konsole (GetConsoleMode, Fehler {Marshal.GetLastPInvokeError()}).");
        }
        var mode = (old | set) & ~clear;
        if (!SetConsoleMode(handle, mode))
            throw new ProbeException(
                $"SetConsoleMode für {name} mit 0x{mode:x} ist gescheitert (Fehler {Marshal.GetLastPInvokeError()}).");
        return old;
    }

    private static void RestoreMode(nint handle, uint? old)
    {
        if (old is { } mode) SetConsoleMode(handle, mode);
    }

    // ---- kernel32 --------------------------------------------------------------------------------------------

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint GetStdHandle(int nStdHandle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetConsoleMode(nint hConsoleHandle, out uint lpMode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetConsoleMode(nint hConsoleHandle, uint dwMode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ReadConsoleInputW(nint hConsoleInput, InputRecord* lpBuffer, int nLength, out int lpNumberOfEventsRead);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ReadConsoleW(nint hConsoleInput, char* lpBuffer, int nNumberOfCharsToRead,
        out int lpNumberOfCharsRead, nint pInputControl);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WriteConsoleW(nint hConsoleOutput, char* lpBuffer, int nNumberOfCharsToWrite,
        out int lpNumberOfCharsWritten, nint lpReserved);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WriteFile(nint hFile, byte* lpBuffer, int nNumberOfBytesToWrite,
        out int lpNumberOfBytesWritten, nint lpOverlapped);

    /// <summary>INPUT_RECORD mit KEY_EVENT_RECORD (20 Bytes; die Vereinigung der Ereignisse ist 16 Bytes groß
    /// und beginnt nach EventType und 2 Bytes Füllung bei Offset 4).</summary>
    [StructLayout(LayoutKind.Explicit, Size = 20)]
    private struct InputRecord
    {
        [FieldOffset(0)] public ushort EventType;
        [FieldOffset(4)] public int KeyDown;
        [FieldOffset(8)] public ushort RepeatCount;
        [FieldOffset(10)] public ushort VirtualKeyCode;
        [FieldOffset(12)] public ushort VirtualScanCode;
        [FieldOffset(14)] public char UnicodeChar;
        [FieldOffset(16)] public uint ControlKeyState;
    }

    private sealed class ProbeException(string message) : Exception(message);
}
