using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EP02.Infrastructure.Adapters.Outbound.Configuration;

/// <summary>
/// Ayar dosyalarını salt okunur açar; hiçbir dosyayı yazmaz veya taşımaz.
/// </summary>
public sealed class SeasonSettingsReader(string directory)
{
    /// <summary>Okunacak en büyük dosya boyutu (EP01 ile aynı).</summary>
    private const int MaxBytes = 64 * 1024;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    public const string ModelFile = "model-config.json";
    public const string PolicyFile = "execution-policy.json";

    /// <summary>EP02'nin kendi ayar klasörü (N37).</summary>
    public static string DefaultDirectory => UserDirectory("EP02");

    /// <summary>EP01'in kayıt klasörü; yalnız aktarımda okunur.</summary>
    public static string ImportDirectory => UserDirectory("Season01");

    /// <summary>EP02'nin hiçbir zaman yazmadığı klasörler.</summary>
    public static IReadOnlyList<string> ProtectedDirectories => [ImportDirectory, UserDirectory("EP01")];

    /// <summary>
    /// İki dosyayı okur ve doğrular. Sorun varsa ayar null döner ve neden açıklanır.
    /// </summary>
    public (SeasonSettings? Settings, string? Problem) Read()
    {
        if (!File.Exists(Path.Combine(directory, ModelFile)) || !File.Exists(Path.Combine(directory, PolicyFile)))
        {
            return (null, "Kayıtlı ayar yok.");
        }

        var model = ReadModel();

        if (model.Value is null)
        {
            return (null, model.Problem);
        }

        var policy = ReadPolicy();

        return policy.Value is null
            ? (null, policy.Problem)
            : (new SeasonSettings(model.Value, policy.Value), null);
    }

    /// <summary>Model dosyasını veya aynı klasördeki bir yedeğini okur; özet, okunan byte'lara aittir.</summary>
    public (SeasonModel? Value, string? Problem, string? Hash) ReadModel(string fileName = ModelFile) =>
        Load<SeasonModel>(fileName, [3], m => m.Validate());

    /// <summary>Politika dosyasını veya aynı klasördeki bir yedeğini okur.</summary>
    public (SeasonPolicy? Value, string? Problem, string? Hash) ReadPolicy(string fileName = PolicyFile) =>
        Load<SeasonPolicy>(fileName, [1, 2], p => p.Validate());

    private static string UserDirectory(string name) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Softbreak", "AI-Software-Team", name);

    /// <summary>
    /// Tek dosyayı boyut, sürüm, yapı ve değer sırasıyla denetler. Mesaj dosya değerlerini içermez.
    /// </summary>
    private (T? Value, string? Problem, string? Hash) Load<T>(
        string name, int[] versions, Func<T, string?> validate)
        where T : class
    {
        byte[] buffer = new byte[MaxBytes + 1];
        int length;

        try
        {
            using FileStream stream = new(
                Path.Combine(directory, name), FileMode.Open, FileAccess.Read, FileShare.Read);
            length = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return (null, $"{name}: dosya yok.", null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return (null, "Ayar dosyası okunamadı.", null);
        }

        (T? value, string? problem) = Parse(name, buffer.AsMemory(0, length), versions, validate);

        return (value, problem, Convert.ToHexString(SHA256.HashData(buffer.AsSpan(0, length))));
    }

    /// <summary>Okunan byte'ları denetler.</summary>
    private static (T? Value, string? Problem) Parse<T>(
        string name, ReadOnlyMemory<byte> json, int[] versions, Func<T, string?> validate)
        where T : class
    {
        if (json.Length > MaxBytes)
        {
            return (null, $"{name}: dosya 64 KB sınırını aşıyor.");
        }

        if (json.Span.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            json = json[3..];
        }

        try
        {
            using (JsonDocument document = JsonDocument.Parse(json))
            {
                // Sürüm alanlardan önce bakılır: yeni şema "bilinmeyen alan" diye bildirilmesin.
                if (document.RootElement.ValueKind != JsonValueKind.Object
                    || !document.RootElement.TryGetProperty("schemaVersion", out JsonElement number)
                    || number.ValueKind != JsonValueKind.Number
                    || !number.TryGetInt32(out int version))
                {
                    return (null, $"{name}: geçerli schemaVersion yok.");
                }

                if (!versions.Contains(version))
                {
                    return (null, $"{name}: desteklenmeyen schemaVersion.");
                }

                if (version == 1 && document.RootElement.TryGetProperty("maxInputTokens", out _))
                {
                    return (null, $"{name}: maxInputTokens geçersiz.");
                }
            }

            T? value = JsonSerializer.Deserialize<T>(json.Span, Json);

            if (value is null)
            {
                return (null, $"{name}: dosya boş.");
            }

            return validate(value) is { } field
                ? (null, $"{name}: {field} geçersiz.")
                : (value, null);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return (null, $"{name}: bozuk JSON veya eksik, yinelenen ya da bilinmeyen alan.");
        }
    }
}
