namespace EP02.Tests.TestDoubles;

/// <summary>
/// Serbest bırakılana kadar satır vermeyen sahte okuyucu; konsolda bekleyen okumayı taklit eder.
/// </summary>
internal sealed class BlockingTextReader : TextReader
{
    private readonly ManualResetEventSlim _released = new();

    /// <summary>Serbest bırakılana kadar bekler.</summary>
    public override string? ReadLine()
    {
        _released.Wait();
        return null;
    }

    /// <summary>Bekleyen okumayı serbest bırakır.</summary>
    public void Release() => _released.Set();
}
