namespace EP02.Infrastructure.Adapters.Outbound.ChatClients;

/// <summary>
/// Model istemcilerinin cevaba eklediği, sağlayıcıdan bağımsız ek alan adları.
/// </summary>
public static class ResponseProperties
{
    /// <summary>Cevabı veren sağlayıcı (string).</summary>
    public const string Provider = "softbreak.provider";

    /// <summary>Bildirilen maliyet, USD (decimal).</summary>
    public const string CostUsd = "softbreak.cost_usd";
}
