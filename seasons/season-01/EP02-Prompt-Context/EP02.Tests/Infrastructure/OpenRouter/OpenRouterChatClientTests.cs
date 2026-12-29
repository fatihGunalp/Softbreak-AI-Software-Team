using System.Net;
using System.Text.Json;
using EP02.Core.Contracts;
using EP02.Infrastructure.Adapters.Outbound.Agents;
using EP02.Infrastructure.Adapters.Outbound.ChatClients;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;
using EP02.Tests.TestDoubles;
using Microsoft.Extensions.AI;

namespace EP02.Tests.Infrastructure.OpenRouter;

/// <summary>
/// OpenRouter istek ve cevap eşlemesini sahte HTTP ile doğrular.
/// </summary>
public sealed class OpenRouterChatClientTests
{
    private static readonly OpenRouterOptions Settings = new(
        "m/x", "saglayici/turbo", "fp8",
        OutputLimitParameter.MaxTokens, 256, ReasoningMode.Disabled);

    private readonly RecordingHttpHandler _handler = new();

    /// <summary>
    /// MAF üzerinden giden gövde talimatı, geçmişi ve sağlayıcı filtrelerini doğru taşır.
    /// </summary>
    [Fact]
    public async Task Maf_uzerinden_istek_govdesi_dogru_kurulur()
    {
        MafAgentRuntime runtime = new(Client(), "talimat");

        await runtime.RunAsync(new AgentRequest("bir"));
        await runtime.RunAsync(new AgentRequest("iki"));

        Assert.Equal(2, _handler.Requests.Count);
        var (method, uri, body) = _handler.Requests[1];
        Assert.Equal(HttpMethod.Post, method);
        Assert.Equal(OpenRouterChatClient.Endpoint, uri);

        using JsonDocument document = JsonDocument.Parse(body);
        JsonElement root = document.RootElement;
        Assert.Equal(
            ["system:talimat", "user:bir", "assistant:cevap", "user:iki"],
            root.GetProperty("messages").EnumerateArray()
                .Select(m => $"{m.GetProperty("role").GetString()}:{m.GetProperty("content").GetString()}"));
        Assert.Equal("m/x", root.GetProperty("model").GetString());
        Assert.False(root.GetProperty("stream").GetBoolean());
        Assert.Equal(256, root.GetProperty("max_tokens").GetInt32());
        Assert.False(root.TryGetProperty("max_completion_tokens", out _));
        Assert.False(root.GetProperty("reasoning").GetProperty("enabled").GetBoolean());

        JsonElement provider = root.GetProperty("provider");
        Assert.Equal("saglayici/turbo", provider.GetProperty("only")[0].GetString());
        Assert.Equal("fp8", provider.GetProperty("quantizations")[0].GetString());
        Assert.False(provider.GetProperty("allow_fallbacks").GetBoolean());
        Assert.True(provider.GetProperty("require_parameters").GetBoolean());
    }

    /// <summary>
    /// Diğer çıktı alanı seçilirse yalnız o gider; varsayılan muhakemede alan gönderilmez.
    /// </summary>
    [Fact]
    public async Task Secilmeyen_alanlar_gonderilmez()
    {
        OpenRouterOptions settings = Settings with
        {
            OutputParameter = OutputLimitParameter.MaxCompletionTokens,
            Reasoning = ReasoningMode.ProviderDefault,
        };

        await new OpenRouterChatClient(new HttpClient(_handler), settings)
            .GetResponseAsync([new ChatMessage(ChatRole.User, "x")]);

        using JsonDocument document = JsonDocument.Parse(_handler.Requests[0].Body);
        Assert.True(document.RootElement.TryGetProperty("max_completion_tokens", out _));
        Assert.False(document.RootElement.TryGetProperty("max_tokens", out _));
        Assert.False(document.RootElement.TryGetProperty("reasoning", out _));
    }

    /// <summary>
    /// Cevap, token sayıları, bitiş nedeni, sağlayıcı ve maliyet okunur.
    /// </summary>
    [Fact]
    public async Task Cevap_ve_olcumler_okunur()
    {
        ChatResponse response = await Client().GetResponseAsync([new ChatMessage(ChatRole.User, "x")]);
        AgentResult result = await new MafAgentRuntime(Client(), "t").RunAsync(new AgentRequest("x"));

        Assert.Equal(new TokenUsage(11, 7, 18, 2), result.Usage);
        Assert.Equal("stop", result.FinishReason);
        Assert.Equal("cevap", result.Text);
        Assert.Equal(0.000123m, result.CostUsd);
        Assert.Equal("P", result.Provider);
        Assert.Equal("m/x", result.Model);
        Assert.NotNull(result.Duration);
        Assert.Equal("P", response.AdditionalProperties![ResponseProperties.Provider]);
        Assert.Equal(0.000123m, response.AdditionalProperties[ResponseProperties.CostUsd]);
    }

    /// <summary>
    /// Bildirilmeyen veya geçersiz ölçüm uydurulmaz.
    /// </summary>
    [Fact]
    public async Task Gecersiz_olcum_null_kalir()
    {
        _handler.Response = """
            {"choices":[{"message":{"content":"c"}}],
             "usage":{"prompt_tokens":-1,"completion_tokens":1.5,"cost":-2}}
            """;

        ChatResponse response = await Client().GetResponseAsync([new ChatMessage(ChatRole.User, "x")]);

        Assert.Null(response.Usage!.InputTokenCount);
        Assert.Null(response.Usage.OutputTokenCount);
        Assert.False(response.AdditionalProperties!.ContainsKey(ResponseProperties.CostUsd));
        Assert.Null(response.FinishReason);
    }

    /// <summary>
    /// HTTP hatasında tek istek gider ve sunucunun metni hata mesajına taşınmaz.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.Found)]
    public async Task Http_hatasi_tekrar_denenmez(HttpStatusCode status)
    {
        _handler.Status = status;
        _handler.Response = "gizli-ayrinti";

        var exception = await Assert.ThrowsAsync<OpenRouterException>(() => Send());

        Assert.Equal(status, exception.StatusCode);
        Assert.DoesNotContain("gizli-ayrinti", exception.Message);
        Assert.Single(_handler.Requests);
    }

    /// <summary>
    /// Kullanılamayan gövde güvenli hata verir.
    /// </summary>
    [Theory]
    [InlineData("bozuk")]
    [InlineData("[]")]
    [InlineData("""{"choices":[]}""")]
    [InlineData("""{"error":{"message":"gizli"}}""")]
    [InlineData("""{"choices":[{"message":{"content":"  "}}]}""")]
    [InlineData("""{"choices":[{"finish_reason":"content_filter","message":{"content":"x"}}]}""")]
    public async Task Kullanilamayan_cevap_hata_verir(string body)
    {
        _handler.Response = body;

        var exception = await Assert.ThrowsAsync<OpenRouterException>(() => Send());

        Assert.DoesNotContain("gizli", exception.Message);
        Assert.Single(_handler.Requests);
    }

    /// <summary>
    /// Zaman aşımı yutulmaz ve tekrar denenmez.
    /// </summary>
    [Fact]
    public async Task Zaman_asimi_iletilir()
    {
        _handler.Failure = new TaskCanceledException();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Send());

        Assert.Single(_handler.Requests);
    }

    /// <summary>
    /// İptal edilmiş istek hiç gönderilmez.
    /// </summary>
    [Fact]
    public async Task Iptal_edilen_istek_gonderilmez()
    {
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Client().GetResponseAsync([new ChatMessage(ChatRole.User, "x")], null, cancellation.Token));

        Assert.Empty(_handler.Requests);
    }

    /// <summary>
    /// Desteklenmeyen rol veya geçersiz ayar istek göndermeden reddedilir.
    /// </summary>
    [Fact]
    public async Task Desteklenmeyen_girdi_gonderilmez()
    {
        await Assert.ThrowsAsync<NotSupportedException>(
            () => Client().GetResponseAsync([new ChatMessage(ChatRole.Tool, "x")]));
        Assert.ThrowsAny<ArgumentException>(
            () => new OpenRouterChatClient(new HttpClient(_handler), Settings with { MaxOutputTokens = 0 }));
        Assert.ThrowsAny<ArgumentException>(
            () => new OpenRouterChatClient(new HttpClient(_handler), Settings with { Quantization = "fp7" }));

        Assert.Empty(_handler.Requests);
    }

    /// <summary>
    /// Sahte HTTP katmanına bağlı istemci oluşturur.
    /// </summary>
    private OpenRouterChatClient Client() => new(new HttpClient(_handler), Settings);

    /// <summary>
    /// Tek mesajlık bir istek gönderir.
    /// </summary>
    private Task<ChatResponse> Send() => Client().GetResponseAsync([new ChatMessage(ChatRole.User, "x")]);
}
