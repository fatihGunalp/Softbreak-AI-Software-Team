using System.Text;
using System.Text.Json;
using EP02.Cli.Adapters.Inbound;
using EP02.Cli.Terminal;
using EP02.Core.Application.Services;
using EP02.Core.Roles;
using EP02.Infrastructure.Adapters.Outbound.Agents;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;
using EP02.Tests.TestDoubles;

namespace EP02.Tests.Cli;

/// <summary>
/// /context komutunu, gerçek koruma zinciri ve sahte ağ üzerinden nihai HTTP mesajlarıyla doğrular.
/// </summary>
public sealed class ContextCommandTests : IDisposable
{
    private const string Off = "Bağlam: KAPALI";
    private const string On = "Bağlam: AÇIK";

    private static readonly string Analyst = TestPrompts.Catalog.For(AgentRole.Analyst).Instructions;

    private readonly RecordingHttpHandler _network = new();
    private readonly RecordingConversationView _view = new();
    private readonly ExecutionGuard _guard = new(TestApprovals.P07);
    private HttpClient? _http;

    /// <summary>Sahte ağ istemcisini kapatır.</summary>
    public void Dispose() => _http?.Dispose();

    /// <summary>Komut ve argüman tanınır; benzer adlar bilinmeyen komuttur.</summary>
    [Theory]
    [InlineData("/context", InputKind.Context)]
    [InlineData("  /CONTEXT   Off ", InputKind.Context)]
    [InlineData("/context\ton", InputKind.Context)]
    [InlineData("/contextoff", InputKind.Unknown)]
    [InlineData("/contexts", InputKind.Unknown)]
    [InlineData("/resets", InputKind.Unknown)]
    [InlineData("context off", InputKind.Message)]
    public void Context_komutu_taninir(string line, InputKind kind) =>
        Assert.Equal(kind, SlashCommands.Classify(line));

    /// <summary>Yardım yeni komutu listeler.</summary>
    [Fact]
    public async Task Yardim_context_komutunu_listeler()
    {
        await Run("/help");

        Assert.Contains(_view.Infos, i => i.StartsWith("/context", StringComparison.Ordinal) && i.Contains("on|off"));
    }

    /// <summary>Durum gösterme ve değiştirme Türkçedir; komutlar istek ve çağrı oluşturmaz.</summary>
    [Fact]
    public async Task Komutlar_model_cagrisi_olusturmaz()
    {
        await Run("/context", "/context off", "/context", "/context ON");

        Assert.Collection(_view.Infos,
            i => Assert.StartsWith(On, i),
            i => Assert.StartsWith(Off, i),
            i => Assert.StartsWith(Off, i),
            i => Assert.StartsWith(On, i));
        Assert.Empty(_network.Requests);
        Assert.Equal(0, _guard.Calls);
    }

    /// <summary>Negatif: geçersiz argüman açık veya kapalı durumu değiştirmez.</summary>
    [Theory]
    [InlineData("on", "kapat")]
    [InlineData("on", "0")]
    [InlineData("on", "on fazla")]
    [InlineData("off", "onn")]
    [InlineData("off", "true")]
    public async Task Gecersiz_arguman_durumu_degistirmez(string state, string argument)
    {
        await Run($"/context {state}", $"/context {argument}", "/context");

        Assert.Contains("Durum değişmedi", Assert.Single(_view.Warnings));
        Assert.Equal(_view.Infos[0], _view.Infos[^1]);
        Assert.Empty(_network.Requests);
    }

    /// <summary>ON, OFF, ON: nihai HTTP mesajları; tek system mesajı ve korunan asıl geçmiş.</summary>
    [Fact]
    public async Task Http_mesajlari_baglam_durumunu_izler()
    {
        await Run("u1", "/context off", "x", "y", "/context on", "u2");

        Assert.Equal(["system", "user:u1"], Body(0));
        Assert.Equal(["system", "user:x"], Body(1));
        Assert.Equal(["system", "user:y"], Body(2));
        Assert.Equal(["system", "user:u1", "assistant:cevap", "user:u2"], Body(3));
        Assert.All(_network.Requests, r => Assert.Equal(Analyst, SystemText(r.Body)));
    }

    /// <summary>Rol değişimi tercihi korur; yeni rol eski geçmişi almaz.</summary>
    [Fact]
    public async Task Rol_degisimi_baglam_tercihini_korur()
    {
        await Run("u1", "/context off", "/role architect", "x", "/context", "/context on", "u2", "u3");

        Assert.StartsWith(Off, _view.Infos[^2]);
        Assert.Equal(["system", "user:x"], Body(1));
        Assert.Equal(["system", "user:u2"], Body(2));
        Assert.Equal(["system", "user:u2", "assistant:cevap", "user:u3"], Body(3));
        Assert.Equal(TestPrompts.Catalog.For(AgentRole.Architect).Instructions, SystemText(_network.Requests[1].Body));
    }

    /// <summary>Bağlam komutları çağrı ve harcama sayaçlarını sıfırlamaz; OFF istekleri de sayılır.</summary>
    [Fact]
    public async Task Sayaclar_korunur()
    {
        await Run("u1", "/context off", "x", "/context on", "/context off");

        Assert.Equal(2, _guard.Calls);
        Assert.Equal(0.000246m, _guard.SpentUsd);
    }

    /// <summary>Çağrı sınırı OFF ile aşılamaz ve bu rette öneri verilmez.</summary>
    [Fact]
    public async Task Cagri_siniri_context_off_ile_asilmaz()
    {
        await Run(maxCalls: 1, lines: ["u1", "u2", "/context off", "x"]);

        Assert.Single(_network.Requests);
        Assert.Equal(2, _view.Errors.Count);
        Assert.All(_view.Errors, e => Assert.DoesNotContain("/context", e));
    }

    /// <summary>
    /// Sınır: girdi sınırı geçmişi de sayar. Tam sınırda gider, bir eksikte gitmez;
    /// reddedilen mesaj /context off ile gönderilebilir ve asıl geçmiş büyümez.
    /// </summary>
    [Theory]
    [InlineData(0, 3)]
    [InlineData(-1, 2)]
    public async Task Girdi_siniri_gecmisle_ve_off_ile(int offset, int sent)
    {
        await Run(maxInput: Estimate("u1", "cevap", "u2") + offset,
            lines: ["u1", "u2", "/context off", "u2"]);

        Assert.Equal(sent, _network.Requests.Count);
        Assert.Equal(sent, _guard.Calls);
        Assert.Equal(["system", "user:u2"], Body(sent - 1));
        AssertHint("Girdi sınırı", 3 - sent);
    }

    /// <summary>Sınır: bağlam kapasitesi geçmişi de sayar; reddedilen mesaj OFF ile gider.</summary>
    [Theory]
    [InlineData(0, 3)]
    [InlineData(-1, 2)]
    public async Task Baglam_kapasitesi_gecmisle_ve_off_ile(int offset, int sent)
    {
        await Run(context: Estimate("u1", "cevap", "u2") + Settings().MaxOutputTokens + offset,
            lines: ["u1", "u2", "/context off", "u2"]);

        Assert.Equal(sent, _network.Requests.Count);
        AssertHint("Bağlam kapasitesi", 3 - sent);
    }

    /// <summary>Geçmiş yoksa veya bağlam zaten kapalıysa OFF önerilmez.</summary>
    [Theory]
    [InlineData("u1")]
    [InlineData("/context off", "u1")]
    [InlineData("u", "/role developer", "/role analyst", "u1")]
    public async Task Gecmis_etkisi_yoksa_oneri_verilmez(params string[] lines)
    {
        // Yalnız "u1" veya daha uzun mesaj sığmaz; "u" sığar.
        int limit = Encoding.UTF8.GetByteCount(Analyst) + "u".Length + 32;

        await Run(maxInput: limit, lines: lines);

        Assert.DoesNotContain("/context", Assert.Single(_view.Errors));
        Assert.DoesNotContain("/reset", _view.Errors[0]);
    }

    /// <summary>Boyut reddinde öneri yalnız beklenen sayıda hatada bulunur ve /reset anılmaz.</summary>
    private void AssertHint(string reason, int errors)
    {
        Assert.Equal(errors, _view.Errors.Count);
        Assert.All(_view.Errors, e =>
        {
            Assert.Contains(reason, e);
            Assert.Contains("/context off", e);
            Assert.DoesNotContain("/reset", e);
        });
    }

    /// <summary>Korumanın tahmini: talimat ve mesajların UTF-8 baytı, mesaj başına 16.</summary>
    private static int Estimate(params string[] messages) =>
        Encoding.UTF8.GetByteCount(Analyst) + 16 +
        messages.Sum(m => Encoding.UTF8.GetByteCount(m) + 16);

    /// <summary>Satırları gerçek konsol adaptörü, rol servisi ve korumalı istemciyle işler.</summary>
    private Task Run(params string[] lines) => Run(lines, maxCalls: 10);

    /// <summary>Verilen sınırlarla oturumu onaylayıp satırları işler.</summary>
    private async Task Run(string[] lines, int maxCalls = 10, int maxInput = 100_000, int context = 200_000)
    {
        LivePlan plan = new(Settings(), new ExecutionPolicy(
            maxCalls, 1m, maxInput, context, 0.000001m, 0.000002m, TimeSpan.FromSeconds(5)));
        _guard.Approve(plan.Options, plan.Policy);
        (var client, _http) = LiveChatClientFactory.Create(_guard, plan, "anahtar", _network);
        RoleConversationService service = new(
            TestPrompts.Catalog, p => new MafAgentRuntime(client, p.Instructions));

        await new ConsoleConversationAdapter(service, new ScriptedMessageInput(lines), _view, roles: service)
            .RunAsync();
    }

    /// <summary>Ağa giden mesajlar; system içeriği ayrıca denetlenir.</summary>
    private string[] Body(int index) =>
    [
        .. Messages(_network.Requests[index].Body).Select(
            m => m.Role == "system" ? m.Role : $"{m.Role}:{m.Content}"),
    ];

    /// <summary>İstekteki tek system mesajının metni.</summary>
    private static string SystemText(string body) => Assert.Single(Messages(body), m => m.Role == "system").Content;

    /// <summary>İstek gövdesindeki rol ve içerikler.</summary>
    private static List<(string Role, string Content)> Messages(string body)
    {
        using JsonDocument document = JsonDocument.Parse(body);

        return
        [
            .. document.RootElement.GetProperty("messages").EnumerateArray().Select(
                m => (m.GetProperty("role").GetString()!, m.GetProperty("content").GetString()!)),
        ];
    }

    /// <summary>Testlerde kullanılan sabit sağlayıcı seçimi.</summary>
    private static OpenRouterOptions Settings() => new(
        "m/x", "saglayici/turbo", "fp8",
        OutputLimitParameter.MaxTokens, 100, ReasoningMode.Disabled);
}
