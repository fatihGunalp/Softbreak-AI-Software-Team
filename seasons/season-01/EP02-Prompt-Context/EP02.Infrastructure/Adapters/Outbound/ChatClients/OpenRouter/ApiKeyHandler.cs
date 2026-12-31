using System.Net.Http.Headers;

namespace EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;

/// <summary>
/// Anahtarı yalnız sabit model adresine giden isteğe ekler. Anahtar saklanmaz, loglanmaz.
/// </summary>
public sealed class ApiKeyHandler(string apiKey, HttpMessageHandler inner) : DelegatingHandler(inner)
{
    /// <summary>Gerekliyse yetki başlığını ekler.</summary>
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        if (request.RequestUri == OpenRouterChatClient.Endpoint)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        }

        return base.SendAsync(request, cancellationToken);
    }
}
