// RoutineFileTests.cs – routine.json, Auftrag und Schreiber der Übergabe-Routine
// Zweck: Rundreise, Ablehnung, Auflösung von Ordner und Vorlage, Wertgleichheit des Auftrags, Schreiben nur bei Änderung.
//        Dateitests nur in Wegwerf-Ordnern unter %TEMP%.
// Stand: 2026-12-21
using System.Text;
using ClaudeCockpit.Core.Handover;

namespace ClaudeCockpit.Core.Tests;

public sealed class RoutineFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cc-routine-" + Guid.NewGuid().ToString("N"));

    public RoutineFileTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static RoutineFile Sample(RoutineContext? context) => new(
        RoutineFile.CurrentVersion, 4711, 1766300000000L, "de", true, false, @"C:\Prüf Ordner\Pröjekt",
        @"C:\Prüf Ordner\Pröjekt\.cockpit\handover", @"C:\Prüf Ordner\Pröjekt\.cockpit\handover\TEMPLATE.md",
        new RoutineLevels(30, 35, [40, 45]), 14, context, @"C:\Users\x\AppData\Local\ClaudeCockpit\logs");

    private static RoutineRequest Request(string path, int percent = 40, bool routine = true) => new(
        path, 1, 2, "de", routine, false, @"C:\P", HandoverDefaults.CockpitFolder, new RoutineLevels(30, 35, [40, 45]), 14,
        new RoutineContext("s1", percent), @"C:\L");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RoutineFile_Rundreise(bool withContext)
    {
        var file = Sample(withContext ? new RoutineContext("sitzung-ä", 42) : null);
        var bytes = file.ToJson();
        Assert.NotEqual(0xEF, bytes[0]);   // kein BOM
        Assert.Equal(file, RoutineFile.TryParse(bytes));
    }

    [Fact]
    public void RoutineFile_Json_Form()
    {
        var file = new RoutineFile(1, 7, 8, "en", true, true, @"C:\P", @"C:\P\.cockpit\handover", null,
            new RoutineLevels(30, 35, [40, 45]), 14, new RoutineContext("s1", 41), @"C:\L");
        const string expected = "{\"version\":1,\"cockpit\":{\"pid\":7,\"started\":8},\"language\":\"en\",\"routine\":true,\"auto\":true," +
            "\"projectRoot\":\"C:\\\\P\",\"folder\":\"C:\\\\P\\\\.cockpit\\\\handover\",\"template\":null," +
            "\"levels\":{\"report\":30,\"remind\":35,\"switch\":[40,45]},\"openReportDays\":14," +
            "\"context\":{\"session\":\"s1\",\"percent\":41},\"logFolder\":\"C:\\\\L\"}";
        Assert.Equal(expected, Encoding.UTF8.GetString(file.ToJson()));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("{\"version\":2,\"cockpit\":{\"pid\":1,\"started\":2},\"language\":\"de\",\"routine\":true,\"auto\":false,\"projectRoot\":\"C:\\\\P\",\"folder\":null,\"template\":null,\"levels\":{\"report\":30,\"remind\":35,\"switch\":[40,45]},\"openReportDays\":14,\"context\":null,\"logFolder\":\"C:\\\\L\"}")]
    [InlineData("{\"version\":1,\"cockpit\":{\"pid\":1,\"started\":2},\"language\":\"de\",\"routine\":\"ja\",\"auto\":false,\"projectRoot\":\"C:\\\\P\",\"folder\":null,\"template\":null,\"levels\":{\"report\":30,\"remind\":35,\"switch\":[40,45]},\"openReportDays\":14,\"context\":null,\"logFolder\":\"C:\\\\L\"}")]
    [InlineData("{\"version\":1,\"cockpit\":{\"pid\":1,\"started\":2},\"language\":\"de\",\"routine\":true,\"auto\":false,\"projectRoot\":\"C:\\\\P\",\"folder\":null,\"template\":null,\"levels\":{\"report\":30,\"remind\":35,\"switch\":[45,40]},\"openReportDays\":14,\"context\":null,\"logFolder\":\"C:\\\\L\"}")]
    [InlineData("{\"version\":1,\"language\":\"de\",\"routine\":true,\"auto\":false,\"projectRoot\":\"C:\\\\P\",\"folder\":null,\"template\":null,\"levels\":{\"report\":30,\"remind\":35,\"switch\":[40,45]},\"openReportDays\":14,\"context\":null,\"logFolder\":\"C:\\\\L\"}")]
    public void TryParse_lehnt_ab(string json) => Assert.Null(RoutineFile.TryParse(Encoding.UTF8.GetBytes(json)));

    [Fact]
    public void Resolve_Ordner_und_Vorlage()
    {
        var request = Request(Path.Combine(_dir, "routine.json")) with { ProjectRoot = @"C:\P" };

        var withTemplate = RoutineFile.Resolve(request, _ => false, p => p == @"C:\P\.cockpit\handover\TEMPLATE.md");
        Assert.Equal(@"C:\P\.cockpit\handover", withTemplate.Folder);
        Assert.Equal(@"C:\P\.cockpit\handover\TEMPLATE.md", withTemplate.Template);

        var without = RoutineFile.Resolve(request, _ => false, _ => false);
        Assert.Equal(@"C:\P\.cockpit\handover", without.Folder);
        Assert.Null(without.Template);

        var network = RoutineFile.Resolve(request, _ => true, _ => true);
        Assert.Null(network.Folder);
        Assert.Null(network.Template);

        var unc = RoutineFile.Resolve(request with { FolderSetting = @"\\server\share\h" }, _ => false, _ => true);
        Assert.Null(unc.Folder);
        Assert.Null(unc.Template);
    }

    [Fact]
    public void RoutineRequest_gleich_bei_gleichem_Inhalt()
    {
        var a = Request("p");
        var b = Request("p");
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.NotEqual(a, Request("p", percent: 41));
    }

    [Fact]
    public void Fehlende_Datei_wird_neu_geschrieben()
    {
        var path = Path.Combine(_dir, "s", "routine.json");
        var writer = new RoutineFileWriter(_ => false);
        Assert.True(writer.WriteIfNeeded(Request(path)));
        Assert.True(File.Exists(path));
        Assert.False(writer.WriteIfNeeded(Request(path)));
        File.Delete(path);
        Assert.True(writer.WriteIfNeeded(Request(path)));
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Fehlgeschlagenes_Schreiben_wird_wiederholt()
    {
        var path = Path.Combine(_dir, "routine.json");
        var writer = new RoutineFileWriter(_ => false);
        // Ziel als Ordner: Ersetzen scheitert dauerhaft
        Directory.CreateDirectory(path);
        Assert.ThrowsAny<Exception>(() => writer.WriteIfNeeded(Request(path)));
        Directory.Delete(path);
        Assert.True(writer.WriteIfNeeded(Request(path)));
    }

    [Fact]
    public void Gleiche_Bytes_schreiben_nicht()
    {
        var path = Path.Combine(_dir, "routine.json");
        var writer = new RoutineFileWriter(_ => false);
        Assert.True(writer.WriteIfNeeded(Request(path)));
        var stamp = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, stamp);
        // anderer Auftrag, gleiche Bytes (Pid ist gleich, nur ein neues, gleiches Switch-Array)
        var same = Request(path) with { Levels = new RoutineLevels(30, 35, [40, 45]) };
        Assert.False(writer.WriteIfNeeded(same));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));

        Assert.True(writer.WriteIfNeeded(Request(path, routine: false)));
        Assert.Contains("\"routine\":false", File.ReadAllText(path));
    }
}
