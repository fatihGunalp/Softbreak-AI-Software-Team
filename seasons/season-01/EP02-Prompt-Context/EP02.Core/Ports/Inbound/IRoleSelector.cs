using EP02.Core.Contracts;
using EP02.Core.Roles;

namespace EP02.Core.Ports.Inbound;

/// <summary>
/// Aktif rolün ve konuşmasının okunması, değiştirilmesi ve sıfırlanması kullanım senaryosu.
/// </summary>
public interface IRoleSelector
{
    /// <summary>Aktif rol.</summary>
    AgentRole Current { get; }

    /// <summary>
    /// Rolü değiştirir ve yeni konuşma başlatır. Rol zaten aktifse false döner, konuşma korunur.
    /// </summary>
    bool Select(AgentRole role);

    /// <summary>Aktif konuşmanın güncel durumu.</summary>
    ConversationStatus Status { get; }

    /// <summary>
    /// Aktif rolle boş geçmişli yeni bir konuşma başlatır. Kurulamazsa eski konuşma korunur.
    /// </summary>
    void Reset();
}
