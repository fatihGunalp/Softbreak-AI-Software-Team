using System.Net;

namespace EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;

/// <summary>
/// OpenRouter isteğinin başarısız olduğunu bildirir. Sunucunun hata metnini ve gizli değerleri taşımaz.
/// </summary>
public sealed class OpenRouterException(string message, HttpStatusCode? statusCode = null)
    : HttpRequestException(message, inner: null, statusCode);
