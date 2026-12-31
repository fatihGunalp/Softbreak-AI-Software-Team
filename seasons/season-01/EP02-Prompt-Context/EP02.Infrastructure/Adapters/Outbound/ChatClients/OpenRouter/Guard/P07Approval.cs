using System.Globalization;

namespace EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;

/// <summary>
/// Ücretli çağrı izninin kaydı. Kayıt yoksa canlı inference isteği gönderilmez.
/// Oturum içi "e" onayı bu kaydın yerine geçmez. Deney izni ayrıca sınır taşıyabilir.
/// </summary>
public sealed record P07Approval
{
    /// <summary>Kararın izlenebilir referansı olmadan kayıt oluşturulamaz.</summary>
    public P07Approval(string reference, P07Limits? limits = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reference);
        Reference = reference;
        Limits = limits;
    }

    /// <summary>Kararın referansı (karar kaydı, tarih).</summary>
    public string Reference { get; }

    /// <summary>Kararla onaylanan çalışma sınırları.</summary>
    public P07Limits? Limits { get; }

    /// <summary>
    /// Uygulamanın kullandığı kayıt: normal ürün çalışma yetkisi (N43). Sabit sınır taşımaz;
    /// sınırları doğrulanmış JSON ayarı ve oturum içi insan onayı belirler.
    /// </summary>
    public static P07Approval? Current { get; } = new("N43-EP02-PRODUCT-LIVE");

    /// <summary>
    /// Oturum ayarı onaylanan sınırların dışındaysa nedenini döndürür. Daha sıkı değerler geçerlidir;
    /// akış, retry ve yedek sağlayıcı istemci ile istek denetçisinde zaten kapalıdır.
    /// </summary>
    public string? Violation(OpenRouterOptions settings, ExecutionPolicy policy)
    {
        if (Limits is not { } limits)
        {
            return null;
        }

        List<string> excess = [];

        void Require(bool allowed, string rule)
        {
            if (!allowed)
            {
                excess.Add(rule);
            }
        }

        Require(settings.Model == limits.Model, $"model {limits.Model}");
        Require(settings.Endpoint == limits.Endpoint, $"uç nokta {limits.Endpoint}");
        Require(settings.Quantization == limits.Precision, $"precision {limits.Precision}");
        Require(settings.Reasoning == ReasoningMode.Disabled, "muhakeme kapalı");
        Require(settings.MaxOutputTokens <= limits.MaxOutputTokens,
            string.Create(CultureInfo.InvariantCulture, $"çıktı sınırı en çok {limits.MaxOutputTokens}"));
        Require(policy.BudgetUsd <= limits.BudgetUsd,
            string.Create(CultureInfo.InvariantCulture, $"bütçe en çok {limits.BudgetUsd} USD"));
        Require(policy.MaxCalls <= limits.MaxCalls,
            string.Create(CultureInfo.InvariantCulture, $"çağrı sınırı en çok {limits.MaxCalls}"));
        Require(policy.MaxInputTokens <= limits.MaxInputTokens,
            string.Create(CultureInfo.InvariantCulture, $"girdi sınırı en çok {limits.MaxInputTokens}"));
        Require(policy.Timeout <= limits.Timeout,
            string.Create(CultureInfo.InvariantCulture, $"bekleme süresi en çok {limits.Timeout.TotalSeconds} sn"));

        return excess.Count == 0 ? null : $"P07 onayının dışında. Gerekli: {string.Join("; ", excess)}.";
    }
}
