using System.Net;
using System.Text.Json;

namespace EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;

/// <summary>
/// Ağdan önceki son kapı: koruma izin vermedikçe hiçbir istek ileriye gitmez.
/// </summary>
public sealed class ExecutionGuardHandler(ExecutionGuard guard, HttpMessageHandler inner)
    : DelegatingHandler(inner)
{
    private const int MaxResponseBytes = 4 * 1024 * 1024;

    /// <summary>Yönlendirme izlemeyen ve cookie tutmayan gerçek ağ katmanı.</summary>
    public static SocketsHttpHandler CreateNetworkHandler() =>
        new() { AllowAutoRedirect = false, UseCookies = false };

    /// <summary>
    /// Adresi ve gövdeyi denetler, tek istek gönderir, süreyi ve cevap boyutunu sınırlar,
    /// maliyeti korumaya bildirir.
    /// </summary>
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        if (request.Method != HttpMethod.Post
            || request.RequestUri != OpenRouterChatClient.Endpoint
            || request.Content is null)
        {
            throw new ExecutionDeniedException("İzin verilmeyen adres veya istek türü.");
        }

        await request.Content.LoadIntoBufferAsync(cancellationToken);
        byte[] body = await request.Content.ReadAsByteArrayAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        guard.Reserve(body);
        decimal? cost = null;

        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(guard.Timeout);

            try
            {
                HttpResponseMessage response = await base.SendAsync(request, limit.Token);
                await response.Content.LoadIntoBufferAsync(MaxResponseBytes, limit.Token);
                cost = ReadCost(await response.Content.ReadAsByteArrayAsync(limit.Token));
                return response;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException("İstek zaman aşımına uğradı.");
            }
        }
        finally
        {
            guard.Report(cost);
        }
    }

    /// <summary>Cevaptaki usage.cost değeri; yoksa veya okunamıyorsa null.</summary>
    private static decimal? ReadCost(byte[] json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty("usage", out JsonElement usage)
                && usage.TryGetProperty("cost", out JsonElement cost)
                && cost.ValueKind == JsonValueKind.Number
                && cost.TryGetDecimal(out decimal value) && value >= 0
                    ? value
                    : null;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}
