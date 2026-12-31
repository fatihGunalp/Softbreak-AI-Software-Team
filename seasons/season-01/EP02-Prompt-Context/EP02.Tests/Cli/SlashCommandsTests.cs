using EP02.Cli.Terminal;

namespace EP02.Tests.Cli;

/// <summary>
/// Komut tanıma ve filtreleme kurallarını doğrular.
/// </summary>
public sealed class SlashCommandsTests
{
    /// <summary>
    /// Yalnız satır başındaki "/" komut sayılır.
    /// </summary>
    [Theory]
    [InlineData("a/b nedir", InputKind.Message)]
    [InlineData("/help", InputKind.Help)]
    [InlineData("/bilinmeyen", InputKind.Unknown)]
    [InlineData("  ", InputKind.Empty)]
    public void Satirin_turu_belirlenir(string input, InputKind expected) =>
        Assert.Equal(expected, SlashCommands.Classify(input));

    /// <summary>
    /// Menü yazılan önekle süzülür.
    /// </summary>
    [Fact]
    public void Menu_onekle_suzulur()
    {
        Assert.Equal(["/clear", "/context", "/config"], SlashCommands.Matching("/c").Select(c => c.Name));
        Assert.Equal("/clear", Assert.Single(SlashCommands.Matching("/cl")).Name);
    }
}
