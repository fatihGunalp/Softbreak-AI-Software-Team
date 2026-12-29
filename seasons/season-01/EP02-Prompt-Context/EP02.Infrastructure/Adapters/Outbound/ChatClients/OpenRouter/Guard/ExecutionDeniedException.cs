namespace EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;

/// <summary>
/// Koruma isteği göndermeden reddetti. Mesaj gizli değer içermez.
/// </summary>
public sealed class ExecutionDeniedException(string reason)
    : InvalidOperationException(reason);
