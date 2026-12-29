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
    private readonly SessionUsage _usage = new();

    /// <summary>
    /// Çıkış komutu, girdi sonu veya iptale kadar konuşma döngüsünü yürütür.
    /// İptal (Ctrl+C) hata sayılmaz; döngü düzgün kapanır.
    /// </summary>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await LoopAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }

        if (cancellationToken.IsCancellationRequested)
        {
            view.ShowInfo("Çıkılıyor.");
        }
    }

    /// <summary>Satırları okur ve komut veya mesaj olarak yönlendirir.</summary>
    private async Task LoopAsync(CancellationToken cancellationToken)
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
                case InputKind.Usage:
                    foreach (string row in _usage.Summary())
                        view.ShowInfo(row);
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

    /// <summary>
    /// Mesajı gönderir ve cevabı gösterir. Hata olursa bildirir ve döngü sürer.
    /// </summary>
    private async Task SendAsync(string message, CancellationToken cancellationToken)
    {
        try
        {
            AgentResult result = await view.WaitAsync(
                () => conversationService.SendAsync(new AgentRequest(message), cancellationToken));

            _usage.Add(result);
            view.ShowAnswer(result.Text);
            view.ShowMeasurements(Measurements.Line(result));
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            _usage.AddFailure();
            view.ShowError(ErrorMessages.For(exception));
        }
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
