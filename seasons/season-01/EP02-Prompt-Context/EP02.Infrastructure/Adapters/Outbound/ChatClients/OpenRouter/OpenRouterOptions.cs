namespace EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;

/// <summary>Uç noktanın desteklediği çıktı sınırı alanı.</summary>
public enum OutputLimitParameter
{
    MaxTokens,
    MaxCompletionTokens,
}

/// <summary>Muhakeme seçimi.</summary>
public enum ReasoningMode
{
    ProviderDefault,
    Disabled,
}

/// <summary>
/// Onaylanmış model ve sağlayıcı seçimi. Yedek sağlayıcıya geçiş her zaman kapalıdır.
/// </summary>
/// <param name="Model">Model kimliği.</param>
/// <param name="Endpoint">Tam endpoint etiketi (ör. saglayici/turbo).</param>
/// <param name="Quantization">Precision; bilinmiyorsa "unknown".</param>
/// <param name="OutputParameter">Gönderilecek çıktı sınırı alanı.</param>
/// <param name="MaxOutputTokens">Çıktı token sınırı.</param>
/// <param name="Reasoning">Muhakeme seçimi.</param>
public sealed record OpenRouterOptions(
    string Model,
    string Endpoint,
    string Quantization,
    OutputLimitParameter OutputParameter,
    int MaxOutputTokens,
    ReasoningMode Reasoning)
{
    private static readonly HashSet<string> Quantizations = new(StringComparer.Ordinal)
    {
        "int4", "int8", "fp4", "mxfp4", "nvfp4", "fp6", "fp8", "mxfp8", "fp16", "bf16", "fp32", "unknown",
    };

    /// <summary>Precision değerinin OpenRouter filtresinde tanınıp tanınmadığı.</summary>
    public static bool IsKnownQuantization(string value) => Quantizations.Contains(value);

    /// <summary>Eksik veya geçersiz seçimde hata verir; istek hiç gönderilmez.</summary>
    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(Model);
        ArgumentException.ThrowIfNullOrWhiteSpace(Endpoint);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxOutputTokens);

        if (!Quantizations.Contains(Quantization))
        {
            throw new ArgumentException("Tanınmayan precision değeri.", nameof(Quantization));
        }

        if (!Enum.IsDefined(OutputParameter) || !Enum.IsDefined(Reasoning))
        {
            throw new ArgumentException("Tanınmayan seçenek değeri.");
        }
    }
}
