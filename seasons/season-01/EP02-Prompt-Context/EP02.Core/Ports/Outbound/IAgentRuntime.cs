using EP02.Core.Contracts;

namespace EP02.Core.Ports.Outbound;

/// <summary>
/// Uygulamanın ajan çalışma ortamıyla iletişim
/// kurmasını sağlayan port sözleşmesidir.
/// </summary>
public interface IAgentRuntime
{
    /// <summary>
    /// Konuşma geçmişindeki kullanıcı ve asistan mesajı sayısı; güvenilir biçimde bilinmiyorsa null.
    /// </summary>
    int? HistoryMessageCount { get; }

    Task<AgentResult> RunAsync(
        AgentRequest request,
        CancellationToken cancellationToken = default);
}