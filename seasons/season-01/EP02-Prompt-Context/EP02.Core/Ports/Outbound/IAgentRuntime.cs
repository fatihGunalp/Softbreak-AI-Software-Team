using EP02.Core.Contracts;

namespace EP02.Core.Ports.Outbound;

/// <summary>
/// Uygulamanın ajan çalışma ortamıyla iletişim
/// kurmasını sağlayan port sözleşmesidir.
/// </summary>
public interface IAgentRuntime
{
    Task<AgentResult> RunAsync(
        AgentRequest request,
        CancellationToken cancellationToken = default);
}