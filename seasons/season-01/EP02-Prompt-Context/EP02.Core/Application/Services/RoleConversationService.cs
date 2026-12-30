using EP02.Core.Contracts;
using EP02.Core.Ports.Inbound;
using EP02.Core.Ports.Outbound;
using EP02.Core.Prompts;
using EP02.Core.Roles;

namespace EP02.Core.Application.Services;

/// <summary>
/// Konuşmayı aktif rolün ajanıyla yürütür. Rol değişiminde yeni bir ajan oturumu kurar;
/// harcama koruması bu sınıfın dışında olduğu için etkilenmez.
/// </summary>
public sealed class RoleConversationService : IConversationService, IRoleSelector
{
    private readonly PromptCatalog _catalog;
    private readonly Func<PromptProfile, IAgentRuntime> _createRuntime;
    private ConversationService _conversation;
    private int _number = 1;

    /// <summary>Analyst rolüyle başlar.</summary>
    public RoleConversationService(
        PromptCatalog catalog,
        Func<PromptProfile, IAgentRuntime> createRuntime)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(createRuntime);

        _catalog = catalog;
        _createRuntime = createRuntime;
        Current = AgentRole.Analyst;
        _conversation = Start(Current);
    }

    /// <inheritdoc />
    public AgentRole Current { get; private set; }

    /// <inheritdoc />
    public bool Select(AgentRole role)
    {
        if (role == Current)
        {
            return false;
        }

        // Yeni oturum kurulamazsa eski rol ve konuşma olduğu gibi kalır.
        ConversationService next = Start(role);
        _conversation = next;
        Current = role;
        _number++;
        return true;
    }

    /// <inheritdoc />
    public ConversationStatus Status => new(
        Current,
        _catalog.For(Current).Version,
        _number,
        _conversation.HistoryMessageCount);

    /// <inheritdoc />
    public void Reset()
    {
        // Yeni ajan kurulamazsa atama yapılmaz; eski konuşma ve numara kalır.
        ConversationService next = Start(Current);
        _conversation = next;
        _number++;
    }

    /// <summary>Mesajı aktif rolün oturumuna iletir.</summary>
    public Task<AgentResult> SendAsync(
        AgentRequest request,
        CancellationToken cancellationToken = default) =>
        _conversation.SendAsync(request, cancellationToken);

    /// <summary>Rolün profiliyle boş geçmişli bir konuşma kurar.</summary>
    private ConversationService Start(AgentRole role) =>
        new(_createRuntime(_catalog.For(role)));
}
