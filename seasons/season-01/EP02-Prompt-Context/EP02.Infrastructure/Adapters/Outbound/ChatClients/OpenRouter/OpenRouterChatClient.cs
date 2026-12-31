using System.Net;
using System.Text;
using Microsoft.Extensions.AI;

namespace EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;

/// <summary>
/// MAF ile OpenRouter arasındaki istemci. İstek başına en fazla bir POST gönderir; tekrar denemez.
/// Anahtar, zaman aşımı ve yönlendirme ayarı verilen HttpClient'ı kuran tarafa aittir.
/// Harcama koruması eklenmeden gerçek ağa bağlanmamalıdır.
/// </summary>
public sealed class OpenRouterChatClient : IChatClient
{
    /// <summary>İsteğin gönderildiği tek adres.</summary>
    public static readonly Uri Endpoint = new("https://openrouter.ai/api/v1/chat/completions");

    private readonly HttpClient _http;
    private OpenRouterOptions _settings;

    public OpenRouterChatClient(HttpClient http, OpenRouterOptions settings)
    {
        settings.Validate();
        _http = http;
        _settings = settings;
    }

    /// <summary>
    /// Sonraki isteklerin ayarını değiştirir. Koruma onayını değiştirmez: onaylanandan farklı bir
    /// istek gövdesi ağa çıkmadan reddedilir.
    /// </summary>
    public void Use(OpenRouterOptions settings)
    {
        settings.Validate();
        _settings = settings;
    }

    /// <summary>Mesajları gönderir ve bütün cevabı döndürür.</summary>
    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string body = OpenRouterRequestBuilder.Build(_settings, messages, options).ToJsonString();
        using StringContent content = new(body, Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await _http.PostAsync(Endpoint, content, cancellationToken);

        if (response.StatusCode != HttpStatusCode.OK)
        {
            throw new OpenRouterException(
                $"OpenRouter isteği başarısız (HTTP {(int)response.StatusCode}).",
                response.StatusCode);
        }

        return OpenRouterResponseParser.Parse(
            await response.Content.ReadAsByteArrayAsync(cancellationToken));
    }

    /// <summary>Akışlı cevap desteklenmez.</summary>
    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Akışlı cevap desteklenmiyor.");

    /// <summary>İstenen tür bu istemciyse kendisini döndürür.</summary>
    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    /// <summary>HttpClient dışarıdan verildiği için burada kapatılmaz.</summary>
    public void Dispose()
    {
    }
}
