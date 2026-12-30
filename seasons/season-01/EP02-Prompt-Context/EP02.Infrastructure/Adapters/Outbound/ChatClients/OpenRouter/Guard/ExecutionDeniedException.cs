namespace EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;

/// <summary>
/// Koruma isteği göndermeden reddetti. Mesaj gizli değer içermez.
/// </summary>
public sealed class ExecutionDeniedException(string reason)
    : InvalidOperationException(reason)
{
    /// <summary>Ret, isteğin girdi veya bağlam kapasitesine sığmamasından kaynaklanıyor.</summary>
    public bool IsSizeLimit { get; init; }
}
