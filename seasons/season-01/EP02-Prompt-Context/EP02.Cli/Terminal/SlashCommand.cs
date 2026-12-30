namespace EP02.Cli.Terminal;

/// <summary>Girilen satırın türü.</summary>
public enum InputKind
{
    Empty,
    Message,
    Help,
    Clear,
    Usage,
    Role,
    Context,
    Reset,
    Config,
    Exit,
    Unknown,
}

/// <summary>Menüde gösterilen yerel komut.</summary>
public sealed record SlashCommand(string Name, string Description, InputKind Kind);
