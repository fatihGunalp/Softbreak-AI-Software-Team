using EP02.Core.Contracts;
using EP02.Core.Ports.Outbound;
using EP02.Infrastructure.Adapters.Outbound.ChatClients;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using System.Diagnostics;

namespace EP02.Infrastructure.Adapters.Outbound.Agents;

/// <summary>
/// Microsoft Agent Framework üzerinden
/// ajan çalıştırılmasını sağlayan adaptördür.
/// </summary>
public sealed class MafAgentRuntime : IAgentRuntime
{
    private readonly ChatClientAgent _agent;
    private AgentSession? _session;

    public MafAgentRuntime(IChatClient chatClient, string instructions)
    {
        _agent = new ChatClientAgent(
            chatClient,
            instructions: instructions,
            name: "SoftbreakAgent");
    }

    /// <summary>
    /// Sayı MAF'ın kendi geçmiş deposundan okunur; ayrıca sayaç veya mesaj kopyası tutulmaz.
    /// Geçmiş uygulama dışında tutuluyorsa sayı bilinmez ve null döner.
    /// </summary>
    public int? HistoryMessageCount
    {
        get
        {
            if (_agent.ChatHistoryProvider is not InMemoryChatHistoryProvider history)
            {
                return null;
            }

            if (_session is null)
            {
                return 0;
            }

            return _session is ChatClientAgentSession { ConversationId: null }
                ? history.GetMessages(_session).Count(
                    m => m.Role == ChatRole.User || m.Role == ChatRole.Assistant)
                : null;
        }
    }

    public async Task<AgentResult> RunAsync(
    AgentRequest request,
    CancellationToken cancellationToken = default)
    {
        // Geçmişin tek sahibi MAF oturumudur. Geçmişsiz istek, saklanmayan geçici bir oturum
        // kullanır; asıl oturum ne okunur ne de değişir.
        AgentSession session = request.IncludeHistory
            ? _session ??= await _agent.CreateSessionAsync(cancellationToken)
            : await _agent.CreateSessionAsync(cancellationToken);

        Stopwatch watch = Stopwatch.StartNew();
        AgentResponse response = await _agent.RunAsync(
            request.Message,
            session: session,
            cancellationToken: cancellationToken);

        return ToResult(response) with { Duration = watch.Elapsed };
    }

    /// <summary>Sağlayıcıya özel ek alanı okur.</summary>
    private static object? Extra(AgentResponse response, string key) =>
        response.AdditionalProperties?.TryGetValue(key, out object? value) == true ? value : null;

    /// <summary>
    /// MAF cevabını uygulamanın sonuç tipine dönüştürür.
    /// </summary>
    private static AgentResult ToResult(AgentResponse response)
    {
        TokenUsage? usage = response.Usage is { } details
            ? new TokenUsage(
                details.InputTokenCount,
                details.OutputTokenCount,
                details.TotalTokenCount,
                details.ReasoningTokenCount)
            : null;

        return new AgentResult(
            response.Text,
            usage,
            response.FinishReason?.Value)
        {
            CostUsd = Extra(response, ResponseProperties.CostUsd) as decimal?,
            Provider = Extra(response, ResponseProperties.Provider) as string,
            Model = (response.RawRepresentation as ChatResponse)?.ModelId,
        };
    }
}