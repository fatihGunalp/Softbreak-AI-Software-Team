using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;

/// <summary>
/// Kullanıcı mesajı başına en fazla bir inference POST gönderir; retry ve fallback yoktur. Yalnız onaylı
/// sınırları denetleyen <see cref="LiveCallGuard"/> ile kurulur.
/// </summary>
internal sealed class LlmClient : IDisposable
{
    /// <summary>Anahtarın gönderildiği tek adres; yapılandırılamaz.</summary>
    public static readonly Uri Endpoint = new("https://openrouter.ai/api/v1/chat/completions");

    private const int MaxResponseBytes = 4 * 1024 * 1024;

    private readonly HttpClient http;
    private readonly string apiKey;
    private readonly LiveCallGuard guard;

    private LlmClient(HttpMessageHandler handler, TimeSpan timeout, string apiKey, LiveCallGuard guard)
    {
        http = new HttpClient(handler) { Timeout = timeout, MaxResponseContentBufferSize = MaxResponseBytes };
        this.apiKey = apiKey;
        this.guard = guard;
    }

    /// <summary>Timeout onaylı çalışma politikasından gelir; onay yoksa istemci kurulsa da istek gönderemez.</summary>
    public static LlmClient Live(string apiKey, LiveCallGuard guard, HttpMessageHandler handler) =>
        new(handler, TimeSpan.FromSeconds(guard.Approval?.Policy.TimeoutSeconds ?? 120), apiKey, guard);

    /// <summary>Yönlendirme izlenmez: anahtar ve mesaj başka bir adrese aktarılamaz.</summary>
    public static SocketsHttpHandler CreateLiveHandler() => new() { AllowAutoRedirect = false, UseCookies = false };

    /// <exception cref="OperationCanceledException">Kullanıcı iptali.</exception>
    public async Task<LlmResponse> SendAsync(
        ModelConfiguration configuration, string message, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        (LlmRequest? request, string? problem) = LlmRequest.Create(configuration, message);
        problem ??= guard.TryReserve(configuration, apiKey, message);
        if (problem is not null)
        {
            return LlmResponse.Failure(problem);
        }

        var watch = Stopwatch.StartNew();
        LlmResponse? response = null;
        try
        {
            response = await PostAsync(request!, cancellationToken);
        }
        finally
        {
            guard.Report(response?.Cost); // Yarıda kalan denemenin maliyeti de bilinmez.
        }

        return Redact(response) with { Duration = watch.Elapsed, Attempted = true };
    }

    private async Task<LlmResponse> PostAsync(LlmRequest body, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
            {
                Content = new ByteArrayContent(body.ToJson()),
            };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

            using HttpResponseMessage response = await http.SendAsync(request, cancellationToken);
            return response.StatusCode == HttpStatusCode.OK
                ? LlmResponse.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken))
                : LlmResponse.Failure(Describe(response.StatusCode));
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException)
        {
            return LlmResponse.Failure("OpenRouter'a ulaşılamadı veya yanıt alınamadı.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return LlmResponse.Failure("İstek zaman aşımına uğradı. Sunucu isteği işlemiş olabilir.");
        }
    }

    private static string Describe(HttpStatusCode status)
    {
        int code = (int)status;
        string reason = code switch
        {
            401 => "API anahtarı geçersiz veya yetkisiz.",
            402 => "OpenRouter kredisi yetersiz.",
            403 => "Erişim reddedildi.",
            408 => "İstek zaman aşımına uğradı.",
            429 => "İstek sınırı aşıldı.",
            >= 500 => "Sunucu veya sağlayıcı hatası.",
            >= 300 and < 400 => "Beklenmeyen yönlendirme izlenmedi.",
            _ => "İstek kabul edilmedi.",
        };
        return $"HTTP {code}: {reason} Otomatik tekrar yapılmadı.";
    }

    // Yanıt anahtarı yansıtırsa ekrana veya sonraki ölçümlere taşınmaz.
    private LlmResponse Redact(LlmResponse response)
    {
        string? Hide(string? text) => text?.Replace(apiKey, "***", StringComparison.Ordinal);
        return response with
        {
            Content = Hide(response.Content),
            GenerationId = Hide(response.GenerationId),
            Model = Hide(response.Model),
            Provider = Hide(response.Provider),
            FinishReason = Hide(response.FinishReason),
        };
    }

    public void Dispose() => http.Dispose();
}
