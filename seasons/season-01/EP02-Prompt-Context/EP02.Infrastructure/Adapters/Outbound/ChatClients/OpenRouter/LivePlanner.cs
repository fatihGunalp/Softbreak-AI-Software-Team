using System.Text.Json;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;
using EP02.Infrastructure.Adapters.Outbound.Configuration;

namespace EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;

/// <summary>
/// İnsanın onayına sunulacak canlı çalışma planı.
/// </summary>
public sealed record LivePlan(OpenRouterOptions Options, ExecutionPolicy Policy);

/// <summary>
/// Kayıtlı ayarları güncel katalogla karşılaştırır. Fark veya eksik bilgi varsa plan üretmez.
/// </summary>
public sealed class LivePlanner(OpenRouterCatalogClient catalog)
{
    /// <summary>Politika belirtmiyorsa (şema 1) tek istekteki en fazla tahmini girdi.</summary>
    public const int MaxInputTokens = SeasonPolicy.DefaultMaxInputTokens;

    private const decimal Million = 1_000_000m;
    private const decimal MaxPricePerToken = 1_000m;

    /// <summary>Anahtarı doğrular; geçerliyse null, değilse nedeni döner.</summary>
    public Task<string?> CheckKeyAsync(string apiKey, CancellationToken cancellationToken = default) =>
        catalog.CheckKeyAsync(apiKey, cancellationToken);

    /// <summary>Anahtar limiti ve hesap kredisi; model çağrısı değildir.</summary>
    public Task<AccountInfo> GetAccountAsync(string apiKey, CancellationToken cancellationToken = default) =>
        catalog.GetAccountAsync(apiKey, cancellationToken);

    /// <summary>Planı veya canlı moda geçilememe nedenini döndürür.</summary>
    public async Task<(LivePlan? Plan, string? Problem)> PrepareAsync(
        SeasonSettings settings, CancellationToken cancellationToken = default)
    {
        SeasonModel model = settings.Model;
        EndpointCapabilities? current;

        try
        {
            current = await catalog.FindAsync(model.ModelId, model.Endpoint, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested
            && exception is HttpRequestException or OperationCanceledException or IOException
                or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return (null, "OpenRouter kataloğu doğrulanamadı.");
        }

        if (current is null)
        {
            return (null, "Kayıtlı sağlayıcı katalogda yok.");
        }

        if (current.Quantization != model.Precision)
        {
            return (null, "Sağlayıcının precision değeri değişmiş.");
        }

        // Çarpımdan önce denetlenir: aşırı değer taşmaya yol açmasın.
        if (current.PromptPrice is not <= MaxPricePerToken || current.CompletionPrice is not <= MaxPricePerToken)
        {
            return (null, "Katalog fiyatı eksik, okunamıyor veya güvenli hesap sınırının üstünde.");
        }

        if (current.UnsupportedCharge is { } charge)
        {
            return (null, $"Desteklenmeyen ücretlendirme: {charge}.");
        }

        if (current.HasConditionalPrice
            || current.PromptPrice * Million != model.Pricing!.Input
            || current.CompletionPrice * Million != model.Pricing.Output)
        {
            return (null, "Fiyat değişmiş veya koşullu. Canlı plan kurulmadı; DEMO sürüyor.");
        }

        bool newName = current.SupportedParameters.Contains("max_completion_tokens");

        if (!newName && !current.SupportedParameters.Contains("max_tokens"))
        {
            return (null, "Sağlayıcı çıktı sınırını desteklemiyor.");
        }

        int output = model.MaxOutputTokens!.Value;

        if (current.MaxCompletionTokens is not { } capacity)
        {
            return (null, "Sağlayıcının çıktı kapasitesi bilinmiyor.");
        }

        if (output > capacity)
        {
            return (null, "Çıktı sınırı sağlayıcının kapasitesini aşıyor.");
        }

        int input = settings.Policy.MaxInputTokens ?? MaxInputTokens;

        if (current.ContextLength is not { } context)
        {
            return (null, "Modelin bağlam kapasitesi bilinmiyor.");
        }

        if ((long)input + output > context)
        {
            return (null, "Girdi ve çıktı sınırı modelin bağlam kapasitesini aşıyor.");
        }

        bool disabled = model.ReasoningMode == "disabled";

        if (disabled && (current.ReasoningMandatory != false || !current.SupportedParameters.Contains("reasoning")))
        {
            return (null, "Muhakemenin kapatılabildiği doğrulanamadı.");
        }

        OpenRouterOptions options = new(
            model.ModelId,
            model.Endpoint,
            model.Precision ?? "unknown",
            newName ? OutputLimitParameter.MaxCompletionTokens : OutputLimitParameter.MaxTokens,
            output,
            disabled ? ReasoningMode.Disabled : ReasoningMode.ProviderDefault);

        ExecutionPolicy policy = new(
            settings.Policy.MaxCalls,
            settings.Policy.BudgetUsd,
            input,
            context,
            current.PromptPrice,
            current.CompletionPrice,
            TimeSpan.FromSeconds(settings.Policy.TimeoutSeconds));

        return (new LivePlan(options, policy), null);
    }
}
