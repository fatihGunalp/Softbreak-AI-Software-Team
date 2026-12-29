using Spectre.Console;

namespace EP02.Cli.Terminal;

/// <summary>
/// Yönlendirilmiş veya sınırlı terminal için renksiz düz metin görünümü.
/// </summary>
public sealed class PlainConversationView(IAnsiConsole console) : IConversationView
{
    /// <summary>Gösterge çizmeden işlemi bekler.</summary>
    public Task<T> WaitAsync<T>(Func<Task<T>> action) => action();

    /// <summary>Cevabı "Ajan:" önekiyle yazar.</summary>
    public void ShowAnswer(string text) => console.WriteLine($"Ajan: {SafeText.Clean(text)}");

    /// <summary>Ölçümleri düz metin yazar.</summary>
    public void ShowMeasurements(string line) => console.WriteLine(line);

    /// <summary>Mesajı düz metin yazar.</summary>
    public void ShowInfo(string message) => console.WriteLine(message);

    /// <summary>Uyarıyı düz metin yazar.</summary>
    public void ShowWarning(string message) => console.WriteLine(message);

    /// <summary>Hatayı "Hata:" önekiyle yazar.</summary>
    public void ShowError(string message) => console.WriteLine($"Hata: {message}");

    /// <summary>Düz çıktıda ekran temizlenmez.</summary>
    public void Clear()
    {
    }
}
