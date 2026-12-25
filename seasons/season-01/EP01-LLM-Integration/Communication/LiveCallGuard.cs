using System.Globalization;
using System.Text;

/// <summary>
/// Kullanıcının bu oturumda görüp onayladığı hedef, sınırlar ve anahtar. Yalnız bellektedir; dosyaya yazılmaz.
/// </summary>
internal sealed record LiveApproval(ModelConfiguration Configuration, ExecutionPolicy Policy, string ApiKey)
{
    // Kayıt veya hata çıktısına yanlışlıkla anahtar yazılmasın.
    public override string ToString() => $"LiveApproval({Configuration.ModelId})";
}

/// <summary>
/// Oturumun tek çağrı denetleyicisi: her canlı POST öncesinde onayı ve sınırları denetler; eksik veya belirsiz
/// bilgide engeller. Harcama, çağrı sayacı ve maliyet engeli ayar değişikliklerinde sıfırlanmaz.
/// </summary>
internal sealed class LiveCallGuard
{
    /// <summary>Gönderilebilecek en uzun mesaj (Unicode Rune).</summary>
    public const int MaxMessageRunes = 4000;

    // Mesaj dışındaki sohbet şablonu token'ları için tahmin payı.
    public const int InputOverheadTokens = 64;
    private const int MaxTimeoutSeconds = 300;

    private LiveApproval? approval;
    private int calls;
    private decimal spent;
    private string? costBlock;

    public LiveApproval? Approval => approval;
    public int Calls => calls;

    /// <summary>API'nin bildirdiği (usage.cost) oturum harcaması. Tahminler buna eklenmez.</summary>
    public decimal Spent => spent;

    /// <summary>Eksik veya geçersiz maliyetten doğan oturum engeli; yoksa null.</summary>
    public string? CostBlock => costBlock;

    public void Approve(LiveApproval approved) => approval = approved;

    public void Revoke() => approval = null;

    /// <summary>Tahmini girdi token: UTF-8 bayt + şablon payı. Gerçek token sayımı değildir.</summary>
    public static int EstimateInputTokens(string message) => Encoding.UTF8.GetByteCount(message) + InputOverheadTokens;

    /// <summary>Tahmini maliyet (USD); fiyatlar 1 milyon token başınadır. Fatura garantisi değildir.</summary>
    public static decimal Estimate(ModelConfiguration configuration, string message) =>
        (EstimateInputTokens(message) * configuration.Pricing.Input!.Value
        + configuration.MaxOutputTokens!.Value * configuration.Pricing.Output!.Value) / 1_000_000m;

    /// <summary>Seçilen yapılandırma ve politikayla canlı onay istenemiyorsa nedeni; uygunsa null.</summary>
    public static string? Problem(ModelConfiguration configuration, ExecutionPolicy? policy, string? apiKey)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return "API anahtarı yok.";
        }

        if (policy is null || policy.SchemaVersion != ExecutionPolicy.CurrentSchemaVersion || policy.BudgetUsd <= 0
            || policy.MaxCalls <= 0 || policy.TimeoutSeconds is <= 0 or > MaxTimeoutSeconds || policy.RetryCount != 0
            || !policy.RequireHumanApproval)
        {
            return "Çalışma politikası geçersiz.";
        }

        if (configuration.Validate() is not null)
        {
            return "Yapılandırma geçersiz.";
        }

        if (configuration.MaxOutputTokens is not { } output)
        {
            return "Çıktı token sınırı seçilmedi.";
        }

        if (configuration.OutputCapacity is not { } capacity)
        {
            return "Endpoint çıktı kapasitesi bilinmiyor (N/A); canlı kullanım yetkisi verilmez.";
        }

        if (output > capacity)
        {
            return "Seçilen çıktı sınırı endpoint kapasitesini aşıyor.";
        }

        if (configuration.OutputParameter is null)
        {
            return "Endpoint'in çıktı sınırı parametresi desteği bilinmiyor.";
        }

        if (configuration.ReasoningMode == ModelConfiguration.DisabledReasoning && !configuration.CanDisableReasoning)
        {
            return "Muhakemenin kapatılabildiği doğrulanmadı; yeniden seçim gerekir.";
        }

        return configuration.Pricing.Input is null || configuration.Pricing.Output is null || configuration.Pricing.IsConditional
            ? "Fiyat eksik veya koşullu; bütçe denetlenemiyor."
            : null;
    }

    /// <summary>Verilen politikayla yeni çağrıyı mesajdan bağımsız olarak engelleyen oturum durumu; yoksa null.</summary>
    public string? SessionBlock(ExecutionPolicy policy) =>
        costBlock
        ?? (calls >= policy.MaxCalls ? "Onaylı çağrı sayısı doldu."
            : spent >= policy.BudgetUsd ? "Onaylı bütçe harcandı; yeni çağrı yapılmaz."
            : null);

    /// <summary>
    /// Onayı, sınırları ve tahmini maliyeti denetler; geçerse bir çağrı hakkı düşer. Reddedilen mesaj hak ve
    /// bütçe harcamaz.
    /// </summary>
    public string? TryReserve(ModelConfiguration configuration, string apiKey, string message)
    {
        if (approval is null)
        {
            return "Canlı çağrı için açık insan onayı yok.";
        }

        if (!Covers(approval, configuration, apiKey))
        {
            return "Onaydan sonra seçim veya anahtar değişti; yeniden onay gerekir.";
        }

        if (Problem(configuration, approval.Policy, apiKey) is { } problem)
        {
            return problem;
        }

        if (SessionBlock(approval.Policy) is { } block)
        {
            return block;
        }

        if (string.IsNullOrWhiteSpace(message))
        {
            return "Boş mesaj gönderilmez.";
        }

        int runes = message.EnumerateRunes().Count();
        if (runes > MaxMessageRunes)
        {
            return $"Mesaj çok uzun: {runes} karakter, sınır {MaxMessageRunes} (Unicode). Gönderilmedi.";
        }

        decimal estimate = Estimate(configuration, message);
        if (spent + estimate > approval.Policy.BudgetUsd)
        {
            return string.Create(CultureInfo.InvariantCulture,
                $"Onaylı bütçe yetersiz: harcanan ${spent} + tahmin ${estimate} > ${approval.Policy.BudgetUsd}.");
        }

        calls++;
        return null;
    }

    /// <summary>
    /// Her gerçek çağrı denemesinden sonra API'nin bildirdiği maliyetle çağrılır. Geçerli değer (sıfır dahil)
    /// harcamaya eklenir; eksik veya geçersiz değer sonraki çağrıları engeller.
    /// </summary>
    public void Report(decimal? cost)
    {
        if (Measurement.Cost(cost) == MetricState.Valid)
        {
            spent += cost!.Value;
        }
        else
        {
            costBlock ??= "Gerçek maliyet eksik veya geçersiz; yeni canlı çağrı yapılmaz.";
        }
    }

    // Onay; model, sağlayıcı, precision, endpoint, token sınırı, muhakeme, fiyat ve anahtar aynı kaldıkça geçerlidir.
    private static bool Covers(LiveApproval approved, ModelConfiguration now, string apiKey)
    {
        ModelConfiguration then = approved.Configuration;
        return approved.ApiKey == apiKey && then.ModelId == now.ModelId && then.ProviderSlug == now.ProviderSlug
            && then.Endpoint == now.Endpoint && then.Precision == now.Precision
            && then.MaxOutputTokens == now.MaxOutputTokens && then.OutputParameter == now.OutputParameter
            && then.ReasoningMode == now.ReasoningMode
            && then.Pricing.Input == now.Pricing.Input && then.Pricing.Output == now.Pricing.Output
            && then.Pricing.IsConditional == now.Pricing.IsConditional;
    }
}
