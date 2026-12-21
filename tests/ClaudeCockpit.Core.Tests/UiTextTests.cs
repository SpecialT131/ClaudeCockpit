// UiTextTests.cs – Sprache und Formatkultur je Prozess und je Ablauf (UiText, UiLanguageSlot)
// Stand: 2026-12-21
using System.Globalization;
using ClaudeCockpit.Core.Texts;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public class UiTextTests
{
    [Fact]
    public void Ohne_Prozesswert_Deutsch_und_de_DE()
    {
        Assert.Equal(UiLanguage.De, UiText.Language);
        Assert.Equal("de-DE", UiText.FormatCulture.Name);
    }

    [Fact]
    public async Task Use_gilt_nur_im_eigenen_Ablauf_auch_nach_await()
    {
        var aInside = new TaskCompletionSource();
        var bChecked = new TaskCompletionSource();
        var a = Task.Run(async () =>
        {
            var scope = UiText.Use(UiLanguage.En);
            aInside.SetResult();
            await bChecked.Task;
            await Task.Delay(50);
            var after = UiText.Language;
            scope.Dispose();
            return (after, UiText.Language);
        });
        var b = Task.Run(async () =>
        {
            await aInside.Task;
            var during = UiText.Language;
            bChecked.SetResult();
            return during;
        });
        Assert.Equal(UiLanguage.De, await b);
        var (inA, afterDispose) = await a;
        Assert.Equal(UiLanguage.En, inA);
        Assert.Equal(UiLanguage.De, afterDispose);
        Assert.Equal(UiLanguage.De, UiText.Language);
    }

    [Fact]
    public void Use_mit_Formatkultur()
    {
        using (UiText.Use(UiLanguage.En, CultureInfo.GetCultureInfo("en-US")))
            Assert.Equal("en-US", UiText.FormatCulture.Name);
        using (UiText.Use(UiLanguage.En))
            Assert.Equal("de-DE", UiText.FormatCulture.Name);
        Assert.Equal("de-DE", UiText.FormatCulture.Name);
    }

    [Fact]
    public void Pick_folgt_der_Sprache()
    {
        Assert.Equal("a", UiText.Pick("a", "b"));
        using (UiText.Use(UiLanguage.En)) Assert.Equal("b", UiText.Pick("a", "b"));
    }

    [Fact]
    public void Slot_zweimal_gleich_erlaubt_anders_wirft()
    {
        var slot = new UiLanguageSlot();
        Assert.False(slot.IsSet);
        slot.Set(UiLanguage.En, CultureInfo.GetCultureInfo("en-US"));
        slot.Set(UiLanguage.En, CultureInfo.GetCultureInfo("en-US"));
        Assert.True(slot.IsSet);
        Assert.Equal(UiLanguage.En, slot.Language);
        Assert.Throws<InvalidOperationException>(() => slot.Set(UiLanguage.De, CultureInfo.GetCultureInfo("en-US")));
        Assert.Throws<InvalidOperationException>(() => slot.Set(UiLanguage.En, CultureInfo.GetCultureInfo("en-GB")));
    }

    [Fact]
    public void SetProcess_nur_in_StartupState_und_den_Programmen()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src"));
        Assert.True(Directory.Exists(root), root);
        var found = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (rel.Contains("/bin/") || rel.Contains("/obj/")) continue;
            if (!File.ReadAllText(file).Contains("UiText.SetProcess(", StringComparison.Ordinal)) continue;
            found.Add(rel);
        }
        Assert.Equal(["ClaudeCockpit.App/Hosting/StartupState.cs", "ClaudeCockpit.Handover/Program.cs", "ClaudeCockpit.Mcp/Program.cs"],
                     found.Order(StringComparer.Ordinal));
    }
}
