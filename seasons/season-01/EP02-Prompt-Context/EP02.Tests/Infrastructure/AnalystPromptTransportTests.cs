using System.Text;
using System.Text.Json;
using EP02.Core.Contracts;
using EP02.Core.Prompts;
using EP02.Infrastructure.Adapters.Outbound.Agents;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;
using EP02.Tests.TestDoubles;

namespace EP02.Tests.Infrastructure;

/// <summary>
/// İki Analyst sürümünün MAF üzerinden eksiksiz ve tek kez aktarıldığını, 2.0.0'ın canlı
/// girdi sınırına sığdığını sahte istemci ve sahte ağ ile doğrular.
/// </summary>
public sealed class AnalystPromptTransportTests
{
    private const int PinnedBytes = 2081;
    private const int Overhead = 16;

    private static readonly string Professional = TestPrompts.Catalog
        .Get(PromptCatalog.AnalystId, PromptCatalog.ProfessionalVersion).Instructions;

    private readonly RecordingHttpHandler _network = new();

    /// <summary>İki turda da istek gövdesinde tek system mesajı vardır ve metin aynen gider.</summary>
    [Theory]
    [InlineData(PromptCatalog.BaselineVersion)]
    [InlineData(PromptCatalog.ProfessionalVersion)]
    public async Task Secilen_surum_eksiksiz_ve_tek_kez_gider(string version)
    {
        PromptProfile profile = TestPrompts.Catalog.Get(PromptCatalog.AnalystId, version);
        MafAgentRuntime runtime = new(
            new OpenRouterChatClient(new HttpClient(_network), Settings()), profile.Instructions);

        await runtime.RunAsync(new AgentRequest("bir"));
        await runtime.RunAsync(new AgentRequest("iki"));

        Assert.Equal(2, _network.Requests.Count);
        Assert.All(_network.Requests, request =>
        {
            using JsonDocument body = JsonDocument.Parse(request.Body);
            string[] contents =
            [
                .. body.RootElement.GetProperty("messages").EnumerateArray()
                    .Select(m => m.GetProperty("content").GetString()!),
            ];
            Assert.Equal(profile.Instructions, contents[0]);
            Assert.Single(contents, c => c.Contains(profile.Instructions, StringComparison.Ordinal));
        });
    }

    /// <summary>
    /// Talimatın girdi tahmini sabitlenir: büyürse bu test kırılır ve konuşmaya kalan pay
    /// yeniden değerlendirilir.
    /// </summary>
    [Fact]
    public void Profesyonel_talimatin_girdi_tahmini_sabittir()
    {
        Assert.Equal(PinnedBytes, Encoding.UTF8.GetByteCount(Professional.ReplaceLineEndings("\r\n")));
        Assert.True(PinnedBytes + Overhead < LivePlanner.MaxInputTokens);
    }

    /// <summary>Sınır: girdi tahmini limite eşitse istek gider, bir eksik limitte gitmez.</summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(-1, 0)]
    public async Task Girdi_siniri_talimati_da_sayar(int offset, int sent)
    {
        ExecutionGuard guard = new(TestApprovals.P07);

        Exception? error = await Send(guard, "merhaba", Estimate("merhaba") + offset, 100000);

        AssertOutcome(guard, error, sent, "Girdi sınırı");
    }

    /// <summary>Üretimdeki girdi sınırında: tam 4.000 gider, 4.001 sahte ağa bile ulaşmaz.</summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public async Task Uretim_girdi_siniri_asilinca_istek_gitmez(int excess, int sent)
    {
        string message = new('a', LivePlanner.MaxInputTokens - Estimate(string.Empty) + excess);
        ExecutionGuard guard = new(TestApprovals.P07);

        Exception? error = await Send(guard, message, LivePlanner.MaxInputTokens, 100000);

        AssertOutcome(guard, error, sent, "Girdi sınırı");
    }

    /// <summary>Sınır: girdi ve çıktı toplamı kapasiteye eşitse gider, bir eksik kapasitede gitmez.</summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(-1, 0)]
    public async Task Baglam_kapasitesi_asilinca_istek_gitmez(int offset, int sent)
    {
        ExecutionGuard guard = new(TestApprovals.P07);

        Exception? error = await Send(
            guard, "merhaba", LivePlanner.MaxInputTokens,
            Estimate("merhaba") + Settings().MaxOutputTokens + offset);

        AssertOutcome(guard, error, sent, "Bağlam kapasitesi");
    }

    /// <summary>Negatif: geçmiş sınırı aşınca ikinci tur gönderilmez.</summary>
    [Fact]
    public async Task Gecmisle_sinir_asilinca_ikinci_istek_gitmez()
    {
        ExecutionGuard guard = new(TestApprovals.P07);
        var (runtime, http) = Guarded(guard, LivePlanner.MaxInputTokens, 100000);

        using (http)
        {
            await runtime.RunAsync(new AgentRequest("bir"));
            var denied = await Assert.ThrowsAsync<ExecutionDeniedException>(
                () => runtime.RunAsync(new AgentRequest(new string('a', 2000))));
            Assert.Contains("Girdi sınırı", denied.Message);
        }

        Assert.Single(_network.Requests);
        Assert.Equal(1, guard.Calls);
    }

    /// <summary>Guard tahmini: UTF-8 bayt sayısı ve mesaj başına 16.</summary>
    private static int Estimate(string message) =>
        Encoding.UTF8.GetByteCount(Professional) + Encoding.UTF8.GetByteCount(message) + 32;

    /// <summary>Gönderildiyse hata yoktur; reddedildiyse neden beklenen kuraldır ve sayaç artmaz.</summary>
    private void AssertOutcome(ExecutionGuard guard, Exception? error, int sent, string reason)
    {
        if (sent == 1)
        {
            Assert.Null(error);
        }
        else
        {
            Assert.Contains(reason, Assert.IsType<ExecutionDeniedException>(error).Message);
        }

        Assert.Equal(sent, _network.Requests.Count);
        Assert.Equal(sent, guard.Calls);
    }

    /// <summary>Tek mesajı koruma zincirinden gönderir; hata varsa döndürür.</summary>
    private async Task<Exception?> Send(ExecutionGuard guard, string message, int maxInput, int context)
    {
        var (runtime, http) = Guarded(guard, maxInput, context);

        using (http)
        {
            return await Record.ExceptionAsync(() => runtime.RunAsync(new AgentRequest(message)));
        }
    }

    /// <summary>Analyst 2.0.0 ajanını verilen sınırlarla sahte ağa bağlar.</summary>
    private (MafAgentRuntime Runtime, HttpClient Http) Guarded(ExecutionGuard guard, int maxInput, int context)
    {
        LivePlan plan = new(Settings(), new ExecutionPolicy(
            3, 1m, maxInput, context, 0.000001m, 0.000002m, TimeSpan.FromSeconds(5)));
        guard.Approve(plan.Options, plan.Policy);
        var (client, http) = LiveChatClientFactory.Create(guard, plan, "anahtar", _network);

        return (new MafAgentRuntime(client, Professional), http);
    }

    /// <summary>Testlerde kullanılan sabit sağlayıcı seçimi.</summary>
    private static OpenRouterOptions Settings() => new(
        "m/x", "saglayici/turbo", "fp8",
        OutputLimitParameter.MaxTokens, 100, ReasoningMode.Disabled);
}
