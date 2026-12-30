using EP02.Core.Prompts;
using EP02.Tests.TestDoubles;

namespace EP02.Tests.Core;

/// <summary>
/// Prompt profili ve kataloğunun doğrulama, seçim ve değiştirilemezlik kurallarını sınar.
/// </summary>
public sealed class PromptCatalogTests
{
    /// <summary>Pozitif: Analyst profili kimliği, sürümü ve değişmemiş talimatıyla gelir.</summary>
    [Fact]
    public void Analyst_profili_degismemis_talimatla_gelir()
    {
        PromptProfile profile = TestPrompts.Catalog.Get(PromptCatalog.AnalystId, PromptCatalog.BaselineVersion);

        Assert.Equal("analyst", profile.Id);
        Assert.Equal("1.0.0", profile.Version);
        // Satır sonu kaynak dosyadan geldiği için karşılaştırma ondan bağımsızdır.
        Assert.Equal(
            "Sen bir yazılım gereksinim analistisin.\n"
                + "Kullanıcının ihtiyaçlarını analiz et.\n"
                + "Bir seferde yalnızca bir soru sor.",
            profile.Instructions.ReplaceLineEndings("\n"));
    }

    /// <summary>Profilin hiçbir özelliği sonradan atanamaz.</summary>
    [Fact]
    public void Profil_degistirilemez() =>
        Assert.All(typeof(PromptProfile).GetProperties(), p => Assert.False(p.CanWrite, p.Name));

    /// <summary>Negatif: boş veya yalnız boşluk olan alan reddedilir.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\r\n\t")]
    public void Bos_alan_reddedilir(string? value)
    {
        Assert.ThrowsAny<ArgumentException>(() => new PromptProfile(value!, "1", "t"));
        Assert.ThrowsAny<ArgumentException>(() => new PromptProfile("a", value!, "t"));
        Assert.ThrowsAny<ArgumentException>(() => new PromptProfile("a", "1", value!));
    }

    /// <summary>Sınır: tek karakterlik alanlar geçerlidir.</summary>
    [Fact]
    public void Tek_karakterlik_alanlar_kabul_edilir() =>
        Assert.Equal("t", new PromptCatalog(new PromptProfile("a", "1", "t")).Get("a", "1").Instructions);

    /// <summary>Negatif ve sınır: bilinmeyen ya da yakın yazılmış kimlik varsayılana düşmez.</summary>
    [Theory]
    [InlineData("tester")]
    [InlineData("Analyst")]
    [InlineData("analyst ")]
    [InlineData("analys")]
    public void Bilinmeyen_kimlik_hata_verir(string id)
    {
        var exception = Assert.Throws<KeyNotFoundException>(() => TestPrompts.Catalog.Get(id, PromptCatalog.BaselineVersion));

        Assert.Contains(id, exception.Message);
    }

    /// <summary>Boş kimlikle seçim yapılamaz.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void Bos_kimlikle_secim_reddedilir(string? id) =>
        Assert.ThrowsAny<ArgumentException>(() => TestPrompts.Catalog.Get(id!, PromptCatalog.BaselineVersion));

    /// <summary>Aynı kimlik ve sürüm, boş katalog ve null profil reddedilir.</summary>
    [Fact]
    public void Gecersiz_katalog_olusturulamaz()
    {
        PromptProfile profile = new("a", "1", "t");

        Assert.Throws<ArgumentException>(() => new PromptCatalog(profile, new PromptProfile("a", "1", "u")));
        Assert.Throws<ArgumentException>(() => new PromptCatalog());
        Assert.Throws<ArgumentNullException>(() => new PromptCatalog(profile, null!));
    }
}
