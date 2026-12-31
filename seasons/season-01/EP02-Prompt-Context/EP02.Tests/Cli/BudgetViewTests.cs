using System.Net;
using EP02.Cli.Adapters.Inbound;
using EP02.Cli.Terminal;
using EP02.Core.Contracts;
using EP02.Core.Ports.Inbound;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;
using EP02.Tests.TestDoubles;
using Spectre.Console;

namespace EP02.Tests.Cli;

/// <summary>
/// Oturum bütçesi, anahtar limiti ve hesap bakiyesinin ayrı ve eksik bilgide N/A gösterildiğini doğrular.
/// </summary>
public sealed class BudgetViewTests
{
    private static readonly SessionBudget Sample = new(1, 3, 0.000135m, 0.01m, false);

    /// <summary>Canlı cevabın altında ölçüm, çağrı, bütçe ve kalan yazılır.</summary>
    [Fact]
    public void Canli_satirlari_korumadan_uretilir() => Assert.Equal(
        "Girdi: 857 · Çıktı: 235 (muhakeme 0) · Süre: 1,45 sn\n"
        + "Maliyet: 0,000135 $ · Çağrı: 1/3\n"
        + "Oturum bütçesi: 0,000135 / 0,010000 $ (%1,35)\n"
        + "Kalan bütçe: 0,009865 $",
        Measurements.Live(Result, Sample));

    /// <summary>Bilinmeyen maliyette harcanan alt sınırdır ve kalan hesaplanmaz.</summary>
    [Fact]
    public void Bilinmeyen_maliyet_kalani_gostermez() => Assert.Equal(
        "Çağrı: 1/3\n"
        + "Oturum bütçesi: en az 0,000135 / 0,010000 $ (en az %1,35)\n"
        + "Kalan bütçe: N/A · yeni istek bloke",
        Measurements.Budget(Sample with { IsBlocked = true }));

    /// <summary>Bütçe harcananın altına inerse kalan eksiye düşmez; onay yoksa sınırlar N/A'dır.</summary>
    [Fact]
    public void Asim_ve_eksik_sinir_gosterilir()
    {
        Assert.EndsWith(
            "Kalan bütçe: 0,000000 $ · bütçe aşıldı",
            Measurements.Budget(Sample with { BudgetUsd = 0.0001m }));
        Assert.Equal(
            "Çağrı: 1/N/A\nOturum bütçesi: 0,000135 / N/A\nKalan bütçe: N/A",
            Measurements.Budget(Sample with { MaxCalls = null, BudgetUsd = null }));
    }

    /// <summary>Oturum, anahtar ve hesap ayrı bölümlerdedir; değerleri karışmaz.</summary>
    [Fact]
    public void Rapor_uc_bilgiyi_ayirir() => Assert.Equal(
        [
            "",
            "Oturum bütçesi (uygulama sınırı)",
            "  Çağrı     : 1/3",
            "  Harcanan  : 0,000135 / 0,010000 $ (%1,35)",
            "  Kalan     : 0,009865 $",
            "",
            "API anahtarı limiti (OpenRouter)",
            "  Limit     : 5,00 $",
            "  Kalan     : 4,00 $",
            "  Kullanım  : 0,0863 $",
            "",
            "Hesap bakiyesi (OpenRouter)",
            "  Bakiye    : 7,50 $",
            "  Alınan    : 10,00 $ · kullanılan 2,50 $",
            "",
            "Not: Kalan bütçe uygulamanın sınırıdır; sağlayıcı harcaması için garanti değildir.",
        ],
        Measurements.Report(Sample, new AccountInfo(
            new KeyInfo(false, 5m, 4m, 0.086261m), null, new CreditInfo(10m, 2.5m), null)).Split('\n'));

    /// <summary>Bilinmeyen alan sıfır değil N/A'dır.</summary>
    [Fact]
    public void Eksik_bilgi_NA_olur()
    {
        string report = Measurements.Report(Sample, new AccountInfo(
            new KeyInfo(false, null, null, null), null, null, "HTTP 500"));

        Assert.Contains("  Limit     : N/A\n  Kalan     : N/A\n  Kullanım  : N/A\n", report);
        Assert.Contains("  Bakiye    : N/A (HTTP 500)", report);
        Assert.Contains("(OpenRouter)\n  Limit     : N/A\n", Measurements.Report(Sample, null));
    }

    /// <summary>Renkli görünümde rapor satırları eksiksiz ve aynen yazılır.</summary>
    [Fact]
    public void Rapor_gorunumde_aynen_yazilir()
    {
        (IAnsiConsole console, StringWriter output) = TextConsole.Create(100);
        string report = Measurements.Report(Sample, null);

        new SpectreConversationView(console).ShowReport(report);

        Assert.Equal(report + "\n", output.ToString().ReplaceLineEndings("\n"));
    }

    /// <summary>İki sorgu resmî adrese anahtarla gider ve sayılar okunur.</summary>
    [Fact]
    public async Task Finans_sorgulari_okunur()
    {
        CatalogHttpHandler handler = new()
        {
            KeyBody = """{"data":{"label":"ETIKET","limit":5,"limit_remaining":4.5,"usage":0}}""",
            CreditStatus = HttpStatusCode.OK,
            CreditBody = """{"data":{"total_credits":10,"total_usage":2.5}}""",
        };

        AccountInfo info = await Account(handler);

        Assert.Equal(new KeyInfo(false, 5m, 4.5m, 0m), info.Key);
        Assert.Equal(7.5m, info.Credit!.Balance);
        Assert.Equal(
            ["https://openrouter.ai/api/v1/key", "https://openrouter.ai/api/v1/credits"],
            handler.Requests.Select(r => r.RequestUri!.AbsoluteUri));
        Assert.All(handler.Requests, r => Assert.Equal("Bearer sk-test", r.Headers.Authorization!.ToString()));
        Assert.DoesNotContain("ETIKET", info.ToString());
    }

    /// <summary>"limit: null" sınırsızdır; alanın yokluğu sınırsız sayılmaz.</summary>
    [Theory]
    [InlineData("""{"data":{"limit":null}}""", true)]
    [InlineData("""{"data":{}}""", false)]
    [InlineData("""{"data":{"limit":"5"}}""", false)]
    public async Task Sinirsiz_yalniz_acik_null_ile_belirlenir(string body, bool unlimited)
    {
        AccountInfo info = await Account(new CatalogHttpHandler { KeyBody = body });

        Assert.Equal(new KeyInfo(unlimited, null, null, null), info.Key);
    }

    /// <summary>Negatif: yetki, sunucu veya veri hatasında bakiye yoktur, nedeni bellidir.</summary>
    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "HAM-GOVDE", "bu anahtarın yetkisi yok")]
    [InlineData(HttpStatusCode.Forbidden, "HAM-GOVDE", "bu anahtarın yetkisi yok")]
    [InlineData(HttpStatusCode.Redirect, "HAM-GOVDE", "HTTP 302")]
    [InlineData(HttpStatusCode.InternalServerError, "HAM-GOVDE", "HTTP 500")]
    [InlineData(HttpStatusCode.OK, "HAM-GOVDE", "cevap okunamadı")]
    [InlineData(HttpStatusCode.OK, "[]", "cevap okunamadı")]
    [InlineData(HttpStatusCode.OK, """{"data":null}""", "cevap okunamadı")]
    [InlineData(HttpStatusCode.OK, """{"data":{"total_credits":10}}""", "cevap okunamadı")]
    [InlineData(HttpStatusCode.OK, """{"data":{"total_usage":1}}""", "cevap okunamadı")]
    public async Task Okunamayan_bakiye_nedeniyle_doner(HttpStatusCode status, string body, string problem)
    {
        AccountInfo info = await Account(new CatalogHttpHandler { CreditStatus = status, CreditBody = body });

        Assert.Null(info.Credit);
        Assert.Equal(problem, info.CreditProblem);
        Assert.NotNull(info.Key);
    }

    /// <summary>Negatif: kullanıcının iptali hata sonucuna çevrilmez.</summary>
    [Fact]
    public async Task Iptal_yukari_iletilir()
    {
        using CancellationTokenSource cancelled = new();
        cancelled.Cancel();
        using HttpClient http = new(new CatalogHttpHandler { KeyStatus = null });

        await Assert.ThrowsAnyAsync<Exception>(
            () => new OpenRouterCatalogClient(http).GetAccountAsync("sk-test", cancelled.Token));
    }

    /// <summary>Dar pencerede değerler kaybolmaz.</summary>
    [Theory]
    [InlineData(40)]
    [InlineData(60)]
    [InlineData(80)]
    public void Dar_pencerede_degerler_korunur(int width)
    {
        (IAnsiConsole console, StringWriter output) = TextConsole.Create(width);
        SpectreConversationView view = new(console, live: true);

        view.ShowMeasurements(Measurements.Live(Result, Sample));
        view.ShowReport(Measurements.Report(Sample, null));

        string text = output.ToString().ReplaceLineEndings("\n");
        Assert.All(text.Split('\n'), line => Assert.True(line.TrimEnd().Length <= width));
        string joined = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains("Oturum bütçesi: 0,000135 / 0,010000 $ (%1,35)", joined);
        Assert.Contains("Kalan bütçe: 0,009865 $", joined);
        Assert.Contains("garanti değildir.", joined);
    }

    /// <summary>
    /// Sorgu beklenmedik hata verse de oturum sürer; başarısız istekten sonra bütçe yine gösterilir.
    /// </summary>
    [Fact]
    public async Task Hata_durumlarinda_butce_gorunur_ve_oturum_surer()
    {
        RecordingConversationView view = new();

        await new ConsoleConversationAdapter(
                new FailingService(), new ScriptedMessageInput("merhaba", "/usage"), view,
                budget: () => Sample,
                account: _ => throw new InvalidOperationException("HAM-HATA"))
            .RunAsync();

        Assert.Equal([Measurements.Budget(Sample)], view.Measured);
        // Açılış ve /usage raporu; hata metni yazılmaz.
        Assert.Equal(2, view.Infos.Count(i => i.EndsWith("garanti değildir.", StringComparison.Ordinal)));
        Assert.DoesNotContain(view.Infos, i => i.Contains("HAM-HATA"));
        Assert.DoesNotContain(view.Infos, i => i.StartsWith("Maliyet     :", StringComparison.Ordinal));
    }

    /// <summary>Her isteği başarısız olan servis.</summary>
    private sealed class FailingService : IConversationService
    {
        /// <summary>Hata fırlatır.</summary>
        public Task<AgentResult> SendAsync(AgentRequest request, CancellationToken cancellationToken = default) =>
            Task.FromException<AgentResult>(new HttpRequestException("sahte"));
    }

    private static AgentResult Result => new("cevap", new TokenUsage(857, 235, 1092, 0), "stop")
    {
        CostUsd = 0.000135m,
        Duration = TimeSpan.FromSeconds(1.45),
    };

    /// <summary>Sahte ağ üzerinden finansal sorguları yapar.</summary>
    private static async Task<AccountInfo> Account(CatalogHttpHandler handler)
    {
        using HttpClient http = new(handler);
        return await new OpenRouterCatalogClient(http).GetAccountAsync("sk-test", CancellationToken.None);
    }
}
