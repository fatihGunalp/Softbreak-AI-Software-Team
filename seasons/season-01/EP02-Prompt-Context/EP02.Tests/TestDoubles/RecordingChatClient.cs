using Microsoft.Extensions.AI;

namespace EP02.Tests.TestDoubles;

/// <summary>Modele gitmeden gelen mesajları kaydeden sahte istemci.</summary>
internal sealed class RecordingChatClient : IChatClient
{
    public List<IReadOnlyList<(ChatRole Role, string Text)>> Calls { get; } = [];

    public List<string?> Instructions { get; } = [];

    public Func<ChatResponse> Respond { get; set; } =
        () => new ChatResponse(new ChatMessage(ChatRole.Assistant, "cevap"));

    /// <summary>
    /// Gelen mesajları ve talimatı kaydedip hazır cevabı döndürür.
    /// </summary>
    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Calls.Add(messages.Select(m => (m.Role, m.Text)).ToList());
        Instructions.Add(options?.Instructions);
        return Task.FromResult(Respond());
    }

    /// <summary>
    /// Akışlı cevap testlerde kullanılmaz.
    /// </summary>
    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    /// <summary>
    /// Ek servis sunmaz.
    /// </summary>
    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    /// <summary>
    /// Serbest bırakılacak kaynak yoktur.
    /// </summary>
    public void Dispose()
    {
    }
}
