using System.Text.Json;
using EP02.Core.Contracts;
using EP02.Core.Prompts;
using EP02.Core.Roles;
using EP02.Infrastructure.Adapters.Outbound.Agents;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;
using EP02.Tests.TestDoubles;

namespace EP02.Tests.Infrastructure;

/// <summary>
/// Katalogdan seçilen talimatın MAF üzerinden modele aynen ulaştığını doğrular.
/// </summary>
public sealed class PromptInstructionTests
{
    private static readonly PromptProfile Analyst = TestPrompts.Catalog.For(AgentRole.Analyst);

    /// <summary>İstemci her turda aynı talimatı bir kez alır.</summary>
    [Fact]
    public async Task MAF_istemciye_profil_talimatini_verir()
    {
        RecordingChatClient client = new();
        MafAgentRuntime runtime = new(client, Analyst.Instructions);

        await runtime.RunAsync(new AgentRequest("bir"));
        await runtime.RunAsync(new AgentRequest("iki"));

        Assert.Equal([Analyst.Instructions, Analyst.Instructions], client.Instructions);
    }

    /// <summary>Sağlayıcıya gidecek gövdede talimat tek sistem mesajıdır (sahte ağ).</summary>
    [Fact]
    public async Task Istek_govdesinde_talimat_sistem_mesajidir()
    {
        RecordingHttpHandler network = new();
        OpenRouterChatClient client = new(
            new HttpClient(network),
            new OpenRouterOptions(
                "m/x", "saglayici/turbo", "fp8",
                OutputLimitParameter.MaxTokens, 100, ReasoningMode.Disabled));

        await new MafAgentRuntime(client, Analyst.Instructions).RunAsync(new AgentRequest("merhaba"));

        using JsonDocument body = JsonDocument.Parse(Assert.Single(network.Requests).Body);
        JsonElement system = Assert.Single(
            body.RootElement.GetProperty("messages").EnumerateArray(),
            m => m.GetProperty("role").GetString() == "system");
        Assert.Equal(Analyst.Instructions, system.GetProperty("content").GetString());
    }
}
