using System.Text;
using System.Text.Json.Nodes;
using EP02.Infrastructure.Adapters.Outbound.Configuration;
using EP02.Tests.TestDoubles;

namespace EP02.Tests.Infrastructure;

/// <summary>
/// Ayar okuyucusunun doğrulama kurallarını geçici klasörlerde sınar. Model örnekleri EP01'in gerçek
/// sınıflarıyla, uydurma bir katalogdan üretilmiştir. Üstel yazımlı katalog fiyatı Temel ile aynı dosyayı
/// ürettiği için ayrı örneği yoktur; planlayıcı testinde sınanır.
/// </summary>
public sealed class SeasonSettingsReaderTests
{
    private const string ModelFile = "model-config.json";
    private const string PolicyFile = "execution-policy.json";

    private const string Temel = """
        {
          "schemaVersion": 3,
          "modelId": "m/x",
          "modelName": "Model X",
          "provider": "Saglayici",
          "providerSlug": "saglayici",
          "precision": "fp8",
          "endpoint": "saglayici/fp8",
          "allowFallbacks": false,
          "requireParameters": true,
          "pricing": {
            "currency": "USD",
            "unit": "perMillionTokens",
            "input": 0.075,
            "output": 0.3,
            "catalogRetrievedAtUtc": "2026-12-30T00:00:00+00:00",
            "isConditional": false
          },
          "approvedAtUtc": "2026-12-30T00:00:00+00:00",
          "maxOutputTokens": 8192,
          "reasoningMode": "disabled"
        }
        """;

    private const string VarsayilanMuhakeme = """
        {
          "schemaVersion": 3,
          "modelId": "m/x",
          "modelName": "Model X",
          "provider": "Saglayici",
          "providerSlug": "saglayici",
          "precision": "fp8",
          "endpoint": "saglayici/fp8",
          "allowFallbacks": false,
          "requireParameters": true,
          "pricing": {
            "currency": "USD",
            "unit": "perMillionTokens",
            "input": 0.075,
            "output": 0.3,
            "catalogRetrievedAtUtc": "2026-12-30T00:00:00+00:00",
            "isConditional": false
          },
          "approvedAtUtc": "2026-12-30T00:00:00+00:00",
          "maxOutputTokens": 8192,
          "reasoningMode": "providerDefault"
        }
        """;

    private const string PrecisionBilinmiyor = """
        {
          "schemaVersion": 3,
          "modelId": "m/x",
          "modelName": "Model X",
          "provider": "Saglayici",
          "providerSlug": "saglayici",
          "precision": null,
          "endpoint": "saglayici/fp8",
          "allowFallbacks": false,
          "requireParameters": true,
          "pricing": {
            "currency": "USD",
            "unit": "perMillionTokens",
            "input": 0.075,
            "output": 0.3,
            "catalogRetrievedAtUtc": "2026-12-30T00:00:00+00:00",
            "isConditional": false
          },
          "approvedAtUtc": "2026-12-30T00:00:00+00:00",
          "maxOutputTokens": 8192,
          "reasoningMode": "disabled"
        }
        """;

    private const string FiyatSifir = """
        {
          "schemaVersion": 3,
          "modelId": "m/x",
          "modelName": "Model X",
          "provider": "Saglayici",
          "providerSlug": "saglayici",
          "precision": "fp8",
          "endpoint": "saglayici/fp8",
          "allowFallbacks": false,
          "requireParameters": true,
          "pricing": {
            "currency": "USD",
            "unit": "perMillionTokens",
            "input": 0,
            "output": 0,
            "catalogRetrievedAtUtc": "2026-12-30T00:00:00+00:00",
            "isConditional": false
          },
          "approvedAtUtc": "2026-12-30T00:00:00+00:00",
          "maxOutputTokens": 8192,
          "reasoningMode": "disabled"
        }
        """;

    private const string FiyatCokBasamakli = """
        {
          "schemaVersion": 3,
          "modelId": "m/x",
          "modelName": "Model X",
          "provider": "Saglayici",
          "providerSlug": "saglayici",
          "precision": "fp8",
          "endpoint": "saglayici/fp8",
          "allowFallbacks": false,
          "requireParameters": true,
          "pricing": {
            "currency": "USD",
            "unit": "perMillionTokens",
            "input": 0.123456789,
            "output": 1.999999999,
            "catalogRetrievedAtUtc": "2026-12-30T00:00:00+00:00",
            "isConditional": false
          },
          "approvedAtUtc": "2026-12-30T00:00:00+00:00",
          "maxOutputTokens": 8192,
          "reasoningMode": "disabled"
        }
        """;

    /// <summary>Pozitif: EP01'in ürettiği her model dosyası okunur; şema 1 politikada girdi sınırı yoktur.</summary>
    [Theory]
    [InlineData(Temel)]
    [InlineData(VarsayilanMuhakeme)]
    [InlineData(PrecisionBilinmiyor)]
    [InlineData(FiyatSifir)]
    [InlineData(FiyatCokBasamakli)]
    public void Ep01_uretimi_dosya_okunur(string model)
    {
        SeasonSettings settings = Accept(model, SettingsDirectory.Policy);

        Assert.Equal("m/x", settings.Model.ModelId);
        Assert.Null(settings.Policy.MaxInputTokens);
    }

    /// <summary>Pozitif: EP01'in sunduğu bütün bütçe, çağrı ve süre birleşimleri okunur.</summary>
    [Fact]
    public void Butun_politika_secenekleri_okunur()
    {
        foreach (string budget in new[] { "0.01", "0.10", "0.50", "1.00" })
        {
            foreach (int calls in new[] { 3, 10, 20, 100 })
            {
                foreach (int timeout in new[] { 60, 120, 300 })
                {
                    Accept(Temel, $$"""
                        {"schemaVersion":1,"budgetUsd":{{budget}},"maxCalls":{{calls}},
                         "timeoutSeconds":{{timeout}},"retryCount":0,"requireHumanApproval":true}
                        """);
                }
            }
        }
    }

    /// <summary>Pozitif: şema 2 politikasındaki dört girdi sınırı okunur.</summary>
    [Theory]
    [InlineData(4000)]
    [InlineData(8000)]
    [InlineData(16000)]
    [InlineData(32000)]
    public void Sema_2_girdi_siniri_okunur(int limit) =>
        Assert.Equal(limit, Accept(Temel, PolicyV2(limit)).Policy.MaxInputTokens);

    /// <summary>Pozitif: BOM'lu dosya EP01 gibi kabul edilir.</summary>
    [Fact]
    public void Bom_kabul_edilir()
    {
        using SettingsDirectory directory = new();
        File.WriteAllText(Path.Combine(directory.Path, ModelFile), Temel, new UTF8Encoding(true));

        Assert.NotNull(new SeasonSettingsReader(directory.Path).Read().Settings);
    }

    /// <summary>Negatif: her model kuralı ihlalinde dosya ve alan adı bildirilir.</summary>
    [Theory]
    [InlineData("modelId", "\"x\"")]
    [InlineData("modelId", "\"a/b c\"")]
    [InlineData("modelName", "\"\"")]
    [InlineData("modelName", "\"a\\u0007b\"")]
    [InlineData("provider", "\"  \"")]
    [InlineData("provider", "\"a\\u202eb\"")]
    [InlineData("provider", "\"a\\u2028b\"")]
    [InlineData("providerSlug", "\"\"")]
    [InlineData("endpoint", "\"baska/fp8\"")]
    [InlineData("endpoint", "\"saglayici/fp 8\"")]
    [InlineData("precision", "\"abc\"")]
    [InlineData("precision", "\"FP8\"")]
    [InlineData("allowFallbacks", "true")]
    [InlineData("requireParameters", "false")]
    [InlineData("maxOutputTokens", "0")]
    [InlineData("maxOutputTokens", "1000001")]
    [InlineData("maxOutputTokens", "null")]
    [InlineData("reasoningMode", "\"off\"")]
    [InlineData("reasoningMode", "null")]
    [InlineData("pricing", "null")]
    [InlineData("pricing.currency", "\"EUR\"")]
    [InlineData("pricing.unit", "\"perToken\"")]
    [InlineData("pricing.input", "-1")]
    [InlineData("pricing.input", "1000000001")]
    [InlineData("pricing.input", "null")]
    [InlineData("pricing.output", "-1")]
    [InlineData("pricing.output", "1000000001")]
    [InlineData("pricing.catalogRetrievedAtUtc", "\"2026-12-30T00:00:00+03:00\"")]
    [InlineData("pricing.catalogRetrievedAtUtc", "\"1999-01-01T00:00:00+00:00\"")]
    [InlineData("approvedAtUtc", "\"2026-12-30T00:00:00+03:00\"")]
    public void Gecersiz_model_alani_reddedilir(string field, string value) =>
        Assert.Contains($"{ModelFile}: {field} geçersiz.", Reject(Set(Temel, field, value), SettingsDirectory.Policy));

    /// <summary>Negatif: onaylı seçenek dışındaki politika değerleri reddedilir.</summary>
    [Theory]
    [InlineData("budgetUsd", "0.02")]
    [InlineData("budgetUsd", "999")]
    [InlineData("maxCalls", "4")]
    [InlineData("maxCalls", "100000")]
    [InlineData("timeoutSeconds", "61")]
    [InlineData("timeoutSeconds", "86400")]
    [InlineData("retryCount", "1")]
    [InlineData("requireHumanApproval", "false")]
    public void Gecersiz_politika_alani_reddedilir(string field, string value) =>
        Assert.Contains($"{PolicyFile}: {field} geçersiz.", Reject(Temel, Set(SettingsDirectory.Policy, field, value)));

    /// <summary>Negatif: şema 1'de girdi sınırı yasaktır; şema 2'de onaylı değer zorunludur.</summary>
    [Fact]
    public void Girdi_siniri_surume_gore_denetlenir()
    {
        string expected = $"{PolicyFile}: maxInputTokens geçersiz.";

        Assert.Contains(expected, Reject(Temel, Set(SettingsDirectory.Policy, "maxInputTokens", "4000")));
        Assert.Contains(expected, Reject(Temel, Set(SettingsDirectory.Policy, "maxInputTokens", "null")));
        Assert.Contains(expected, Reject(Temel, PolicyV2(5000)));
        Assert.Contains(expected, Reject(Temel, Set(SettingsDirectory.Policy, "schemaVersion", "2")));
    }

    /// <summary>F01: doğrudan oluşturulan politikada da şema 1 girdi sınırı taşıyamaz.</summary>
    [Theory]
    [InlineData(1, null, null)]
    [InlineData(1, 4000, "maxInputTokens")]
    [InlineData(1, 5000, "maxInputTokens")]
    [InlineData(2, 4000, null)]
    [InlineData(2, null, "maxInputTokens")]
    public void Politika_nesnesi_surum_kuralini_uygular(int version, int? limit, string? expected) =>
        Assert.Equal(expected, new SeasonPolicy(version, 0.01m, 3, 120, 0, true, limit).Validate());

    /// <summary>Negatif: desteklenmeyen sürüm, alan hatasından önce bildirilir.</summary>
    [Theory]
    [InlineData(ModelFile, "2")]
    [InlineData(ModelFile, "4")]
    [InlineData(PolicyFile, "3")]
    public void Desteklenmeyen_surum_reddedilir(string file, string version)
    {
        string model = file == ModelFile ? Set(Temel, "schemaVersion", version) : Temel;
        string policy = file == PolicyFile
            ? Set(SettingsDirectory.Policy, "schemaVersion", version)
            : SettingsDirectory.Policy;

        Assert.Contains($"{file}: desteklenmeyen schemaVersion.", Reject(model, policy));
    }

    /// <summary>Negatif: her zorunlu alanın eksikliği ve null değeri reddedilir.</summary>
    [Fact]
    public void Eksik_veya_null_alan_reddedilir()
    {
        foreach ((string file, string json) in new[] { (ModelFile, Temel), (PolicyFile, PolicyV2(4000)) })
        {
            JsonObject root = JsonNode.Parse(json)!.AsObject();
            List<string> fields = [.. root.Select(p => p.Key)];

            if (root["pricing"] is JsonObject pricing)
            {
                fields.AddRange(pricing.Select(p => "pricing." + p.Key));
            }

            foreach (string field in fields)
            {
                string removed = Remove(json, field);
                string nulled = Set(json, field, "null");
                Assert.Contains(file, Reject(file == ModelFile ? removed : Temel, file == PolicyFile ? removed : SettingsDirectory.Policy));

                // precision bilinmiyorsa EP01 null yazar; bu geçerlidir.
                if (field != "precision")
                {
                    Assert.Contains(file, Reject(file == ModelFile ? nulled : Temel, file == PolicyFile ? nulled : SettingsDirectory.Policy));
                }
            }
        }
    }

    /// <summary>Negatif: zorunlu alandaki null, değer denetimine ulaşmadan okuma aşamasında durur.</summary>
    [Theory]
    [InlineData("modelName")]
    [InlineData("pricing.currency")]
    public void Null_okuma_asamasinda_reddedilir(string field) =>
        Assert.Contains("bozuk JSON", Reject(Set(Temel, field, "null"), SettingsDirectory.Policy));

    /// <summary>Negatif: yinelenen, bilinmeyen, yanlış harfli alan ve bozuk yapı reddedilir.</summary>
    [Theory]
    [InlineData("\"modelId\": \"m/x\",", "\"modelId\": \"m/x\", \"modelId\": \"m/x\",")]
    [InlineData("\"input\": 0.075,", "\"input\": 500, \"input\": 0.075,")]
    [InlineData("\"modelId\": \"m/x\",", "\"modelId\": \"m/x\", \"extra\": 1,")]
    [InlineData("\"input\": 0.075,", "\"input\": 0.075, \"extra\": 1,")]
    [InlineData("\"modelId\"", "\"ModelId\"")]
    [InlineData("\"schemaVersion\": 3", "\"SchemaVersion\": 3")]
    [InlineData("\"reasoningMode\": \"disabled\"", "\"reasoningMode\": \"disabled\" x")]
    public void Yapisal_hata_reddedilir(string oldText, string newText)
    {
        string model = Temel.Replace(oldText, newText);
        Assert.NotEqual(Temel, model);

        Assert.Contains(ModelFile, Reject(model, SettingsDirectory.Policy));
    }

    /// <summary>Negatif: yinelenen bütçe alanı son değerle kabul edilmez.</summary>
    [Fact]
    public void Yinelenen_butce_reddedilir() =>
        Assert.Contains(PolicyFile, Reject(
            Temel, SettingsDirectory.Policy.Replace("\"maxCalls\":3", "\"budgetUsd\":1.00,\"maxCalls\":3")));

    /// <summary>Negatif: nesne olmayan kök ve boş içerik reddedilir.</summary>
    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("")]
    [InlineData("{}")]
    public void Nesne_olmayan_kok_reddedilir(string content) =>
        Assert.Contains(ModelFile, Reject(content, SettingsDirectory.Policy));

    /// <summary>Sınır: 64 KB kabul edilir, bir bayt fazlası reddedilir.</summary>
    [Fact]
    public void Boyut_siniri_uygulanir()
    {
        string exact = Temel + new string(' ', 65536 - Encoding.UTF8.GetByteCount(Temel));

        Accept(exact, SettingsDirectory.Policy);
        Assert.Contains("64 KB", Reject(exact + " ", SettingsDirectory.Policy));
    }

    /// <summary>Sınır: metin uzunluğu, çıktı sınırı ve fiyatın uç değerleri.</summary>
    [Fact]
    public void Uc_degerler_kurala_uyar()
    {
        Accept(Set(Temel, "modelName", $"\"{new string('a', 200)}\""), SettingsDirectory.Policy);
        Assert.Contains("modelName", Reject(
            Set(Temel, "modelName", $"\"{new string('a', 201)}\""), SettingsDirectory.Policy));
        Accept(Set(Temel, "maxOutputTokens", "1"), SettingsDirectory.Policy);
        Accept(Set(Temel, "maxOutputTokens", "1000000"), SettingsDirectory.Policy);
        Accept(Set(Temel, "pricing.input", "0"), SettingsDirectory.Policy);
        Accept(Set(Temel, "pricing.input", "1000000000"), SettingsDirectory.Policy);
        Accept(Set(Temel, "pricing.output", "1000000000"), SettingsDirectory.Policy);
    }

    /// <summary>Güvenlik: hata mesajı dosyadaki değeri veya alan içeriğini taşımaz.</summary>
    [Fact]
    public void Mesaj_dosya_degeri_icermez()
    {
        string problem = Reject(Set(Temel, "modelName", "\"GIZLI\\u0007\""), SettingsDirectory.Policy);
        string structural = Reject(
            Temel.Replace("\"modelId\": \"m/x\",", "\"modelId\": \"m/x\", \"GIZLI\": 1,"), SettingsDirectory.Policy);

        Assert.DoesNotContain("GIZLI", problem);
        Assert.DoesNotContain("GIZLI", structural);
    }

    /// <summary>Güvenlik: kilitli veya eksik dosyada çökme olmaz ve dosyalar değişmez.</summary>
    [Fact]
    public void Kilitli_dosya_guvenle_reddedilir()
    {
        using SettingsDirectory directory = new();
        string path = Path.Combine(directory.Path, ModelFile);
        byte[] before = File.ReadAllBytes(path);

        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Null(new SeasonSettingsReader(directory.Path).Read().Settings);
        }

        Assert.NotNull(new SeasonSettingsReader(directory.Path).Read().Settings);
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal(2, Directory.GetFiles(directory.Path).Length);
    }

    /// <summary>Şema 2 politikası.</summary>
    private static string PolicyV2(int limit) =>
        Set(Set(SettingsDirectory.Policy, "schemaVersion", "2"), "maxInputTokens", limit.ToString());

    /// <summary>Alanı verilen JSON değeriyle yazar; alan "pricing.input" biçiminde olabilir.</summary>
    private static string Set(string json, string field, string value)
    {
        JsonObject root = JsonNode.Parse(json)!.AsObject();
        string[] path = field.Split('.');
        JsonObject parent = path.Length == 1 ? root : root[path[0]]!.AsObject();
        parent[path[^1]] = JsonNode.Parse(value);

        return root.ToJsonString();
    }

    /// <summary>Alanı kaldırır.</summary>
    private static string Remove(string json, string field)
    {
        JsonObject root = JsonNode.Parse(json)!.AsObject();
        string[] path = field.Split('.');
        JsonObject parent = path.Length == 1 ? root : root[path[0]]!.AsObject();
        parent.Remove(path[^1]);

        return root.ToJsonString();
    }

    /// <summary>Okumanın başarılı olduğunu doğrular.</summary>
    private static SeasonSettings Accept(string model, string policy)
    {
        using SettingsDirectory directory = new(model, policy);
        (SeasonSettings? settings, string? problem) = new SeasonSettingsReader(directory.Path).Read();

        Assert.True(settings is not null, problem);
        return settings;
    }

    /// <summary>Okumanın reddedildiğini doğrular ve nedeni döndürür.</summary>
    private static string Reject(string model, string policy)
    {
        using SettingsDirectory directory = new(model, policy);
        (SeasonSettings? settings, string? problem) = new SeasonSettingsReader(directory.Path).Read();

        Assert.True(settings is null, "Reddedilmeliydi: " + model + policy);
        return problem!;
    }
}
