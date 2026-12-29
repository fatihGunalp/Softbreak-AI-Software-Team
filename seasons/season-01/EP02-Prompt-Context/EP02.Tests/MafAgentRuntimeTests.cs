using EP02.Core.Contracts;
using EP02.Infrastructure.Adapters.Outbound.Agents;
using Microsoft.Extensions.AI;

namespace EP02.Tests;

public sealed class MafAgentRuntimeTests
{
    private const string Instructions = "test talimatı";

    [Fact]
    public async Task Talimat_secenekle_gider_ve_mesaj_olarak_tekrarlanmaz()
    {
        RecordingChatClient client = new();
        MafAgentRuntime runtime = new(client, Instructions);

        await runtime.RunAsync(new AgentRequest("merhaba"));

        Assert.Equal(Instructions, Assert.Single(client.Instructions));
        Assert.Equal(
            [(ChatRole.User, "merhaba")],
            Assert.Single(client.Calls));
    }

    [Fact]
    public async Task Ikinci_turda_gecmis_sirayla_ve_tekrarsiz_gider()
    {
        RecordingChatClient client = new();
        MafAgentRuntime runtime = new(client, Instructions);

        await runtime.RunAsync(new AgentRequest("bir"));
        await runtime.RunAsync(new AgentRequest("iki"));

        Assert.Equal(
            [
                (ChatRole.User, "bir"),
                (ChatRole.Assistant, "cevap"),
                (ChatRole.User, "iki")
            ],
            client.Calls[1]);
        Assert.Equal(Instructions, client.Instructions[1]);
    }

    [Fact]
    public async Task Yeni_calisma_ortami_eski_gecmisi_tasimaz()
    {
        RecordingChatClient client = new();

        await new MafAgentRuntime(client, Instructions).RunAsync(new AgentRequest("bir"));
        await new MafAgentRuntime(client, Instructions).RunAsync(new AgentRequest("iki"));

        Assert.Equal([(ChatRole.User, "iki")], client.Calls[1]);
    }

    [Fact]
    public async Task Bildirilen_kullanim_ve_bitis_nedeni_aynen_tasinir()
    {
        AgentResult result = await RunWith(
            new UsageDetails
            {
                InputTokenCount = 100,
                OutputTokenCount = 50,
                TotalTokenCount = 150,
                ReasoningTokenCount = 20
            },
            ChatFinishReason.Length);

        Assert.Equal("cevap", result.Text);
        Assert.Equal(new TokenUsage(100, 50, 150, 20), result.Usage);
        Assert.Equal("length", result.FinishReason);
    }

    [Fact]
    public async Task Bildirilmeyen_olcum_null_kalir()
    {
        AgentResult result = await RunWith(usage: null, finishReason: null);

        Assert.Null(result.Usage);
        Assert.Null(result.FinishReason);
    }

    [Fact]
    public async Task Eksik_sayac_hesaplanmaz_ve_sifir_sifir_kalir()
    {
        AgentResult result = await RunWith(
            new UsageDetails { InputTokenCount = 7, OutputTokenCount = 0 },
            finishReason: null);

        Assert.Equal(new TokenUsage(7, 0, null, null), result.Usage);
    }

    [Fact]
    public async Task Bilinmeyen_bitis_nedeni_korunur()
    {
        AgentResult result = await RunWith(
            usage: null,
            new ChatFinishReason("saglayiciya_ozel"));

        Assert.Equal("saglayiciya_ozel", result.FinishReason);
    }

    private static Task<AgentResult> RunWith(
        UsageDetails? usage,
        ChatFinishReason? finishReason)
    {
        RecordingChatClient client = new()
        {
            Respond = () => new ChatResponse(
                new ChatMessage(ChatRole.Assistant, "cevap"))
            {
                Usage = usage,
                FinishReason = finishReason
            }
        };

        return new MafAgentRuntime(client, Instructions)
            .RunAsync(new AgentRequest("soru"));
    }
}
