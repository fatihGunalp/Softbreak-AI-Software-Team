namespace EP02.Cli.Terminal;

/// <summary>
/// Yönlendirilmiş veya etkileşimsiz terminal için düz satır girişi.
/// </summary>
public sealed class PlainMessageInput(
    TextReader reader, TextWriter writer, Func<string>? role = null, StatusBoard? status = null)
    : IMessageInput
{
    private string _shown = string.Empty;

    /// <summary>Durum değiştiyse yazar, istemi yazar ve bir satır okur.</summary>
    public async Task<string?> ReadAsync(CancellationToken cancellationToken)
    {
        string label = role is null ? string.Empty : $"[{role()}] ";
        string lines = string.Join("\n", status?.PlainLines() ?? []);

        if (lines != _shown)
        {
            _shown = lines;
            await writer.WriteAsync($"\n{lines}");
        }

        await writer.WriteAsync($"\n{label}Mesajınızı yazın: ");
        // Konsol okuması iptali kendisi izlemez; bekleme ayrıca iptal edilir.
        return await Task.Run(reader.ReadLine, CancellationToken.None).WaitAsync(cancellationToken);
    }
}
