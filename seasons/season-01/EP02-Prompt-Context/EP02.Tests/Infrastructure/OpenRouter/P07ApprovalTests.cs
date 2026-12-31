using EP02.Cli.Terminal;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;
using EP02.Infrastructure.Adapters.Outbound.Configuration;
using EP02.Tests.TestDoubles;
using Microsoft.Extensions.AI;

namespace EP02.Tests.Infrastructure.OpenRouter;

/// <summary>
/// P07 kaydı olmadan ücretli isteğin hiçbir yoldan gitmediğini doğrular.
/// </summary>
public sealed class P07ApprovalTests
{
    private static readonly OpenRouterOptions Settings = new(
        "m/x", "saglayici/turbo", "fp8",
        OutputLimitParameter.MaxTokens, 100, ReasoningMode.Disabled);

    private static readonly ExecutionPolicy Policy = new(
        MaxCalls: 3, BudgetUsd: 1m, MaxInputTokens: 1000, ContextLength: 4000,
        PromptPrice: 0.000001m, CompletionPrice: 0.000002m, Timeout: TimeSpan.FromSeconds(5));

    private readonly RecordingHttpHandler _network = new();

    // Onaylı manuel deneyin sınırları içindeki en yüksek değerler.
    private static readonly OpenRouterOptions Approved = new(
        "deepseek/deepseek-v4.1-flash-1017", "deepinfra/fp8", "fp8",
        OutputLimitParameter.MaxTokens, 2048, ReasoningMode.Disabled);

    private static readonly ExecutionPolicy Ceiling = new(
        MaxCalls: 10, BudgetUsd: 0.01m, MaxInputTokens: 16000, ContextLength: 100_000,
        PromptPrice: 0.000000098m, CompletionPrice: 0.000000294m, Timeout: TimeSpan.FromSeconds(120));

    // Sınırlı deney kaydı (30 Aralık 2026 manuel deney onayındaki değerler).
    private static readonly P07Approval Experiment = new(
        "P07-EP02-MANUAL-2026-12-30",
        new P07Limits(
            "deepseek/deepseek-v4.1-flash-1017", "deepinfra/fp8", "fp8",
            BudgetUsd: 0.01m, MaxCalls: 10, MaxInputTokens: 16000, MaxOutputTokens: 2048,
            Timeout: TimeSpan.FromSeconds(120)));

    /// <summary>Uygulamanın kaydı ürün yetkisidir (N43); sabit model veya sınır taşımaz.</summary>
    [Fact]
    public void Uygulamanin_kaydi_sabit_sinir_tasimaz()
    {
        Assert.Equal("N43-EP02-PRODUCT-LIVE", P07Approval.Current!.Reference);
        Assert.Null(P07Approval.Current.Limits);
    }

    /// <summary>
    /// Ürün kaydıyla, koda bağlı olmayan bir sağlayıcı ve deney sınırlarını aşan JSON değerleri
    /// onaylanınca istek yalnız o sağlayıcıya gider; onaylanmazsa hiç gitmez.
    /// </summary>
    [Theory]
    [InlineData('e', 1)]
    [InlineData('H', 0)]
    public async Task Baska_saglayici_yalniz_insan_onayiyla_kullanilir(char answer, int sent)
    {
        using SettingsDirectory settings = new(
            SettingsDirectory.Model
                .Replace("saglayici/fp8", "parasail/fp8").Replace("\"saglayici\"", "\"parasail\""),
            SettingsDirectory.Policy
                .Replace("\"budgetUsd\":0.01", "\"budgetUsd\":0.50").Replace("\"maxCalls\":3", "\"maxCalls\":20"));
        CatalogHttpHandler catalog = new()
        {
            EndpointsJson = CatalogHttpHandler.Endpoints.Replace("saglayici/fp8", "parasail/fp8"),
        };

        LiveModeResult result = await new LiveModeSetup(
                P07Approval.Current,
                new SeasonSettingsReader(settings.Path),
                new LivePlanner(new OpenRouterCatalogClient(new HttpClient(catalog))),
                TextConsole.Create().Console,
                new ScriptedKeyInput(new ConsoleKeyInfo(answer, default, false, false, false)))
            .RunAsync("anahtar");

        ExecutionGuard guard = new(P07Approval.Current);
        LivePlan plan = result.Approved ?? new LivePlan(Settings, Policy);

        if (result.Approved is not null)
        {
            guard.Approve(plan.Options, plan.Policy);
        }

        var (client, http) = LiveChatClientFactory.Create(guard, plan, "anahtar", _network);

        using (http)
        {
            if (sent == 0)
            {
                await Assert.ThrowsAsync<ExecutionDeniedException>(() => Send(client));
            }
            else
            {
                await Send(client);
                Assert.Equal((20, 0.50m), (plan.Policy.MaxCalls, plan.Policy.BudgetUsd));
                Assert.Contains("\"only\":[\"parasail/fp8\"]", _network.Requests[0].Body);
            }
        }

        Assert.Equal(sent, _network.Requests.Count);
    }

    /// <summary>Pozitif: onaylanan sınırlarda on istek gider, on birinci gitmez.</summary>
    [Fact]
    public async Task Onayli_sinirlarda_en_cok_on_istek_gider()
    {
        ExecutionGuard guard = new(Experiment);
        guard.Approve(Approved, Ceiling);
        var (client, http) = LiveChatClientFactory.Create(
            guard, new LivePlan(Approved, Ceiling), "anahtar", _network);

        using (http)
        {
            for (int call = 0; call < 10; call++)
            {
                await Send(client);
            }

            await Assert.ThrowsAsync<ExecutionDeniedException>(() => Send(client));
        }

        Assert.Equal(10, _network.Requests.Count);
    }

    /// <summary>Negatif: oturum onayı verilse de P07 dışındaki her değer isteği ağa çıkmadan durdurur.</summary>
    [Theory]
    [InlineData("model")]
    [InlineData("uç nokta")]
    [InlineData("precision")]
    [InlineData("muhakeme")]
    [InlineData("çıktı")]
    [InlineData("bütçe")]
    [InlineData("çağrı")]
    [InlineData("girdi")]
    [InlineData("bekleme")]
    public async Task P07_disindaki_ayarla_istek_gitmez(string field)
    {
        OpenRouterOptions settings = field switch
        {
            "model" => Approved with { Model = "m/x" },
            "uç nokta" => Approved with { Endpoint = "deepinfra/turbo" },
            "precision" => Approved with { Quantization = "fp16" },
            "muhakeme" => Approved with { Reasoning = ReasoningMode.ProviderDefault },
            "çıktı" => Approved with { MaxOutputTokens = 2049 },
            _ => Approved,
        };
        ExecutionPolicy policy = field switch
        {
            "bütçe" => Ceiling with { BudgetUsd = 0.10m },
            "çağrı" => Ceiling with { MaxCalls = 20 },
            "girdi" => Ceiling with { MaxInputTokens = 32000 },
            "bekleme" => Ceiling with { Timeout = TimeSpan.FromSeconds(300) },
            _ => Ceiling,
        };
        ExecutionGuard guard = new(Experiment);
        guard.Approve(settings, policy);
        var (client, http) = LiveChatClientFactory.Create(
            guard, new LivePlan(settings, policy), "anahtar", _network);

        using (http)
        {
            var denied = await Assert.ThrowsAsync<ExecutionDeniedException>(() => Send(client));
            Assert.Contains("P07", denied.Message);
            Assert.Contains(field, denied.Message);
        }

        Assert.Empty(_network.Requests);
        Assert.Equal(0, guard.Calls);
    }

    /// <summary>Negatif: kayıtlı ayar sınır dışındaysa "e" basılsa da onay sorulmaz, plan dönmez.</summary>
    [Fact]
    public async Task Sinir_disi_ayarda_onay_sorulmaz()
    {
        using SettingsDirectory settings = new();
        var (console, output) = TextConsole.Create();
        ScriptedKeyInput keys = new(new ConsoleKeyInfo('e', ConsoleKey.E, false, false, false));

        LiveModeResult result = await new LiveModeSetup(
                Experiment,
                new SeasonSettingsReader(settings.Path),
                new LivePlanner(new OpenRouterCatalogClient(new HttpClient(new CatalogHttpHandler()))),
                console,
                keys)
            .RunAsync("anahtar");

        Assert.Null(result.Approved);
        Assert.Contains("P07 onayının dışında", result.Notice);
        Assert.DoesNotContain("Canlı moda geçilsin mi?", output.ToString());
    }

    /// <summary>Negatif: oturum onayı geçerli olsa da P07 yoksa POST gitmez, sayaç değişmez.</summary>
    [Fact]
    public async Task P07_yoksa_onayli_oturumda_bile_istek_gitmez()
    {
        ExecutionGuard guard = new(null);
        guard.Approve(Settings, Policy);
        var (client, http) = LiveChatClientFactory.Create(
            guard, new LivePlan(Settings, Policy), "anahtar", _network);

        using (http)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                var denied = await Assert.ThrowsAsync<ExecutionDeniedException>(() => Send(client));
                Assert.Contains("P07", denied.Message);
            }
        }

        Assert.Empty(_network.Requests);
        Assert.Equal(0, guard.Calls);
        Assert.False(guard.IsBlocked);
    }

    /// <summary>Pozitif: P07 kaydı ve oturum onayı birlikte varsa tek POST gider.</summary>
    [Fact]
    public async Task P07_ve_oturum_onayi_varsa_tek_istek_gider()
    {
        ExecutionGuard guard = new(TestApprovals.P07);
        guard.Approve(Settings, Policy);
        var (client, http) = LiveChatClientFactory.Create(
            guard, new LivePlan(Settings, Policy), "anahtar", _network);

        using (http)
        {
            await Send(client);
        }

        Assert.Single(_network.Requests);
    }

    /// <summary>Sınır: P07 kaydı tek başına yetmez; oturum onayı da gerekir.</summary>
    [Fact]
    public async Task P07_tek_basina_yetmez()
    {
        ExecutionGuard guard = new(TestApprovals.P07);
        var (client, http) = LiveChatClientFactory.Create(
            guard, new LivePlan(Settings, Policy), "anahtar", _network);

        using (http)
        {
            await Assert.ThrowsAsync<ExecutionDeniedException>(() => Send(client));
        }

        Assert.Empty(_network.Requests);
    }

    /// <summary>Sınır: referanssız P07 kaydı oluşturulamaz.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Bos_referansla_kayit_olusmaz(string? reference) =>
        Assert.ThrowsAny<ArgumentException>(() => new P07Approval(reference!));

    /// <summary>Negatif: P07 yoksa "e" basılsa da plan dönmez, kataloğa gidilmez, onay sorulmaz.</summary>
    [Fact]
    public async Task P07_yoksa_canli_mod_hazirlanmaz()
    {
        using SettingsDirectory settings = new();
        CatalogHttpHandler catalog = new();
        ScriptedKeyInput keys = new(new ConsoleKeyInfo('e', ConsoleKey.E, false, false, false));

        LiveModeResult result = await new LiveModeSetup(
                null,
                new SeasonSettingsReader(settings.Path),
                new LivePlanner(new OpenRouterCatalogClient(new HttpClient(catalog))),
                TextConsole.Create().Console,
                keys)
            .RunAsync("anahtar");

        Assert.Null(result.Approved);
        Assert.Contains("P07", result.Notice);
        Assert.Empty(catalog.Requests);
    }

    /// <summary>Tek mesajlık istek gönderir.</summary>
    private static Task<ChatResponse> Send(IChatClient client) =>
        client.GetResponseAsync([new ChatMessage(ChatRole.User, "merhaba")]);
}
