using System.Net;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;

namespace EP02.Cli.Terminal;

/// <summary>
/// Hataları kullanıcıya gösterilecek güvenli metne çevirir.
/// Hatanın kendi mesajı gizli bilgi içerebileceği için yazılmaz; yalnız korumanın ret nedeni yazılır.
/// </summary>
public static class ErrorMessages
{
    /// <summary>
    /// Hata türüne göre kısa bir açıklama döndürür. Oturum yeni istek gönderemiyorsa
    /// (<paramref name="closedReason"/> doluysa) tekrar deneme önerilmez. İstek boyut sınırına
    /// takıldıysa ve geçmiş gönderiliyorsa (<paramref name="sentHistory"/>) /context off önerilir.
    /// </summary>
    public static string For(Exception exception, string? closedReason = null, bool sentHistory = false)
    {
        if (exception is ExecutionDeniedException denied)
        {
            string hint = sentHistory && denied.IsSizeLimit
                ? " Geçmiş olmadan denemek için /context off yazabilirsiniz; geçmiş silinmez."
                : string.Empty;

            return $"İstek gönderilmedi: {denied.Message}{hint}";
        }

        string reason = exception switch
        {
            OpenRouterException { StatusCode: HttpStatusCode.Unauthorized } => "API anahtarı reddedildi",
            OpenRouterException { StatusCode: HttpStatusCode.PaymentRequired } => "OpenRouter bakiyesi yetersiz",
            OpenRouterException { StatusCode: HttpStatusCode.TooManyRequests } => "istek sınırı aşıldı",
            OpenRouterException => "sağlayıcı hatası",
            HttpRequestException => "bağlantı hatası",
            TimeoutException or OperationCanceledException => "zaman aşımı",
            _ => $"beklenmeyen hata ({exception.GetType().Name})",
        };

        return closedReason is null
            ? $"Cevap alınamadı: {reason}. Tekrar deneyebilirsiniz."
            : $"Cevap alınamadı: {reason}. {closedReason} Bu oturumda yeni istek gönderilmez.";
    }
}
