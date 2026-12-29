using EP02.Core.Contracts;
using EP02.Core.Ports.Inbound;

namespace EP02.Tests.TestDoubles;

/// <summary>
/// İlk çağrıda verilen eylemi (hata fırlatma) çalıştıran, sonrakilerde cevap dönen sahte servis.
/// </summary>
internal sealed class FailingConversationService(Action fail) : IConversationService
{
    public int Calls { get; private set; }

    /// <summary>İlk çağrıda hata üretir.</summary>
    public Task<AgentResult> SendAsync(
        AgentRequest request,
        CancellationToken cancellationToken = default)
    {
        if (Calls++ == 0)
        {
            fail();
        }

        return Task.FromResult(new AgentResult("cevap", Usage: null, FinishReason: null));
    }
}
