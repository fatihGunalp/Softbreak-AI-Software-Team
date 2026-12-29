using EP02.Core.Contracts;
using EP02.Core.Ports.Outbound;

namespace EP02.Tests.Infrastructure;

/// <summary>
/// Her IAgentRuntime uygulamasının uyması gereken ortak kurallar.
/// </summary>
public abstract class AgentRuntimeContractTests
{
    /// <summary>
    /// Sınanacak ajan uygulamasını oluşturur.
    /// </summary>
    private protected abstract IAgentRuntime CreateRuntime();

    /// <summary>
    /// Her ajan boş olmayan bir cevap metni döndürür.
    /// </summary>
    [Fact]
    public async Task Cevap_metni_dondurur()
    {
        AgentResult result = await CreateRuntime().RunAsync(new AgentRequest("merhaba"));

        Assert.False(string.IsNullOrWhiteSpace(result.Text));
    }

    /// <summary>
    /// İptal edilmiş istek cevap üretmez, iptal hatası verir.
    /// </summary>
    [Fact]
    public async Task Iptal_edilen_istek_iptal_hatasi_verir()
    {
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();
        IAgentRuntime runtime = CreateRuntime();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => runtime.RunAsync(new AgentRequest("merhaba"), cancellation.Token));
    }
}
