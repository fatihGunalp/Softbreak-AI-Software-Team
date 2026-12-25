using System.Text.Json.Serialization;

/// <summary>Onaylanan katalog fiyatı. Değerler 1 milyon token başınadır; bilinmeyen fiyat null'dır, sıfır ücretsizdir.</summary>
internal sealed record ModelPricing
{
    public required string Currency { get; init; }
    public required string Unit { get; init; }
    public required decimal? Input { get; init; }
    public required decimal? Output { get; init; }
    public required DateTimeOffset CatalogRetrievedAtUtc { get; init; }
    public required bool IsConditional { get; init; }
}

/// <summary>Kayıtlı yapılandırmanın güncel katalogla karşılaştırması.</summary>
/// <param name="Problem">Yapılandırma kullanılamıyorsa nedeni.</param>
/// <param name="Changes">Yeniden onay gerektiren farklar.</param>
internal sealed record CatalogCheck(string? Problem, IReadOnlyList<string> Changes)
{
    public bool IsCurrent => Problem is null && Changes.Count == 0;
}

/// <summary>
/// Kullanıcının onayladığı model yapılandırması (şema sürümü 3; sürüm 1 ve 2 okunur ama yeniden onay ister). Anahtar, mesaj veya ölçüm verisi taşımaz
/// ve model çağrısı yetkisi vermez.
/// </summary>
internal sealed record ModelConfiguration
{
    public const int CurrentSchemaVersion = 3;

    /// <summary>Muhakeme seçimi taşımayan eski kayıt.</summary>
    public const int TokenLimitSchemaVersion = 2;

    /// <summary>Çıktı token sınırı taşımayan eski kayıt.</summary>
    public const int LegacySchemaVersion = 1;

    public const string CompletionTokensParameter = "max_completion_tokens";
    public const string TokensParameter = "max_tokens";
    public const string ReasoningParameter = "reasoning";

    /// <summary>İstekte reasoning alanı gönderilmez.</summary>
    public const string ProviderDefaultReasoning = "providerDefault";

    /// <summary>İstekte reasoning.enabled false gönderilir.</summary>
    public const string DisabledReasoning = "disabled";

    private const int MaxOutputTokensCeiling = 1_000_000;
    public const string Currency = "USD";
    public const string PriceUnit = "perMillionTokens";

    private const int MaxTextLength = 200;

    public required int SchemaVersion { get; init; }
    public required string ModelId { get; init; }
    public required string ModelName { get; init; }
    public required string Provider { get; init; }

    /// <summary>Sağlayıcının kısa adı: endpoint etiketinin ilk parçası. Etiketin kendisi değildir.</summary>
    public required string ProviderSlug { get; init; }

    /// <summary>Sağlayıcının bildirdiği quantization; bildirilmemişse null.</summary>
    public required string? Precision { get; init; }

    /// <summary>Seçilen uç noktanın etiketi (tag).</summary>
    public required string Endpoint { get; init; }

    /// <summary>EP01'de her zaman false.</summary>
    public required bool AllowFallbacks { get; init; }

    /// <summary>EP01'de her zaman true.</summary>
    public required bool RequireParameters { get; init; }

    public required ModelPricing Pricing { get; init; }
    public required DateTimeOffset ApprovedAtUtc { get; init; }

    /// <summary>Kullanıcının seçtiği çıktı token sınırı; yalnız sürüm 1 kayıtta null.</summary>
    public int? MaxOutputTokens { get; init; }

    /// <summary><see cref="ProviderDefaultReasoning"/> veya <see cref="DisabledReasoning"/>; eski kayıtta null.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReasoningMode { get; init; }

    /// <summary>
    /// Güncel katalog muhakemenin kapatılabildiğini bildiriyorsa true; bilinmiyorsa false. Kaydedilmez.
    /// </summary>
    [JsonIgnore]
    public bool CanDisableReasoning { get; init; }

    /// <summary>Güncel katalogdaki endpoint çıktı kapasitesi; kaydedilmez, bilinmiyorsa null.</summary>
    [JsonIgnore]
    public long? OutputCapacity { get; init; }

    /// <summary>Endpoint'in desteklediği çıktı sınırı parametresi; kaydedilmez, bilinmiyorsa null.</summary>
    [JsonIgnore]
    public string? OutputParameter { get; init; }

    /// <summary>Katalogdan gelen, kaydedilmeyen endpoint bilgilerini ekler.</summary>
    /// <param name="model">Muhakeme yeteneği için; verilmezse kapatma desteklenmiyor sayılır.</param>
    public ModelConfiguration WithEndpoint(ProviderEndpoint endpoint, CatalogModel? model = null) => this with
    {
        CanDisableReasoning = model is not null && SupportsDisablingReasoning(model, endpoint),
        OutputCapacity = endpoint.MaxCompletionTokens,
        OutputParameter = endpoint.SupportedParameters?.Contains(CompletionTokensParameter) == true ? CompletionTokensParameter
            : endpoint.SupportedParameters?.Contains(TokensParameter) == true ? TokensParameter
            : null,
    };

    /// <summary>
    /// Kapatma yalnız endpoint reasoning parametresini destekliyor ve model muhakemenin zorunlu olmadığını açıkça
    /// bildiriyorsa sunulur; bilinmeyen yetenek tahmin edilmez.
    /// </summary>
    public static bool SupportsDisablingReasoning(CatalogModel model, ProviderEndpoint endpoint) =>
        model.ReasoningMandatory == false && endpoint.SupportedParameters?.Contains(ReasoningParameter) == true;

    /// <summary>Katalog kayıtlarından yapılandırma üretir. Yönlendirme kuralları sabittir.</summary>
    public static ModelConfiguration Create(
        CatalogModel model, ProviderEndpoint endpoint, DateTimeOffset catalogRetrievedAtUtc, DateTimeOffset approvedAtUtc,
        int? maxOutputTokens, string reasoningMode = ProviderDefaultReasoning) =>
        new ModelConfiguration
        {
            SchemaVersion = CurrentSchemaVersion,
            ModelId = model.Id,
            ModelName = Clean(model.Name),
            Provider = Clean(endpoint.ProviderName),
            ProviderSlug = SlugOf(endpoint.Tag),
            Precision = endpoint.Quantization is null ? null : Clean(endpoint.Quantization),
            Endpoint = endpoint.Tag,
            AllowFallbacks = false,
            RequireParameters = true,
            Pricing = new ModelPricing
            {
                Currency = Currency,
                Unit = PriceUnit,
                Input = CatalogPricing.ToPerMillion(endpoint.InputPrice),
                Output = CatalogPricing.ToPerMillion(endpoint.OutputPrice),
                CatalogRetrievedAtUtc = catalogRetrievedAtUtc.ToUniversalTime(),
                IsConditional = endpoint.HasPriceOverrides,
            },
            ApprovedAtUtc = approvedAtUtc.ToUniversalTime(),
            MaxOutputTokens = maxOutputTokens,
            ReasoningMode = reasoningMode,
        }.WithEndpoint(endpoint, model);

    /// <summary>Katalogdan bağımsız değer doğrulaması.</summary>
    /// <returns>İlk sorun; geçerliyse null. Metin dosya içeriğini yansıtmaz.</returns>
    public string? Validate()
    {
        if (SchemaVersion is not (CurrentSchemaVersion or TokenLimitSchemaVersion or LegacySchemaVersion))
        {
            return "Desteklenmeyen schemaVersion.";
        }

        if (SchemaVersion == LegacySchemaVersion ? MaxOutputTokens is not null
            : MaxOutputTokens is not (> 0 and <= MaxOutputTokensCeiling))
        {
            return "maxOutputTokens eksik veya geçersiz.";
        }

        if (SchemaVersion == CurrentSchemaVersion ? ReasoningMode is not (ProviderDefaultReasoning or DisabledReasoning)
            : ReasoningMode is not null)
        {
            return "reasoningMode eksik veya geçersiz.";
        }

        (string Field, string? Value)[] texts =
        [
            ("modelId", ModelId), ("modelName", ModelName), ("provider", Provider),
            ("providerSlug", ProviderSlug), ("endpoint", Endpoint),
        ];
        foreach ((string field, string? value) in texts)
        {
            if (!IsText(value))
            {
                return $"{field} boş veya geçersiz.";
            }
        }

        if (Precision is not null && !IsText(Precision))
        {
            return "precision geçersiz.";
        }

        if (ModelId.Split('/') is not [{ Length: > 0 }, { Length: > 0 }] || ModelId.Any(char.IsWhiteSpace))
        {
            return "modelId geçersiz.";
        }

        if (Endpoint.Any(char.IsWhiteSpace) || !string.Equals(SlugOf(Endpoint), ProviderSlug, StringComparison.Ordinal))
        {
            return "endpoint ile providerSlug uyuşmuyor.";
        }

        if (AllowFallbacks)
        {
            return "allowFallbacks false olmalı.";
        }

        if (!RequireParameters)
        {
            return "requireParameters true olmalı.";
        }

        if (Pricing is null || Pricing.Currency != Currency || Pricing.Unit != PriceUnit)
        {
            return "pricing para birimi veya birimi geçersiz.";
        }

        if (Pricing.Input is < 0 or > CatalogPricing.MaxPricePerMillion || Pricing.Output is < 0 or > CatalogPricing.MaxPricePerMillion)
        {
            return "pricing fiyatı geçersiz.";
        }

        if (!IsUtcTime(Pricing.CatalogRetrievedAtUtc) || !IsUtcTime(ApprovedAtUtc))
        {
            return "Zaman alanları geçerli UTC olmalı.";
        }

        return null;
    }

    /// <summary>Uyumluluğu ve güncelliği katalog kayıtlarıyla denetler; başka model veya sağlayıcı aramaz.</summary>
    /// <param name="endpoints">Kayıtlı modelin güncel uç noktaları.</param>
    public CatalogCheck Check(IReadOnlyList<CatalogModel> models, IReadOnlyList<ProviderEndpoint> endpoints)
    {
        if (Validate() is { } invalid)
        {
            return new CatalogCheck(invalid, []);
        }

        CatalogModel? model = models.FirstOrDefault(item => item.Id == ModelId);
        if (model is null)
        {
            return new CatalogCheck("Kayıtlı model artık katalogda yok.", []);
        }

        ProviderEndpoint? endpoint = endpoints.FirstOrDefault(item => item.Tag == Endpoint);
        if (endpoint is null)
        {
            return new CatalogCheck("Kayıtlı endpoint bu model için sunulmuyor.", []);
        }

        ModelConfiguration current = Create(model, endpoint, Pricing.CatalogRetrievedAtUtc, ApprovedAtUtc, MaxOutputTokens);
        var changes = new List<string>();
        Compare("Model adı", ModelName, current.ModelName);
        Compare("Provider", Provider, current.Provider);
        Compare("Precision", Precision ?? "N/A", current.Precision ?? "N/A");
        ComparePrice("Girdi fiyatı", Pricing.Input, current.Pricing.Input);
        ComparePrice("Çıktı fiyatı", Pricing.Output, current.Pricing.Output);
        Compare("Koşullu fiyat", YesNo(Pricing.IsConditional), YesNo(current.Pricing.IsConditional));
        if (MaxOutputTokens is null)
        {
            changes.Add("Maksimum çıktı token: eski kayıtta yok; seçim ve onay gerekiyor.");
        }
        else if (MaxOutputTokens > endpoint.MaxCompletionTokens)
        {
            changes.Add($"Maksimum çıktı token: {MaxOutputTokens}, endpoint kapasitesi {endpoint.MaxCompletionTokens} aşılıyor.");
        }

        if (ReasoningMode is null)
        {
            changes.Add("Muhakeme: eski kayıtta yok; seçim ve onay gerekiyor.");
        }
        else if (ReasoningMode == DisabledReasoning && !current.CanDisableReasoning)
        {
            changes.Add("Muhakeme: kapalı seçimi güncel katalogda bu model ve endpoint için sunulmuyor; yeniden seçim gerekiyor.");
        }

        return new CatalogCheck(null, changes);

        void Compare(string label, string saved, string now)
        {
            if (!string.Equals(saved, now, StringComparison.Ordinal))
            {
                changes.Add($"{label}: {saved} → {now}");
            }
        }

        void ComparePrice(string label, decimal? saved, decimal? now)
        {
            if (saved != now)
            {
                changes.Add($"{label}: {FormatPrice(saved)} → {FormatPrice(now)}");
            }
        }
    }

    public static string FormatPrice(decimal? perMillion) => CatalogPricing.FormatPrice(perMillion);

    private static string YesNo(bool value) => value ? "evet" : "hayır";

    private static string Clean(string text) => SafeText.Clean(text).Trim();

    private static string SlugOf(string tag) => tag.Split('/')[0];

    private static bool IsText(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= MaxTextLength && SafeText.Clean(value) == value;

    private static bool IsUtcTime(DateTimeOffset time) => time.Offset == TimeSpan.Zero && time.Year >= 2000;
}
