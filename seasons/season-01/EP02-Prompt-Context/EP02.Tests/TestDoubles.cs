using EP02.Core.Contracts;
using EP02.Core.Ports.Inbound;
using EP02.Core.Ports.Outbound;
using Microsoft.Extensions.AI;

// Konsol testleri genel Console durumunu değiştirdiği için testler sırayla çalışır.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace EP02.Tests;

/// <summary>Modele gitmeden gelen mesajları kaydeden sahte istemci.</summary>
internal sealed class RecordingChatClient : IChatClient
{
    public List<IReadOnlyList<(ChatRole Role, string Text)>> Calls { get; } = [];

    public List<string?> Instructions { get; } = [];

    public Func<ChatResponse> Respond { get; set; } =
        () => new ChatResponse(new ChatMessage(ChatRole.Assistant, "cevap"));

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        Calls.Add(messages.Select(m => (m.Role, m.Text)).ToList());
        Instructions.Add(options?.Instructions);
        return Task.FromResult(Respond());
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}

internal sealed class RecordingAgentRuntime : IAgentRuntime
{
    public List<(AgentRequest Request, CancellationToken Token)> Calls { get; } = [];

    public AgentResult Result { get; } = new("cevap", Usage: null, FinishReason: null);

    public Task<AgentResult> RunAsync(
        AgentRequest request,
        CancellationToken cancellationToken = default)
    {
        Calls.Add((request, cancellationToken));
        return Task.FromResult(Result);
    }
}

internal sealed class RecordingConversationService : IConversationService
{
    public List<string> Messages { get; } = [];

    public Task<AgentResult> SendAsync(
        AgentRequest request,
        CancellationToken cancellationToken = default)
    {
        Messages.Add(request.Message);
        return Task.FromResult(new AgentResult("cevap", Usage: null, FinishReason: null));
    }
}
