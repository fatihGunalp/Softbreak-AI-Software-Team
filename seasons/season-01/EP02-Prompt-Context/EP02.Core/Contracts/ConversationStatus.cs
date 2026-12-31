using EP02.Core.Roles;

namespace EP02.Core.Contracts;

/// <summary>
/// Aktif konuşmanın kullanıcıya gösterilen durumu. Mesaj içeriği taşımaz.
/// </summary>
/// <param name="Role">Aktif rol.</param>
/// <param name="PromptVersion">Aktif talimatın sürümü.</param>
/// <param name="Number">
/// Uygulama çalıştığı sürece artan yerel konuşma numarası; oturum veya güvenlik kimliği değildir.
/// </param>
/// <param name="HistoryMessages">
/// Geçmişte tutulan kullanıcı ve asistan mesajı sayısı; güvenilir biçimde bilinmiyorsa null.
/// </param>
public sealed record ConversationStatus(
    AgentRole Role,
    string PromptVersion,
    int Number,
    int? HistoryMessages);
