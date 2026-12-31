using System.Net;
using EP02.Cli.Adapters.Inbound;
using EP02.Core.Application.Services;
using EP02.Infrastructure.Adapters.Outbound.Agents;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;
using EP02.Tests.TestDoubles;

namespace EP02.Tests.Cli;

/// <summary>
/// Hata mesajının oturumun gerçek durumunu yansıttığını koruma ve sahte ağ ile doğrular.
/// </summary>
public sealed class SessionStateMessageTests
{
    private const string Retry = "Tekrar deneyebilirsiniz";
    private const string Closed = "Bu oturumda yeni istek gönderilmez";

    // Maliyeti bildirilen ama cevabı olmayan yanıt: hata verir, oturumu bloke etmez.
    private const string CostedFailure = """{"usage":{"cost":0.0001}}""";

    private readonly RecordingHttpHandler _network = new();
    private readonly RecordingConversationView _view = new();
    private readonly ExecutionGuard _guard = new(TestApprovals.P07);

    /// <summary>Bağlantı hatası oturumu bloke eder; tekrar deneme önerilmez ve ikinci POST gitmez.</summary>
    [Fact]
    public async Task Baglanti_hatasinda_tekrar_deneme_onerilmez()
    {
        _network.Failure = new HttpRequestException("gizli-ayrinti");

        await Run(maxCalls: 3, "bir", "iki");

        Assert.Contains("bağlantı hatası", _view.Errors[0]);
        Assert.Contains(Closed, _view.Errors[0]);
        Assert.DoesNotContain(Retry, _view.Errors[0]);
        Assert.DoesNotContain("gizli-ayrinti", _view.Errors[0]);
        Assert.StartsWith("İstek gönderilmedi", _view.Errors[1]);
        Assert.Single(_network.Requests);
    }

    /// <summary>Maliyeti bildirilmeyen HTTP hataları da oturumu kapatır.</summary>
    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Maliyetsiz_HTTP_hatasinda_tekrar_deneme_onerilmez(HttpStatusCode status)
    {
        _network.Status = status;
        _network.Response = "{}";

        await Run(maxCalls: 3, "bir");

        Assert.Contains(Closed, Assert.Single(_view.Errors));
    }

    /// <summary>Zaman aşımı da oturumu kapatır.</summary>
    [Fact]
    public async Task Zaman_asiminda_tekrar_deneme_onerilmez()
    {
        _network.Delay = TimeSpan.FromSeconds(30);

        await Run(maxCalls: 3, TimeSpan.FromMilliseconds(50), "bir");

        Assert.Contains("zaman aşımı", Assert.Single(_view.Errors));
        Assert.Contains(Closed, _view.Errors[0]);
    }

    /// <summary>Sınır: kalan çağrı hakkı varsa tekrar önerilir, son hak tükendiyse önerilmez.</summary>
    [Theory]
    [InlineData(2, Retry, Closed)]
    [InlineData(1, Closed, Retry)]
    public async Task Cagri_hakkina_gore_mesaj_degisir(int maxCalls, string expected, string absent)
    {
        _network.Response = CostedFailure;

        await Run(maxCalls, "bir");

        string error = Assert.Single(_view.Errors);
        Assert.Contains(expected, error);
        Assert.DoesNotContain(absent, error);
    }

    /// <summary>Hiç istek yapılmadan oturum açıktır.</summary>
    [Fact]
    public void Baslangicta_oturum_aciktir() => Assert.Null(_guard.ClosedReason);

    /// <summary>Verilen satırları beş saniyelik süre sınırıyla çalıştırır.</summary>
    private Task Run(int maxCalls, params string[] lines) =>
        Run(maxCalls, TimeSpan.FromSeconds(5), lines);

    /// <summary>Adaptörü gerçek koruma zinciri ve sahte ağ ile çalıştırır.</summary>
    private async Task Run(int maxCalls, TimeSpan timeout, params string[] lines)
    {
        OpenRouterOptions settings = new(
            "m/x", "saglayici/turbo", "fp8",
            OutputLimitParameter.MaxTokens, 100, ReasoningMode.Disabled);
        ExecutionPolicy policy = new(
            maxCalls, 1m, 1000, 4000, 0.000001m, 0.000002m, timeout);

        _guard.Approve(settings, policy);
        var (client, http) = LiveChatClientFactory.Create(
            _guard, new LivePlan(settings, policy), "anahtar", _network);

        using (http)
        {
            ConversationService service = new(new MafAgentRuntime(client, "t"));

            await new ConsoleConversationAdapter(
                    service, new ScriptedMessageInput(lines), _view,
                    closedReason: () => _guard.ClosedReason)
                .RunAsync();
        }
    }
}
