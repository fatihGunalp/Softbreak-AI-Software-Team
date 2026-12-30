using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;

/// <summary>
/// Seçilen uç noktanın katalogda bildirilen güncel yetenekleri. Fiyatlar token başına USD'dir.
/// </summary>
public sealed record EndpointCapabilities(
    string? Quantization,
    int? ContextLength,
    long? MaxCompletionTokens,
    decimal? PromptPrice,
    decimal? CompletionPrice,
    bool HasConditionalPrice,
    IReadOnlyList<string> SupportedParameters,
    bool? ReasoningMandatory,
    string? UnsupportedCharge)
{
    /// <summary>Uç noktanın katalog etiketi.</summary>
    public string Tag { get; init; } = string.Empty;

    /// <summary>Sağlayıcının görünen adı.</summary>
    public string ProviderName { get; init; } = string.Empty;
}

/// <summary>Katalogdaki bir model.</summary>
public sealed record CatalogModel(string Id, string Name);

/// <summary>API anahtarının OpenRouter'daki limiti ve kullanımı; bilinmeyen alan null.</summary>
public sealed record KeyInfo(bool Unlimited, decimal? Limit, decimal? Remaining, decimal? Usage);

/// <summary>Hesabın alınan ve kullanılan toplam kredisi.</summary>
public sealed record CreditInfo(decimal Total, decimal Used)
{
    public decimal Balance => Total - Used;
}

/// <summary>Finansal sorguların sonucu; okunamayan kısım için neden döner.</summary>
public sealed record AccountInfo(KeyInfo? Key, string? KeyProblem, CreditInfo? Credit, string? CreditProblem);

/// <summary>
/// OpenRouter kataloğunu okur ve anahtarı doğrular. Model çağırmaz; anahtar yalnız doğrulama
/// isteğine eklenir, katalog istekleri anahtarsızdır.
/// </summary>
public sealed class OpenRouterCatalogClient(HttpClient http)
{
    private static readonly TimeSpan AccountTimeout = TimeSpan.FromSeconds(10);

    private static readonly Uri BaseAddress = new("https://openrouter.ai/api/v1/");

    /// <summary>
    /// Uç noktayı etiketiyle bulur; kayıtlı değilse null döner. Anahtarsız iki GET isteği gönderir.
    /// </summary>
    public async Task<EndpointCapabilities?> FindAsync(
        string modelId, string endpoint, CancellationToken cancellationToken) =>
        IsModelId(modelId)
            ? (await ReadEndpointsAsync(modelId, item => Text(item, "tag") == endpoint, cancellationToken))
                .FirstOrDefault()
            : null;

    /// <summary>
    /// Modelin seçilebilecek uç noktaları. Etiketi veya fiyat nesnesi olmayan kayıt atlanır;
    /// yinelenen etiketin yalnız ilki alınır.
    /// </summary>
    public async Task<IReadOnlyList<EndpointCapabilities>> ListEndpointsAsync(
        string modelId, CancellationToken cancellationToken) =>
        IsModelId(modelId)
            ? [.. (await ReadEndpointsAsync(
                    modelId,
                    item => !string.IsNullOrWhiteSpace(Text(item, "tag"))
                        && item.TryGetProperty("pricing", out JsonElement pricing)
                        && pricing.ValueKind == JsonValueKind.Object,
                    cancellationToken))
                .DistinctBy(endpoint => endpoint.Tag, StringComparer.Ordinal)]
            : [];

    /// <summary>
    /// Anahtarı resmî adrese tek GET ile sorar; geçerliyse null, değilse gösterilebilir nedeni döner.
    /// Cevap gövdesi okunmaz. Yönlendirme izlenmemesi verilen HttpClient'ın ağ katmanına aittir.
    /// </summary>
    public async Task<string?> CheckKeyAsync(string apiKey, CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, new Uri(BaseAddress, "key"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        try
        {
            using HttpResponseMessage response = await http.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            return response.StatusCode switch
            {
                HttpStatusCode.OK => null,
                HttpStatusCode.Unauthorized => "API anahtarı reddedildi (HTTP 401).",
                var status => $"API anahtarı doğrulanamadı (HTTP {(int)status}).",
            };
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested
            && exception is HttpRequestException or OperationCanceledException or IOException)
        {
            return "API anahtarı doğrulanamadı (bağlantı hatası).";
        }
    }

    /// <summary>
    /// Anahtarın limitini ve hesap kredisini sorar. Model çağırmaz, koruma sayaçlarına dokunmaz ve hata
    /// fırlatmaz; okunamayan bilgi null döner. Anahtarın "label" alanı okunmaz.
    /// </summary>
    public async Task<AccountInfo> GetAccountAsync(string apiKey, CancellationToken cancellationToken)
    {
        (KeyInfo? key, string? keyProblem) = await ReadAccountAsync(apiKey, "key", ReadKeyInfo, cancellationToken);
        (CreditInfo? credit, string? creditProblem) =
            await ReadAccountAsync(apiKey, "credits", ReadCreditInfo, cancellationToken);

        return new AccountInfo(key, keyProblem, credit, creditProblem);
    }

    /// <summary>Tek finansal sorgu; ham gövde veya hata metni dışarı verilmez.</summary>
    private async Task<(T? Value, string? Problem)> ReadAccountAsync<T>(
        string apiKey, string path, Func<JsonElement, T?> read, CancellationToken cancellationToken)
        where T : class
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(AccountTimeout);

        using HttpRequestMessage request = new(HttpMethod.Get, new Uri(BaseAddress, path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        try
        {
            using HttpResponseMessage response = await http.SendAsync(request, limit.Token);

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return (null, "bu anahtarın yetkisi yok");
            }

            if (response.StatusCode != HttpStatusCode.OK)
            {
                return (null, $"HTTP {(int)response.StatusCode}");
            }

            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(limit.Token));

            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("data", out JsonElement data)
                && data.ValueKind == JsonValueKind.Object
                && read(data) is { } value
                    ? (value, null)
                    : (null, "cevap okunamadı");
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            return (null, exception is JsonException ? "cevap okunamadı" : "bağlantı hatası");
        }
    }

    /// <summary>Anahtar bilgisi; "limit: null" sınırsızdır, eksik alan bilinmiyor demektir.</summary>
    private static KeyInfo ReadKeyInfo(JsonElement data) => new(
        data.TryGetProperty("limit", out JsonElement limit) && limit.ValueKind == JsonValueKind.Null,
        Amount(data, "limit"),
        Amount(data, "limit_remaining"),
        Amount(data, "usage"));

    /// <summary>Kredi bilgisi; iki alandan biri yoksa bakiye hesaplanmaz.</summary>
    private static CreditInfo? ReadCreditInfo(JsonElement data) =>
        Amount(data, "total_credits") is { } credits && Amount(data, "total_usage") is { } usage
            ? new CreditInfo(credits, usage)
            : null;

    /// <summary>Sayısal alan; yoksa veya sayı değilse null (sıfır sayılmaz).</summary>
    private static decimal? Amount(JsonElement data, string name) =>
        data.TryGetProperty(name, out JsonElement value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetDecimal(out decimal amount)
                ? amount
                : null;

    /// <summary>Katalogdaki modeller; kimliği kullanılamayan ve yinelenen kayıtlar atlanır.</summary>
    public async Task<IReadOnlyList<CatalogModel>> ListModelsAsync(CancellationToken cancellationToken)
    {
        using JsonDocument models = await GetAsync("models", cancellationToken);
        List<CatalogModel> result = [];

        foreach (JsonElement model in models.RootElement.GetProperty("data").EnumerateArray())
        {
            if (Text(model, "id") is { } id && IsModelId(id))
            {
                string? name = Text(model, "name");
                result.Add(new CatalogModel(id, string.IsNullOrWhiteSpace(name) ? id : name));
            }
        }

        return [.. result.DistinctBy(model => model.Id, StringComparer.Ordinal)
            .OrderBy(model => model.Id, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Kimlik istek yolunu değiştiremesin.</summary>
    private static bool IsModelId(string modelId) =>
        modelId.Split('/') is [var author, var slug]
        && author is not ("" or "." or "..") && slug is not ("" or "." or "..")
        && !modelId.Any(c => c is '?' or '#' or '%' or '\\' || char.IsWhiteSpace(c) || char.IsControl(c));

    /// <summary>İstenen uç noktaları katalogdan okuyup ayrıştırır.</summary>
    private async Task<IReadOnlyList<EndpointCapabilities>> ReadEndpointsAsync(
        string modelId, Func<JsonElement, bool> wanted, CancellationToken cancellationToken)
    {
        using JsonDocument endpoints = await GetAsync($"models/{modelId}/endpoints", cancellationToken);
        using JsonDocument models = await GetAsync("models", cancellationToken);
        List<EndpointCapabilities> result = [];

        foreach (JsonElement item in endpoints.RootElement.GetProperty("data").GetProperty("endpoints").EnumerateArray())
        {
            if (!wanted(item))
            {
                continue;
            }

            JsonElement pricing = item.GetProperty("pricing");
            string? quantization = Text(item, "quantization");
            decimal? prompt = Price(pricing, "prompt");
            string? charge = item.EnumerateObject().Count(p => p.NameEquals("pricing")) > 1
                ? "yinelenen fiyat alanı"
                : Unsupported(pricing, prompt);

            result.Add(new EndpointCapabilities(
                quantization is null or "unknown" ? null : quantization,
                (int?)Whole(item, "context_length", int.MaxValue),
                Whole(item, "max_completion_tokens", long.MaxValue),
                prompt,
                Price(pricing, "completion"),
                pricing.TryGetProperty("overrides", out JsonElement rules)
                    && rules.ValueKind == JsonValueKind.Array && rules.GetArrayLength() > 0,
                Strings(item, "supported_parameters"),
                ReasoningMandatory(models.RootElement, modelId),
                charge)
            {
                Tag = Text(item, "tag")!,
                ProviderName = Text(item, "provider_name") is { } provider && !string.IsNullOrWhiteSpace(provider)
                    ? provider
                    : Text(item, "tag")!,
            });
        }


        return result;
    }

    /// <summary>Katalogdan JSON okur.</summary>
    private async Task<JsonDocument> GetAsync(string path, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await http.GetAsync(new Uri(BaseAddress, path), cancellationToken);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));
    }

    /// <summary>Modelin muhakemeyi zorunlu tutup tutmadığı; bildirilmemişse null.</summary>
    private static bool? ReasoningMandatory(JsonElement root, string modelId)
    {
        foreach (JsonElement model in root.GetProperty("data").EnumerateArray())
        {
            if (Text(model, "id") == modelId
                && model.TryGetProperty("reasoning", out JsonElement reasoning)
                && reasoning.ValueKind == JsonValueKind.Object
                && reasoning.TryGetProperty("mandatory", out JsonElement mandatory)
                && mandatory.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                return mandatory.GetBoolean();
            }
        }

        return null;
    }

    /// <summary>Metin alanı; yoksa null.</summary>
    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>Pozitif tam sayı; yoksa veya sınır dışındaysa null.</summary>
    private static long? Whole(JsonElement element, string property, long maximum) =>
        element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt64(out long number) && number > 0 && number <= maximum
                ? number
                : null;

    /// <summary>Metin olarak bildirilen fiyat; yoksa, okunamıyorsa veya negatifse null.</summary>
    private static decimal? Price(JsonElement pricing, string property) => Exact(Text(pricing, property));

    /// <summary>
    /// Negatif olmayan tutar; okunamıyorsa null. decimal çok küçük pozitif değeri sessizce sıfıra
    /// yuvarladığı için sıfır sonucu yalnız yazımdaki bütün rakamlar sıfırsa kabul edilir.
    /// </summary>
    private static decimal? Exact(string? text)
    {
        if (!decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal amount)
            || amount < 0)
        {
            return null;
        }

        bool roundedToZero = amount == 0
            && text!.TakeWhile(c => c is not ('e' or 'E')).Any(c => c is >= '1' and <= '9');

        return roundedToZero ? null : amount;
    }

    /// <summary>
    /// Girdi ve çıktı token fiyatıyla hesaplanamayan ilk ücreti döndürür; yoksa null. Yalnız metin
    /// gönderildiği için girdi görseli ve sesi ücretleri sayılmaz; yine de okunabilir ve negatif olmayan
    /// tutar taşımalıdır. Belgede olmayan alan sıfır olmalıdır.
    /// </summary>
    private static string? Unsupported(JsonElement pricing, decimal? prompt)
    {
        // Önce yinelenenlere bakılır: hangi değerin geçerli olduğu belli değildir.
        if (pricing.EnumerateObject().GroupBy(p => p.Name, StringComparer.Ordinal).Any(g => g.Count() > 1))
        {
            return "yinelenen fiyat alanı";
        }

        foreach (JsonProperty field in pricing.EnumerateObject())
        {
            string name = field.Name;

            JsonElement value = field.Value;
            decimal? amount = value.ValueKind switch
            {
                JsonValueKind.String => Exact(value.GetString()),
                JsonValueKind.Number => Exact(value.GetRawText()),
                _ => null,
            };

            bool supported = name switch
            {
                "prompt" or "completion" => true,
                "image" or "audio" or "input_audio_cache" => amount is not null,
                "overrides" => value.ValueKind is JsonValueKind.Array or JsonValueKind.Null,
                "discount" => value.ValueKind == JsonValueKind.Number && amount <= 1,
                "input_cache_read" or "input_cache_write" or "input_cache_write_1h" => amount <= prompt,
                _ => amount == 0,
            };

            if (!supported)
            {
                return name is "overrides" or "discount" or "input_cache_read" or "input_cache_write"
                    or "input_cache_write_1h" or "request" or "internal_reasoning" or "web_search"
                    or "image_output" or "audio_output" or "image_token" or "image" or "audio" or "input_audio_cache"
                        ? name
                        : "bilinmeyen ücret alanı";
            }
        }

        return null;
    }

    /// <summary>Metin listesi; yoksa boş.</summary>
    private static IReadOnlyList<string> Strings(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.Array
            ? [.. value.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!)]
            : [];
}
