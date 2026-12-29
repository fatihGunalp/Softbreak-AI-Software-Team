namespace EP02.Core.Contracts;

/// <summary>
/// Bir ajan çalıştırmasında bildirilen token sayıları.
/// null değer "ölçülmedi" demektir, sıfır değildir.
/// </summary>
/// <param name="InputTokens">Girdi token sayısı.</param>
/// <param name="OutputTokens">Çıktı token sayısı.</param>
/// <param name="TotalTokens">Toplam token sayısı.</param>
/// <param name="ReasoningTokens">
/// Muhakeme token sayısı. Ayrı bir bilgidir;
/// çıktı veya toplam sayıya eklenmez.
/// </param>
public sealed record TokenUsage(
    long? InputTokens,
    long? OutputTokens,
    long? TotalTokens,
    long? ReasoningTokens);
