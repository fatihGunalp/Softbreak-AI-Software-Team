using EP02.Core.Contracts;

namespace EP02.Core.Ports.Inbound;

/// <summary>
/// Uygulamanın dış dünyaya sunduğu
/// konuşma kullanım senaryosunu tanımlar.
/// </summary>
public interface IConversationService
{
    Task<AgentResult> SendAsync(
        AgentRequest request,
        CancellationToken cancellationToken = default);
}