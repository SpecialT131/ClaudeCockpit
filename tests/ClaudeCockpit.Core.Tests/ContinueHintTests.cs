// ContinueHintTests.cs – Tests der Regel „Kein Gespräch zum Fortsetzen“
// Zweck: Der Hinweis gilt nur, wenn der Start von der Startseite kam, Claude genau „--continue“ bekam, in unter 5 s
//        und mit einem Code ungleich 0 endete (gemessen: „No conversation found to continue“, Code 1 nach ≈ 1 s).
// Stand: 2026-11-09
using ClaudeCockpit.Core.StartPage;

namespace ClaudeCockpit.Core.Tests;

public sealed class ContinueHintTests
{
    private static readonly string[] Continue = ["--continue"];

    [Fact]
    public void Kein_Gespraech_nach_kurzem_Lauf_mit_Fehler()
        => Assert.True(ContinueHint.IsNoConversation(true, Continue, TimeSpan.FromSeconds(1), 1));

    [Fact]
    public void Nicht_von_der_Startseite_kein_Hinweis()
        => Assert.False(ContinueHint.IsNoConversation(false, Continue, TimeSpan.FromSeconds(1), 1));

    [Theory]
    [InlineData("--continue", "--model", "opus")]
    [InlineData("--resume")]
    [InlineData("-c")]
    public void Andere_Argumente_kein_Hinweis(params string[] args)
        => Assert.False(ContinueHint.IsNoConversation(true, args, TimeSpan.FromSeconds(1), 1));

    [Fact]
    public void Ohne_Argumente_kein_Hinweis()
        => Assert.False(ContinueHint.IsNoConversation(true, [], TimeSpan.FromSeconds(1), 1));

    [Fact]
    public void Lauf_ab_fuenf_Sekunden_kein_Hinweis()
    {
        Assert.True(ContinueHint.IsNoConversation(true, Continue, TimeSpan.FromMilliseconds(4999), 1));
        Assert.False(ContinueHint.IsNoConversation(true, Continue, TimeSpan.FromSeconds(5), 1));
    }

    [Fact]
    public void Code_null_kein_Hinweis()
        => Assert.False(ContinueHint.IsNoConversation(true, Continue, TimeSpan.FromSeconds(1), 0));

    [Fact]
    public void Startfehler_minus_eins_zaehlt_wie_jeder_Fehlercode()
        => Assert.True(ContinueHint.IsNoConversation(true, Continue, TimeSpan.FromSeconds(1), -1));
}
