using EP02.Core.Prompts;
using EP02.Core.Roles;
using EP02.Tests.TestDoubles;

namespace EP02.Tests.Core;

/// <summary>
/// Analyst sürümlerinin seçimini ve 2.0.0 metninin beklenen kuralları içerdiğini sınar.
/// Metin kontrolü modelin bu kurallara uyduğunu kanıtlamaz.
/// </summary>
public sealed class AnalystPromptTests
{
    private static readonly PromptProfile Professional =
        TestPrompts.Catalog.Get(PromptCatalog.AnalystId, PromptCatalog.ProfessionalVersion);

    /// <summary>Uygulamadaki Analyst rolü 2.0.0 kullanır; 1.0.0 seçilebilir kalır.</summary>
    [Fact]
    public void Analyst_rolu_profesyonel_surumu_kullanir()
    {
        Assert.Same(Professional, TestPrompts.Catalog.For(AgentRole.Analyst));
        Assert.Equal("2.0.0", Professional.Version);
        Assert.NotEqual(
            Professional.Instructions,
            TestPrompts.Catalog.Get(PromptCatalog.AnalystId, PromptCatalog.BaselineVersion).Instructions);
    }

    /// <summary>BA01–BA10 ve görev kuralları metinde karşılığını bulur.</summary>
    [Theory]
    [InlineData("BA01", "Çözümden önce iş problemini anla")]
    [InlineData("BA02", "İş değerini ve gözlenebilir başarı ölçütünü öğren; hedef rakam uydurma")]
    [InlineData("BA03", "kullanıcıyı, etkileneni, karar sahibini ve mevcut akışı ayır")]
    [InlineData("BA04", "Dahil, hariç ve korunacak davranışı netleştir")]
    [InlineData("BA05", "turda yalnız tek bir karar sorusu sor")]
    [InlineData("BA05 ölçütleri", "iş değeri, güvenlik, yetki, kapsam, veri kaybı ve yeniden iş yapma riski")]
    [InlineData("BA05 seçim", "Çözümü en fazla etkileyen belirsizliğe")]
    [InlineData("BA05 gerekçe", "nedenini bir cümleyle söyle")]
    [InlineData("BA08 doğrulanabilirlik", "gözlenebilir ve doğrulanabilir davranışlara dönüştürmek için netleştir")]
    [InlineData("BA10 yeniden değerlendirme", "Yeni bilgi geldiğinde önceki beyanları, varsayımları ve gereksinim önerilerini yeniden değerlendir")]
    [InlineData("BA10 tamamlanma", "Kritik veya kapsamı değiştiren belirsizlik çözülmeden analizi tamamlanmış sayma")]
    [InlineData("BA06", "Kullanıcı beyanı, kanıt, çıkarım, varsayım ve öneriyi adıyla ayır")]
    [InlineData("BA07", "Çelişkide eski ve yeni ifadeyi birlikte göster")]
    [InlineData("BA08", "normal, olumsuz ve sınır senaryolarını")]
    [InlineData("BA09", "en fazla üç alternatifi")]
    [InlineData("BA10", "Taslak insan onayı değildir")]
    [InlineData("Tekrar yok", "Cevaplanmış soruyu tekrarlama")]
    [InlineData("Küçük istek", "İstek küçük ve açıksa keşif turu açma")]
    [InlineData("Gereksiz üretim", "Gereksiz özellik veya gereksinim üretme")]
    [InlineData("Karar", "kullanıcı adına karar verme")]
    [InlineData("Kod yok", "Kod yazmaz, uygulama gerçekleştirmezsin")]
    public void Davranis_metinde_yer_alir(string behavior, string text) =>
        Assert.True(Professional.Instructions.Contains(text, StringComparison.Ordinal), behavior);

    /// <summary>Architect ve Developer metinleri ile sürümleri değişmemiştir.</summary>
    [Theory]
    [InlineData(AgentRole.Architect,
        "Sen bir yazılım mimarısın.\nKullanıcının isteği için sistem sınırlarını ve bileşenleri değerlendir.\n"
            + "Önerini temel gerekçesiyle kısaca açıkla.")]
    [InlineData(AgentRole.Developer,
        "Sen bir yazılım geliştiricisisin.\nKullanıcının isteği için uygulama adımlarını açıkla.\n"
            + "Kısa ve somut yanıt ver.")]
    public void Diger_roller_degismemistir(AgentRole role, string expected)
    {
        PromptProfile profile = TestPrompts.Catalog.For(role);

        Assert.Equal("1.0.0", profile.Version);
        Assert.Equal(expected, profile.Instructions.ReplaceLineEndings("\n"));
    }

    /// <summary>Negatif ve sınır: bilinmeyen kimlik veya sürüm başka profile düşmez.</summary>
    [Theory]
    [InlineData("analyst", "3.0.0")]
    [InlineData("analyst", "2.0")]
    [InlineData("analyst", "2.0.0 ")]
    [InlineData("Analyst", "2.0.0")]
    [InlineData("architect", "2.0.0")]
    [InlineData("tester", "1.0.0")]
    public void Bilinmeyen_surum_hata_verir(string id, string version) =>
        Assert.Throws<KeyNotFoundException>(() => TestPrompts.Catalog.Get(id, version));

    /// <summary>Boş sürümle seçim yapılamaz.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Bos_surum_reddedilir(string? version) =>
        Assert.ThrowsAny<ArgumentException>(
            () => TestPrompts.Catalog.Get(PromptCatalog.AnalystId, version!));

    /// <summary>2.0.0 bulunmayan katalogda Analyst rolü 1.0.0'a düşmez.</summary>
    [Fact]
    public void Profesyonel_surum_yoksa_rol_hata_verir()
    {
        PromptCatalog catalog = new(
            new PromptProfile(PromptCatalog.AnalystId, PromptCatalog.BaselineVersion, "t"));

        Assert.Throws<KeyNotFoundException>(() => catalog.For(AgentRole.Analyst));
    }

    /// <summary>Aynı kimliğin iki sürümü birlikte durabilir.</summary>
    [Fact]
    public void Ayni_kimlik_iki_surumle_eklenir()
    {
        PromptCatalog catalog = new(new PromptProfile("a", "1", "bir"), new PromptProfile("a", "2", "iki"));

        Assert.Equal("bir", catalog.Get("a", "1").Instructions);
        Assert.Equal("iki", catalog.Get("a", "2").Instructions);
    }
}
