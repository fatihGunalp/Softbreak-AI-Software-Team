namespace EP02.Cli.Terminal;

/// <summary>
/// Kullanıcıdan bir satır okuyan giriş kaynağı.
/// </summary>
public interface IMessageInput
{
    /// <summary>Bir satır okur. Girdi bittiyse null döner.</summary>
    Task<string?> ReadAsync(CancellationToken cancellationToken);
}
