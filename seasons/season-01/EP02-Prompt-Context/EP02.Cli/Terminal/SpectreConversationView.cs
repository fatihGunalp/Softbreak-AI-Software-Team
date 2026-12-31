using EP02.Core.Contracts;
using Spectre.Console;

namespace EP02.Cli.Terminal;

/// <summary>
/// Spectre.Console ile renkli konuşma görünümü.
/// </summary>
public sealed class SpectreConversationView(
    IAnsiConsole console, bool live = false, StatusBoard? board = null) : IConversationView
{
    /// <summary>Oturum canlıya geçince true yapılır.</summary>
    public bool Live { get; set; } = live;

    /// <summary>İşlem sürerken dönen gösterge çizer.</summary>
    public Task<T> WaitAsync<T>(Func<Task<T>> action) =>
        console.Status().StartAsync("Cevap bekleniyor...", _ => action());

    /// <summary>Cevabı model etiketiyle yazar; DEMO veya CANLI olduğu belirtilir.</summary>
    public void ShowAnswer(string text)
    {
        console.Write(new Text(Live ? "AI [CANLI]\n" : "AI [DEMO]\n", new Style(TerminalTheme.Ai, decoration: Decoration.Bold)));
        MarkdownText.Write(console, SafeText.Clean(text));
    }

    /// <summary>Ölçümleri soluk renkle yazar.</summary>
    public void ShowMeasurements(string line) => Write(line + "\n", TerminalTheme.Muted);

    /// <summary>Bilgi mesajını yazar.</summary>
    public void ShowInfo(string message) => Write(message, TerminalTheme.Text);

    /// <summary>Rapor başlıklarını vurgular, açıklama satırını soluk yazar.</summary>
    public void ShowReport(string report)
    {
        foreach (string line in report.Split('\n'))
        {
            bool note = line.StartsWith("Not:", StringComparison.Ordinal);
            bool heading = !note && line.Length > 0 && line[0] != ' ';

            console.Write(new Text(line + "\n", new Style(
                heading ? TerminalTheme.Primary : note ? TerminalTheme.Muted : TerminalTheme.Text,
                decoration: heading ? Decoration.Bold : Decoration.None)));
        }
    }

    /// <summary>Uyarıyı uyarı rengiyle yazar.</summary>
    public void ShowWarning(string message) => Write(message, TerminalTheme.Warning);

    /// <summary>Hatayı etiketiyle ve hata rengiyle yazar.</summary>
    public void ShowError(string message) => Write($"Hata: {message}", TerminalTheme.Error);

    /// <summary>
    /// Durumu yazmaz; giriş alanının altındaki çubuk için kaydeder. Böylece geçmişte kopya kalmaz.
    /// </summary>
    public void ShowStatus(ConversationStatus status, bool includeHistory, bool compact = false) =>
        board?.Update(status, includeHistory);

    /// <summary>Ekranı temizler.</summary>
    public void Clear() => console.Clear(true);

    /// <summary>Metni biçimlendirme komutu olarak yorumlamadan yazar.</summary>
    private void Write(string message, Color color) =>
        console.Write(new Text(message + "\n", new Style(color)));
}
