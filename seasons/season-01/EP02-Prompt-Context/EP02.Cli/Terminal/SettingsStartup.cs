using System.Globalization;
using EP02.Infrastructure.Adapters.Outbound.Configuration;
using Spectre.Console;

namespace EP02.Cli.Terminal;

/// <summary>
/// Açılışta ayar klasörünü denetler; gerekirse insan onayıyla geri yükler veya aktarır.
/// </summary>
public sealed class SettingsStartup(IAnsiConsole console, IAnsiConsoleInput input)
{
    private const string Demo = " Canlı plan kurulmadı; DEMO sürüyor.";

    /// <summary>
    /// "--config-dir &lt;klasör&gt;" argümanını çözer. Klasör verilirse aktarım kapalıdır.
    /// </summary>
    public static (string Directory, bool AllowImport, string? Problem) Resolve(
        string[] args, string defaultDirectory, IReadOnlyList<string> protectedDirectories)
    {
        if (args.Length == 0)
        {
            return (defaultDirectory, true, null);
        }

        if (args is not ["--config-dir", var value] || string.IsNullOrWhiteSpace(value))
        {
            return (defaultDirectory, false, "Geçersiz argüman. Kullanım: --config-dir <klasör>");
        }

        return SettingsStore.Refusal(value, protectedDirectories) is { } refusal
            ? (defaultDirectory, false, refusal)
            : (Path.GetFullPath(value), false, null);
    }

    /// <summary>
    /// Gösterilecek uyarıyı döndürür; yoksa null. Yönlendirilmiş modda soru sorulmaz ve yazılmaz.
    /// </summary>
    public async Task<string?> RunAsync(
        string directory,
        string? importDirectory,
        SettingsStore store,
        bool interactive,
        CancellationToken cancellationToken = default)
    {
        (SeasonSettings? saved, string? problem) = new SeasonSettingsReader(directory).Read();

        if (saved is not null)
        {
            return null;
        }

        try
        {
            if (HasSettingsOrBackups(directory))
            {
                return await RestoreAsync(store, problem!, interactive, cancellationToken);
            }

            if (Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any())
            {
                return $"Ayar klasöründe ayar yok ama başka dosya var; aktarım yapılmadı: {directory}";
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return "Ayar klasörü okunamadı." + Demo;
        }

        return importDirectory is null || !HasSettingsOrBackups(importDirectory)
            ? null
            : await ImportAsync(directory, importDirectory, store, interactive, cancellationToken);
    }

    /// <summary>Klasörde ayar dosyası veya yedeği var mı.</summary>
    private static bool HasSettingsOrBackups(string directory) =>
        File.Exists(Path.Combine(directory, SeasonSettingsReader.ModelFile))
        || File.Exists(Path.Combine(directory, SeasonSettingsReader.PolicyFile))
        || (Directory.Exists(directory)
            && (Directory.EnumerateFiles(directory, "model-config.*.bak.json").Any()
                || Directory.EnumerateFiles(directory, "execution-policy.*.bak.json").Any()));

    /// <summary>Geri yükleme adaylarını gösterir ve onaylanırsa uygular.</summary>
    private async Task<string> RestoreAsync(
        SettingsStore store, string problem, bool interactive, CancellationToken cancellationToken)
    {
        (RestorePlan? plan, string? refusal) = store.FindRestore();

        if (plan is null)
        {
            return (refusal ?? problem) + Demo;
        }

        if (!interactive)
        {
            return $"{problem} Geri yükleme etkileşimli terminal ister.{Demo}";
        }

        Show(
            "Ayar geri yükleme",
            plan.Settings,
            $"Neden            : {problem}",
            $"Model kaynağı    : {plan.ModelBackup ?? "mevcut dosya (değişmez)"}",
            $"Politika kaynağı : {plan.PolicyBackup ?? "mevcut dosya (değişmez)"}");

        if (!await ConfirmAsync("Geri yüklensin mi? (e/H) ", cancellationToken))
        {
            return "Geri yükleme yapılmadı." + Demo;
        }

        return store.Restore(plan) is { } failure ? failure + Demo : "Ayarlar yedekten geri yüklendi.";
    }

    /// <summary>
    /// EP01 ayarını bir kez okur, kaydedilecek nesneyi gösterir ve yalnız onu yazar.
    /// </summary>
    private async Task<string> ImportAsync(
        string directory,
        string importDirectory,
        SettingsStore store,
        bool interactive,
        CancellationToken cancellationToken)
    {
        SeasonSettingsReader source = new(importDirectory);
        var model = source.ReadModel();
        var policy = source.ReadPolicy();

        if (model.Value is null || policy.Value is null)
        {
            return $"EP01 ayarı aktarılamadı. {model.Problem ?? policy.Problem}{Demo}";
        }

        if (!interactive)
        {
            return "Kayıtlı ayar yok; aktarım etkileşimli terminal ister.";
        }

        SeasonSettings approved = new(model.Value, policy.Value.ToCurrent());
        Show("EP01 ayarlarını aktarma", approved, $"Hedef klasör     : {directory}");

        if (!await ConfirmAsync("Aktarılsın mı? (e/H) ", cancellationToken))
        {
            return "Aktarım yapılmadı.";
        }

        if (source.ReadModel().Hash != model.Hash || source.ReadPolicy().Hash != policy.Hash)
        {
            return "Kaynak ayar onay sırasında değişti; aktarım yapılmadı.";
        }

        return store.Create(approved) is { } failure ? failure + Demo : "EP01 ayarları aktarıldı.";
    }

    /// <summary>Aktarılacak veya geri yüklenecek ayarın bütün alanlarını yazar.</summary>
    private void Show(string title, SeasonSettings settings, params string[] details)
    {
        (SeasonModel model, SeasonPolicy policy) = settings;
        string[] rows =
        [
            title,
            .. details,
            .. DescribeModel(model),
            .. DescribePolicy(policy),
            $"Şema             : model {model.SchemaVersion}, politika {policy.SchemaVersion}",
        ];

        foreach (string row in rows)
        {
            console.Write(new Text(SafeText.Clean(row) + "\n", new Style(TerminalTheme.Text)));
        }
    }

    /// <summary>Doğrulanmış model ayarının gösterim satırları; sıra ve sayı sabittir.</summary>
    public static IReadOnlyList<string> DescribeModel(SeasonModel model)
    {
        SeasonPricing pricing = model.Pricing!;
        CultureInfo invariant = CultureInfo.InvariantCulture;

        return
        [
            $"Model            : {model.ModelId} ({model.ModelName})",
            $"Sağlayıcı        : {model.Provider} ({model.ProviderSlug})",
            $"Endpoint         : {model.Endpoint}",
            $"Precision        : {model.Precision ?? "bilinmiyor"}",
            $"Yedek sağlayıcı  : {(model.AllowFallbacks ? "açık" : "kapalı")}",
            $"Parametre şartı  : {(model.RequireParameters ? "zorunlu" : "serbest")}",
            $"Çıktı sınırı     : {model.MaxOutputTokens?.ToString(invariant)}",
            $"Muhakeme         : {model.ReasoningMode}",
            string.Create(invariant,
                $"Fiyat            : girdi {pricing.Input} / çıktı {pricing.Output} {pricing.Currency} ({pricing.Unit})"),
            $"Koşullu fiyat    : {(pricing.IsConditional ? "evet" : "hayır")}",
            string.Create(invariant, $"Katalog zamanı   : {pricing.CatalogRetrievedAtUtc:u}"),
            string.Create(invariant, $"Onay zamanı      : {model.ApprovedAtUtc:u}"),
        ];
    }

    /// <summary>Doğrulanmış çalışma politikasının gösterim satırları; sıra ve sayı sabittir.</summary>
    public static IReadOnlyList<string> DescribePolicy(SeasonPolicy policy) =>
    [
        string.Create(CultureInfo.InvariantCulture, $"Bütçe            : {policy.BudgetUsd} USD"),
        $"Çağrı sınırı     : {policy.MaxCalls}",
        $"Bekleme süresi   : {policy.TimeoutSeconds} sn",
        $"Yeniden deneme   : {policy.RetryCount}",
        $"İnsan onayı      : {(policy.RequireHumanApproval ? "zorunlu" : "yok")}",
        $"Girdi sınırı     : {policy.MaxInputTokens ?? SeasonPolicy.DefaultMaxInputTokens} "
            + "(tahmini, UTF-8 bayt; gerçek token değil)",
    ];

    /// <summary>Yalnız "e" onaydır; önceden basılmış tuşlar sayılmaz.</summary>
    private async Task<bool> ConfirmAsync(string question, CancellationToken cancellationToken)
    {
        console.Write(new Text(question, new Style(TerminalTheme.Warning)));

        while (input.IsKeyAvailable())
        {
            input.ReadKey(true);
        }

        ConsoleKeyInfo? answer = await input.ReadKeyAsync(true, cancellationToken);
        console.WriteLine();

        return answer?.KeyChar is 'e' or 'E';
    }
}
