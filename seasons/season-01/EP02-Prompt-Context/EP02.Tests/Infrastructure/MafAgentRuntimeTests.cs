using EP02.Core.Contracts;
using EP02.Core.Ports.Outbound;
using EP02.Infrastructure.Adapters.Outbound.Agents;
using Microsoft.Extensions.AI;
using EP02.Tests.TestDoubles;

namespace EP02.Tests.Infrastructure;

/// <summary>
/// MAF adaptörünün talimat, geçmiş ve ölçüm aktarımını doğrular.
/// </summary>
public sealed class MafAgentRuntimeTests : AgentRuntimeContractTests
{
    private const string Instructions = "test talimatı";

    /// <summary>
    /// Sınanacak MAF ajanını sahte model istemcisiyle oluşturur.
    /// </summary>
    private protected override IAgentRuntime CreateRuntime() =>
        new MafAgentRuntime(new RecordingChatClient(), Instructions);

    /// <summary>
    /// Sistem talimatı seçeneklerle bir kez gider, mesaj listesine eklenmez.
    /// </summary>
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

    /// <summary>
    /// İkinci mesajda önceki konuşma sırasıyla ve tekrarsız gönderilir.
    /// </summary>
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

    /// <summary>
    /// Başarısız mesaj geçmişe eklenmez; sonraki istek temiz gider.
    /// </summary>
    [Fact]
    public async Task Basarisiz_mesaj_gecmise_eklenmez()
    {
        RecordingChatClient client = new()
        {
            Respond = () => throw new HttpRequestException()
        };
        MafAgentRuntime runtime = new(client, Instructions);

        await Assert.ThrowsAsync<HttpRequestException>(
            () => runtime.RunAsync(new AgentRequest("bir")));

        client.Respond = () => new ChatResponse(new ChatMessage(ChatRole.Assistant, "cevap"));
        await runtime.RunAsync(new AgentRequest("iki"));

        Assert.Equal([(ChatRole.User, "iki")], client.Calls[1]);
    }

    /// <summary>
    /// Yeni bir ajan önceki konuşmayı hatırlamaz.
    /// </summary>
    [Fact]
    public async Task Yeni_calisma_ortami_eski_gecmisi_tasimaz()
    {
        RecordingChatClient client = new();

        await new MafAgentRuntime(client, Instructions).RunAsync(new AgentRequest("bir"));
        await new MafAgentRuntime(client, Instructions).RunAsync(new AgentRequest("iki"));

        Assert.Equal([(ChatRole.User, "iki")], client.Calls[1]);
    }

    /// <summary>
    /// Modelin bildirdiği token sayıları ve bitiş nedeni aynen aktarılır.
    /// </summary>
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

    /// <summary>
    /// Model ölçüm bildirmezse değer uydurulmaz, null kalır.
    /// </summary>
    [Fact]
    public async Task Bildirilmeyen_olcum_null_kalir()
    {
        AgentResult result = await RunWith(usage: null, finishReason: null);

        Assert.Null(result.Usage);
        Assert.Null(result.FinishReason);
    }

    /// <summary>
    /// Eksik sayaç hesaplanmaz; sıfır ile "ölçülmedi" karıştırılmaz.
    /// </summary>
    [Fact]
    public async Task Eksik_sayac_hesaplanmaz_ve_sifir_sifir_kalir()
    {
        AgentResult result = await RunWith(
            new UsageDetails { InputTokenCount = 7, OutputTokenCount = 0 },
            finishReason: null);

        Assert.Equal(new TokenUsage(7, 0, null, null), result.Usage);
    }

    /// <summary>
    /// Sağlayıcıya özel bitiş nedeni kaybolmaz.
    /// </summary>
    [Fact]
    public async Task Bilinmeyen_bitis_nedeni_korunur()
    {
        AgentResult result = await RunWith(
            usage: null,
            new ChatFinishReason("saglayiciya_ozel"));

        Assert.Equal("saglayiciya_ozel", result.FinishReason);
    }

    /// <summary>
    /// Verilen ölçümleri döndüren sahte modelle ajanı bir kez çalıştırır.
    /// </summary>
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
