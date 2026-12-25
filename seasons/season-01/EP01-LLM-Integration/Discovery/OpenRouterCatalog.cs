using System.Globalization;
using System.Net;
using System.Text.Json;

/// <summary>
/// Katalogdaki bir model. Fiyatlar token başına USD'dir; eksikse null, değişkense negatiftir.
/// Yanıtta bulunmayan bilgiler null kalır.
/// </summary>
internal sealed record CatalogModel(
    string Id, string Name, decimal? InputPrice, decimal? OutputPrice,
    long? ContextLength = null, IReadOnlyList<string>? SupportedParameters = null, bool? ReasoningMandatory = null);

/// <summary>
/// Bir modelin sağlayıcı uç noktası. <see cref="Tag"/> onu tekil tanımlar; aynı sağlayıcının birden çok
/// uç noktası olabilir. Fiyatlar token başına USD'dir. Bilinmeyen precision ve ölçümler null'dır.
/// </summary>
internal sealed record ProviderEndpoint(
    string Tag, string ProviderName, decimal? InputPrice, decimal? OutputPrice, bool HasPriceOverrides, int Status,
    string? Quantization = null, long? ContextLength = null, double? Uptime = null, double? Throughput = null,
    IReadOnlyList<string>? SupportedParameters = null, long? MaxCompletionTokens = null);

/// <summary>Aynı sağlayıcıya ait uç noktalar. <see cref="Slug"/> etiketin ilk parçasıdır.</summary>
internal sealed record ProviderGroup(string Slug, string Name, IReadOnlyList<ProviderEndpoint> Endpoints);

/// <summary>Bir sağlayıcıda aynı precision değerini sunan uç noktalar. Bilinmeyen precision null'dır.</summary>
internal sealed record PrecisionOption(string? Quantization, IReadOnlyList<ProviderEndpoint> Endpoints);

/// <summary>Kullanıcıya gösterilmesi güvenli katalog hatası. Yanıt gövdesi veya iç ayrıntı taşımaz.</summary>
internal sealed class CatalogException(string message) : Exception(message);

/// <summary>OpenRouter model ve sağlayıcı uç noktası listeleri. Model çağrısı yapmaz.</summary>
internal static class OpenRouterCatalog
{
    public static readonly Uri BaseAddress = new("https://openrouter.ai/api/v1/");

    /// <summary>
    /// Metin çıktısı veren modellerin tamamını alır. API'nin varsayılanı budur;
    /// offset ve limit verilmediğinde liste sayfalanmadan döner.
    /// </summary>
    /// <exception cref="CatalogException">Ağ, HTTP, zaman aşımı veya biçim hatası.</exception>
    /// <exception cref="OperationCanceledException">Kullanıcı iptali.</exception>
    public static async Task<IReadOnlyList<CatalogModel>> GetModelsAsync(HttpClient http, CancellationToken cancellationToken) =>
        Parse(await GetAsync(http, "models", "Model kataloğu", cancellationToken));

    /// <summary>Modelin sağlayıcı uç noktalarını alır (GET /api/v1/models/{author}/{slug}/endpoints).</summary>
    /// <exception cref="CatalogException">Kimlik, ağ, HTTP, zaman aşımı veya biçim hatası.</exception>
    /// <exception cref="OperationCanceledException">Kullanıcı iptali.</exception>
    public static async Task<IReadOnlyList<ProviderEndpoint>> GetEndpointsAsync(
        HttpClient http, string modelId, CancellationToken cancellationToken) =>
        ParseEndpoints(await GetAsync(http, EndpointsPath(modelId), "Sağlayıcı listesi", cancellationToken));

    /// <summary>Kimliği istek yoluna çevirir; yolu değiştirebilecek kimlikler reddedilir.</summary>
    public static string EndpointsPath(string modelId)
    {
        string[] parts = modelId.Split('/');
        bool safe = parts.Length == 2
            && parts.All(part => part.Length > 0 && part is not "." and not "..")
            && !modelId.Any(c => c is '?' or '#' or '%' or '\\' || char.IsControl(c) || char.IsWhiteSpace(c));

        return safe
            ? $"models/{parts[0]}/{parts[1]}/endpoints"
            : throw new CatalogException("Model kimliği sağlayıcı sorgusu için uygun değil.");
    }

    private static async Task<byte[]> GetAsync(
        HttpClient http, string path, string subject, CancellationToken cancellationToken)
    {
        try
        {
            using HttpResponseMessage response = await http.GetAsync(path, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                string hint = response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => " Erişim reddedildi.",
                    HttpStatusCode.NotFound => " Kayıt bulunamadı.",
                    HttpStatusCode.TooManyRequests => " İstek sınırı aşıldı; biraz sonra deneyin.",
                    _ => string.Empty,
                };
                throw new CatalogException($"{subject} alınamadı (HTTP {(int)response.StatusCode}).{hint}");
            }

            return await response.Content.ReadAsByteArrayAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException)
        {
            throw new CatalogException("OpenRouter'a ulaşılamadı. Ağ bağlantınızı kontrol edin.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new CatalogException($"{subject} zaman aşımına uğradı.");
        }
    }

    /// <summary>Uç nokta yanıtını ayrıştırır. Etiketi kullanılamayan veya yinelenen kayıtlar atlanır.</summary>
    public static IReadOnlyList<ProviderEndpoint> ParseEndpoints(ReadOnlyMemory<byte> json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("data", out JsonElement data)
                || data.ValueKind != JsonValueKind.Object
                || !data.TryGetProperty("endpoints", out JsonElement list)
                || list.ValueKind != JsonValueKind.Array)
            {
                throw new CatalogException("Sağlayıcı listesi beklenen biçimde değil.");
            }

            var endpoints = new List<ProviderEndpoint>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonElement item in list.EnumerateArray())
            {
                string? tag = ReadString(item, "tag");
                if (string.IsNullOrEmpty(tag) || tag.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)) || !seen.Add(tag))
                {
                    continue;
                }

                string? provider = ReadString(item, "provider_name");
                JsonElement pricing = item.TryGetProperty("pricing", out JsonElement value) ? value : default;
                bool overrides = pricing.ValueKind == JsonValueKind.Object
                    && pricing.TryGetProperty("overrides", out JsonElement rules)
                    && rules.ValueKind == JsonValueKind.Array
                    && rules.GetArrayLength() > 0;
                int status = item.TryGetProperty("status", out JsonElement code)
                    && code.ValueKind == JsonValueKind.Number
                    && code.TryGetInt32(out int number)
                        ? number
                        : 0;

                string? quantization = ReadString(item, "quantization");
                JsonElement throughput = item.TryGetProperty("throughput_last_30m", out JsonElement stats) ? stats : default;

                endpoints.Add(new ProviderEndpoint(
                    tag,
                    string.IsNullOrWhiteSpace(provider) ? tag : provider,
                    ReadPrice(pricing, "prompt"),
                    ReadPrice(pricing, "completion"),
                    overrides,
                    status,
                    string.IsNullOrWhiteSpace(quantization) || quantization == "unknown" ? null : quantization,
                    ReadPositive(item, "context_length"),
                    ReadNumber(item, "uptime_last_30m") is >= 0 and <= 100 and { } uptime ? uptime : null,
                    // Anahtarsız isteklerde null döner. Birim: token/sn, p50, son 30 dakika.
                    ReadNumber(throughput, "p50") is > 0 and { } speed ? speed : null,
                    ReadStrings(item, "supported_parameters"),
                    // Kesirli, sıfır veya negatif kapasite tahmin edilmez; bilinmiyor sayılır.
                    ReadNumber(item, "max_completion_tokens") is > 0 and < 1e12 and { } capacity
                        && capacity == Math.Floor(capacity)
                            ? (long)capacity
                            : null));
            }

            if (endpoints.Count == 0 && list.GetArrayLength() > 0)
            {
                throw new CatalogException("Sağlayıcı listesinde kullanılabilir kayıt yok.");
            }

            return endpoints; // API sırası korunur.
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            throw new CatalogException("Sağlayıcı listesi geçerli JSON değil.");
        }
    }

    /// <summary>Katalog yanıtını ayrıştırır. Kimliği kullanılamayan veya yinelenen kayıtlar atlanır.</summary>
    public static IReadOnlyList<CatalogModel> Parse(ReadOnlyMemory<byte> json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("data", out JsonElement data)
                || data.ValueKind != JsonValueKind.Array)
            {
                throw new CatalogException("Model kataloğu beklenen biçimde değil.");
            }

            var models = new List<CatalogModel>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonElement item in data.EnumerateArray())
            {
                string? id = ReadString(item, "id");
                if (string.IsNullOrEmpty(id) || id.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)) || !seen.Add(id))
                {
                    continue;
                }

                string? name = ReadString(item, "name");
                JsonElement pricing = item.TryGetProperty("pricing", out JsonElement value) ? value : default;
                models.Add(new CatalogModel(
                    id,
                    string.IsNullOrWhiteSpace(name) ? id : name,
                    ReadPrice(pricing, "prompt"),
                    ReadPrice(pricing, "completion"),
                    ReadPositive(item, "context_length"),
                    ReadStrings(item, "supported_parameters"),
                    ReadReasoningMandatory(item)));
            }

            if (models.Count == 0 && data.GetArrayLength() > 0)
            {
                throw new CatalogException("Model kataloğunda kullanılabilir kayıt yok.");
            }

            return [.. models.OrderBy(model => model.Name, StringComparer.OrdinalIgnoreCase)];
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            // InvalidOperationException: bozuk metin kaçışı gibi okunamayan değerler.
            throw new CatalogException("Model kataloğu geçerli JSON değil.");
        }
    }

    /// <summary>
    /// Uç noktaları sağlayıcıya göre gruplar. Yalnız hem etiket kısaltması hem sağlayıcı adı aynı olanlar
    /// birleşir; biri farklıysa ayrı satır kalır. İlk görülme sırası korunur.
    /// </summary>
    public static IReadOnlyList<ProviderGroup> GroupByProvider(IReadOnlyList<ProviderEndpoint> endpoints) =>
    [
        .. endpoints
            .GroupBy(endpoint => (Slug: endpoint.Tag.Split('/')[0], Name: endpoint.ProviderName))
            .Select(group => new ProviderGroup(group.Key.Slug, group.Key.Name, [.. group])),
    ];

    /// <summary>Sağlayıcının benzersiz precision seçenekleri; her seçenek yalnız kendi uç noktalarını taşır.</summary>
    public static IReadOnlyList<PrecisionOption> PrecisionOptions(ProviderGroup provider) =>
    [
        .. provider.Endpoints
            .GroupBy(endpoint => endpoint.Quantization, StringComparer.Ordinal)
            .OrderBy(group => group.Key is null) // Bilinmeyen sona.
            .Select(group => new PrecisionOption(group.Key, [.. group])),
    ];

    /// <summary>reasoning.mandatory; model muhakeme bilgisi bildirmiyorsa null (bilinmiyor).</summary>
    private static bool? ReadReasoningMandatory(JsonElement model) =>
        model.ValueKind == JsonValueKind.Object
        && model.TryGetProperty("reasoning", out JsonElement reasoning)
        && reasoning.ValueKind == JsonValueKind.Object
        && reasoning.TryGetProperty("mandatory", out JsonElement mandatory)
        && mandatory.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? mandatory.GetBoolean()
            : null;

    private static long? ReadPositive(JsonElement element, string property) =>
        ReadNumber(element, property) is > 0 and < 1e12 and { } number ? (long)number : null;

    private static double? ReadNumber(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(property, out JsonElement value)
        && value.ValueKind == JsonValueKind.Number
        && value.TryGetDouble(out double number)
            ? number
            : null;

    /// <summary>Metin dizisini okur; alan yoksa veya boşsa null (bilinmiyor).</summary>
    private static IReadOnlyList<string>? ReadStrings(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(property, out JsonElement value)
        && value.ValueKind == JsonValueKind.Array
        && value.GetArrayLength() > 0
            ? [.. value.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString()!)]
            : null;

    private static string? ReadString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(property, out JsonElement value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static decimal? ReadPrice(JsonElement pricing, string property) =>
        decimal.TryParse(ReadString(pricing, property), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal price)
            ? price
            : null;
}
