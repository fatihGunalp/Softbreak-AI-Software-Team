namespace EP02.Core.Contracts;

/// <summary>
/// Ajana iletilen isteği temsil eder.
/// </summary>
/// <param name="Message">Kullanıcı mesajı.</param>
public sealed record AgentRequest(string Message);
