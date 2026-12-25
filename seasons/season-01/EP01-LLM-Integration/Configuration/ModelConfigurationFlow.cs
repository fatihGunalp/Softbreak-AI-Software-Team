using System.Globalization;
using Spectre.Console;
using Spectre.Console.Rendering;

/// <summary>Model, sağlayıcı, precision, endpoint ve onay akışını yönetir.</summary>
internal sealed class ModelConfigurationFlow(
    IAnsiConsole console, bool plain, HttpClient http, ConfigurationStore store, CancellationToken cancellationToken,
    ConfigurationStore? legacy = null)
{
    private const int DefaultOutputTokens = 8192;

    private static readonly (int Tokens, string Purpose)[] OutputOptions =
    [
        (1024, "Kısa cevaplar"), (2048, "Temel görevler"), (4096, "Standart"),
        (DefaultOutputTokens, "Karmaşık görevler"), (16384, "Uzun üretimler"),
    ];

    // Önceki seçim, token listesinde işaretli gelir.
    private int? chosenTokens;
    private string? chosenReasoning;

    public async Task<ConfigurationFlowResult> RunAsync(IReadOnlyList<CatalogModel> models)
    {
        // Seçimler onaya kadar bellekte tutulur. Sağlayıcı seçimi modele bağlıdır: model yeniden seçilince sıfırlanır.
        CatalogModel? model = null;
        if (store.Exists)
        {
            (ConfigurationFlowResult? result, CatalogModel? preselected) = await UseSavedAsync(models);
            if (result is not null)
            {
                return result;
            }

            model = preselected;
        }
        else if (legacy is { Exists: true })
        {
            (ConfigurationFlowResult? result, CatalogModel? preselected) = await ImportAsync(models, legacy);
            if (result is not null)
            {
                return result;
            }

            model = preselected;
        }
        else if (await ChooseFirstLaunchAsync() is { } exit)
        {
            return exit;
        }

        return await SelectAsync(models, model, null);
    }

    /// <summary>
    /// Sohbetten yapılandırma değiştirme: açılış menüsü gösterilmez, mevcut model işaretli gelir. Ready dışındaki
    /// sonuçta kayıt değişmemiştir.
    /// </summary>
    public Task<ConfigurationFlowResult> ChangeAsync(IReadOnlyList<CatalogModel> models, ModelConfiguration current)
    {
        chosenTokens = current.MaxOutputTokens;
        chosenReasoning = current.ReasoningMode;
        return SelectAsync(models, models.FirstOrDefault(item => item.Id == current.ModelId), "Esc temizle/geri");
    }

    private async Task<ConfigurationFlowResult> SelectAsync(
        IReadOnlyList<CatalogModel> models, CatalogModel? model, string? escape)
    {
        while (true)
        {
            CatalogModel? picked = await ListPicker.SelectModelAsync(console, models, model, cancellationToken, escape);
            if (picked is null)
            {
                TerminalUi.ShowWarning(console, "Model seçilmedi.");
                return ConfigurationFlowResult.Cancelled();
            }

            model = picked;

            IReadOnlyList<ProviderGroup>? providers = null;
            IReadOnlyList<ProviderEndpoint> endpoints = [];
            DateTimeOffset retrievedAt = default;
            while (providers is null)
            {
                string problem;
                try
                {
                    IReadOnlyList<ProviderEndpoint> found = await TerminalUi.WithStatusAsync(
                        console, plain, "Sağlayıcılar alınıyor...",
                        () => OpenRouterCatalog.GetEndpointsAsync(http, model.Id, cancellationToken));
                    if (found.Count > 0)
                    {
                        (endpoints, retrievedAt) = (found, DateTimeOffset.UtcNow);
                        providers = OpenRouterCatalog.GroupByProvider(found);
                        continue;
                    }

                    problem = "Bu model için sağlayıcı uç noktası bulunamadı.";
                }
                catch (CatalogException exception)
                {
                    problem = exception.Message;
                }

                RecoveryChoice choice = await TerminalUi.AskRecoveryAsync(console, model, problem, cancellationToken);
                if (choice == RecoveryChoice.Exit)
                {
                    return ConfigurationFlowResult.Failed();
                }

                if (choice == RecoveryChoice.Back)
                {
                    break;
                }
            }

            ProviderGroup? provider = null;
            while (providers is not null)
            {
                provider = await ListPicker.SelectProviderAsync(
                    console, TerminalUi.Context(model), providers, provider, cancellationToken);
                if (provider is null)
                {
                    break; // Model seçimine dönülür.
                }

                // Precision ve endpoint seçimleri bu çağrıya aittir; sağlayıcı değişince sıfırlanır.
                SelectionResult result = await ChooseEndpointAsync(model, provider, new CatalogSnapshot(models, endpoints, retrievedAt));
                if (result.Action == SelectionAction.Saved)
                {
                    return ConfigurationFlowResult.Ready(result.Configuration!, result.Notices);
                }

                if (result.Action == SelectionAction.Cancelled)
                {
                    return ConfigurationFlowResult.Cancelled();
                }

                if (result.Action == SelectionAction.ChangeModel)
                {
                    break;
                }
            }
        }
    }

    // Kayıt yokken açılış logosu silinmeden beklenir; Enter model seçimine geçer. null: devam et.
    private async Task<ConfigurationFlowResult?> ChooseFirstLaunchAsync()
    {
        int choice = await ListPicker.MenuAsync(
            console,
            new Rows(new Text(" "), new Text("Kayıtlı yapılandırma bulunamadı.", new Style(TerminalUi.Muted))),
            ["Yeni yapılandırma oluştur", "Çıkış"], 1, cancellationToken, newScreen: false);
        return choice == 0 ? null : ConfigurationFlowResult.Cancelled();
    }

    // Sağlayıcı içinde Precision → Endpoint seçimi. Tek seçenek varsa liste açılmaz.
    private async Task<SelectionResult> ChooseEndpointAsync(CatalogModel model, ProviderGroup provider, CatalogSnapshot catalog)
    {
        IReadOnlyList<PrecisionOption> options = OpenRouterCatalog.PrecisionOptions(provider);
        PrecisionOption? precision = null;
        while (true)
        {
            precision = options.Count == 1
                ? options[0]
                : await ListPicker.SelectPrecisionAsync(
                    console, TerminalUi.Context(model, provider), options, precision, cancellationToken);
            if (precision is null)
            {
                return new SelectionResult(SelectionAction.ChangeProvider);
            }

            // Tek precision'da liste açılmadığı için bildirim ve rehber sonraki ekranlarda gösterilir.
            bool auto = options.Count == 1;
            IRenderable? guide = auto ? TerminalUi.PrecisionGuide(precision.Quantization, console.Profile.Width) : null;
            IRenderable? notice = auto ? TerminalUi.AutoPrecisionNotice(precision.Quantization) : null;

            ProviderEndpoint? endpoint = null;
            while (true)
            {
                IRenderable configuration = TerminalUi.Context(model, provider, precision);
                endpoint = precision.Endpoints.Count == 1
                    ? precision.Endpoints[0]
                    : await ListPicker.SelectEndpointAsync(
                        console, notice is null ? configuration : new Rows(configuration, notice),
                        precision.Endpoints, endpoint, cancellationToken, guide);
                if (endpoint is null)
                {
                    break;
                }

                // Muhakeme (sunuluyorsa) → çıktı sınırı. Sınır listesinden geri dönülürse muhakemeye dönülür.
                bool canDisable = ModelConfiguration.SupportsDisablingReasoning(model, endpoint);
                string? reasoning = ModelConfiguration.ProviderDefaultReasoning;
                int? tokens = null;
                while (tokens is null)
                {
                    if (canDisable && (reasoning = await ChooseReasoningAsync(configuration, canDisable: true)) is null)
                    {
                        break;
                    }

                    tokens = await ChooseOutputTokensAsync(configuration, endpoint);
                    if (tokens is null && !canDisable)
                    {
                        break;
                    }
                }

                if (tokens is null)
                {
                    if (precision.Endpoints.Count > 1)
                    {
                        continue; // Endpoint listesine dönülür.
                    }

                    if (options.Count > 1)
                    {
                        break;
                    }

                    return new SelectionResult(SelectionAction.ChangeProvider);
                }

                chosenTokens = tokens;
                chosenReasoning = reasoning;
                bool choosable = options.Count > 1 || precision.Endpoints.Count > 1;
                ModelConfiguration candidate = ModelConfiguration.Create(
                    model, endpoint, catalog.RetrievedAt, DateTimeOffset.UtcNow, tokens, reasoning!);
                SelectionResult result = await ConfirmAsync(candidate, catalog, null, async () =>
                {
                    List<(string Label, SelectionAction? Result)> edits =
                        [("Model", SelectionAction.ChangeModel), ("Sağlayıcı", SelectionAction.ChangeProvider)];
                    if (choosable)
                    {
                        edits.Add(("Precision / Endpoint", SelectionAction.ChangeEndpoint));
                    }

                    edits.Add(("Onay ekranına dön", null));
                    int picked = await ListPicker.MenuAsync(
                        console, new Text("Neyi düzenlemek istiyorsunuz?", new Style(TerminalUi.Value, decoration: Decoration.Bold)),
                        [.. edits.Select(edit => edit.Label)], edits.Count - 1, cancellationToken);
                    return edits[picked].Result;
                }, auto);
                if (result.Action != SelectionAction.ChangeEndpoint)
                {
                    return result;
                }

                if (precision.Endpoints.Count == 1)
                {
                    break; // Endpoint listesi açılmadıysa precision seçimine dönülür.
                }
            }
        }
    }

    // Kapatma yalnız destekleniyorsa sunulur. null: geri dönüldü.
    private async Task<string?> ChooseReasoningAsync(IRenderable context, bool canDisable, string? warning = null)
    {
        string[] modes = canDisable
            ? [ModelConfiguration.ProviderDefaultReasoning, ModelConfiguration.DisabledReasoning]
            : [ModelConfiguration.ProviderDefaultReasoning];
        int picked = await ListPicker.MenuAsync(
            console,
            TerminalUi.Stack(
                console, context, TerminalUi.Heading("Muhakeme ayarı"),
                warning is null ? null : new Text(warning, new Style(TerminalUi.Warning))),
            [.. modes.Select(TerminalUi.ReasoningLabel)], -1, cancellationToken,
            start: Math.Max(0, Array.IndexOf(modes, chosenReasoning)),
            note: new Text("Muhakeme, token tüketimini ve cevap süresini etkileyebilir.", new Style(TerminalUi.Muted)));
        return picked < 0 ? null : modes[picked];
    }

    // Kayıtlı seçim güncel katalogda geçerliyse korunur; eski kayıtta veya uyumsuzlukta yeniden seçtirilir.
    // Cancelled true: kullanıcı geri döndü.
    private async Task<(string Mode, bool Cancelled)> ResolveReasoningAsync(
        ModelConfiguration saved, CatalogModel model, ProviderEndpoint endpoint)
    {
        bool canDisable = ModelConfiguration.SupportsDisablingReasoning(model, endpoint);
        bool incompatible = saved.ReasoningMode == ModelConfiguration.DisabledReasoning && !canDisable;
        chosenReasoning = saved.ReasoningMode;
        if (!incompatible && (saved.ReasoningMode is not null || !canDisable))
        {
            return (saved.ReasoningMode ?? ModelConfiguration.ProviderDefaultReasoning, false);
        }

        string? mode = await ChooseReasoningAsync(
            TerminalUi.Context(model), canDisable,
            incompatible ? "! Kayıtlı \"Kapalı\" seçimi bu model ve endpoint için artık sunulmuyor." : null);
        return mode is null ? (ModelConfiguration.ProviderDefaultReasoning, true) : (chosenReasoning = mode, false);
    }

    // Endpoint'in bilinen kapasitesini aşan seçenek sunulmaz; null: geri dönüldü.
    private async Task<int?> ChooseOutputTokensAsync(IRenderable context, ProviderEndpoint endpoint)
    {
        long? capacity = endpoint.MaxCompletionTokens;
        List<(int Tokens, string Purpose)> offered = [.. OutputOptions.Where(option => !(option.Tokens > capacity))];
        int preferred = offered.FindLastIndex(option => option.Tokens <= DefaultOutputTokens);
        int previous = offered.FindIndex(option => option.Tokens == chosenTokens);

        var muted = new Style(TerminalUi.Muted);
        var warning = new Style(TerminalUi.Warning);
        var lines = new List<IRenderable>
        {
            new Text($"Endpoint çıktı kapasitesi: {capacity?.ToString("N0", CultureInfo.GetCultureInfo("tr-TR")) ?? "N/A"}", muted),
            new Text("Tutar: en yüksek çıktı maliyeti tahmini.", muted),
            new Text("Girdi maliyeti dahil değildir.", muted),
        };
        if (endpoint.HasPriceOverrides)
        {
            lines.Add(new Text("! Koşullu fiyat var; taban fiyatla hesaplandı.", warning));
        }

        if (capacity is null)
        {
            lines.Add(new Text("! Kapasite N/A: bu seçimle canlı kullanım yetkisi verilmez.", warning));
        }

        if (offered.Count == 0)
        {
            lines.Add(new Text("! Bu kapasiteye uyan seçenek yok.", warning));
        }

        // Katalog fiyatı token başınadır; milyona bölünmez. Değişken veya gerçek dışı fiyat N/A'dır.
        string Cost(int tokens) => CatalogPricing.FormatPrice(
            CatalogPricing.ToPerMillion(endpoint.OutputPrice) is null ? null : tokens * endpoint.OutputPrice);

        List<string> labels =
        [
            .. offered.Select((option, index) =>
                $"{option.Tokens} — {option.Purpose}{(index == preferred ? " (varsayılan)" : string.Empty)} · {Cost(option.Tokens)}"),
            "Geri",
        ];
        int picked = await ListPicker.MenuAsync(
            console,
            TerminalUi.Stack(
                console, context, TerminalUi.Heading("Maksimum çıktı token seç"), new Rows(lines)),
            labels, offered.Count, cancellationToken, start: previous >= 0 ? previous : Math.Max(0, preferred));
        return picked < offered.Count ? offered[picked].Tokens : null;
    }

    // Onay ekranı: onaylanmadan dosyaya dokunulmaz. edit, null döndürürse onay ekranında kalınır.
    private async Task<SelectionResult> ConfirmAsync(
        ModelConfiguration candidate, CatalogSnapshot catalog, IReadOnlyList<string>? changes,
        Func<Task<SelectionAction?>> edit, bool autoPrecision = false)
    {
        string? failure = null;
        while (true)
        {
            IRenderable header = TerminalUi.Stack(
                console,
                TerminalUi.Progress(3),
                TerminalUi.ConfigurationReview(console, candidate, "Yapılandırmanı onayla", changes, autoPrecision),
                failure is null ? null : TerminalUi.ErrorText($"HATA: {failure}"));

            int choice = await ListPicker.MenuAsync(
                console, header, ["Onayla ve kaydet", "Seçimleri düzenle", "İptal et"], 1, cancellationToken, start: 1,
                details: TerminalUi.ConfigurationDetails(candidate, store.FilePath, console.Profile.Width));
            if (choice == 2)
            {
                TerminalUi.ShowWarning(console, "İptal edildi; dosya yazılmadı.");
                return new SelectionResult(SelectionAction.Cancelled);
            }

            if (choice == 1)
            {
                if (await edit() is { } target)
                {
                    return new SelectionResult(target);
                }

                continue;
            }

            ModelConfiguration approved = candidate with { ApprovedAtUtc = DateTimeOffset.UtcNow };
            CatalogCheck check = approved.Check(catalog.Models, catalog.Endpoints);
            if (!check.IsCurrent)
            {
                failure = check.Problem ?? "Seçim katalog kayıtlarıyla uyuşmuyor.";
                continue;
            }

            bool overwrite = store.Exists;
            if (overwrite && await ListPicker.MenuAsync(
                    console,
                    new Text($"Mevcut kayıt var: {TerminalUi.Safe(store.FilePath)}\nÜzerine yazılsın mı? Önceki dosyanın yedeği alınır."),
                    ["Hayır, geri dön", "Evet, üzerine yaz"], 0, cancellationToken) != 1)
            {
                failure = null;
                continue;
            }

            try
            {
                string? backup = store.Save(approved, overwrite);
                List<string> notices = ["✓ Yapılandırma kaydedildi."];
                if (backup is not null)
                {
                    notices.Add("✓ Önceki yapılandırma yedeklendi.");
                }

                return new SelectionResult(SelectionAction.Saved, approved, notices);
            }
            catch (ConfigurationException exception)
            {
                failure = exception.Message;
            }
        }
    }

    // Başlangıçta kayıt varsa. Result null ise seçim akışına geçilir; Model önceden işaretlenecek modeldir.
    private async Task<(ConfigurationFlowResult? Result, CatalogModel? Model)> UseSavedAsync(IReadOnlyList<CatalogModel> models)
    {
        ModelConfiguration saved;
        try
        {
            saved = store.Load();
        }
        catch (ConfigurationException exception)
        {
            return await OfferNewAsync(exception.Message, null, atLaunch: true);
        }

        // Açılış ekranı (büyük logo) korunur; ayrıntılar F1 ile açılır.
        int choice = await ListPicker.MenuAsync(
            console,
            new Rows(new Text(" "), TerminalUi.Stack(console, TerminalUi.Heading("Kayıtlı yapılandırma"), TerminalUi.ConfigurationSummary(saved))),
            ["Kayıtlı yapılandırmayı kullan", "Yeni yapılandırma oluştur", "Çıkış"], 2, cancellationToken,
            details: TerminalUi.Stack(
                console,
                TerminalUi.ConfigurationReview(console, saved, "Kayıtlı ayrıntılar"),
                TerminalUi.ConfigurationDetails(saved, store.FilePath, console.Profile.Width)),
            newScreen: false);
        if (choice != 0)
        {
            return (choice == 2 ? ConfigurationFlowResult.Cancelled() : null, null);
        }

        CatalogModel? model = models.FirstOrDefault(item => item.Id == saved.ModelId);
        if (model is null)
        {
            return await OfferNewAsync("Kayıtlı model artık katalogda yok.", null);
        }

        (IReadOnlyList<ProviderEndpoint>? endpoints, ConfigurationFlowResult? stop) = await FetchSavedEndpointsAsync(model);
        if (endpoints is null)
        {
            return (stop, model);
        }

        DateTimeOffset retrievedAt = DateTimeOffset.UtcNow;
        CatalogCheck check = saved.Check(models, endpoints);
        if (check.Problem is not null)
        {
            return await OfferNewAsync(check.Problem, model);
        }

        ProviderEndpoint endpoint = endpoints.First(item => item.Tag == saved.Endpoint);
        if (check.Changes.Count == 0)
        {
            return (ConfigurationFlowResult.Ready(
                saved.WithEndpoint(endpoint, model), ["✓ Yapılandırma güncel katalogla doğrulandı."]), model);
        }

        // Eksik veya uyumsuz seçimler yeniden istenir; onaya kadar dosya değişmez.
        (string reasoning, bool cancelled) = await ResolveReasoningAsync(saved, model, endpoint);
        if (cancelled)
        {
            return (null, model);
        }

        int? limit = chosenTokens = saved.MaxOutputTokens;
        if (limit is null || limit > endpoint.MaxCompletionTokens)
        {
            limit = await ChooseOutputTokensAsync(TerminalUi.Context(model), endpoint);
            if (limit is null)
            {
                return (null, model);
            }
        }

        SelectionResult result = await ConfirmAsync(
            ModelConfiguration.Create(model, endpoint, retrievedAt, DateTimeOffset.UtcNow, limit, reasoning),
            new CatalogSnapshot(models, endpoints, retrievedAt), check.Changes,
            () => Task.FromResult<SelectionAction?>(SelectionAction.ChangeModel));
        return (result.Action switch
        {
            SelectionAction.ChangeModel => null,
            SelectionAction.Saved => ConfigurationFlowResult.Ready(result.Configuration!, result.Notices),
            _ => ConfigurationFlowResult.Cancelled(),
        }, model);
    }

    // Kayıtlı modelin güncel uç noktaları. Endpoints null ise Stop: uygulama sonucu veya (null) seçim akışı.
    private async Task<(IReadOnlyList<ProviderEndpoint>? Endpoints, ConfigurationFlowResult? Stop)> FetchSavedEndpointsAsync(
        CatalogModel model)
    {
        while (true)
        {
            try
            {
                return (await TerminalUi.WithStatusAsync(
                    console, plain, "Kayıt güncel katalogla doğrulanıyor...",
                    () => OpenRouterCatalog.GetEndpointsAsync(http, model.Id, cancellationToken)), null);
            }
            catch (CatalogException exception)
            {
                int retry = await ListPicker.MenuAsync(
                    console, TerminalUi.ErrorText($"HATA: {exception.Message}\nKayıt doğrulanamadı."),
                    ["Yeniden dene", "Yeni yapılandırma oluştur", "Çıkış"], 2, cancellationToken);
                if (retry != 0)
                {
                    return (null, retry == 2 ? ConfigurationFlowResult.Failed() : null);
                }
            }
        }
    }

    // Sezon kaydı yokken eski EP01 kaydı. Eski dosya yalnız okunur; sezon kaydı onaydan sonra yazılır.
    private async Task<(ConfigurationFlowResult? Result, CatalogModel? Model)> ImportAsync(
        IReadOnlyList<CatalogModel> models, ConfigurationStore source)
    {
        int choice = await ListPicker.MenuAsync(
            console,
            new Rows(
                new Text(" "),
                new Text("Eski EP01 yapılandırması bulundu:", new Style(TerminalUi.Value)),
                new Text(TerminalUi.Safe(source.FilePath), new Style(TerminalUi.Muted))),
            ["Sezon yapılandırmasına aktar", "Yeni yapılandırma oluştur", "Çıkış"], 2, cancellationToken, newScreen: false);
        if (choice != 0)
        {
            return (choice == 2 ? ConfigurationFlowResult.Cancelled() : null, null);
        }

        ModelConfiguration old;
        try
        {
            old = source.Load();
        }
        catch (ConfigurationException exception)
        {
            return await OfferNewAsync(exception.Message, null, path: source.FilePath);
        }

        CatalogModel? model = models.FirstOrDefault(item => item.Id == old.ModelId);
        if (model is null)
        {
            return await OfferNewAsync("Kayıtlı model artık katalogda yok.", null, path: source.FilePath);
        }

        (IReadOnlyList<ProviderEndpoint>? endpoints, ConfigurationFlowResult? stop) = await FetchSavedEndpointsAsync(model);
        if (endpoints is null)
        {
            return (stop, model);
        }

        DateTimeOffset retrievedAt = DateTimeOffset.UtcNow;
        CatalogCheck check = old.Check(models, endpoints);
        if (check.Problem is not null)
        {
            return await OfferNewAsync(check.Problem, model, path: source.FilePath);
        }

        ProviderEndpoint endpoint = endpoints.First(item => item.Tag == old.Endpoint);
        (string reasoning, bool cancelled) = await ResolveReasoningAsync(old, model, endpoint);
        if (cancelled)
        {
            return (null, model);
        }

        int? limit = chosenTokens = old.MaxOutputTokens;
        if (limit is null || limit > endpoint.MaxCompletionTokens)
        {
            limit = await ChooseOutputTokensAsync(TerminalUi.Context(model), endpoint);
            if (limit is null)
            {
                return (null, model);
            }
        }

        // Fark olmasa da aktarım onay ekranından geçer.
        SelectionResult result = await ConfirmAsync(
            check.Changes.Count == 0 ? old.WithEndpoint(endpoint, model)
                : ModelConfiguration.Create(model, endpoint, retrievedAt, DateTimeOffset.UtcNow, limit, reasoning),
            new CatalogSnapshot(models, endpoints, retrievedAt), check.Changes.Count == 0 ? null : check.Changes,
            () => Task.FromResult<SelectionAction?>(SelectionAction.ChangeModel));
        return (result.Action switch
        {
            SelectionAction.ChangeModel => null,
            SelectionAction.Saved => ConfigurationFlowResult.Ready(result.Configuration!, result.Notices),
            _ => ConfigurationFlowResult.Cancelled(),
        }, model);
    }

    // Geçersiz kayıtla devam edilmez ve başka model veya sağlayıcıya kendiliğinden geçilmez.
    /// <param name="atLaunch">İlk ekransa açılış logosu korunur.</param>
    private async Task<(ConfigurationFlowResult? Result, CatalogModel? Model)> OfferNewAsync(
        string problem, CatalogModel? model, bool atLaunch = false, string? path = null)
    {
        int choice = await ListPicker.MenuAsync(
            console,
            TerminalUi.ErrorText($"HATA: {problem}\nKayıt kullanılamıyor: {path ?? store.FilePath}"),
            ["Yeni yapılandırma oluştur", "Çıkış"], 1, cancellationToken, newScreen: !atLaunch);
        return (choice == 0 ? null : ConfigurationFlowResult.Failed(), model);
    }

    private enum SelectionAction
    {
        Saved,
        Cancelled,
        ChangeModel,
        ChangeProvider,
        ChangeEndpoint,
    }

    private sealed record SelectionResult(
        SelectionAction Action, ModelConfiguration? Configuration = null, IReadOnlyList<string>? Notices = null);
    private sealed record CatalogSnapshot(
        IReadOnlyList<CatalogModel> Models, IReadOnlyList<ProviderEndpoint> Endpoints, DateTimeOffset RetrievedAt);
}

/// <summary>EP01'de seçim akışının sonucu; yalnız Ready geçerli yapılandırma taşır.</summary>
internal enum ConfigurationFlowStatus
{
    Ready,
    Cancelled,
    Failed,
}

internal sealed class ConfigurationFlowResult
{
    private ConfigurationFlowResult(ConfigurationFlowStatus status, ModelConfiguration? configuration)
    {
        Status = status;
        Configuration = configuration;
    }

    public ConfigurationFlowStatus Status { get; }
    public ModelConfiguration? Configuration { get; }
    /// <summary>Sonraki ekranın üstünde gösterilecek kısa sonuç satırları.</summary>
    public IReadOnlyList<string> Notices { get; private init; } = [];

    public int ExitCode => Status == ConfigurationFlowStatus.Failed ? 1 : 0;

    public static ConfigurationFlowResult Ready(ModelConfiguration configuration, IReadOnlyList<string>? notices = null) =>
        new(ConfigurationFlowStatus.Ready, configuration ?? throw new ArgumentNullException(nameof(configuration)))
        {
            Notices = notices ?? [],
        };

    public static ConfigurationFlowResult Cancelled() => new(ConfigurationFlowStatus.Cancelled, null);
    public static ConfigurationFlowResult Failed() => new(ConfigurationFlowStatus.Failed, null);
}
