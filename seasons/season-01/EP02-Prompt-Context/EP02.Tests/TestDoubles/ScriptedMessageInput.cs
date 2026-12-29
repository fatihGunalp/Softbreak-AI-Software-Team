using EP02.Cli.Terminal;

namespace EP02.Tests.TestDoubles;

/// <summary>
/// Verilen satırları sırayla döndüren sahte giriş; bitince null döner.
/// </summary>
internal sealed class ScriptedMessageInput(params string[] lines) : IMessageInput
{
    private readonly Queue<string> _lines = new(lines);

    /// <summary>Sıradaki satırı döndürür.</summary>
    public Task<string?> ReadAsync(CancellationToken cancellationToken) =>
        Task.FromResult(_lines.TryDequeue(out string? line) ? line : null);
}
