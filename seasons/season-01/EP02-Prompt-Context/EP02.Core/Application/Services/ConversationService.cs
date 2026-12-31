using EP02.Core.Contracts;
using EP02.Core.Ports.Inbound;
using EP02.Core.Ports.Outbound;

namespace EP02.Core.Application.Services;

/// <summary>
/// Kullanıcı ile ajan arasındaki konuşma
/// iş akışını yönetir.
/// </summary>
public sealed class ConversationService : IConversationService
{
    private readonly IAgentRuntime _agentRuntime;

    public ConversationService(IAgentRuntime agentRuntime)
    {
        _agentRuntime = agentRuntime;
    }

    /// <summary>Ajanın tuttuğu geçmişteki mesaj sayısı.</summary>
    public int? HistoryMessageCount => _agentRuntime.HistoryMessageCount;

    public async Task<AgentResult> SendAsync(
        AgentRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Message);

        return await _agentRuntime.RunAsync(
            request,
            cancellationToken);
    }
}