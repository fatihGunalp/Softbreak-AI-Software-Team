namespace EP02.Tests.TestDoubles;

/// <summary>
/// Geçici klasörde EP01 biçiminde ayar dosyaları oluşturur; kullanıcının gerçek ayarlarına dokunmaz.
/// </summary>
internal sealed class SettingsDirectory : IDisposable
{
    /// <summary>EP01'in gerçek sınıflarıyla, uydurma katalogdan üretilen model dosyası.</summary>
    public const string Model = """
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

    public const string Policy = """
        {"schemaVersion":1,"budgetUsd":0.01,"maxCalls":3,"timeoutSeconds":120,
         "retryCount":0,"requireHumanApproval":true}
        """;

    public string Path { get; } = Directory.CreateTempSubdirectory("ep02-test-").FullName;

    /// <summary>Verilen içeriklerle iki dosyayı yazar.</summary>
    public SettingsDirectory(string? model = Model, string? policy = Policy)
    {
        Write("model-config.json", model);
        Write("execution-policy.json", policy);
    }

    /// <summary>Geçici klasörü kaldırır.</summary>
    public void Dispose() => Directory.Delete(Path, recursive: true);

    /// <summary>İçerik verildiyse dosyayı yazar.</summary>
    private void Write(string name, string? content)
    {
        if (content is not null)
        {
            File.WriteAllText(System.IO.Path.Combine(Path, name), content);
        }
    }
}
