using System.Net;
using EP02.Cli.Terminal;
using EP02.Core.Contracts;
using EP02.Infrastructure.Adapters.Outbound.Agents;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;
using EP02.Infrastructure.Adapters.Outbound.Configuration;
using EP02.Tests.TestDoubles;

namespace EP02.Tests.Cli;

/// <summary>
/// Ayar okuma, katalog denetimi, onay ve canlı bağlantıyı sahte ağ ile doğrular.
/// </summary>
public sealed class LiveModeTests
{
    private readonly CatalogHttpHandler _catalog = new();

    /// <summary>
    /// "e" ile onaylanan plan kayıtlı sınırları ve katalog kapasitesini taşır; ayar dosyaları değişmez.
    /// </summary>
    [Fact]
    public async Task Onay_verilince_plan_doner()
    {
        using SettingsDirectory settings = new();

        LiveModeResult result = await Run(settings, 'e');

        LivePlan plan = Assert.IsType<LivePlan>(result.Approved);
        Assert.Equal(3, plan.Policy.MaxCalls);
        Assert.Equal(0.01m, plan.Policy.BudgetUsd);
        Assert.Equal(100000, plan.Policy.ContextLength);
        Assert.Equal(ReasoningMode.Disabled, plan.Options.Reasoning);
        Assert.Equal(SettingsDirectory.Model, File.ReadAllText(Path.Combine(settings.Path, "model-config.json")));
        Assert.Equal(2, Directory.GetFiles(settings.Path).Length);
        Assert.All(_catalog.Requests, r => Assert.Null(r.Headers.Authorization));
    }

    /// <summary>
    /// Varsayılan cevap hayırdır.
    /// </summary>
    [Theory]
    [InlineData('h')]
    [InlineData('\r')]
    [InlineData('y')]
    public async Task Baska_tus_DEMO_birakir(char key)
    {
        using SettingsDirectory settings = new();

        Assert.Null((await Run(settings, key)).Approved);
    }

    /// <summary>
    /// Anahtar yoksa kataloğa bile gidilmez.
    /// </summary>
    [Fact]
    public async Task Anahtarsiz_DEMO_kalinir()
    {
        using SettingsDirectory settings = new();

        LiveModeResult result = await Run(settings, 'e', apiKey: null);

        Assert.Null(result.Approved);
        Assert.Empty(_catalog.Requests);
    }

    /// <summary>
    /// Eksik, eski veya kuralı gevşetilmiş ayarla canlı moda geçilmez.
    /// </summary>
    [Theory]
    [InlineData(null, SettingsDirectory.Policy)]
    [InlineData(SettingsDirectory.Model, null)]
    [InlineData("bozuk", SettingsDirectory.Policy)]
    [InlineData("""{"schemaVersion":2}""", SettingsDirectory.Policy)]
    [InlineData(SettingsDirectory.Model, """{"schemaVersion":1,"budgetUsd":1,"maxCalls":3,"timeoutSeconds":60,"retryCount":1,"requireHumanApproval":true}""")]
    public async Task Gecersiz_ayarla_onay_sorulmaz(string? model, string? policy)
    {
        using SettingsDirectory settings = new(model, policy);

        LiveModeResult result = await Run(settings, 'e');

        Assert.Null(result.Approved);
        Assert.NotNull(result.Notice);
    }

    /// <summary>
    /// Katalog kayıtlı seçimle uyuşmuyorsa onay sorulmaz.
    /// </summary>
    [Theory]
    [InlineData("saglayici/fp8", "baska/fp8")]
    [InlineData("\"quantization\":\"fp8\"", "\"quantization\":\"int8\"")]
    [InlineData("0.000000075", "0.000000080")]
    [InlineData("\"context_length\":100000,", "")]
    [InlineData("\"max_completion_tokens\":32000", "\"max_completion_tokens\":100")]
    [InlineData(",\"reasoning\"]", "]")]
    public async Task Katalog_farkinda_onay_sorulmaz(string oldText, string newText)
    {
        using SettingsDirectory settings = new();
        _catalog.EndpointsJson = CatalogHttpHandler.Endpoints.Replace(oldText, newText);
        Assert.NotEqual(CatalogHttpHandler.Endpoints, _catalog.EndpointsJson);

        Assert.Null((await Run(settings, 'e')).Approved);
    }

    /// <summary>
    /// Katalog okunamazsa DEMO'da kalınır.
    /// </summary>
    [Fact]
    public async Task Katalog_hatasinda_DEMO_kalinir()
    {
        using SettingsDirectory settings = new();
        _catalog.Status = HttpStatusCode.InternalServerError;

        Assert.Null((await Run(settings, 'e')).Approved);
    }

    /// <summary>
    /// Onaylanan planla kurulan istemci tek istek gönderir ve anahtarı yalnız başlıkta taşır.
    /// </summary>
    [Fact]
    public async Task Onayli_istemci_anahtarla_tek_istek_gonderir()
    {
        using SettingsDirectory settings = new();
        LivePlan plan = (await Run(settings, 'e')).Approved!;
        ExecutionGuard guard = new(TestApprovals.P07);
        guard.Approve(plan.Options, plan.Policy);
        RecordingHttpHandler network = new();
        AuthorizationProbe probe = new(network);
        var (client, http) = LiveChatClientFactory.Create(guard, plan, "gizli-anahtar", probe);
        using (http)
        {
            await new MafAgentRuntime(client, "t").RunAsync(new AgentRequest("merhaba"));
        }

        Assert.Equal("Bearer gizli-anahtar", probe.Authorization);
        Assert.DoesNotContain("gizli-anahtar", Assert.Single(network.Requests).Body);
    }

    /// <summary>
    /// Ret nedeni ve sağlayıcı hataları ayrı mesajlarla gösterilir.
    /// </summary>
    [Fact]
    public void Hata_mesajlari_ayrilir()
    {
        Assert.Contains("Bütçe", ErrorMessages.For(new ExecutionDeniedException("Bütçe aşılabilir.")));
        Assert.Contains("anahtarı", ErrorMessages.For(new OpenRouterException("x", HttpStatusCode.Unauthorized)));
        Assert.Contains("bakiyesi", ErrorMessages.For(new OpenRouterException("x", HttpStatusCode.PaymentRequired)));
    }

    /// <summary>Hazırlığı sahte katalog ve verilen tuşla çalıştırır.</summary>
    private Task<LiveModeResult> Run(SettingsDirectory settings, char key, string? apiKey = "anahtar") =>
        new LiveModeSetup(
            TestApprovals.P07,
            new SeasonSettingsReader(settings.Path),
            new LivePlanner(new OpenRouterCatalogClient(new HttpClient(_catalog))),
            TextConsole.Create().Console,
            new ScriptedKeyInput(new ConsoleKeyInfo(key, default, false, false, false)))
        .RunAsync(apiKey);
}
