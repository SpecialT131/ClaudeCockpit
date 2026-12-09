// ModelNamesTests.cs
// Stand: 2026-11-10
using ClaudeCockpit.Core.Agents;

namespace ClaudeCockpit.Core.Tests;

public sealed class ModelNamesTests
{
    [Theory]
    [InlineData("claude-fable-5-1", "Fable 5.1")]
    [InlineData("claude-opus-5-5", "Opus 5.5")]
    [InlineData("claude-haiku-5-5", "Haiku 5.5")]
    [InlineData("claude-sonnet-5-5", "Sonnet 5.5")]
    [InlineData("claude-haiku-4-5-20251001", "Haiku 4.5")]      // Datum entfällt
    [InlineData("claude-sonnet-4-20250514", "Sonnet 4")]        // Datum ist keine Unterversion
    [InlineData("claude-haiku-4-5@20251001", "Haiku 4.5")]      // Datum auch mit @
    [InlineData("claude-sonnet-4@20250514", "Sonnet 4")]
    [InlineData("claude-opus-5-5x", "claude-opus-5-5x")]        // unbekannte Form bleibt roh
    [InlineData("claude-opus-5-5-latest", "claude-opus-5-5-latest")]
    [InlineData("claude-opus-5-5@2025", "claude-opus-5-5@2025")]
    [InlineData("claude-opus-5-5[1m]", "Opus 5.5 [1m]")]
    [InlineData("opus", "Opus")]
    [InlineData("Sonnet", "Sonnet")]
    [InlineData("fable[1m]", "Fable [1m]")]
    [InlineData("claude-3-5-sonnet-20241022", "claude-3-5-sonnet-20241022")]
    [InlineData("test-model", "test-model")]
    [InlineData("default", "default")]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("  ", null)]
    public void Anzeigename(string? modelId, string? expected)
    {
        Assert.Equal(expected, ModelNames.Display(modelId));
    }

    [Theory]   // eine Regel für Claudes künstliche Antworten, statt drei Abschriften
    [InlineData("<synthetic>", true)]
    [InlineData("<irgendwann-neu>", true)]
    [InlineData("<", true)]
    [InlineData("claude-opus-5-5", false)]
    [InlineData("opus", false)]
    [InlineData(" <synthetic>", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Kuenstliches_Modell_beginnt_mit_spitzer_Klammer(string? modelId, bool expected)
    {
        Assert.Equal(expected, ModelNames.IsSynthetic(modelId));
    }
}