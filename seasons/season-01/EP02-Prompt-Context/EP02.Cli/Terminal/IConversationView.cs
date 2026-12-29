namespace EP02.Cli.Terminal;

/// <summary>
/// Konuşmanın ekranda nasıl gösterileceğini tanımlar.
/// </summary>
public interface IConversationView
{
    /// <summary>İşlem sürerken bekleme durumunu gösterir.</summary>
    Task<T> WaitAsync<T>(Func<Task<T>> action);

    /// <summary>Ajan cevabını gösterir.</summary>
    void ShowAnswer(string text);

    /// <summary>Cevabın altındaki ölçüm satırını gösterir.</summary>
    void ShowMeasurements(string line);

    /// <summary>Bilgi mesajı gösterir.</summary>
    void ShowInfo(string message);

    /// <summary>Uyarı mesajı gösterir.</summary>
    void ShowWarning(string message);

    /// <summary>Hata mesajı gösterir.</summary>
    void ShowError(string message);

    /// <summary>Yalnız görünümü temizler.</summary>
    void Clear();
}
