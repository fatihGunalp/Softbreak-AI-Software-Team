

using EP02.Core.Contracts;
using EP02.Core.Ports.Outbound;

namespace EP02.Infrastructure.Adapters.Outbound.Agents;

/// <summary>
/// Gerçek bir model çağrısı yapmadan
/// ajan davranışını simüle eder.
/// </summary>
public sealed class FakeAgentRuntime : IAgentRuntime
{
    public Task<AgentResult> RunAsync(
        AgentRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        AgentResult response = new(
            $"Mesajınız alındı: {request.Message}",
            Usage: null,
            FinishReason: null);

        return Task.FromResult(response);
    }
}