using Spectre.Console;

namespace EP02.Tests.TestDoubles;

/// <summary>
/// Tuşları tek tek yazılıyormuş gibi veren sahte klavye.
/// </summary>
internal sealed class ScriptedKeyInput(params ConsoleKeyInfo[] keys) : IAnsiConsoleInput
{
    private readonly Queue<ConsoleKeyInfo> _keys = new(keys);

    /// <summary>Elle yazımda okumadan önce bekleyen tuş yoktur.</summary>
    public bool IsKeyAvailable() => false;

    /// <summary>Sıradaki tuşu döndürür.</summary>
    public ConsoleKeyInfo? ReadKey(bool intercept) =>
        _keys.TryDequeue(out ConsoleKeyInfo key) ? key : null;

    /// <summary>Sıradaki tuşu eşzamansız döndürür.</summary>
    public Task<ConsoleKeyInfo?> ReadKeyAsync(bool intercept, CancellationToken cancellationToken) =>
        Task.FromResult(ReadKey(intercept));
}
