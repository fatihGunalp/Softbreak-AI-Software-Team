namespace EP02.Cli.Terminal;

/// <summary>
/// Kullanıcıdan bir satır okuyan giriş kaynağı.
/// </summary>
public interface IMessageInput
{
    /// <summary>Bir satır okur. Girdi bittiyse null döner.</summary>
    Task<string?> ReadAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Menü veya onay cevabı okur. Giriş alanı çizen kaynaklar ipucunu gösterir; diğerleri satır okur.
    /// </summary>
    Task<string?> ReadChoiceAsync(string hint, CancellationToken cancellationToken) => ReadAsync(cancellationToken);

    /// <summary>
    /// Gizli değeri maskeli okur. Maskeleyemeyen kaynak hiç okumaz ve vazgeçilmiş sayar.
    /// </summary>
    Task<string?> ReadSecretAsync(string hint, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
}
