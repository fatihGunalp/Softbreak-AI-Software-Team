using System.Security.Cryptography;
using System.Text;
using EP02.Core.Prompts;
using EP02.Infrastructure.Adapters.Outbound.Prompts;
using EP02.Tests.TestDoubles;

namespace EP02.Tests.Infrastructure;

/// <summary>
/// Gömülü promptların yüklenmesini ve eksik, boş, bozuk veya değiştirilmiş kaynağın reddini doğrular.
/// </summary>
public sealed class EmbeddedPromptLoaderTests
{
    private const string Analyst = "Prompts/Analyst/2.0.0.md";

    /// <summary>Pozitif: dört metin taşıma öncesindeki SHA256 değerlerini korur.</summary>
    [Theory]
    [InlineData(PromptCatalog.AnalystId, "1.0.0",
        "870504369e3d15d1e225f76ef7b08837bd83c3e2c2d1c75878ebed06a12c218b")]
    [InlineData(PromptCatalog.AnalystId, "2.0.0",
        "cbe9fcb840d713fd2a761193c6c3ab91b9f92c0aed3f23c6b150fb1896326dec")]
    [InlineData(PromptCatalog.ArchitectId, "1.0.0",
        "c3bef680cea729c6042411ed8007b83017b8da04802beb3db6dc5be248ba7f46")]
    [InlineData(PromptCatalog.DeveloperId, "1.0.0",
        "a64088d44db3d6ff23f3eb8176102c07726ebdce5d18eb506facad43953863f6")]
    public void Icerik_tasima_oncesiyle_aynidir(string id, string version, string sha256)
    {
        string instructions = TestPrompts.Catalog.Get(id, version).Instructions;

        Assert.Equal(sha256, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(instructions))));
    }

    /// <summary>Negatif: dört kaynaktan herhangi biri eksikse katalog oluşmaz.</summary>
    [Theory]
    [InlineData("Prompts/Analyst/1.0.0.md")]
    [InlineData(Analyst)]
    [InlineData("Prompts/Architect/1.0.0.md")]
    [InlineData("Prompts/Developer/1.0.0.md")]
    public void Eksik_kaynak_reddedilir(string resource) => Rejected(resource, _ => null, "yok");

    /// <summary>Sınır: boş veya yalnız boşluk içeren kaynak reddedilir.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\r\n\r\n")]
    public void Bos_kaynak_reddedilir(string content) =>
        Rejected(Analyst, _ => Encoding.UTF8.GetBytes(content), "boş");

    /// <summary>Negatif: geçersiz UTF-8 dizisi düzeltilmeden reddedilir.</summary>
    [Theory]
    [InlineData(new byte[] { 0xC3, 0x28 })]
    [InlineData(new byte[] { 0xFF })]
    [InlineData(new byte[] { 0xED, 0xA0, 0x80 })]
    public void Gecersiz_utf8_reddedilir(byte[] invalid) =>
        Rejected(Analyst, original => [.. original, .. invalid], "UTF-8");

    /// <summary>Negatif ve sınır: tek karakterlik fark bile reddedilir.</summary>
    [Theory]
    [InlineData("Kod yazmaz", "Kod yazar")]
    [InlineData("sade yanıt ver.", "sade yanıt ver. ")]
    [InlineData("\r\n\r\n-", "\r\n\r\n\r\n-")]
    [InlineData("\r\n\r\n-", "\r\r\n-")]
    [InlineData("\r\n\r\n-", "\u2028\r\n-")]
    [InlineData("Sen ", " Sen ")]
    public void Degistirilmis_kaynak_reddedilir(string oldText, string newText) =>
        Rejected(Analyst, original => Changed(original, oldText, newText), "değiştirilmiş");

    /// <summary>Sınır: LF, BOM ve sondaki satır sonu içerik değişikliği sayılmaz.</summary>
    [Theory]
    [InlineData("\r\n", "\n", "", "")]
    [InlineData("\r\n", "\r\n", "\uFEFF", "")]
    [InlineData("\r\n", "\n", "", "\n\n")]
    [InlineData("\r\n", "\r\n", "", "\r\n")]
    public void Satir_sonu_ve_BOM_farki_kabul_edilir(string from, string to, string prefix, string suffix)
    {
        PromptCatalog catalog = LoadWith(
            Analyst,
            original => Encoding.UTF8.GetBytes(
                prefix + Encoding.UTF8.GetString(original).Replace(from, to) + suffix));

        Assert.Equal(
            TestPrompts.Catalog.Get("analyst", "2.0.0").Instructions,
            catalog.Get("analyst", "2.0.0").Instructions);
    }

    /// <summary>Core derlemesi prompt kaynağı taşımaz.</summary>
    [Fact]
    public void Core_derlemesinde_kaynak_yoktur() =>
        Assert.Empty(typeof(PromptCatalog).Assembly.GetManifestResourceNames());

    /// <summary>Program promptları API anahtarından ve canlı mod hazırlığından önce doğrular.</summary>
    [Theory]
    [InlineData("GetEnvironmentVariable")]
    [InlineData("LiveModeSetup setup")]
    public void Program_promptlari_once_yukler(string later)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null &&
               !File.Exists(Path.Combine(directory.FullName, "EP02-Prompt-Context.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        string program = File.ReadAllText(Path.Combine(directory.FullName, "EP02.Cli", "Program.cs"));
        int load = program.IndexOf("EmbeddedPromptLoader.Load", StringComparison.Ordinal);

        int target = program.IndexOf(later, StringComparison.Ordinal);

        Assert.True(load >= 0 && target > load, later);
    }

    /// <summary>Gömülü kaynağın gerçek baytlarını okur.</summary>
    private static byte[] Original(string resource)
    {
        using Stream stream = typeof(EmbeddedPromptLoader).Assembly.GetManifestResourceStream(resource)!;
        using MemoryStream buffer = new();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    /// <summary>Metindeki ilk eşleşmeyi değiştirir; eşleşme yoksa test geçersizdir.</summary>
    private static byte[] Changed(byte[] original, string oldText, string newText)
    {
        string text = Encoding.UTF8.GetString(original);
        int index = text.IndexOf(oldText, StringComparison.Ordinal);
        Assert.True(index >= 0);

        return Encoding.UTF8.GetBytes(text[..index] + newText + text[(index + oldText.Length)..]);
    }

    /// <summary>Tek kaynağı değiştirip diğerlerini olduğu gibi yükler.</summary>
    private static PromptCatalog LoadWith(string target, Func<byte[], byte[]?> change) =>
        EmbeddedPromptLoader.Load(resource =>
        {
            byte[] original = Original(resource);
            byte[]? content = resource == target ? change(original) : original;
            return content is null ? null : new MemoryStream(content);
        });

    /// <summary>Yüklemenin beklenen nedenle ve kaynak adıyla reddedildiğini doğrular.</summary>
    private static void Rejected(string resource, Func<byte[], byte[]?> change, string reason)
    {
        var error = Assert.Throws<PromptIntegrityException>(() => LoadWith(resource, change));

        Assert.Contains(reason, error.Message);
        Assert.Contains(resource, error.Message);
    }
}
