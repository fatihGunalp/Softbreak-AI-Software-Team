using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;

namespace EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;

/// <summary>
/// MAF mesajlarını OpenRouter istek gövdesine çevirir.
/// </summary>
internal static class OpenRouterRequestBuilder
{
    /// <summary>
    /// Sistem talimatını tek system mesajı olarak başa koyar ve yönlendirme filtrelerini ekler.
    /// Desteklenmeyen içerikte sessizce atlamak yerine hata verir.
    /// </summary>
    public static JsonObject Build(
        OpenRouterOptions settings,
        IEnumerable<ChatMessage> messages,
        ChatOptions? options)
    {
        if (options?.Tools is { Count: > 0 })
        {
            throw new NotSupportedException("Araç çağrısı desteklenmiyor.");
        }

        JsonArray items = [];

        if (!string.IsNullOrWhiteSpace(options?.Instructions))
        {
            items.Add((JsonNode)Message("system", options.Instructions));
        }

        foreach (ChatMessage message in messages)
        {
            items.Add((JsonNode)Convert(message));
        }

        JsonObject body = new()
        {
            ["model"] = settings.Model,
            ["messages"] = items,
            ["provider"] = new JsonObject
            {
                ["only"] = new JsonArray(settings.Endpoint),
                ["quantizations"] = new JsonArray(settings.Quantization),
                ["allow_fallbacks"] = false,
                ["require_parameters"] = true,
            },
            ["stream"] = false,
        };

        string limit = settings.OutputParameter == OutputLimitParameter.MaxTokens
            ? "max_tokens"
            : "max_completion_tokens";
        body[limit] = settings.MaxOutputTokens;

        if (settings.Reasoning == ReasoningMode.Disabled)
        {
            body["reasoning"] = new JsonObject { ["enabled"] = false };
        }

        return body;
    }

    /// <summary>Yalnız kullanıcı ve asistan rolündeki metin mesajlarını kabul eder.</summary>
    private static JsonObject Convert(ChatMessage message)
    {
        if (message.Role != ChatRole.User && message.Role != ChatRole.Assistant)
        {
            throw new NotSupportedException($"Desteklenmeyen mesaj rolü: {message.Role}.");
        }

        if (message.Contents.Any(c => c is not TextContent))
        {
            throw new NotSupportedException("Yalnız metin içeriği desteklenir.");
        }

        return Message(message.Role.Value, message.Text);
    }

    /// <summary>Tek bir mesaj nesnesi oluşturur.</summary>
    private static JsonObject Message(string role, string content) =>
        new() { ["role"] = role, ["content"] = content };
}
