using System.Text.Json.Nodes;
using EP02.Cli.Terminal;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;
using EP02.Infrastructure.Adapters.Outbound.Configuration;
using EP02.Tests.TestDoubles;
using Microsoft.Extensions.AI;

namespace EP02.Tests.Infrastructure.OpenRouter;

/// <summary>
/// Canlı planın kapasite, fiyat ve ücret denetimlerini sahte katalogla sınar; ağa çıkılmaz.
/// </summary>
public sealed class LivePlannerTests
{
    private const string Pricing = "\"pricing\":{";
    private const string Context = "\"context_length\":100000,";
    private const string Capacity = "\"max_completion_tokens\":32000";
    private const string Prompt = "\"prompt\":\"0.000000075\"";

    /// <summary>Pozitif: plan, onaylanan dosya fiyatıyla eşit olan güncel katalog fiyatını kullanır.</summary>
    [Theory]
    [InlineData("0.000000075", "0.075")]
    [InlineData("7.5e-8", "0.075")]
    [InlineData("0.000000123456789", "0.123456789")]
    public async Task Plan_katalog_fiyatini_kullanir(string catalogPrice, string saved)
    {
        LivePlan plan = await Plan(
            Endpoints(Prompt, $"\"prompt\":\"{catalogPrice}\""), Model("\"input\": 0.075", $"\"input\": {saved}"));

        Assert.Equal(decimal.Parse(saved, System.Globalization.CultureInfo.InvariantCulture) / 1_000_000m, plan.Policy.PromptPrice);
        Assert.Equal(0.0000003m, plan.Policy.CompletionPrice);
        Assert.Equal(4000, plan.Policy.MaxInputTokens);
    }

    /// <summary>Negatif: context bilinmiyor veya geçersizse plan yoktur.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("\"context_length\":null,")]
    [InlineData("\"context_length\":0,")]
    [InlineData("\"context_length\":-1,")]
    [InlineData("\"context_length\":\"100000\",")]
    [InlineData("\"context_length\":100000.5,")]
    [InlineData("\"context_length\":2147483648,")]
    public async Task Context_bilinmiyorsa_plan_yok(string replacement) =>
        Assert.Contains("bağlam kapasitesi bilinmiyor", await Refusal(Endpoints(Context, replacement)));

    /// <summary>Sınır: girdi ve çıktı toplamı context'e sığmalıdır.</summary>
    [Theory]
    [InlineData(4000, 12192, true)]
    [InlineData(4000, 12191, false)]
    [InlineData(32000, 40192, true)]
    [InlineData(32000, 40191, false)]
    [InlineData(4000, int.MaxValue, true)]
    public async Task Context_toplami_denetlenir(int input, int context, bool planned)
    {
        (LivePlan? plan, _) = await Prepare(
            Endpoints(Context, $"\"context_length\":{context},"), policy: PolicyV2(input));

        Assert.Equal(planned, plan is not null);
        Assert.Equal(planned ? input : null, plan?.Policy.MaxInputTokens);
    }

    /// <summary>Negatif (A1): çıktı kapasitesi bilinmiyorsa plan yoktur.</summary>
    [Theory]
    [InlineData("\"max_completion_tokens\":null")]
    [InlineData("\"max_completion_tokens\":0")]
    [InlineData("\"max_completion_tokens\":\"32000\"")]
    [InlineData("\"other\":1")]
    public async Task Cikti_kapasitesi_bilinmiyorsa_plan_yok(string replacement) =>
        Assert.Contains("çıktı kapasitesi bilinmiyor", await Refusal(Endpoints(Capacity, replacement)));

    /// <summary>Sınır: çıktı kapasitesi istenen değere eşit olabilir, altında olamaz.</summary>
    [Theory]
    [InlineData(8192, true)]
    [InlineData(8191, false)]
    public async Task Cikti_kapasitesi_siniri(int capacity, bool planned)
    {
        (LivePlan? plan, _) = await Prepare(Endpoints(Capacity, $"\"max_completion_tokens\":{capacity}"));

        Assert.Equal(planned, plan is not null);
    }

    /// <summary>Negatif (A2): güvenli hesaba izin vermeyen fiyat plan üretmez ve hata fırlatmaz.</summary>
    [Theory]
    [InlineData("\"other\":\"1\"")]
    [InlineData("\"prompt\":\"-1\"")]
    [InlineData("\"prompt\":\"abc\"")]
    [InlineData("\"prompt\":0.000000075")]
    [InlineData("\"prompt\":\"1e28\"")]
    [InlineData("\"prompt\":\"1000.000001\"")]
    public async Task Guvensiz_fiyatta_plan_yok(string replacement) =>
        Assert.Contains("Katalog fiyatı", await Refusal(Endpoints(Prompt, replacement)));

    /// <summary>Sınır (A2): token başına tam 1000 USD hesaplanabilir.</summary>
    [Fact]
    public async Task Fiyat_ust_siniri_kabul_edilir()
    {
        LivePlan plan = await Plan(
            Endpoints(Prompt, "\"prompt\":\"1000\""), Model("\"input\": 0.075", "\"input\": 1000000000"));

        Assert.Equal(1000m, plan.Policy.PromptPrice);
    }

    /// <summary>Negatif: sıfıra yuvarlanan çok küçük pozitif fiyat, sıfır fiyat sayılmaz.</summary>
    [Theory]
    [InlineData("1e-40")]
    [InlineData("0.00000000000000000000000000000001")]
    public async Task Sifira_yuvarlanan_fiyat_reddedilir(string price)
    {
        string free = Model("\"input\": 0.075", "\"input\": 0");

        Assert.Contains("Katalog fiyatı", await Refusal(Endpoints(Prompt, $"\"prompt\":\"{price}\""), free));
        Assert.Contains("request", await Refusal(Endpoints(Pricing, Pricing + $"\"request\":\"{price}\",")));
    }

    /// <summary>Negatif (A2): çıktı fiyatı da aynı sınırlara tabidir.</summary>
    [Theory]
    [InlineData("1e28", "Katalog fiyatı")]
    [InlineData("1000.000001", "Katalog fiyatı")]
    [InlineData("0.0000004", "Fiyat değişmiş")]
    public async Task Cikti_fiyati_denetlenir(string price, string expected) =>
        Assert.Contains(expected, await Refusal(
            Endpoints("\"completion\":\"0.0000003\"", $"\"completion\":\"{price}\"")));

    /// <summary>Negatif: onaylanan fiyattan farklı veya koşullu katalog fiyatı plan üretmez.</summary>
    [Theory]
    [InlineData(Prompt, "\"prompt\":\"0.000000080\"")]
    [InlineData(Pricing, Pricing + "\"overrides\":[{\"prompt\":\"0.1\"}],")]
    public async Task Degisen_fiyatta_plan_yok(string oldText, string newText) =>
        Assert.Contains("Fiyat değişmiş veya koşullu", await Refusal(Endpoints(oldText, newText)));

    /// <summary>Pozitif (A3): ücretsiz veya metin isteğine uygulanmayan alanlar planı engellemez.</summary>
    [Theory]
    [InlineData("\"request\":\"0\",")]
    [InlineData("\"request\":\"0.0\",")]
    [InlineData("\"request\":\"0e0\",")]
    [InlineData("\"internal_reasoning\":\"0\",\"web_search\":\"0\",")]
    [InlineData("\"image\":\"0.001\",\"audio\":\"0.001\",\"input_audio_cache\":\"0.001\",")]
    [InlineData("\"input_cache_read\":\"0.000000075\",\"input_cache_write\":\"0\",\"input_cache_write_1h\":\"0.000000075\",")]
    [InlineData("\"discount\":0,")]
    [InlineData("\"discount\":0.5,")]
    [InlineData("\"discount\":1,")]
    [InlineData("\"overrides\":[],")]
    [InlineData("\"yeni_alan\":\"0\",")]
    public async Task Desteklenen_ucretlendirme_plan_uretir(string fields) =>
        await Plan(Endpoints(Pricing, Pricing + fields));

    /// <summary>Negatif (A3): hesaplanamayan ücret plan üretmez; mesaj katalog metnini taşımaz.</summary>
    [Theory]
    [InlineData("\"request\":\"5\",", "request")]
    [InlineData("\"request\":\"0.0000000000000000000000000001\",", "request")]
    [InlineData("\"request\":\"-1\",", "request")]
    [InlineData("\"request\":null,", "request")]
    [InlineData("\"internal_reasoning\":\"0.000001\",", "internal_reasoning")]
    [InlineData("\"web_search\":\"0.01\",", "web_search")]
    [InlineData("\"image_output\":\"0.01\",", "image_output")]
    [InlineData("\"audio_output\":\"0.01\",", "audio_output")]
    [InlineData("\"image_token\":\"0.01\",", "image_token")]
    [InlineData("\"input_cache_read\":\"0.0000000750000000001\",", "input_cache_read")]
    [InlineData("\"input_cache_write\":\"0.0000000750000000001\",", "input_cache_write")]
    [InlineData("\"input_cache_write_1h\":\"abc\",", "input_cache_write_1h")]
    [InlineData("\"discount\":-0.1,", "discount")]
    [InlineData("\"discount\":1.1,", "discount")]
    [InlineData("\"discount\":\"0.5\",", "discount")]
    [InlineData("\"overrides\":{},", "overrides")]
    [InlineData("\"GIZLI_ALAN\":\"1\",", "bilinmeyen ücret alanı")]
    [InlineData("\"yeni_alan\":{},", "bilinmeyen ücret alanı")]
    public async Task Desteklenmeyen_ucretlendirme_reddedilir(string fields, string named)
    {
        string problem = await Refusal(Endpoints(Pricing, Pricing + fields));

        Assert.Equal($"Desteklenmeyen ücretlendirme: {named}.", problem);
    }

    /// <summary>F02: metin isteğine uygulanmayan ücret alanı, varsa okunabilir ve negatif olmayan tutar taşır.</summary>
    [Theory]
    [MemberData(nameof(BozukGirdiUcretleri))]
    public async Task Bozuk_girdi_gorseli_ve_ses_ucreti_reddedilir(string field, string value) =>
        Assert.Equal(
            $"Desteklenmeyen ücretlendirme: {field}.",
            await Refusal(Endpoints(Pricing, Pricing + $"\"{field}\":{value},")));

    /// <summary>Üç alan ile geçersiz değerlerin bütün birleşimleri.</summary>
    public static TheoryData<string, string> BozukGirdiUcretleri()
    {
        TheoryData<string, string> data = [];

        foreach (string field in new[] { "image", "audio", "input_audio_cache" })
        {
            foreach (string value in new[] { "\"-1\"", "-1", "\"abc\"", "\"\"", "null", "{}", "[]", "true" })
            {
                data.Add(field, value);
            }
        }

        return data;
    }

    /// <summary>F02: sayı olarak yazılmış geçerli pozitif tutar kabul edilir.</summary>
    [Theory]
    [InlineData("image")]
    [InlineData("audio")]
    [InlineData("input_audio_cache")]
    public async Task Sayi_olarak_girdi_ucreti_kabul_edilir(string field) =>
        await Plan(Endpoints(Pricing, Pricing + $"\"{field}\":0.001,"));

    /// <summary>F03: fiyat nesnesi eksik veya nesne değilse plan yoktur ve hata dışarı sızmaz.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("[{\"prompt\":\"0\"}]")]
    [InlineData("\"0.000000075\"")]
    [InlineData("\"\"")]
    [InlineData("0")]
    [InlineData("true")]
    public async Task Hatali_fiyat_nesnesi_reddedilir(string? pricing)
    {
        JsonNode root = JsonNode.Parse(CatalogHttpHandler.Endpoints)!;
        JsonObject endpoint = root["data"]!["endpoints"]![0]!.AsObject();
        Assert.True(endpoint.Remove("pricing"));

        if (pricing is not null)
        {
            endpoint["pricing"] = JsonNode.Parse(pricing);
        }

        Assert.Equal("OpenRouter kataloğu doğrulanamadı.", await Refusal(root.ToJsonString()));
    }

    /// <summary>Negatif: yinelenen fiyat alanı veya fiyat nesnesi, son değerle kabul edilmez.</summary>
    [Theory]
    [InlineData(Pricing, Pricing + "\"request\":\"5\",\"request\":\"0\",")]
    [InlineData(Pricing, Pricing + "\"prompt\":\"9\",")]
    [InlineData(Pricing, "\"pricing\":{\"request\":\"5\"}," + Pricing)]
    public async Task Yinelenen_fiyat_alani_reddedilir(string oldText, string newText) =>
        Assert.Contains("yinelenen fiyat alanı", await Refusal(Endpoints(oldText, newText)));

    /// <summary>Negatif: tanınmayan precision'lı ayarla kataloğa gidilmez ve onay sorulmaz.</summary>
    [Fact]
    public async Task Taninmayan_precision_canli_modu_acmaz()
    {
        CatalogHttpHandler catalog = new();

        LiveModeResult result = await SetupWithOutput(catalog, Model("\"fp8\",", "\"abc\","), SettingsDirectory.Policy).Run;

        Assert.Null(result.Approved);
        Assert.Contains("precision", result.Notice);
        Assert.Empty(catalog.Requests);
    }

    /// <summary>Sınır: onay ekranı yalnız en pahalı istek bütçeyi aşınca uyarır; girdi sınırı tahmindir.</summary>
    [Theory]
    [InlineData("0.0000025", "2.5", false)]
    [InlineData("0.000002501", "2.501", true)]
    public async Task Onay_ekrani_butce_asimini_bildirir(string catalogPrice, string saved, bool warned)
    {
        CatalogHttpHandler catalog = new()
        {
            EndpointsJson = Endpoints(Prompt, $"\"prompt\":\"{catalogPrice}\"")
                .Replace("\"completion\":\"0.0000003\"", "\"completion\":\"0\""),
        };
        string model = Model("\"input\": 0.075", $"\"input\": {saved}").Replace("\"output\": 0.3", "\"output\": 0");

        (Task<LiveModeResult> run, StringWriter output) = SetupWithOutput(catalog, model, SettingsDirectory.Policy);
        Assert.NotNull((await run).Approved);

        Assert.Equal(warned, output.ToString().Contains("bütçeyi aşıyor"));
        Assert.Contains("gerçek token değil", output.ToString());
    }

    /// <summary>Bütçe kanıtı: plan fiyatıyla en pahalı istek bütçeye eşitse gider, bir birim azsa gitmez.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Butce_plan_fiyatiyla_hesaplanir(bool enough)
    {
        LivePlan plan = await Plan(CatalogHttpHandler.Endpoints);
        // "merhaba" 7 bayt + mesaj başına 16.
        decimal worst = 23 * plan.Policy.PromptPrice!.Value + 8192 * plan.Policy.CompletionPrice!.Value;
        decimal budget = enough ? worst : worst - 0.0000000000000000000000000001m;
        RecordingHttpHandler network = new();

        Exception? error = await Record.ExceptionAsync(
            () => Send(plan with { Policy = plan.Policy with { BudgetUsd = budget } }, network, times: 1));

        Assert.Equal(enough, error is null);
        Assert.Equal(enough ? 1 : 0, network.Requests.Count);
    }

    /// <summary>Bütçe kanıtı: cevapta bildirilen maliyet sonraki isteğin denetimine eklenir.</summary>
    [Theory]
    [InlineData("0.000123", 2)]
    [InlineData("0.000122", 1)]
    public async Task Gercek_maliyet_sonraki_istege_eklenir(string margin, int sent)
    {
        LivePlan plan = await Plan(CatalogHttpHandler.Endpoints);
        decimal worst = 23 * plan.Policy.PromptPrice!.Value + 8192 * plan.Policy.CompletionPrice!.Value;
        decimal budget = worst + decimal.Parse(margin, System.Globalization.CultureInfo.InvariantCulture);
        RecordingHttpHandler network = new();

        await Record.ExceptionAsync(
            () => Send(plan with { Policy = plan.Policy with { BudgetUsd = budget } }, network, times: 2));

        Assert.Equal(sent, network.Requests.Count);
    }

    /// <summary>Onaylı guard ve sahte ağ üzerinden aynı mesajı gönderir.</summary>
    private static async Task Send(LivePlan plan, RecordingHttpHandler network, int times)
    {
        ExecutionGuard guard = new(TestApprovals.P07);
        guard.Approve(plan.Options, plan.Policy);
        var (client, http) = LiveChatClientFactory.Create(guard, plan, "anahtar", network);

        using (http)
        {
            for (int i = 0; i < times; i++)
            {
                await client.GetResponseAsync([new ChatMessage(ChatRole.User, "merhaba")]);
            }
        }
    }

    /// <summary>Sahte kataloğun tek parçasını değiştirir.</summary>
    private static string Endpoints(string oldText, string newText)
    {
        Assert.Contains(oldText, CatalogHttpHandler.Endpoints);
        return CatalogHttpHandler.Endpoints.Replace(oldText, newText);
    }

    /// <summary>EP01 üretimi model dosyasının tek parçasını değiştirir.</summary>
    private static string Model(string oldText, string newText)
    {
        Assert.Contains(oldText, SettingsDirectory.Model);
        return SettingsDirectory.Model.Replace(oldText, newText);
    }

    /// <summary>Şema 2 politikası.</summary>
    private static string PolicyV2(int limit) => SettingsDirectory.Policy
        .Replace("\"schemaVersion\":1", $"\"schemaVersion\":2,\"maxInputTokens\":{limit}");

    /// <summary>Ayarları okuyup planlayıcıyı sahte katalogla çalıştırır.</summary>
    private static async Task<(LivePlan? Plan, string? Problem)> Prepare(
        string endpoints, string model = SettingsDirectory.Model, string policy = SettingsDirectory.Policy)
    {
        using SettingsDirectory directory = new(model, policy);
        (SeasonSettings? settings, string? problem) = new SeasonSettingsReader(directory.Path).Read();
        Assert.True(settings is not null, problem);
        CatalogHttpHandler catalog = new() { EndpointsJson = endpoints };

        return await new LivePlanner(new OpenRouterCatalogClient(new HttpClient(catalog))).PrepareAsync(settings);
    }

    /// <summary>Planın kurulduğunu doğrular.</summary>
    private static async Task<LivePlan> Plan(string endpoints, string model = SettingsDirectory.Model)
    {
        (LivePlan? plan, string? problem) = await Prepare(endpoints, model);
        Assert.True(plan is not null, problem);
        return plan;
    }

    /// <summary>Planın reddedildiğini doğrular ve nedeni döndürür.</summary>
    private static async Task<string> Refusal(string endpoints, string model = SettingsDirectory.Model)
    {
        (LivePlan? plan, string? problem) = await Prepare(endpoints, model);
        Assert.Null(plan);
        return problem!;
    }

    /// <summary>Canlı mod hazırlığını "e" tuşuyla çalıştırır ve ekran çıktısını verir.</summary>
    private static (Task<LiveModeResult> Run, StringWriter Output) SetupWithOutput(
        CatalogHttpHandler catalog, string model, string policy)
    {
        var (console, output) = TextConsole.Create(200);

        return (RunAsync(), output);

        async Task<LiveModeResult> RunAsync()
        {
            using SettingsDirectory directory = new(model, policy);
            return await new LiveModeSetup(
                    TestApprovals.P07,
                    new SeasonSettingsReader(directory.Path),
                    new LivePlanner(new OpenRouterCatalogClient(new HttpClient(catalog))),
                    console,
                    new ScriptedKeyInput(new ConsoleKeyInfo('e', ConsoleKey.E, false, false, false)))
                .RunAsync("anahtar");
        }
    }
}
