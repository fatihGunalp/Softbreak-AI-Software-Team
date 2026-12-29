namespace EP02.Cli.Terminal;

/// <summary>
/// Hataları kullanıcıya gösterilecek güvenli metne çevirir.
/// Hatanın kendi mesajı gizli bilgi içerebileceği için yazılmaz.
/// </summary>
public static class ErrorMessages
{
    /// <summary>Hata türüne göre kısa bir açıklama döndürür.</summary>
    public static string For(Exception exception)
    {
        string reason = exception switch
        {
            HttpRequestException => "bağlantı hatası",
            TimeoutException or OperationCanceledException => "zaman aşımı",
            _ => $"beklenmeyen hata ({exception.GetType().Name})",
        };

        return $"Cevap alınamadı: {reason}. Tekrar deneyebilirsiniz.";
    }
}
