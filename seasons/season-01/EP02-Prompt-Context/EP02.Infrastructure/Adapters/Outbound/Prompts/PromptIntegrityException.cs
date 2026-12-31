namespace EP02.Infrastructure.Adapters.Outbound.Prompts;

/// <summary>
/// Bir prompt kaynağı eksik, boş, bozuk veya değiştirilmiş. Mesaj prompt metnini taşımaz.
/// </summary>
public sealed class PromptIntegrityException(string message, Exception? inner = null)
    : Exception(message, inner);
