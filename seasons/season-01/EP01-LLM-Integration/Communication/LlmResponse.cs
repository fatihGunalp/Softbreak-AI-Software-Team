using System.Text.Json;

/// <summary>
/// Tek çağrının sonucu. Bildirilmeyen ölçümler null'dır, sıfır değildir. Bildirilen ama kabul edilmeyen ölçüm
/// null yapılmaz; geçerliliği <see cref="Measurement"/> belirler. Muhakeme token'ı üretim token'ının
/// alt kırılımıdır; toplama ayrıca eklenmez. <see cref="Error"/> doluysa çağrı başarısızdır ve cevap yoktur.
/// </summary>
internal sealed record LlmResponse
{
    public string? Content { get; init; }
    public string? Error { get; init; }
    public string? GenerationId { get; init; }
    public string? Model { get; init; }

    /// <summary>Yanıtın bildirdiği sağlayıcı; seçilen sağlayıcıdan ayrıdır.</summary>
    public string? Provider { get; init; }

    public string? FinishReason { get; init; }
    public long? PromptTokens { get; init; }
    public long? CompletionTokens { get; init; }
    public long? ReasoningTokens { get; init; }
    public long? CachedTokens { get; init; }
    public long? TotalTokens { get; init; }

    /// <summary>API'nin bildirdiği usage.cost; katalog fiyatından hesaplanmaz.</summary>
    public decimal? Cost { get; init; }

    public TimeSpan Duration { get; init; }

    /// <summary>Gerçek API isteği gönderildiyse true; yerel engelleme sayılmaz.</summary>
    public bool Attempted { get; init; }

    public bool IsSuccess => Error is null;

    public static LlmResponse Failure(string error) => new() { Error = error };

    /// <summary>HTTP 200 gövdesini ayrıştırır. Sunucunun hata metni kullanıcıya aktarılmaz.</summary>
    public static LlmResponse Parse(ReadOnlyMemory<byte> json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return Failure("Yanıt beklenen biçimde değil.");
            }

            JsonElement choice = Get(root, "choices") is { ValueKind: JsonValueKind.Array } choices && choices.GetArrayLength() > 0
                ? choices[0]
                : default;
            JsonElement usage = Get(root, "usage");
            var response = new LlmResponse
            {
                GenerationId = Text(root, "id"),
                Model = Text(root, "model"),
                Provider = Text(root, "provider"),
                FinishReason = Text(choice, "finish_reason"),
                PromptTokens = Count(usage, "prompt_tokens"),
                CompletionTokens = Count(usage, "completion_tokens"),
                ReasoningTokens = Count(Get(usage, "completion_tokens_details"), "reasoning_tokens"),
                CachedTokens = Count(Get(usage, "prompt_tokens_details"), "cached_tokens"),
                TotalTokens = Count(usage, "total_tokens"),
                Cost = Number(usage, "cost"),
            };

            JsonElement error = Get(root, "error");
            if (!IsPresent(error))
            {
                error = Get(choice, "error");
            }

            if (IsPresent(error))
            {
                string code = Get(error, "code") is { ValueKind: JsonValueKind.Number } number && number.TryGetInt32(out int status)
                    ? $" (kod {status})"
                    : string.Empty;
                return response with { Error = $"Sağlayıcı hata bildirdi{code}. Cevap kullanılmadı." };
            }

            if (choice.ValueKind != JsonValueKind.Object)
            {
                return response with { Error = "Yanıtta model cevabı yok." };
            }

            JsonElement message = Get(choice, "message");
            string? content = Text(message, "content");
            return response.FinishReason switch
            {
                "error" => response with { Error = "Model cevabı hata ile sonlandı. Cevap kullanılmadı." },
                "content_filter" => response with { Error = "Cevap içerik filtresine takıldı." },
                _ when !string.IsNullOrWhiteSpace(content) => response with { Content = content },
                _ when !string.IsNullOrWhiteSpace(Text(message, "refusal")) =>
                    response with { Error = "Model cevap vermeyi reddetti." },
                "length" => response with { Error = "Token sınırı cevap üretilmeden doldu; cevap boş." },
                _ => response with { Error = "Model boş cevap döndürdü." },
            };
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return Failure("Yanıt geçerli JSON değil.");
        }
    }

    private static bool IsPresent(JsonElement element) =>
        element.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null);

    private static JsonElement Get(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out JsonElement value)
            ? value
            : default;

    private static string? Text(JsonElement element, string property) =>
        Get(element, property) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    /// <summary>
    /// Bildirilmiş ama okunamayan ölçümün işareti (sayı değil, tam sayı değil veya türe sığmıyor). Negatif
    /// olduğu için <see cref="Measurement"/> bunu geçersiz sayar; ekranda sayı olarak gösterilmez.
    /// </summary>
    private const int Unreadable = -1;

    /// <returns>Alan yoksa veya null ise null (eksik); okunamıyorsa <see cref="Unreadable"/>.</returns>
    private static decimal? Number(JsonElement element, string property)
    {
        JsonElement value = Get(element, property);
        if (!IsPresent(value))
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out decimal number))
        {
            return Unreadable;
        }

        // Sıfırdan farklı olup decimal'de sıfıra düşen değer gerçek sıfır gibi gösterilmez.
        return number == 0m && value.GetRawText().Split('e', 'E')[0].AsSpan().IndexOfAnyInRange('1', '9') >= 0
            ? Unreadable
            : number;
    }

    private static long? Count(JsonElement element, string property) => Number(element, property) switch
    {
        null => null,
        { } number when number == decimal.Truncate(number) && number is >= long.MinValue and <= long.MaxValue =>
            (long)number,
        _ => Unreadable,
    };
}
