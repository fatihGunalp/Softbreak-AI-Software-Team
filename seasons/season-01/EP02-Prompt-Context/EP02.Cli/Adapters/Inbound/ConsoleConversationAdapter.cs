using EP02.Cli.Terminal;
using EP02.Core.Contracts;
using EP02.Core.Ports.Inbound;

namespace EP02.Cli.Adapters.Inbound;

/// <summary>
/// Kullanıcı ile uygulama arasındaki
/// terminal etkileşimini yönetir.
/// </summary>
public sealed class ConsoleConversationAdapter(
    IConversationService conversationService,
    IMessageInput input,
    IConversationView view)
{
    /// <summary>Çıkış komutu veya girdi sonuna kadar konuşma döngüsünü yürütür.</summary>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            string? line = await input.ReadAsync(cancellationToken);

            if (line is null)
                break;

            switch (SlashCommands.Classify(line))
            {
                case InputKind.Exit:
                    return;
                case InputKind.Empty:
                    view.ShowWarning("Mesaj boş olamaz.");
                    break;
                case InputKind.Help:
                    ShowHelp();
                    break;
                case InputKind.Clear:
                    view.Clear();
                    view.ShowInfo("Görünüm temizlendi; konuşma geçmişi korunur.");
                    break;
                case InputKind.Unknown:
                    view.ShowWarning("Bilinmeyen komut. Komutlar için /help yazın.");
                    break;
                default:
                    await SendAsync(line, cancellationToken);
                    break;
            }
        }
    }

    /// <summary>Mesajı gönderir ve cevabı gösterir.</summary>
    private async Task SendAsync(string message, CancellationToken cancellationToken)
    {
        AgentResult result = await view.WaitAsync(
            () => conversationService.SendAsync(new AgentRequest(message), cancellationToken));

        view.ShowAnswer(result.Text);
    }

    /// <summary>Komut listesini gösterir.</summary>
    private void ShowHelp()
    {
        foreach (SlashCommand command in SlashCommands.All)
        {
            view.ShowInfo($"{command.Name,-9} {command.Description}");
        }
    }
}
