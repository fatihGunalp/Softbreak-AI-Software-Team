using EP02.Core.Contracts;
using EP02.Core.Ports.Inbound;

namespace EP02.Cli.Adapters.Inbound;

/// <summary>
/// Kullanıcı ile uygulama arasındaki
/// terminal etkileşimini yönetir.
/// </summary>
public sealed class ConsoleConversationAdapter
{
    private readonly IConversationService _conversationService;

    public ConsoleConversationAdapter(
        IConversationService conversationService)
    {
        _conversationService = conversationService;
    }

    public async Task RunAsync(
    CancellationToken cancellationToken = default)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            Console.Write("\nMesajınızı yazın: ");

            string? message = Console.ReadLine();

            if (message is null)
                break;

            if (string.Equals(
                message.Trim(),
                "/exit",
                StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            if (string.IsNullOrWhiteSpace(message))
            {
                Console.WriteLine("Mesaj boş olamaz.");
                continue;
            }

            AgentResult result = await _conversationService.SendAsync(
                new AgentRequest(message),
                cancellationToken);

            Console.WriteLine($"Ajan: {result.Text}");
        }
    }
}