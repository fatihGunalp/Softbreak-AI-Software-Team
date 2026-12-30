using System.Net;
using EP02.Core.Contracts;
using EP02.Infrastructure.Adapters.Outbound.Agents;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;
using EP02.Tests.TestDoubles;
using Microsoft.Extensions.AI;

namespace EP02.Tests.Infrastructure.OpenRouter;

/// <summary>
/// Harcama korumasının izin ve ret kurallarını doğrular.
/// </summary>
public sealed class ExecutionGuardTests
{
    private static readonly OpenRouterOptions Settings = new(
        "m/x", "saglayici/turbo", "fp8",
        OutputLimitParameter.MaxTokens, 100, ReasoningMode.Disabled);

    private static readonly ExecutionPolicy Policy = new(
        MaxCalls: 3, BudgetUsd: 1m, MaxInputTokens: 1000, ContextLength: 4000,
        PromptPrice: 0.000001m, CompletionPrice: 0.000002m, Timeout: TimeSpan.FromSeconds(5));

    private readonly RecordingHttpHandler _network = new();
    private readonly ExecutionGuard _guard = new(TestApprovals.P07);

    /// <summary>
    /// Onayla tek istek gider; sayaç ve maliyet işlenir.
    /// </summary>
    [Fact]
    public async Task Onayli_istek_gider_ve_maliyet_islenir()
    {
        _guard.Approve(Settings, Policy);

        AgentResult result = await new MafAgentRuntime(Client(Settings), "t")
            .RunAsync(new AgentRequest("merhaba"));

        Assert.Equal("cevap", result.Text);
        Assert.Single(_network.Requests);
        Assert.Equal(1, _guard.Calls);
        Assert.Equal(0.000123m, _guard.SpentUsd);
        Assert.False(_guard.IsBlocked);
    }

    /// <summary>
    /// Onay yoksa veya geri alındıysa hiçbir istek gitmez.
    /// </summary>
    [Fact]
    public async Task Onaysiz_istek_gitmez()
    {
        await Denied(Settings);
        _guard.Approve(Settings, Policy);
        _guard.Revoke();
        await Denied(Settings);

        Assert.Empty(_network.Requests);
    }

    /// <summary>
    /// Onaylanandan farklı seçim gönderilmez.
    /// </summary>
    [Theory]
    [InlineData("m/y", "saglayici/turbo", "fp8", 100)]
    [InlineData("m/x", "baska/turbo", "fp8", 100)]
    [InlineData("m/x", "saglayici/turbo", "int8", 100)]
    [InlineData("m/x", "saglayici/turbo", "fp8", 101)]
    public async Task Onaylanandan_farkli_secim_gitmez(string model, string endpoint, string precision, int output)
    {
        _guard.Approve(Settings, Policy);

        await Denied(Settings with
        {
            Model = model, Endpoint = endpoint, Quantization = precision, MaxOutputTokens = output
        });

        Assert.Empty(_network.Requests);
        Assert.Equal(0, _guard.Calls);
    }

    /// <summary>
    /// Girdi, bağlam kapasitesi, fiyat ve bütçe sınırlarında istek gitmez.
    /// </summary>
    [Fact]
    public async Task Sinir_asan_veya_bilinmeyen_kosulda_istek_gitmez()
    {
        ExecutionPolicy[] policies =
        [
            Policy with { MaxInputTokens = 10 },
            Policy with { ContextLength = null },
            Policy with { ContextLength = 100 },
            Policy with { PromptPrice = null },
            Policy with { CompletionPrice = null },
            Policy with { BudgetUsd = 0.0001m },
        ];

        foreach (ExecutionPolicy policy in policies)
        {
            _guard.Approve(Settings, policy);
            await Denied(Settings);
        }

        Assert.Empty(_network.Requests);
        Assert.Equal(0, _guard.Calls);
    }

    /// <summary>
    /// Çağrı sınırından sonraki istek gitmez; yeniden onay sayacı sıfırlamaz.
    /// </summary>
    [Fact]
    public async Task Cagri_siniri_yeniden_onayla_sifirlanmaz()
    {
        _guard.Approve(Settings, Policy with { MaxCalls = 1 });
        await Send(Settings);
        _guard.Approve(Settings, Policy with { MaxCalls = 1 });

        await Denied(Settings);

        Assert.Single(_network.Requests);
    }

    /// <summary>
    /// Maliyet bilinmiyorsa sonraki istek gitmez.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.OK, """{"choices":[{"message":{"content":"c"}}]}""")]
    [InlineData(HttpStatusCode.OK, """{"choices":[{"message":{"content":"c"}}],"usage":{"cost":-1}}""")]
    [InlineData(HttpStatusCode.InternalServerError, "bozuk")]
    public async Task Bilinmeyen_maliyet_sonraki_istegi_bloke_eder(HttpStatusCode status, string body)
    {
        _guard.Approve(Settings, Policy);
        _network.Status = status;
        _network.Response = body;

        await Record.ExceptionAsync(() => Send(Settings));
        await Denied(Settings);

        Assert.True(_guard.IsBlocked);
        Assert.Single(_network.Requests);
    }

    /// <summary>
    /// Bağlantı hatasında tekrar denenmez; deneme sayılır ve sonrası bloke olur.
    /// </summary>
    [Fact]
    public async Task Baglanti_hatasi_tekrar_denenmez_ve_sayilir()
    {
        _guard.Approve(Settings, Policy);
        _network.Failure = new HttpRequestException();

        await Assert.ThrowsAsync<HttpRequestException>(() => Send(Settings));

        Assert.Equal(1, _guard.Calls);
        Assert.True(_guard.IsBlocked);
        Assert.Single(_network.Requests);
    }

    /// <summary>
    /// Süre dolunca istek kesilir ve zaman aşımı bildirilir.
    /// </summary>
    [Fact]
    public async Task Sure_dolunca_zaman_asimi()
    {
        _guard.Approve(Settings, Policy with { Timeout = TimeSpan.FromMilliseconds(50) });
        _network.Delay = TimeSpan.FromSeconds(30);

        await Assert.ThrowsAsync<TimeoutException>(() => Send(Settings));

        Assert.True(_guard.IsBlocked);
    }

    /// <summary>
    /// İzinli adres dışındaki veya POST olmayan istek gitmez.
    /// </summary>
    [Theory]
    [InlineData("POST", "https://ornek.test/api")]
    [InlineData("GET", "https://openrouter.ai/api/v1/chat/completions")]
    public async Task Baska_adrese_istek_gitmez(string method, string url)
    {
        _guard.Approve(Settings, Policy);
        using HttpClient http = Http();
        using HttpRequestMessage request = new(new HttpMethod(method), url)
        {
            Content = new StringContent("{}")
        };

        await Assert.ThrowsAsync<ExecutionDeniedException>(() => http.SendAsync(request));

        Assert.Empty(_network.Requests);
    }

    /// <summary>
    /// Gerçek ağ katmanı yönlendirme izlemez ve cookie tutmaz.
    /// </summary>
    [Fact]
    public void Ag_katmani_yonlendirme_izlemez()
    {
        using SocketsHttpHandler handler = ExecutionGuardHandler.CreateNetworkHandler();

        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseCookies);
    }

    /// <summary>
    /// Ek kural isteği reddedebilir; temel kurallar çıkarılamadan koruma genişler.
    /// </summary>
    [Fact]
    public async Task Ek_kural_istegi_reddeder()
    {
        ExecutionGuard guard = new(TestApprovals.P07, new RejectingRule());
        guard.Approve(Settings, Policy);
        OpenRouterChatClient client = new(
            new HttpClient(new ExecutionGuardHandler(guard, _network)), Settings);

        var exception = await Assert.ThrowsAsync<ExecutionDeniedException>(
            () => client.GetResponseAsync([new ChatMessage(ChatRole.User, "x")]));

        Assert.Equal("ek kural", exception.Message);
        Assert.Empty(_network.Requests);
    }

    /// <summary>
    /// Korumalı sahte ağa bağlı HttpClient oluşturur.
    /// </summary>
    private HttpClient Http() => new(new ExecutionGuardHandler(_guard, _network));

    /// <summary>
    /// Korumalı istemci oluşturur.
    /// </summary>
    private OpenRouterChatClient Client(OpenRouterOptions settings) => new(Http(), settings);

    /// <summary>
    /// Tek mesajlık istek gönderir.
    /// </summary>
    private Task<ChatResponse> Send(OpenRouterOptions settings) =>
        Client(settings).GetResponseAsync(
            [new ChatMessage(ChatRole.User, "merhaba dünya")]);

    /// <summary>
    /// İsteğin koruma tarafından reddedildiğini doğrular.
    /// </summary>
    private Task Denied(OpenRouterOptions settings) =>
        Assert.ThrowsAsync<ExecutionDeniedException>(() => Send(settings));
}
