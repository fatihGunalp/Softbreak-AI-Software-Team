using EP02.Cli.Terminal;
using EP02.Tests.TestDoubles;

namespace EP02.Tests.Cli;

/// <summary>
/// Model cevabının Markdown biçimlerinin ekranda okunur yazıldığını ve metnin kaybolmadığını doğrular.
/// </summary>
public sealed class MarkdownTextTests
{
    /// <summary>Başlık ve kalın işaretleri kalkar; başlığın üstüne boşluk girer.</summary>
    [Fact]
    public void Baslik_ve_kalin_isaretsiz_yazilir() => Assert.Equal(
        ["AI [DEMO]", "Giriş", "", "Sistem Sınırları", "Bileşenler: iki tane"],
        Show("Giriş\n## Sistem **Sınırları**\n**Bileşenler:** iki tane"));

    /// <summary>Madde işareti "•" olur, numara korunur, iç girinti kalır.</summary>
    [Fact]
    public void Listeler_yazilir() => Assert.Equal(
        ["AI [DEMO]", "• bir", "  • iç", "1. kalın ve kod", "│ alıntı"],
        Show("- bir\n  * iç\n1. **kalın** ve `kod`\n> alıntı"));

    /// <summary>Taşan liste satırı işaretin altına değil metnin hizasına sarılır.</summary>
    [Fact]
    public void Liste_satiri_girintili_sarilir() => Assert.Equal(
        ["AI [DEMO]", "• bir iki üç", "  dört beş"],
        Show("- bir iki üç dört beş", width: 13));

    /// <summary>Kod bloğunda işaretler ve girinti aynen kalır; çit satırları yazılmaz.</summary>
    [Fact]
    public void Kod_blogu_aynen_yazilir() => Assert.Equal(
        ["AI [DEMO]", "  # yorum **değil**", "      - girintili", "son"],
        Show("```csharp\n# yorum **değil**\n    - girintili\n```\nson"));

    /// <summary>Tablo çizgili ve hizalı yazılır; ayırıcı satır görünmez.</summary>
    [Fact]
    public void Tablo_cizilir()
    {
        string[] lines = Show("| Katman | Öneri |\n|---|:--|\n| **Frontend** | Web |\n| Veri | a \\| b |\n| Boş |");

        Assert.Equal(
            [
                "AI [DEMO]",
                "┌──────────┬───────┐",
                "│ Katman   │ Öneri │",
                "├──────────┼───────┤",
                "│ Frontend │ Web   │",
                "│ Veri     │ a | b │",
                "│ Boş      │       │",
                "└──────────┴───────┘",
            ],
            lines);
    }

    /// <summary>Negatif: fazla hücreli, ayırıcısız veya dar pencereye sığmayan tablo ham kalır.</summary>
    [Theory]
    [InlineData("| a | b |\n|---|---|\n| 1 | 2 | kaybolmasın |", 100)]
    [InlineData("| a | b |\n| 1 | 2 |", 100)]
    [InlineData("| a | b | c | d |\n|---|---|---|---|\n| 1 | 2 | 3 | 4 |", 30)]
    public void Uygun_olmayan_tablo_ham_yazilir(string markdown, int width) => Assert.Equal(
        ["AI [DEMO]", .. markdown.Split('\n')],
        Show(markdown, width));

    /// <summary>Eşi olmayan işaretler, çarpma, alt çizgi ve Spectre biçimi metinde kalır.</summary>
    [Theory]
    [InlineData("2 ** 3 ve a*b")]
    [InlineData("yarım **kalın")]
    [InlineData("tek ` işareti")]
    [InlineData("__init__ ve [red]x[/] :smile:")]
    [InlineData("#etiket -5 derece")]
    public void Taninmayan_bicim_aynen_kalir(string text) =>
        Assert.Equal(["AI [DEMO]", text], Show(text));

    /// <summary>Uzun paragraf geniş pencerede en çok 100 sütuna sarılır; pencere genişliği geri verilir.</summary>
    [Fact]
    public void Satir_genisligi_sinirlanir()
    {
        var (console, output) = TextConsole.Create(200);
        string text = string.Join(' ', Enumerable.Repeat("sözcük", 60));

        new SpectreConversationView(console).ShowAnswer(text);

        string[] lines = output.ToString().ReplaceLineEndings("\n").Split('\n');
        Assert.All(lines, line => Assert.True(line.TrimEnd().Length <= MarkdownText.MaxWidth));
        Assert.Equal(60, lines.Sum(line => line.Split(' ').Count(word => word == "sözcük")));
        Assert.Equal(200, console.Profile.Width);
    }

    /// <summary>Cevabı yazdırıp sağ boşlukları atılmış satırları döndürür.</summary>
    private static string[] Show(string markdown, int width = 100)
    {
        var (console, output) = TextConsole.Create(width);

        new SpectreConversationView(console).ShowAnswer(markdown);

        return [.. output.ToString().ReplaceLineEndings("\n").TrimEnd('\n').Split('\n').Select(l => l.TrimEnd())];
    }
}
