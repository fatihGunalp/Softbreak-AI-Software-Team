using EP02.Cli.Terminal;
using EP02.Core.Contracts;

namespace EP02.Tests.TestDoubles;

/// <summary>
/// Ekrana yazmak yerine gösterilenleri kaydeden sahte görünüm.
/// </summary>
internal sealed class RecordingConversationView : IConversationView
{
    public List<string> Answers { get; } = [];

    public List<string> Infos { get; } = [];

    public List<string> Warnings { get; } = [];

    public List<string> Errors { get; } = [];

    public List<string> Measured { get; } = [];

    public int Clears { get; private set; }

    public List<(ConversationStatus Status, bool IncludeHistory, bool Compact)> Statuses { get; } = [];

    /// <summary>Gösterilen durumu kaydeder.</summary>
    public void ShowStatus(ConversationStatus status, bool includeHistory, bool compact = false) =>
        Statuses.Add((status, includeHistory, compact));

    /// <summary>İşlemi doğrudan çalıştırır.</summary>
    public Task<T> WaitAsync<T>(Func<Task<T>> action) => action();

    /// <summary>Cevabı kaydeder.</summary>
    public void ShowAnswer(string text) => Answers.Add(text);

    /// <summary>Bilgi mesajını kaydeder.</summary>
    public void ShowInfo(string message) => Infos.Add(message);

    /// <summary>Uyarıyı kaydeder.</summary>
    public void ShowWarning(string message) => Warnings.Add(message);

    /// <summary>Hatayı kaydeder.</summary>
    public void ShowError(string message) => Errors.Add(message);

    /// <summary>Ölçüm satırını kaydeder.</summary>
    public void ShowMeasurements(string line) => Measured.Add(line);

    /// <summary>Temizleme isteğini sayar.</summary>
    public void Clear() => Clears++;
}
