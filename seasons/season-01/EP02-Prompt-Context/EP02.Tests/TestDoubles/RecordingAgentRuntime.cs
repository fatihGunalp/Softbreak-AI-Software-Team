using EP02.Core.Contracts;
using EP02.Core.Ports.Outbound;

namespace EP02.Tests.TestDoubles;

/// <summary>
/// Gelen istekleri ve iptal belirteçlerini kaydeden sahte ajan.
/// </summary>
internal sealed class RecordingAgentRuntime : IAgentRuntime
{
    public List<(AgentRequest Request, CancellationToken Token)> Calls { get; } = [];

    public AgentResult Result { get; } = new("cevap", Usage: null, FinishReason: null);

    /// <summary>Bu sahte ajan geçmiş tutmaz.</summary>
    public int? HistoryMessageCount => 0;

    /// <summary>
    /// İsteği kaydedip sabit sonucu döndürür.
    /// </summary>
    public Task<AgentResult> RunAsync(
        AgentRequest request,
        CancellationToken cancellationToken = default)
    {
        Calls.Add((request, cancellationToken));
        return Task.FromResult(Result);
    }
}
