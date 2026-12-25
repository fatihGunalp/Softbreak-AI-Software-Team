using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>execution-policy.json dosyasını <see cref="ConfigurationStore"/> ile aynı güvenlik kurallarıyla okur ve yazar.</summary>
internal sealed class ExecutionPolicyStore(string directory)
{
    public const string FileName = "execution-policy.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
    };

    /// <summary>Kayıt dosyasının mutlak yolu.</summary>
    public string FilePath { get; } = Path.GetFullPath(Path.Combine(directory, FileName));

    public bool Exists => File.Exists(FilePath);

    /// <exception cref="ConfigurationException">Okunamayan veya geçersiz dosya.</exception>
    public ExecutionPolicy Load() => Read(FilePath);

    /// <summary>
    /// Aynı dizindeki geçici dosyaya yazar, doğrular ve hedefe taşır. Üzerine yazarken önceki dosyanın
    /// kopyası saklanır; herhangi bir adım başarısız olursa hedef değişmez.
    /// </summary>
    /// <returns>Önceki dosyanın yedek yolu; önceki dosya yoksa null.</returns>
    /// <exception cref="ConfigurationException">Geçersiz politika, onaysız üzerine yazma veya yazma hatası.</exception>
    public string? Save(ExecutionPolicy policy, bool overwrite)
    {
        if (policy.Validate() is { } invalid)
        {
            throw new ConfigurationException($"Politika kaydedilmedi: {invalid}");
        }

        string folder = Path.GetDirectoryName(FilePath)!;
        string temporary = $"{FilePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(folder);
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, policy, Options);
                stream.Flush(flushToDisk: true);
            }

            Read(temporary); // Hedefe dokunmadan önce yazılan dosya doğrulanır.

            string? backup = null;
            if (File.Exists(FilePath))
            {
                if (!overwrite)
                {
                    throw new ConfigurationException("Politika dosyası zaten var; üzerine yazma onaylanmadı.");
                }

                backup = Path.Combine(
                    folder, $"execution-policy.{DateTime.UtcNow:yyyyMMdd'T'HHmmssfff'Z'}.{Guid.NewGuid():N}.bak.json");
                File.Copy(FilePath, backup, overwrite: false);
            }

            File.Move(temporary, FilePath, overwrite: backup is not null);
            return backup;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ConfigurationException("Dosya yazılamadı. Mevcut politika değiştirilmedi.");
        }
        finally
        {
            try
            {
                File.Delete(temporary); // Yalnız bu çağrının oluşturduğu dosya.
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Geçici dosya kalabilir; hedef dosyayı etkilemez.
            }
        }
    }

    /// <exception cref="ConfigurationException">Bozuk, eksik, yinelenen, bilinmeyen veya geçersiz içerik.</exception>
    public static ExecutionPolicy Parse(ReadOnlyMemory<byte> json)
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
                    throw new ConfigurationException("Politika dosyasında geçerli schemaVersion yok.");
                }

                if (number != ExecutionPolicy.CurrentSchemaVersion)
                {
                    throw new ConfigurationException($"Desteklenmeyen schemaVersion: {number}.");
                }
            }

            ExecutionPolicy policy = JsonSerializer.Deserialize<ExecutionPolicy>(json.Span, Options)
                ?? throw new ConfigurationException("Politika dosyası boş.");
            return policy.Validate() is { } invalid
                ? throw new ConfigurationException($"Politika dosyasında geçersiz değer: {invalid}")
                : policy;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            throw new ConfigurationException(
                "Politika dosyası geçerli değil: bozuk JSON veya eksik, yinelenen ya da bilinmeyen alan.");
        }
    }

    private static ExecutionPolicy Read(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var buffer = new byte[ConfigurationStore.MaxBytes + 1];
            int length = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            return length > ConfigurationStore.MaxBytes
                ? throw new ConfigurationException("Politika dosyası beklenenden büyük.")
                : Parse(buffer.AsMemory(0, length));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ConfigurationException("Politika dosyası okunamadı.");
        }
    }
}
