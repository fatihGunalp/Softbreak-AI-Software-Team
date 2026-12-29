namespace EP02.Cli.Terminal;

/// <summary>
/// Yönlendirilmiş veya etkileşimsiz terminal için düz satır girişi.
/// </summary>
public sealed class PlainMessageInput(TextReader reader, TextWriter writer) : IMessageInput
{
    /// <summary>İstemi yazar ve bir satır okur.</summary>
    public async Task<string?> ReadAsync(CancellationToken cancellationToken)
    {
        await writer.WriteAsync("\nMesajınızı yazın: ");
        // Konsol okuması iptali kendisi izlemez; bekleme ayrıca iptal edilir.
        return await Task.Run(reader.ReadLine, CancellationToken.None).WaitAsync(cancellationToken);
    }
}
