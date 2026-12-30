using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;

namespace EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;

/// <summary>
/// Korumalı canlı istemciyi kurar: koruma, anahtar ve ağ sırasıyla.
/// </summary>
public static class LiveChatClientFactory
{
    /// <summary>Onaylanan plan için istemci ve ona ait HttpClient üretir.</summary>
    public static (OpenRouterChatClient Client, HttpClient Http) Create(
        ExecutionGuard guard, LivePlan plan, string apiKey, HttpMessageHandler network)
    {
        // Süreyi koruma yönetir; HttpClient'ın kendi süresi kapatılır.
        HttpClient http = new(new ExecutionGuardHandler(guard, new ApiKeyHandler(apiKey, network)))
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };

        return (new OpenRouterChatClient(http, plan.Options), http);
    }
}
