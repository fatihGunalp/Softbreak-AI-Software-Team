using System.Text.Json;
using Microsoft.Extensions.AI;

namespace EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;

/// <summary>
/// OpenRouter cevabını MAF cevabına çevirir. Bildirilmeyen veya okunamayan ölçüm null kalır.
/// </summary>
internal static class OpenRouterResponseParser
{
    public const string ProviderKey = "openrouter.provider";
    public const string CostKey = "openrouter.cost";

    /// <summary>Başarılı HTTP gövdesini ayrıştırır; kullanılamayan cevapta hata verir.</summary>
    public static ChatResponse Parse(ReadOnlyMemory<byte> json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            JsonElement choice = Get(root, "choices") is { ValueKind: JsonValueKind.Array } choices
                && choices.GetArrayLength() > 0 ? choices[0] : default;

            if (IsPresent(Get(root, "error")) || IsPresent(Get(choice, "error")))
            {
                throw new OpenRouterException("Sağlayıcı hata bildirdi.");
            }

            string? finishReason = Text(choice, "finish_reason");
            string? content = Text(Get(choice, "message"), "content");

            if (finishReason is "error" or "content_filter")
            {
                throw new OpenRouterException("Cevap hata veya içerik filtresiyle sonlandı.");
            }

            if (string.IsNullOrWhiteSpace(content))
            {
                throw new OpenRouterException("Model boş cevap döndürdü.");
            }

            ChatResponse response = new(new ChatMessage(ChatRole.Assistant, content))
            {
                ResponseId = Text(root, "id"),
                ModelId = Text(root, "model"),
                FinishReason = finishReason is null ? null : new ChatFinishReason(finishReason),
                Usage = Usage(Get(root, "usage")),
            };

            AdditionalPropertiesDictionary extra = [];

            if (Text(root, "provider") is { } provider)
            {
                extra[ProviderKey] = provider;
            }

            if (Cost(Get(root, "usage")) is { } cost)
            {
                extra[CostKey] = cost;
            }

            response.AdditionalProperties = extra;

            return response;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            throw new OpenRouterException("Cevap beklenen biçimde değil.");
        }
    }

    /// <summary>Token sayılarını okur; hiç bildirilmediyse null döner.</summary>
    private static UsageDetails? Usage(JsonElement usage) =>
        usage.ValueKind != JsonValueKind.Object ? null : new UsageDetails
        {
            InputTokenCount = Count(usage, "prompt_tokens"),
            OutputTokenCount = Count(usage, "completion_tokens"),
            TotalTokenCount = Count(usage, "total_tokens"),
            ReasoningTokenCount = Count(Get(usage, "completion_tokens_details"), "reasoning_tokens"),
        };

    /// <summary>Negatif veya tam sayı olmayan sayaç okunamamış sayılır.</summary>
    private static long? Count(JsonElement element, string property) =>
        Get(element, property) is { ValueKind: JsonValueKind.Number } value
            && value.TryGetInt64(out long number) && number >= 0 ? number : null;

    /// <summary>API'nin bildirdiği maliyet; negatif veya okunamayan değer yok sayılır.</summary>
    private static decimal? Cost(JsonElement usage) =>
        Get(usage, "cost") is { ValueKind: JsonValueKind.Number } value
            && value.TryGetDecimal(out decimal number) && number >= 0 ? number : null;

    /// <summary>Alan var ve null değil mi.</summary>
    private static bool IsPresent(JsonElement element) =>
        element.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null);

    /// <summary>Nesne alanını güvenli okur.</summary>
    private static JsonElement Get(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out JsonElement value)
            ? value
            : default;

    /// <summary>Metin alanını okur.</summary>
    private static string? Text(JsonElement element, string property) =>
        Get(element, property) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
}
