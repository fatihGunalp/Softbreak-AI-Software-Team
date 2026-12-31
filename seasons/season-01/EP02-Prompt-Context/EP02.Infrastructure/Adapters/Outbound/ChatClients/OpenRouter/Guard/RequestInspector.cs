using System.Text;
using System.Text.Json;

namespace EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;

/// <summary>
/// Gönderilecek gövdenin onaylanan seçimle aynı olduğunu denetler.
/// </summary>
internal static class RequestInspector
{
    /// <summary>Mesaj başına eklenen tahmini token.</summary>
    private const int MessageOverhead = 16;

    /// <summary>
    /// Gövdeyi denetler ve tahmini girdi token sayısını döndürür. Tahmin, metnin UTF-8 bayt
    /// sayısıdır; gerçek token sayısından büyük olacak şekilde temkinlidir.
    /// </summary>
    public static int Inspect(ReadOnlyMemory<byte> body, OpenRouterOptions approved)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            JsonElement root = document.RootElement;
            JsonElement provider = root.GetProperty("provider");

            Require(root.GetProperty("model").GetString() == approved.Model, "Model onaylanandan farklı.");
            Require(Single(provider, "only") == approved.Endpoint, "Sağlayıcı onaylanandan farklı.");
            Require(Single(provider, "quantizations") == approved.Quantization, "Precision onaylanandan farklı.");
            Require(!provider.GetProperty("allow_fallbacks").GetBoolean(), "Yedek sağlayıcıya izin verilmez.");
            Require(provider.GetProperty("require_parameters").GetBoolean(), "Parametre zorunluluğu kapatılamaz.");
            Require(!root.GetProperty("stream").GetBoolean(), "Akışlı istek desteklenmez.");

            bool first = root.TryGetProperty("max_tokens", out JsonElement tokens);
            bool second = root.TryGetProperty("max_completion_tokens", out JsonElement completion);
            Require(first != second, "Tek bir çıktı sınırı olmalı.");
            Require(
                (first ? tokens : completion).GetInt32() == approved.MaxOutputTokens,
                "Çıktı sınırı onaylanandan farklı.");

            return EstimateInput(root.GetProperty("messages"));
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException
            or InvalidOperationException and not ExecutionDeniedException or FormatException)
        {
            throw new ExecutionDeniedException("İstek gövdesi denetlenemedi.");
        }
    }

    /// <summary>Rolleri ve içerikleri denetleyip girdi boyutunu toplar.</summary>
    private static int EstimateInput(JsonElement messages)
    {
        int total = 0;
        int index = 0;

        foreach (JsonElement message in messages.EnumerateArray())
        {
            string? role = message.GetProperty("role").GetString();
            Require(
                role is "user" or "assistant" || (role == "system" && index == 0),
                "Mesaj rolü veya sırası desteklenmiyor.");

            string content = message.GetProperty("content").GetString()
                ?? throw new ExecutionDeniedException("Mesaj içeriği boş.");
            total = checked(total + Encoding.UTF8.GetByteCount(content) + MessageOverhead);
            index++;
        }

        Require(index > 0, "Gönderilecek mesaj yok.");
        return total;
    }

    /// <summary>Tek elemanlı listenin değerini okur.</summary>
    private static string? Single(JsonElement element, string property)
    {
        JsonElement list = element.GetProperty(property);
        return list.GetArrayLength() == 1 ? list[0].GetString() : null;
    }

    /// <summary>Koşul sağlanmazsa isteği reddeder.</summary>
    private static void Require(bool condition, string reason)
    {
        if (!condition)
        {
            throw new ExecutionDeniedException(reason);
        }
    }
}
