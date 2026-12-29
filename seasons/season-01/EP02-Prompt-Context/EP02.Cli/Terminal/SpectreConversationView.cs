using Spectre.Console;

namespace EP02.Cli.Terminal;

/// <summary>
/// Spectre.Console ile renkli konuşma görünümü.
/// </summary>
public sealed class SpectreConversationView(IAnsiConsole console) : IConversationView
{
    /// <summary>İşlem sürerken dönen gösterge çizer.</summary>
    public Task<T> WaitAsync<T>(Func<Task<T>> action) =>
        console.Status().StartAsync("Cevap bekleniyor...", _ => action());

    /// <summary>Cevabı model etiketiyle yazar; model sahte olduğu için DEMO belirtilir.</summary>
    public void ShowAnswer(string text)
    {
        console.Write(new Text("AI [DEMO]\n", new Style(TerminalTheme.Ai, decoration: Decoration.Bold)));
        Write(SafeText.Clean(text), TerminalTheme.Text);
    }

    /// <summary>Ölçümleri soluk renkle yazar.</summary>
    public void ShowMeasurements(string line) => Write(line + "\n", TerminalTheme.Muted);

    /// <summary>Bilgi mesajını yazar.</summary>
    public void ShowInfo(string message) => Write(message, TerminalTheme.Text);

    /// <summary>Uyarıyı uyarı rengiyle yazar.</summary>
    public void ShowWarning(string message) => Write(message, TerminalTheme.Warning);

    /// <summary>Hatayı etiketiyle ve hata rengiyle yazar.</summary>
    public void ShowError(string message) => Write($"Hata: {message}", TerminalTheme.Error);

    /// <summary>Ekranı temizler.</summary>
    public void Clear() => console.Clear(true);

    /// <summary>Metni biçimlendirme komutu olarak yorumlamadan yazar.</summary>
    private void Write(string message, Color color) =>
        console.Write(new Text(message + "\n", new Style(color)));
}
