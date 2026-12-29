using EP02.Core.Contracts;
using EP02.Core.Ports.Inbound;

namespace EP02.Tests.TestDoubles;

/// <summary>
/// Konsoldan gelen mesajları kaydeden sahte konuşma servisi.
/// </summary>
internal sealed class RecordingConversationService : IConversationService
{
    public List<string> Messages { get; } = [];

    /// <summary>
    /// Mesajı kaydedip sabit cevap döndürür.
    /// </summary>
    public Task<AgentResult> SendAsync(
        AgentRequest request,
        CancellationToken cancellationToken = default)
    {
        Messages.Add(request.Message);
        return Task.FromResult(new AgentResult("cevap", Usage: null, FinishReason: null));
    }
}
