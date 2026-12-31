using EP02.Cli.Terminal;
using EP02.Tests.TestDoubles;

namespace EP02.Tests.Cli;

/// <summary>
/// Başlık, güvenli metin ve görünüm çıktısını doğrular.
/// </summary>
public sealed class TerminalOutputTests
{
    /// <summary>
    /// ANSI ve görünmez karakterler temizlenir, satır sonu korunur.
    /// </summary>
    [Fact]
    public void Guvenilmeyen_metin_temizlenir() =>
        Assert.Equal(" [31mkırmızı\nson", SafeText.Clean("\u001b[31mkır\u200Bmızı\r\nson"));

    /// <summary>
    /// Köşeli parantez biçimlendirme komutu sayılmaz.
    /// </summary>
    [Fact]
    public void Cevap_markup_olarak_yorumlanmaz()
    {
        var (console, output) = TextConsole.Create();

        new SpectreConversationView(console).ShowAnswer("[red]uyarı[/]");

        Assert.Contains("AI [DEMO]", output.ToString());
        Assert.Contains("[red]uyarı[/]", output.ToString());
    }

    /// <summary>
    /// Başlık bölüm kimliğini gösterir; dar pencerede blok harf kullanılmaz.
    /// </summary>
    [Theory]
    [InlineData(100, true)]
    [InlineData(60, false)]
    public void Baslik_pencere_genisligine_uyar(int width, bool block)
    {
        var (console, output) = TextConsole.Create(width);

        TitleScreen.Show(console, plain: false);

        Assert.Contains("SEASON 01 · EP02", output.ToString());
        Assert.Contains("Prompt & Context", output.ToString());
        Assert.Equal(block, output.ToString().Contains('█'));
    }
}
