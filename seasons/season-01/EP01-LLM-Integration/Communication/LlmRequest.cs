using System.Text.Json;
using System.Text.Json.Serialization;

internal sealed record LlmMessage(string Role, string Content);

/// <summary>Sağlayıcı yönlendirme filtreleri. Kesin endpoint garantisi vermez.</summary>
internal sealed record ProviderRouting(
    IReadOnlyList<string> Only, IReadOnlyList<string> Quantizations, bool AllowFallbacks, bool RequireParameters);

internal sealed record ReasoningSettings(bool Enabled);

/// <summary>Chat Completions istek gövdesi: tek kullanıcı mesajı, sistem talimatı ve geçmiş yok.</summary>
internal sealed record LlmRequest(
    string Model, IReadOnlyList<LlmMessage> Messages, ProviderRouting Provider, bool Stream,
    // Endpoint hangisini destekliyorsa yalnız o gönderilir.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? MaxCompletionTokens,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? MaxTokens,
    // Sağlayıcı varsayılanında alan hiç gönderilmez.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ReasoningSettings? Reasoning)
{
    /// <summary>Sağlayıcı precision bildirmediyse filtre kaldırılmaz; yalnız bu değere kısıtlanır.</summary>
    public const string UnknownPrecision = "unknown";

    private static readonly HashSet<string> Quantizations = new(StringComparer.Ordinal)
    {
        "int4", "int8", "fp4", "mxfp4", "nvfp4", "fp6", "fp8", "mxfp8", "fp16", "bf16", "fp32", UnknownPrecision,
    };

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    /// <summary>Onaylanmış yapılandırmadan istek üretir.</summary>
    /// <returns>İstek ya da istek gönderilmemesinin nedeni.</returns>
    public static (LlmRequest? Request, string? Problem) Create(ModelConfiguration configuration, string message)
    {
        if (configuration.Validate() is { } invalid)
        {
            return (null, $"Yapılandırma geçersiz: {invalid}");
        }

        if (string.IsNullOrWhiteSpace(message))
        {
            return (null, "Boş mesaj gönderilmez.");
        }

        if (configuration.MaxOutputTokens is not { } limit)
        {
            return (null, "Çıktı token sınırı seçilmedi; istek gönderilmedi.");
        }

        string precision = configuration.Precision ?? UnknownPrecision;
        if (!Quantizations.Contains(precision))
        {
            return (null, "Precision değeri OpenRouter filtresinde tanınmıyor; istek gönderilmedi.");
        }

        return (new LlmRequest(
            configuration.ModelId,
            [new LlmMessage("user", message)],
            new ProviderRouting(
                [configuration.Endpoint], [precision], // Tam endpoint etiketi (ör. saglayici/turbo).
                configuration.AllowFallbacks, configuration.RequireParameters),
            Stream: false,
            configuration.OutputParameter == ModelConfiguration.CompletionTokensParameter ? limit : null,
            configuration.OutputParameter == ModelConfiguration.TokensParameter ? limit : null,
            configuration.ReasoningMode == ModelConfiguration.DisabledReasoning ? new ReasoningSettings(false) : null), null);
    }

    public byte[] ToJson() => JsonSerializer.SerializeToUtf8Bytes(this, Options);
}
