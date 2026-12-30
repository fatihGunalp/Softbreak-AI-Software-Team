using EP02.Core.Application.Services;
using EP02.Core.Contracts;
using EP02.Core.Prompts;
using EP02.Core.Roles;
using EP02.Infrastructure.Adapters.Outbound.Agents;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;
using EP02.Tests.TestDoubles;
using Microsoft.Extensions.AI;

namespace EP02.Tests.Infrastructure;

/// <summary>
/// Rol seçimini, oturum yalıtımını ve korumanın rol değişiminden etkilenmediğini doğrular.
/// </summary>
public sealed class RoleSessionTests
{
    private readonly RecordingChatClient _client = new();

    /// <summary>Başlangıç rolü Analyst'tir ve onun talimatı gider.</summary>
    [Fact]
    public async Task Baslangic_rolu_Analyst()
    {
        RoleConversationService service = Service(_client);

        await service.SendAsync(new AgentRequest("merhaba"));

        Assert.Equal(AgentRole.Analyst, service.Current);
        Assert.Equal(Instructions(AgentRole.Analyst), Assert.Single(_client.Instructions));
    }

    /// <summary>Her rol kendi talimatını kullanır.</summary>
    [Theory]
    [InlineData(AgentRole.Analyst, PromptCatalog.AnalystId, "2.0.0", "analistisin")]
    [InlineData(AgentRole.Architect, PromptCatalog.ArchitectId, "1.0.0", "mimarısın")]
    [InlineData(AgentRole.Developer, PromptCatalog.DeveloperId, "1.0.0", "geliştiricisisin")]
    public async Task Her_rol_kendi_talimatini_kullanir(AgentRole role, string id, string version, string word)
    {
        RoleConversationService service = Service(_client);
        service.Select(role);

        await service.SendAsync(new AgentRequest("merhaba"));

        PromptProfile profile = TestPrompts.Catalog.For(role);
        Assert.Equal(id, profile.Id);
        Assert.Equal(version, profile.Version);
        Assert.Contains(word, profile.Instructions);
        Assert.Equal(profile.Instructions, Assert.Single(_client.Instructions));
    }

    /// <summary>Geçmiş rol değişiminde taşınmaz; eski role dönünce de geri gelmez.</summary>
    [Fact]
    public async Task Roller_arasinda_gecmis_tasinmaz()
    {
        RoleConversationService service = Service(_client);
        await service.SendAsync(new AgentRequest("analiste"));

        Assert.True(service.Select(AgentRole.Architect));
        await service.SendAsync(new AgentRequest("mimara"));
        Assert.True(service.Select(AgentRole.Analyst));
        await service.SendAsync(new AgentRequest("yeniden"));

        Assert.Equal([(ChatRole.User, "mimara")], _client.Calls[1]);
        Assert.Equal([(ChatRole.User, "yeniden")], _client.Calls[2]);
    }

    /// <summary>Sınır: aktif rolü yeniden seçmek konuşmayı sıfırlamaz.</summary>
    [Fact]
    public async Task Ayni_rol_secilirse_gecmis_korunur()
    {
        RoleConversationService service = Service(_client);
        await service.SendAsync(new AgentRequest("bir"));

        Assert.False(service.Select(AgentRole.Analyst));
        await service.SendAsync(new AgentRequest("iki"));

        Assert.Equal(3, _client.Calls[1].Count);
    }

    /// <summary>Negatif ve sınır: tanımsız rol değeri rolü ve oturumu değiştirmez.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    public async Task Tanimsiz_rol_oturumu_degistirmez(int value)
    {
        RoleConversationService service = Service(_client);
        await service.SendAsync(new AgentRequest("bir"));

        Assert.Throws<ArgumentOutOfRangeException>(() => service.Select((AgentRole)value));
        await service.SendAsync(new AgentRequest("iki"));

        Assert.Equal(AgentRole.Analyst, service.Current);
        Assert.Equal(3, _client.Calls[1].Count);
    }

    /// <summary>Yeni ajan kurulamazsa eski rol ve geçmiş kalır.</summary>
    [Fact]
    public async Task Kurulum_hatasinda_eski_oturum_kalir()
    {
        int created = 0;
        RoleConversationService service = new(
            TestPrompts.Catalog,
            p => created++ == 0
                ? new MafAgentRuntime(_client, p.Instructions)
                : throw new InvalidOperationException());
        await service.SendAsync(new AgentRequest("bir"));

        Assert.Throws<InvalidOperationException>(() => service.Select(AgentRole.Developer));
        await service.SendAsync(new AgentRequest("iki"));

        Assert.Equal(AgentRole.Analyst, service.Current);
        Assert.Equal(3, _client.Calls[1].Count);
    }

    /// <summary>Sayaç, harcama ve çağrı sınırı rol değişiminde sıfırlanmaz.</summary>
    [Fact]
    public async Task Rol_degisimi_sayac_ve_butceyi_sifirlamaz()
    {
        RecordingHttpHandler network = new();
        ExecutionGuard guard = new(TestApprovals.P07);
        using HttpClient http = Guarded(guard, network, maxCalls: 2, out IChatClient client);
        RoleConversationService service = Service(client);

        await service.SendAsync(new AgentRequest("bir"));
        service.Select(AgentRole.Architect);
        await service.SendAsync(new AgentRequest("iki"));
        service.Select(AgentRole.Developer);

        Assert.Equal(2, guard.Calls);
        Assert.Equal(0.000246m, guard.SpentUsd);
        var denied = await Assert.ThrowsAsync<ExecutionDeniedException>(
            () => service.SendAsync(new AgentRequest("üç")));
        Assert.Contains("Çağrı sayısı sınırı", denied.Message);
        Assert.Equal(2, network.Requests.Count);
    }

    /// <summary>Bloke oturum rol değiştirerek açılamaz.</summary>
    [Fact]
    public async Task Rol_degisimi_blogu_kaldirmaz()
    {
        RecordingHttpHandler network = new() { Failure = new HttpRequestException() };
        ExecutionGuard guard = new(TestApprovals.P07);
        using HttpClient http = Guarded(guard, network, maxCalls: 3, out IChatClient client);
        RoleConversationService service = Service(client);
        await Assert.ThrowsAsync<HttpRequestException>(
            () => service.SendAsync(new AgentRequest("bir")));

        service.Select(AgentRole.Architect);

        var denied = await Assert.ThrowsAsync<ExecutionDeniedException>(
            () => service.SendAsync(new AgentRequest("iki")));
        Assert.Contains("maliyeti bilinmiyor", denied.Message);
        Assert.True(guard.IsBlocked);
        Assert.Single(network.Requests);
    }

    /// <summary>P07 yoksa hiçbir rolde istek gitmez.</summary>
    [Fact]
    public async Task P07_yoksa_hicbir_rolde_istek_gitmez()
    {
        RecordingHttpHandler network = new();
        ExecutionGuard guard = new(null);
        using HttpClient http = Guarded(guard, network, maxCalls: 3, out IChatClient client);
        RoleConversationService service = Service(client);

        foreach (AgentRole role in Enum.GetValues<AgentRole>())
        {
            service.Select(role);
            var denied = await Assert.ThrowsAsync<ExecutionDeniedException>(
                () => service.SendAsync(new AgentRequest("x")));
            Assert.Contains("P07", denied.Message);
        }

        Assert.Empty(network.Requests);
    }

    /// <summary>Modelin cevabındaki rol komutu uygulamanın rolünü değiştirmez.</summary>
    [Fact]
    public async Task Model_cevabi_rolu_degistirmez()
    {
        _client.Respond = () => new ChatResponse(new ChatMessage(ChatRole.Assistant, "/role developer"));
        RoleConversationService service = Service(_client);

        await service.SendAsync(new AgentRequest("rolünü değiştir"));

        Assert.Equal(AgentRole.Analyst, service.Current);
    }

    /// <summary>Varsayılan katalogla MAF tabanlı rol servisi kurar.</summary>
    private static RoleConversationService Service(IChatClient client) =>
        new(TestPrompts.Catalog, p => new MafAgentRuntime(client, p.Instructions));

    /// <summary>Rolün katalogdaki talimatı.</summary>
    private static string Instructions(AgentRole role) => TestPrompts.Catalog.For(role).Instructions;

    /// <summary>Koruma zincirini sahte ağa bağlar.</summary>
    private static HttpClient Guarded(
        ExecutionGuard guard, RecordingHttpHandler network, int maxCalls, out IChatClient client)
    {
        LivePlan plan = new(
            new OpenRouterOptions(
                "m/x", "saglayici/turbo", "fp8",
                OutputLimitParameter.MaxTokens, 100, ReasoningMode.Disabled),
            new ExecutionPolicy(
                maxCalls, 1m, LivePlanner.MaxInputTokens, 4000, 0.000001m, 0.000002m, TimeSpan.FromSeconds(5)));
        guard.Approve(plan.Options, plan.Policy);
        (OpenRouterChatClient live, HttpClient http) =
            LiveChatClientFactory.Create(guard, plan, "anahtar", network);
        client = live;
        return http;
    }
}
