namespace EP02.Core.Contracts;

/// <summary>
/// Ajana iletilen isteği temsil eder.
/// </summary>
/// <param name="Message">Kullanıcı mesajı.</param>
/// <param name="IncludeHistory">
/// false ise istek önceki konuşma olmadan gönderilir ve bu tur konuşma geçmişine eklenmez.
/// </param>
public sealed record AgentRequest(string Message, bool IncludeHistory = true);
