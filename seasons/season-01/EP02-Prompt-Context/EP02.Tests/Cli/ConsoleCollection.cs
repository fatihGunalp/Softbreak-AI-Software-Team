namespace EP02.Tests.Cli;

/// <summary>
/// Genel Console durumunu değiştiren testleri diğer testlerle aynı anda çalıştırmaz.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ConsoleCollection
{
    public const string Name = "Console";
}
