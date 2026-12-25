using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Kullanıcıya gösterilmesi güvenli kayıt hatası. Dosya içeriği taşımaz.</summary>
internal sealed class ConfigurationException(string message) : Exception(message);

/// <summary>model-config.json dosyasını okur ve güvenli biçimde yazar.</summary>
internal sealed class ConfigurationStore(string directory)
{
    public const string FileName = "model-config.json";
    public const int MaxBytes = 64 * 1024;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
    };

    /// <summary>Season 01'in ortak kayıt dizini.</summary>
    public static string DefaultDirectory => UserDirectory("Season01");

    /// <summary>Yalnız aktarım için okunan eski EP01 dizini; buraya yazılmaz, buradan silinmez.</summary>
    public static string LegacyDirectory => UserDirectory("EP01");

    private static string UserDirectory(string name) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Softbreak", "AI-Software-Team", name);

    /// <summary>Kayıt dosyasının mutlak yolu.</summary>
    public string FilePath { get; } = Path.GetFullPath(Path.Combine(directory, FileName));

    public bool Exists => File.Exists(FilePath);

    /// <exception cref="ConfigurationException">Okunamayan veya geçersiz dosya.</exception>
    public ModelConfiguration Load() => Read(FilePath);

    /// <summary>
    /// Aynı dizindeki geçici dosyaya yazar, doğrular ve hedefe taşır. Üzerine yazarken önceki dosyanın
    /// kopyası saklanır; herhangi bir adım başarısız olursa hedef değişmez.
    /// </summary>
    /// <param name="overwrite">Kullanıcı mevcut dosyanın üzerine yazılmasını onayladıysa true.</param>
    /// <returns>Önceki dosyanın yedek yolu; önceki dosya yoksa null.</returns>
    /// <exception cref="ConfigurationException">Geçersiz yapılandırma, onaysız üzerine yazma veya yazma hatası.</exception>
    public string? Save(ModelConfiguration configuration, bool overwrite)
    {
        if (configuration.SchemaVersion != ModelConfiguration.CurrentSchemaVersion)
        {
            throw new ConfigurationException("Yapılandırma kaydedilmedi: eski şema yazılmaz.");
        }

        if (configuration.Validate() is { } invalid)
        {
            throw new ConfigurationException($"Yapılandırma kaydedilmedi: {invalid}");
        }

        string folder = Path.GetDirectoryName(FilePath)!;
        string temporary = $"{FilePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(folder);
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, configuration, Options);
                stream.Flush(flushToDisk: true);
            }

            Read(temporary); // Hedefe dokunmadan önce yazılan dosya doğrulanır.

            string? backup = null;
            if (File.Exists(FilePath))
            {
                if (!overwrite)
                {
                    throw new ConfigurationException("Kayıt dosyası zaten var; üzerine yazma onaylanmadı.");
                }

                backup = Path.Combine(
                    folder, $"model-config.{DateTime.UtcNow:yyyyMMdd'T'HHmmssfff'Z'}.{Guid.NewGuid():N}.bak.json");
                File.Copy(FilePath, backup, overwrite: false);
            }

            File.Move(temporary, FilePath, overwrite: backup is not null);
            return backup;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ConfigurationException("Dosya yazılamadı. Mevcut kayıt değiştirilmedi.");
        }
        finally
        {
            DeleteTemporary(temporary);
        }
    }

    /// <summary>JSON metnini sürüm, alan ve değer denetiminden geçirir.</summary>
    /// <exception cref="ConfigurationException">Bozuk, eksik, yinelenen, bilinmeyen veya geçersiz içerik.</exception>
    public static ModelConfiguration Parse(ReadOnlyMemory<byte> json)
    {
        if (json.Span.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            json = json[3..];
        }

        try
        {
            using (var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowDuplicateProperties = false }))
            {
                // Sürüm, alan denetiminden önce bakılır: yeni şema "bilinmeyen alan" diye bildirilmesin.
                if (document.RootElement.ValueKind != JsonValueKind.Object
                    || !document.RootElement.TryGetProperty("schemaVersion", out JsonElement version)
                    || version.ValueKind != JsonValueKind.Number
                    || !version.TryGetInt32(out int number))
                {
                    throw new ConfigurationException("Kayıt dosyasında geçerli schemaVersion yok.");
                }

                if (number is not (ModelConfiguration.CurrentSchemaVersion or ModelConfiguration.TokenLimitSchemaVersion
                    or ModelConfiguration.LegacySchemaVersion))
                {
                    throw new ConfigurationException($"Desteklenmeyen schemaVersion: {number}.");
                }
            }

            ModelConfiguration configuration = JsonSerializer.Deserialize<ModelConfiguration>(json.Span, Options)
                ?? throw new ConfigurationException("Kayıt dosyası boş.");
            return configuration.Validate() is { } invalid
                ? throw new ConfigurationException($"Kayıt dosyasında geçersiz değer: {invalid}")
                : configuration;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            throw new ConfigurationException(
                "Kayıt dosyası geçerli değil: bozuk JSON veya eksik, yinelenen ya da bilinmeyen alan.");
        }
    }

    private static ModelConfiguration Read(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var buffer = new byte[MaxBytes + 1];
            int length = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            return length > MaxBytes
                ? throw new ConfigurationException("Kayıt dosyası beklenenden büyük.")
                : Parse(buffer.AsMemory(0, length));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ConfigurationException("Kayıt dosyası okunamadı.");
        }
    }

    private static void DeleteTemporary(string path)
    {
        try
        {
            File.Delete(path); // Yalnız bu çağrının oluşturduğu dosya.
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Geçici dosya kalabilir; hedef dosyayı etkilemez.
        }
    }
}
