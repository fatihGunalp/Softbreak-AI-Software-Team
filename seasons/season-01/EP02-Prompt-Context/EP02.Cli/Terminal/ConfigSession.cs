using System.Globalization;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;
using EP02.Core.Ports.Inbound;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;
using EP02.Infrastructure.Adapters.Outbound.Configuration;
using Microsoft.Extensions.AI;

namespace EP02.Cli.Terminal;

/// <summary>Canlı oturumda ayar değişikliğinin uygulanacağı nesneler.</summary>
public sealed record LiveSession(ExecutionGuard Guard, OpenRouterChatClient Client, LiveModeSetup Setup, string ApiKey)
{
    /// <summary>Anahtar metin dökümüne yazılmasın diye alanlar gösterilmez.</summary>
    public override string ToString() => nameof(LiveSession);
}

/// <summary>
/// DEMO oturumunu canlıya geçirmek için gerekenler. UseClient sonraki konuşmaların istemcisini
/// değiştirip öncekini döndürür; Opened, geçiş tamamlanınca ağ istemcisini teslim alır.
/// </summary>
public sealed record LiveActivation(
    ExecutionGuard Guard,
    LiveModeSetup Setup,
    Func<HttpMessageHandler> Network,
    Func<IChatClient, IChatClient> UseClient,
    Action<HttpClient> Opened);

/// <summary>
/// /config akışını yürütür: aday doğrulanır, onaylanır, kaydedilir ve ancak kayıt başarılıysa
/// oturuma uygulanır. Sayaçlar ve harcama koruması korunur.
/// </summary>
public sealed class ConfigSession
{
    /// <summary>Uygulama yarım kaldıktan sonra gösterilen neden.</summary>
    public const string RestartReason = "Ayar değişikliği oturuma uygulanamadı; uygulamayı yeniden başlatın.";

    private const string ConfirmHint = "e: evet · diğer: vazgeç";

    private readonly string _directory;
    private readonly SettingsStore _store;
    private readonly SeasonSettingsReader _reader;
    private readonly LivePlanner _planner;
    private readonly ConfigMenu _menu;
    private readonly IConversationView _view;
    private readonly IMessageInput _input;
    private readonly IRoleSelector _roles;
    private readonly bool _interactive;
    private const int MaxKeyLength = 512;

    private readonly LiveActivation? _activation;
    private LiveSession? _live;
    private readonly string? _importDirectory;

    // Aktif konuşmanın ait olduğu model; disk elle değişse de konuşma buna göre korunur.
    private SeasonModel? _running;
    private bool _approved;

    /// <summary>Açılıştaki kayıtlı modeli oturumun modeli sayar.</summary>
    public ConfigSession(
        string directory,
        SettingsStore store,
        LivePlanner planner,
        ConfigMenu menu,
        IConversationView view,
        IMessageInput input,
        IRoleSelector roles,
        bool interactive,
        LiveSession? live = null,
        string? importDirectory = null,
        LiveActivation? activation = null)
    {
        _importDirectory = importDirectory;
        _activation = activation;
        _directory = directory;
        _store = store;
        _reader = new SeasonSettingsReader(directory);
        _planner = planner;
        _menu = menu;
        _view = view;
        _input = input;
        _roles = roles;
        _interactive = interactive;
        _live = live;
        _running = _reader.ReadModel().Value;
        _approved = live is not null;
    }

    /// <summary>Uygulama yarım kaldıysa canlı çağrının kapalı olma nedeni, yoksa null.</summary>
    public string? BlockedReason { get; private set; }

    /// <summary>Yapılandırma sıfırlandıysa true; uygulama kapanmalıdır.</summary>
    public bool ExitRequested { get; private set; }

    /// <summary>Menüyü bir kez çalıştırır. Yeni konuşma başladıysa true döner.</summary>
    public async Task<bool> RunAsync(CancellationToken cancellationToken)
    {
        var model = _reader.ReadModel();
        var policy = _reader.ReadPolicy();

        if (!_interactive)
        {
            Show(model, policy);
            return false;
        }

        if (await _menu.PickAsync("Yapılandırma",
                ["Mevcut yapılandırma", "Model ve sağlayıcı", "Model parametreleri", "Çalışma politikası", "Yapılandırmayı sıfırla", "API anahtarını tanımla"],
                cancellationToken) is not { } choice)
        {
            return Cancelled();
        }

        if (choice == 0)
        {
            Show(model, policy);
            return false;
        }

        if (BlockedReason is not null)
        {
            _view.ShowWarning(BlockedReason);
            return false;
        }

        if (choice == 4)
        {
            return await ResetAsync(cancellationToken);
        }

        if (choice == 5)
        {
            return await ActivateAsync(cancellationToken);
        }

        try
        {
            bool absent = Absent(SeasonSettingsReader.ModelFile) && Absent(SeasonSettingsReader.PolicyFile);
            int inputLimit = policy.Value?.MaxInputTokens ?? SeasonPolicy.DefaultMaxInputTokens;

            if (choice == 2)
            {
                if (model.Value is null)
                {
                    _view.ShowWarning("Geçerli model ayarı yok; önce Model ve sağlayıcı seçeneğini kullanın.");
                    return false;
                }

                SeasonModel? changed = await _menu.ChooseParametersAsync(model.Value, inputLimit, cancellationToken);
                return changed is null
                    ? Cancelled()
                    : await SaveModelAsync(changed, model, policy, cancellationToken);
            }

            if (absent)
            {
                return await CreateAsync(cancellationToken);
            }

            if (choice == 1)
            {
                SeasonModel? chosen = await _menu.ChooseModelAsync(inputLimit, cancellationToken);
                return chosen is null ? Cancelled() : await SaveModelAsync(chosen, model, policy, cancellationToken);
            }

            SeasonPolicy? edited = await _menu.ChoosePolicyAsync(policy.Value?.ToCurrent(), cancellationToken);
            return edited is null ? Cancelled() : await SavePolicyAsync(edited, model, policy, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested
            && exception is HttpRequestException or OperationCanceledException or IOException
                or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException
                or UnauthorizedAccessException)
        {
            _view.ShowWarning("Katalog veya ayar klasörü okunamadı; hiçbir şey değiştirilmedi.");
            return false;
        }
    }

    /// <summary>Ayar hiç yokken model ve politikayı sorup iki dosyayı birlikte oluşturur.</summary>
    private async Task<bool> CreateAsync(CancellationToken cancellationToken)
    {
        if (Directory.Exists(_directory) && Directory.EnumerateFileSystemEntries(_directory).Any())
        {
            _view.ShowWarning("Ayar klasöründe ayar yok ama başka dosya var; yazılmadı. Yeniden başlatıp geri yüklemeyi deneyin.");
            return false;
        }

        if (await _menu.ChooseModelAsync(SeasonPolicy.DefaultMaxInputTokens, cancellationToken) is not { } model
            || await _menu.ChoosePolicyAsync(null, cancellationToken) is not { } policy)
        {
            return Cancelled();
        }

        SeasonSettings candidate = new(model, policy);

        if (!await ValidateAsync(candidate, cancellationToken))
        {
            return false;
        }

        string[] rows = [.. SettingsStartup.DescribeModel(model), .. SettingsStartup.DescribePolicy(policy)];

        if (!await ConfirmAsync(rows, candidate, "Yeni konuşma başlar.", cancellationToken))
        {
            return Cancelled();
        }

        if (_store.Create(candidate) is { } failure)
        {
            _view.ShowWarning(failure);

            if (!Absent(SeasonSettingsReader.ModelFile) || !Absent(SeasonSettingsReader.PolicyFile))
            {
                Block();
            }

            return false;
        }

        _view.ShowInfo("Ayarlar kaydedildi.");
        return await ApplyAsync(model, cancellationToken);
    }

    /// <summary>Aday modeli doğrular, onaylatır, kaydeder ve uygular.</summary>
    private async Task<bool> SaveModelAsync(
        SeasonModel candidate,
        (SeasonModel? Value, string? Problem, string? Hash) model,
        (SeasonPolicy? Value, string? Problem, string? Hash) policy,
        CancellationToken cancellationToken)
    {
        if (model.Value is { } current && Unchanged(current, candidate))
        {
            _view.ShowInfo("Değişiklik yok; dosya yazılmadı.");
            return false;
        }

        SeasonSettings pair = new(candidate, policy.Value?.ToCurrent() ?? new SeasonPolicy(
            2, SeasonPolicy.Budgets[0], SeasonPolicy.Calls[0], SeasonPolicy.Timeouts[0], 0, true,
            SeasonPolicy.DefaultMaxInputTokens));

        if (!await ValidateAsync(pair, cancellationToken))
        {
            return false;
        }

        IReadOnlyList<string> rows = Differences(
            model.Value is null ? null : SettingsStartup.DescribeModel(model.Value),
            SettingsStartup.DescribeModel(candidate));
        string effect = SameTarget(_running, candidate) ? "Konuşma geçmişi korunur." : "Yeni konuşma başlar.";

        if (!await ConfirmAsync(rows, pair, effect, cancellationToken))
        {
            return Cancelled();
        }

        if (_reader.ReadPolicy().Hash != policy.Hash)
        {
            _view.ShowWarning("Politika dosyası bu arada değişti; yazılmadı.");
            return false;
        }

        // Eksik dosyada özet null'dur; depo dosyanın hâlâ olmamasını bekler.
        if (!Saved(_store.Save(candidate, model.Hash!), () => _reader.ReadModel().Hash, model.Hash))
        {
            return false;
        }

        return await ApplyAsync(candidate, cancellationToken);
    }

    /// <summary>Aday politikayı doğrular, onaylatır, kaydeder ve uygular.</summary>
    private async Task<bool> SavePolicyAsync(
        SeasonPolicy candidate,
        (SeasonModel? Value, string? Problem, string? Hash) model,
        (SeasonPolicy? Value, string? Problem, string? Hash) policy,
        CancellationToken cancellationToken)
    {
        if (candidate == policy.Value?.ToCurrent())
        {
            _view.ShowInfo("Değişiklik yok; dosya yazılmadı.");
            return false;
        }

        SeasonSettings? pair = model.Value is null ? null : new(model.Value, candidate);
        int previous = policy.Value?.MaxInputTokens ?? SeasonPolicy.DefaultMaxInputTokens;

        // Katalog yalnız girdi sınırı büyürken gerekir: küçülen sınır context'e her zaman sığar.
        if (pair is not null && candidate.MaxInputTokens > previous
            && !await ValidateAsync(pair, cancellationToken))
        {
            return false;
        }

        IReadOnlyList<string> rows = Differences(
            policy.Value is null ? null : SettingsStartup.DescribePolicy(policy.Value),
            SettingsStartup.DescribePolicy(candidate));

        if (!await ConfirmAsync(rows, pair, "Konuşma geçmişi korunur.", cancellationToken))
        {
            return Cancelled();
        }

        if (_reader.ReadModel().Hash != model.Hash)
        {
            _view.ShowWarning("Model dosyası bu arada değişti; yazılmadı.");
            return false;
        }

        if (!Saved(_store.Save(candidate, policy.Hash!), () => _reader.ReadPolicy().Hash, policy.Hash))
        {
            return false;
        }

        return await ApplyAsync(null, cancellationToken);
    }

    /// <summary>
    /// Kayıt sonucunu bildirir. Hata bildirilmesine rağmen dosya değiştiyse oturum ile disk
    /// ayrışmış olabilir; canlı çağrı engellenir.
    /// </summary>
    private bool Saved(string? failure, Func<string?> hash, string? expected)
    {
        if (failure is null)
        {
            _view.ShowInfo("Ayarlar kaydedildi.");
            return true;
        }

        _view.ShowWarning(failure);

        if (hash() != expected)
        {
            Block();
        }

        return false;
    }

    /// <summary>
    /// Kaydedilen ayarı oturuma uygular. Canlı onay önce kaldırılır; herhangi bir adım başarısız
    /// olursa canlı çağrı kapalı kalır ve yeniden başlatma istenir. Yeni konuşma başladıysa true döner.
    /// </summary>
    private async Task<bool> ApplyAsync(SeasonModel? saved, CancellationToken cancellationToken)
    {
        _live?.Guard.Revoke();
        _approved = false;
        bool reset = false;

        try
        {
            if (saved is not null)
            {
                if (!SameTarget(_running, saved))
                {
                    _roles.Reset();
                    reset = true;
                    _view.ShowInfo("Yeni konuşma başladı; önceki geçmiş taşınmaz.");
                }

                _running = saved;
            }

            if (_live is null)
            {
                _view.ShowInfo("Oturum DEMO; canlı moda geçmek için /config → API anahtarını tanımla.");
                return reset;
            }

            SeasonSettings? expected = _reader.Read().Settings;
            LiveModeResult result = await _live.Setup.RunAsync(_live.ApiKey, cancellationToken);
            // Onay sorusu satır sonu yazmaz.
            _view.ShowInfo(string.Empty);

            if (result.Approved is not { } plan)
            {
                _view.ShowWarning($"{result.Notice} Canlı çağrı kapalı; onay için uygulamayı yeniden başlatın.");
                return reset;
            }

            // Onay ekranı dosyayı yeniden okur; arada değiştiyse konuşma kuralı uygulanmamış olur.
            if (expected is null || _reader.Read().Settings != expected || !SameTarget(_running, expected.Model))
            {
                Block();
                return reset;
            }

            _live.Client.Use(plan.Options);
            _live.Guard.Approve(plan.Options, plan.Policy);
            _approved = true;
            _view.ShowInfo("Yeni ayarlar canlı oturuma uygulandı.");
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            Block();
        }

        return reset;
    }

    /// <summary>
    /// Canlı oturumun anahtar limiti ve hesap kredisi; DEMO'da null döner ve ağa çıkılmaz.
    /// </summary>
    public async Task<AccountInfo?> AccountAsync(CancellationToken cancellationToken) =>
        _live is null ? null : await _planner.GetAccountAsync(_live.ApiKey, cancellationToken);

    /// <summary>
    /// DEMO oturumunu canlıya geçirir: anahtar maskeli alınır, doğrulanır, plan insana onaylatılır ve
    /// yeni boş konuşma canlı istemciyle açılır. Herhangi bir adım başarısızsa DEMO ve geçmiş aynen
    /// kalır. Anahtar yalnız bellekte tutulur ve hiçbir mesaja yazılmaz. Yeni konuşma başladıysa true döner.
    /// </summary>
    private async Task<bool> ActivateAsync(CancellationToken cancellationToken)
    {
        if (_live is not null)
        {
            _view.ShowWarning("Canlı modda API anahtarı değiştirilemez; uygulamayı yeniden başlatın.");
            return false;
        }

        if (_activation is not { } activation)
        {
            _view.ShowWarning("Bu oturumda canlı moda geçilemez.");
            return false;
        }

        string? key = (await _input.ReadSecretAsync("API anahtarı · boş Enter veya Esc: vazgeç", cancellationToken))
            ?.Trim();

        if (string.IsNullOrEmpty(key))
        {
            return Cancelled();
        }

        if (key.Length > MaxKeyLength || key.Any(c => c is < '!' or > '~'))
        {
            _view.ShowWarning("API anahtarı biçimi geçersiz; DEMO sürüyor.");
            return false;
        }

        HttpClient? http = null;
        IChatClient? previous = null;

        try
        {
            if (await _planner.CheckKeyAsync(key, cancellationToken) is { } problem)
            {
                _view.ShowWarning($"{problem} DEMO sürüyor.");
                return false;
            }

            SeasonSettings? expected = _reader.Read().Settings;
            LiveModeResult result = await activation.Setup.RunAsync(key, cancellationToken);
            // Onay sorusu satır sonu yazmaz.
            _view.ShowInfo(string.Empty);

            if (result.Approved is not { } plan)
            {
                _view.ShowWarning($"{result.Notice} DEMO sürüyor.");
                return false;
            }

            if (expected is null || _reader.Read().Settings != expected)
            {
                _view.ShowWarning("Ayarlar onay sırasında değişti; DEMO sürüyor.");
                return false;
            }

            (OpenRouterChatClient client, http) = LiveChatClientFactory.Create(
                activation.Guard, plan, key, activation.Network());
            activation.Guard.Approve(plan.Options, plan.Policy);
            previous = activation.UseClient(client);
            // Yeni boş konuşma: DEMO geçmişi canlı modele gitmez.
            _roles.Reset();

            activation.Opened(http);
            _live = new LiveSession(activation.Guard, client, activation.Setup, key);
            _approved = true;
            _running = expected.Model;
            _view.ShowInfo("Canlı moda geçildi. Yeni konuşma başladı; DEMO geçmişi taşınmadı.");
            return true;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            if (previous is not null)
            {
                activation.UseClient(previous);
            }

            activation.Guard.Revoke();
            http?.Dispose();
            // Hata metni gösterilmez: anahtar veya sunucu gövdesi sızmasın.
            _view.ShowWarning("Canlı moda geçilemedi; DEMO sürüyor.");
            return false;
        }
    }

    /// <summary>
    /// Onaylanırsa ayar klasörünü yedek adına taşır, canlı onayı kaldırır ve çıkış ister. Konuşmaya
    /// ve sayaçlara dokunmaz. Her zaman false döner: yeni konuşma başlamaz.
    /// </summary>
    private async Task<bool> ResetAsync(CancellationToken cancellationToken)
    {
        if (_importDirectory is null)
        {
            _view.ShowWarning("Sıfırlama yalnız varsayılan ayar klasöründe kullanılır; --config-dir ile açılışta "
                + "EP01 aktarımı yapılmaz. Hiçbir şey değiştirilmedi.");
            return false;
        }

        // Aktarılacak geçerli EP01 ayarı yoksa sıfırlama kullanıcıyı ayarsız bırakır.
        SeasonSettingsReader source = new(_importDirectory);
        var model = source.ReadModel();
        var policy = source.ReadPolicy();

        if (model.Value is null || policy.Value is null)
        {
            _view.ShowWarning(SafeText.Clean(
                $"EP01 ayarı okunamadı; sıfırlanmadı. {model.Problem ?? policy.Problem}"));
            return false;
        }

        string[] rows =
        [
            "Yapılandırma sıfırlanacak:",
            $"- {_directory} klasörü zaman damgalı yedek adına taşınır; hiçbir dosya silinmez.",
            "- Canlı onay kaldırılır ve uygulama kapanır; konuşma geçmişi kaybolur.",
            string.Create(CultureInfo.InvariantCulture,
                $"- Sonraki açılışta EP01 aktarımı önerilir: {model.Value.ModelId}, {model.Value.Endpoint}, "
                + $"{policy.Value.BudgetUsd} USD, {policy.Value.MaxCalls} çağrı."),
        ];

        foreach (string row in rows)
        {
            _view.ShowInfo(SafeText.Clean(row));
        }

        _view.ShowWarning("Sıfırlansın mı? (e/H)");

        if (await _input.ReadChoiceAsync(ConfirmHint, cancellationToken) is not ("e" or "E"))
        {
            return Cancelled();
        }

        (string? backup, string? problem) = _store.Reset();

        if (backup is null)
        {
            _view.ShowWarning(SafeText.Clean(problem!));
            return false;
        }

        _live?.Guard.Revoke();
        _approved = false;
        ExitRequested = true;
        BlockedReason = "Yapılandırma sıfırlandı; uygulamayı yeniden başlatın.";

        if (problem is null)
        {
            _view.ShowInfo(SafeText.Clean($"Yedek: {backup}"));
            _view.ShowInfo("Uygulama kapanıyor. Sonraki açılışta EP01 aktarımı önerilecek.");
        }
        else
        {
            _view.ShowError(SafeText.Clean(problem));
        }

        return false;
    }

    /// <summary>Canlı onayı kaldırır ve bu oturumda yeni değişiklik uygulanmasını kapatır.</summary>
    private void Block()
    {
        _live?.Guard.Revoke();
        _approved = false;
        BlockedReason = RestartReason;
        _view.ShowError(RestartReason);
    }

    /// <summary>Adayı canlı planlayıcının kurallarıyla denetler; ayrı kural yazılmaz.</summary>
    private async Task<bool> ValidateAsync(SeasonSettings candidate, CancellationToken cancellationToken)
    {
        string? invalid = candidate.Model.Validate() ?? candidate.Policy.Validate();
        string? problem = invalid is not null
            ? $"Geçersiz alan: {invalid}."
            : (await _planner.PrepareAsync(candidate, cancellationToken)).Problem;

        if (problem is null)
        {
            return true;
        }

        _view.ShowWarning($"Kaydedilmedi. {problem}");
        return false;
    }

    /// <summary>Değişiklikleri, en pahalı isteği ve konuşmaya etkisini gösterip onay ister.</summary>
    private async Task<bool> ConfirmAsync(
        IReadOnlyList<string> rows, SeasonSettings? pair, string effect, CancellationToken cancellationToken)
    {
        foreach (string row in rows)
        {
            _view.ShowInfo(SafeText.Clean(row));
        }

        if (pair?.Model.Pricing is { } pricing)
        {
            decimal? worst = ((pair.Policy.MaxInputTokens ?? SeasonPolicy.DefaultMaxInputTokens) * pricing.Input
                + pair.Model.MaxOutputTokens * pricing.Output) / 1_000_000m;
            _view.ShowInfo($"En pahalı istek: {Measurements.Cost(worst)} (tahmin, fatura garantisi değil)");

            if (worst > pair.Policy.BudgetUsd)
            {
                _view.ShowWarning("En pahalı istek bütçeyi aşıyor; böyle istekler engellenecek.");
            }
        }

        _view.ShowInfo(effect);
        _view.ShowWarning("Kaydedilsin mi? (e/H)");
        return await _input.ReadChoiceAsync(ConfirmHint, cancellationToken) is "e" or "E";
    }

    /// <summary>Kayıtlı ayarın bütün alanlarını veya okunamama nedenini gösterir.</summary>
    private void Show(
        (SeasonModel? Value, string? Problem, string? Hash) model,
        (SeasonPolicy? Value, string? Problem, string? Hash) policy)
    {
        string[] rows =
        [
            "Kayıtlı yapılandırma",
            $"Klasör           : {_directory}",
            .. model.Value is { } m ? SettingsStartup.DescribeModel(m) : [$"Model ayarı      : {Missing(SeasonSettingsReader.ModelFile, model.Problem)}"],
            .. policy.Value is { } p ? SettingsStartup.DescribePolicy(p) : [$"Politika ayarı   : {Missing(SeasonSettingsReader.PolicyFile, policy.Problem)}"],
        ];

        foreach (string row in rows)
        {
            _view.ShowInfo(SafeText.Clean(row));
        }

        if (_live is not null)
        {
            _view.ShowInfo(_approved ? "Canlı onay       : var" : "Canlı onay       : yok; istek gönderilmez");
        }

        if (BlockedReason is not null)
        {
            _view.ShowWarning(BlockedReason);
        }
    }

    /// <summary>Dosya yoksa "kayıtlı değil", varsa okunamama nedeni.</summary>
    private string? Missing(string name, string? problem) => Absent(name) ? "kayıtlı değil" : problem;

    /// <summary>Ayar dosyası diskte yok mu.</summary>
    private bool Absent(string name) => !File.Exists(Path.Combine(_directory, name));

    /// <summary>Vazgeçildiğini bildirir.</summary>
    private bool Cancelled()
    {
        _view.ShowInfo("Vazgeçildi; hiçbir şey değiştirilmedi.");
        return false;
    }

    /// <summary>
    /// Model, sağlayıcı uç noktası ve precision aynı mı. Fiyat, çıktı sınırı ve muhakeme değişimi
    /// konuşmayı sıfırlamaz.
    /// </summary>
    private static bool SameTarget(SeasonModel? current, SeasonModel next) =>
        current is not null && current.ModelId == next.ModelId && current.Endpoint == next.Endpoint
        && current.Precision == next.Precision;

    /// <summary>Zaman damgaları dışında hiçbir alan değişmedi mi.</summary>
    private static bool Unchanged(SeasonModel current, SeasonModel candidate) =>
        candidate with
        {
            ApprovedAtUtc = current.ApprovedAtUtc,
            Pricing = candidate.Pricing! with { CatalogRetrievedAtUtc = current.Pricing!.CatalogRetrievedAtUtc },
        } == current;

    /// <summary>Değişen satırları "eski → yeni" olarak; eski yoksa bütün yeni satırları döndürür.</summary>
    private static IReadOnlyList<string> Differences(IReadOnlyList<string>? before, IReadOnlyList<string> after) =>
        before is null
            ? after
            : [.. before.Zip(after)
                .Where(pair => pair.First != pair.Second)
                .Select(pair => $"{pair.First}  →  {pair.Second[(pair.Second.IndexOf(':') + 2)..]}")];
}
