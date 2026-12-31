using EP02.Core.Contracts;
using EP02.Core.Ports.Outbound;
using EP02.Infrastructure.Adapters.Outbound.Agents;

namespace EP02.Tests.Infrastructure;

/// <summary>
/// Sahte ajanın port sözleşmesine uyduğunu doğrular.
/// </summary>
public sealed class FakeAgentRuntimeTests : AgentRuntimeContractTests
{
    /// <summary>
    /// Sınanacak sahte ajanı oluşturur.
    /// </summary>
    private protected override IAgentRuntime CreateRuntime() => new FakeAgentRuntime();

    /// <summary>
    /// Sahte ajan mesajı cevaba ekler ve ölçüm uydurmaz.
    /// </summary>
    [Fact]
    public async Task Mesaji_yankilar_ve_olcum_uydurmaz()
    {
        AgentResult result = await CreateRuntime().RunAsync(new AgentRequest("merhaba"));

        Assert.Contains("merhaba", result.Text);
        Assert.Null(result.Usage);
        Assert.Null(result.FinishReason);
    }
}
