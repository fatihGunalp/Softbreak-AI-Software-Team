using System.Globalization;
using System.Net;
using EP02.Cli.Adapters.Inbound;
using EP02.Cli.Terminal;
using EP02.Core.Application.Services;
using EP02.Core.Contracts;
using EP02.Core.Roles;
using EP02.Core.Ports.Inbound;
using EP02.Infrastructure.Adapters.Outbound.Agents;
using EP02.Infrastructure.Adapters.Outbound.ChatClients;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;
using EP02.Infrastructure.Adapters.Outbound.Configuration;
using EP02.Tests.TestDoubles;
using Microsoft.Extensions.AI;
using Spectre.Console;

namespace EP02.Tests.Cli;

/// <summary>
/// /config akışını yalnız geçici klasör, sahte katalog ve sahte ağ ile doğrular.
/// </summary>
public sealed class ConfigCommandTests : IDisposable
{
    private const string Endpoints = """
        {"data":{"endpoints":[{"tag":"saglayici/fp8","provider_name":"Saglayici","quantization":"fp8",
         "context_length":100000,"max_completion_tokens":32000,"supported_parameters":["max_tokens","reasoning"],
         "pricing":{"prompt":"0.000000075","completion":"0.0000003"}}]}}
        """;

    private const string Models = """
        {"data":[{"id":"m/x","name":"Model X","reasoning":{"mandatory":false}},
                 {"id":"m/y","name":"Model Y","reasoning":{"mandatory":false}}]}
        """;

    // Menü 2: ara, ilk model, ilk uç nokta, 8192, disabled.
    private static readonly string[] SelectY = ["/config", "2", "m/y", "1", "1", "4", "2", "e"];
    private static readonly string[] SelectX = ["/config", "2", "m/x", "1", "1", "4", "2", "e"];
    private static readonly string[] ShorterOutput = ["/config", "3", "1", "1", "e"];
    private static readonly string[] MoreCalls = ["/config", "4", "2", "2", "e"];

    private readonly SettingsDirectory _settings = new();
    private readonly SettingsDirectory _source = new();
    private readonly CatalogHttpHandler _catalog = new() { EndpointsJson = Endpoints, ModelsJson = Models };
    private readonly RecordingHttpHandler _network = new();
    private readonly RecordingConversationView _view = new();
    private readonly string _guarded = Path.Combine(Path.GetTempPath(), $"ep02-korunan-{Guid.NewGuid():N}");
    private readonly ExecutionGuard _guard = new(TestApprovals.P07);

    private string _directory;
    private RoleConversationService? _service;
    private IRoleSelector? _roles;
    private ConfigSession? _session;
    private Action<string>? _checkpoint;
    private IAnsiConsoleInput _keys = new ScriptedKeyInput();
    private bool _live;
    private bool _interactive = true;
    private bool _importAllowed = true;
    private IChatClient? _client;
    private bool _activatable;
    private HttpClient? _opened;
    private StringWriter? _screen;

    /// <summary>Her test kendi geçici ayar klasörüyle başlar.</summary>
    public ConfigCommandTests() => _directory = _settings.Path;

    /// <summary>Geçici klasörü kaldırır.</summary>
    public void Dispose()
    {
        // Sıfırlanan klasör yedek adına taşınmıştır; geçici klasörde artık bırakılmaz.
        foreach (string backup in Backups())
        {
            Directory.Delete(backup, recursive: true);
        }

        Directory.CreateDirectory(_settings.Path);
        _settings.Dispose();
        _source.Dispose();
    }

    /// <summary>/config argümansız bir komuttur ve yardımda listelenir.</summary>
    [Fact]
    public async Task Config_komutu_taninir()
    {
        Assert.Equal(InputKind.Config, SlashCommands.Classify(" /CONFIG "));
        Assert.Equal(InputKind.Unknown, SlashCommands.Classify("/config 2"));

        await Run("/help");

        Assert.Contains(_view.Infos, i => i.StartsWith("/config", StringComparison.Ordinal));
    }

    /// <summary>Görüntüleme bütün alanları gösterir, yazmaz ve kataloğa gitmez.</summary>
    [Fact]
    public async Task Mevcut_yapilandirma_gosterilir()
    {
        var before = Snapshot();

        await Run("/config", "1");

        string shown = string.Join("\n", _view.Infos);
        foreach (string expected in new[]
        {
            "m/x (Model X)", "Saglayici (saglayici)", "saglayici/fp8", "fp8", "8192", "disabled", "0.075", "0.3",
            "0.01 USD", "Çağrı sınırı     : 3", "120 sn", "4000", _directory,
        })
        {
            Assert.Contains(expected, shown);
        }

        Assert.DoesNotContain("Canlı onay", shown);
        Assert.Equal(before, Snapshot());
        Assert.Empty(_catalog.Requests);
    }

    /// <summary>Yönlendirilmiş modda soru sorulmadan yalnız ayar gösterilir.</summary>
    [Fact]
    public async Task Yonlendirilmis_modda_yalniz_gosterilir()
    {
        _interactive = false;
        var before = Snapshot();

        await Run("/config", "mesaj");

        Assert.Contains(_view.Infos, i => i.Contains("m/x"));
        Assert.DoesNotContain(_view.Infos, i => i.StartsWith("Numara", StringComparison.Ordinal));
        Assert.Single(_view.Answers);
        Assert.Equal(before, Snapshot());
    }

    /// <summary>Eksik ve bozuk dosya nedeniyle birlikte gösterilir.</summary>
    [Fact]
    public async Task Eksik_ve_bozuk_dosya_gosterilir()
    {
        File.WriteAllText(ModelPath, "bozuk");
        File.Delete(PolicyPath);

        await Run("/config", "1");

        Assert.Contains(_view.Infos, i => i.StartsWith("Model ayarı", StringComparison.Ordinal) && i.Contains("model-config.json"));
        Assert.Contains("Politika ayarı   : kayıtlı değil", _view.Infos);
    }

    /// <summary>Model değişimi onayla kaydedilir, yeni konuşma başlar; rol ve bağlam tercihi korunur.</summary>
    [Fact]
    public async Task Model_degisimi_yeni_konusma_baslatir()
    {
        string policy = File.ReadAllText(PolicyPath);

        await Run(["/role architect", "u1", "/context off", .. SelectY, "/context"]);

        SeasonSettings saved = Read()!;
        Assert.Equal("m/y", saved.Model.ModelId);
        Assert.Equal("Model Y", saved.Model.ModelName);
        Assert.Equal("saglayici", saved.Model.ProviderSlug);
        Assert.Equal(8192, saved.Model.MaxOutputTokens);
        Assert.Equal("disabled", saved.Model.ReasoningMode);
        Assert.Equal(0.075m, saved.Model.Pricing!.Input);
        Assert.Equal(policy, File.ReadAllText(PolicyPath));
        Assert.Single(Directory.GetFiles(_directory, "model-config.*.bak.json"));
        Assert.Equal((3, 0, AgentRole.Architect), Conversation());
        Assert.Contains(_view.Infos, i => i.StartsWith("Bağlam: KAPALI", StringComparison.Ordinal));
        Assert.Contains("Yeni konuşma başlar.", _view.Infos);
        Assert.Contains(_view.Infos, i => i.Contains("m/x (Model X)  →  m/y (Model Y)"));
        Assert.Contains(_view.Infos, i => i.StartsWith("Oturum DEMO", StringComparison.Ordinal));
        Assert.All(_catalog.Requests, r => Assert.Equal((HttpMethod.Get, null), (r.Method, r.Headers.Authorization)));
        Assert.NotEmpty(_catalog.Requests);
    }

    /// <summary>Aynı seçim dosya ve yedek üretmez.</summary>
    [Fact]
    public async Task Ayni_secim_yazmaz()
    {
        var before = Snapshot();

        await Run(["u1", .. SelectX[..^1]]);

        Assert.Contains("Değişiklik yok; dosya yazılmadı.", _view.Infos);
        Assert.Equal(before, Snapshot());
        Assert.Equal((1, 2, AgentRole.Analyst), Conversation());
    }

    /// <summary>Yalnız fiyat değiştiğinde kayıt güncellenir ve konuşma geçmişi korunur.</summary>
    [Fact]
    public async Task Yalniz_fiyat_degisimi_gecmisi_korur()
    {
        _catalog.EndpointsJson = Endpoints.Replace("0.000000075", "0.0000001");

        await Run(["u1", .. SelectX]);

        Assert.Equal(0.1m, Read()!.Model.Pricing!.Input);
        Assert.Equal((1, 2, AgentRole.Analyst), Conversation());
        Assert.Contains("Konuşma geçmişi korunur.", _view.Infos);
        Assert.Single(_view.Infos, i => i.Contains("  →  ") && i.StartsWith("Fiyat", StringComparison.Ordinal));
    }

    /// <summary>Çıktı sınırı veya muhakeme değişimi geçmişi korur.</summary>
    [Theory]
    [InlineData("1", "1", 1024, "disabled")]
    [InlineData("2", "1", 8192, "providerDefault")]
    public async Task Parametre_degisimi_gecmisi_korur(string field, string value, int output, string reasoning)
    {
        await Run("u1", "/config", "3", field, value, "e");

        Assert.Equal((output, reasoning), (Read()!.Model.MaxOutputTokens, Read()!.Model.ReasoningMode));
        Assert.Equal((1, 2, AgentRole.Analyst), Conversation());
    }

    /// <summary>Kapasiteyi aşan çıktı sınırı sunulmaz.</summary>
    [Fact]
    public async Task Sigmayan_cikti_siniri_sunulmaz()
    {
        _catalog.EndpointsJson = Endpoints.Replace("32000", "5000");

        await Run("/config", "3", "1", "");

        Assert.Equal([" 1) 1024", " 2) 2048", " 3) 4096"], Options("Çıktı sınırı (token)"));
    }

    /// <summary>Context'e girdi sınırıyla birlikte sığmayan çıktı sınırı da sunulmaz.</summary>
    [Fact]
    public async Task Context_siniri_cikti_secenegini_daraltir()
    {
        _catalog.EndpointsJson = Endpoints.Replace("100000", "8096");

        await Run("/config", "3", "1", "");

        Assert.Equal([" 1) 1024", " 2) 2048", " 3) 4096"], Options("Çıktı sınırı (token)"));
    }

    /// <summary>Kapatma doğrulanamıyorsa yalnız sağlayıcı varsayılanı sunulur.</summary>
    [Theory]
    [InlineData("\"mandatory\":false", "\"mandatory\":true")]
    [InlineData(",\"reasoning\"]", "]")]
    public async Task Muhakeme_kapatma_dogrulanamiyorsa_sunulmaz(string from, string to)
    {
        _catalog.ModelsJson = Models.Replace(from, to);
        _catalog.EndpointsJson = Endpoints.Replace(from, to);

        await Run("/config", "3", "2", "");

        Assert.Equal([" 1) providerDefault"], Options("Muhakeme"));
    }

    /// <summary>Politika alanları tek tek kaydedilir, şema 2 yazılır ve geçmiş korunur.</summary>
    [Theory]
    [InlineData("1", "3", "0.50", 3, 120, 4000)]
    [InlineData("2", "4", "0.01", 100, 120, 4000)]
    [InlineData("3", "3", "0.01", 3, 300, 4000)]
    [InlineData("4", "4", "0.01", 3, 120, 32000)]
    public async Task Politika_alani_kaydedilir(
        string field, string value, string budget, int calls, int timeout, int input)
    {
        string model = File.ReadAllText(ModelPath);

        await Run("u1", "/config", "4", field, value, "e");

        Assert.Equal(new SeasonPolicy(2, decimal.Parse(budget, CultureInfo.InvariantCulture), calls, timeout, 0, true, input), Read()!.Policy);
        Assert.Equal(model, File.ReadAllText(ModelPath));
        Assert.Equal((1, 2, AgentRole.Analyst), Conversation());
    }

    /// <summary>Katalog yokken girdi sınırı büyütmeyen politika değişiklikleri kaydedilir.</summary>
    [Fact]
    public async Task Katalogsuz_politika_degisimi_kaydedilir()
    {
        File.WriteAllText(PolicyPath, SettingsDirectory.Policy
            .Replace("\"schemaVersion\":1", "\"schemaVersion\":2,\"maxInputTokens\":16000"));
        _catalog.Status = HttpStatusCode.InternalServerError;

        await Run("/config", "4", "4", "1", "e");

        Assert.Equal(4000, Read()!.Policy.MaxInputTokens);
        Assert.Empty(_catalog.Requests);
    }

    /// <summary>Girdi sınırı büyürken katalog denetlenemiyorsa kaydedilmez.</summary>
    [Fact]
    public async Task Sinir_artisi_katalog_ister()
    {
        _catalog.Status = HttpStatusCode.InternalServerError;
        var before = Snapshot();

        await Run("/config", "4", "4", "2", "e");

        Assert.Equal(before, Snapshot());
        Assert.Contains(_view.Warnings, w => w.StartsWith("Kaydedilmedi.", StringComparison.Ordinal));
    }

    /// <summary>Kayıtlı model fiyatı değiştiyse parametre kaydı reddedilir.</summary>
    [Fact]
    public async Task Fiyati_degisen_modelde_parametre_kaydedilmez()
    {
        _catalog.EndpointsJson = Endpoints.Replace("0.000000075", "0.0000001");
        var before = Snapshot();

        await Run(ShorterOutput);

        Assert.Equal(before, Snapshot());
        Assert.Contains(_view.Warnings, w => w.Contains("Fiyat değişmiş"));
    }

    /// <summary>Bütçeyi aşan en pahalı istek kaydı engellemez ama uyarır.</summary>
    [Fact]
    public async Task Butce_asimi_uyarilir()
    {
        _catalog.EndpointsJson = Endpoints.Replace("0.0000003", "0.000002");

        await Run(SelectY);

        Assert.Contains(_view.Warnings, w => w.StartsWith("En pahalı istek bütçeyi aşıyor", StringComparison.Ordinal));
        Assert.Equal(2m, Read()!.Model.Pricing!.Output);
    }

    /// <summary>Her adımda vazgeçme veya onay reddi dosyaları ve konuşmayı korur.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("iptal")]
    [InlineData("/x")]
    [InlineData("2|")]
    [InlineData("2|m/y|")]
    [InlineData("2|m/y|1|")]
    [InlineData("2|m/y|1|1|")]
    [InlineData("2|m/y|1|1|4|")]
    [InlineData("2|m/y|1|1|4|2|h")]
    [InlineData("2|m/y|1|1|4|2|")]
    [InlineData("2|m/y|1|1|4|2|E!")]
    [InlineData("3|")]
    [InlineData("3|1|")]
    [InlineData("3|2|")]
    [InlineData("3|1|1|h")]
    [InlineData("4|")]
    [InlineData("4|2|")]
    [InlineData("4|2|2|h")]
    public async Task Vazgecme_hicbir_seyi_degistirmez(string steps)
    {
        var before = Snapshot();

        await Run(["u1", "/config", .. steps.Split('|')]);

        Assert.Equal(before, Snapshot());
        Assert.Equal((1, 2, AgentRole.Analyst), Conversation());
        Assert.DoesNotContain("Ayarlar kaydedildi.", _view.Infos);
    }

    /// <summary>Girdi sonu vazgeçmedir.</summary>
    [Fact]
    public async Task Girdi_sonu_vazgecer()
    {
        var before = Snapshot();

        await Run("/config", "2", "m/y");

        Assert.Equal(before, Snapshot());
    }

    /// <summary>Geçersiz numara ve boş arama sonucu soruyu yineler.</summary>
    [Fact]
    public async Task Gecersiz_secim_yeniden_sorulur()
    {
        await Run("/config", "0", "9", "x", "2", "yok", "m/y", "1", "1", "4", "2", "e");

        Assert.Equal(3, _view.Warnings.Count(w => w == "Geçersiz numara."));
        Assert.Contains("Eşleşen model yok.", _view.Warnings);
        Assert.Equal("m/y", Read()!.Model.ModelId);
    }

    /// <summary>Uzun model listesi 20 satırla sınırlanır ve kimliğe göre sıralanır.</summary>
    [Fact]
    public async Task Model_listesi_sinirlanir()
    {
        _catalog.ModelsJson = $$"""{"data":[{{string.Join(",", Enumerable.Range(10, 25).Reverse()
            .Select(i => $$"""{"id":"m/a{{i}}"}"""))}}]}""";

        await Run("/config", "2", "m/a", "");

        string[] listed = Options("Model");
        Assert.Equal(20, listed.Length);
        Assert.Equal(" 1) m/a10 - m/a10", listed[0]);
        Assert.Contains(_view.Infos, i => i.StartsWith("25 eşleşme", StringComparison.Ordinal));
    }

    /// <summary>Güvenle kullanılamayan uç nokta listelenmez ve nedeni bildirilir.</summary>
    [Theory]
    [InlineData("\"completion\":\"0.0000003\"", "\"completion\":\"x\"", "fiyat eksik")]
    [InlineData("\"prompt\":\"0.000000075\"", "\"prompt\":\"2000\"", "fiyat eksik")]
    [InlineData("\"completion\":\"0.0000003\"", "\"completion\":\"0.0000003\",\"overrides\":[{}]", "koşullu fiyat")]
    [InlineData("\"completion\":\"0.0000003\"", "\"completion\":\"0.0000003\",\"request\":\"1\"", "desteklenmeyen ücret (request)")]
    [InlineData("\"quantization\":\"fp8\"", "\"quantization\":\"yeni9\"", "tanınmayan precision")]
    [InlineData("\"max_tokens\",", "", "çıktı sınırı desteklenmiyor")]
    [InlineData("\"max_completion_tokens\":32000", "\"max_completion_tokens\":null", "kapasite bilinmiyor")]
    [InlineData("\"context_length\":100000", "\"context_length\":null", "kapasite bilinmiyor")]
    [InlineData("100000", "4500", "context'e sığmıyor")]
    public async Task Uygun_olmayan_uc_nokta_elenir(string from, string to, string reason)
    {
        _catalog.EndpointsJson = Endpoints.Replace(from, to);
        var before = Snapshot();

        await Run("/config", "2", "m/y", "1");

        Assert.Contains(_view.Infos, i => i.StartsWith("1 uç nokta listelenmedi", StringComparison.Ordinal) && i.Contains(reason));
        Assert.Contains("Bu model için seçilebilir uç nokta yok.", _view.Warnings);
        Assert.Equal(before, Snapshot());
    }

    /// <summary>Katalog hatası veya bozuk katalog hiçbir şeyi değiştirmez.</summary>
    [Theory]
    [InlineData("500", "2")]
    [InlineData("bozuk", "2")]
    [InlineData("""{"data":5}""", "2")]
    [InlineData("500", "3|1")]
    public async Task Katalog_hatasi_degistirmez(string failure, string steps)
    {
        if (failure == "500")
        {
            _catalog.Status = HttpStatusCode.InternalServerError;
        }
        else
        {
            _catalog.ModelsJson = _catalog.EndpointsJson = failure;
        }

        var before = Snapshot();

        await Run(["u1", "/config", .. steps.Split('|'), "u2"]);

        Assert.Contains("Katalog veya ayar klasörü okunamadı; hiçbir şey değiştirilmedi.", _view.Warnings);
        Assert.Equal(before, Snapshot());
        Assert.Equal(2, _view.Answers.Count);
    }

    /// <summary>Diğer dosya onay sırasında değişirse yazılmaz.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Diger_dosya_degisirse_yazilmaz(bool savingModel)
    {
        string other = savingModel ? PolicyPath : ModelPath;
        string target = savingModel ? ModelPath : PolicyPath;
        string before = File.ReadAllText(target);
        string[] steps = savingModel ? SelectY : MoreCalls;

        await Run(new HookInput(steps, "e", () => File.AppendAllText(other, " ")));

        Assert.Equal(before, File.ReadAllText(target));
        Assert.Contains(_view.Warnings, w => w.Contains("dosyası bu arada değişti"));
        Assert.Null(_session!.BlockedReason);
    }

    /// <summary>Kaydedilecek dosya onay sırasında değişirse yazılmaz ve canlı kullanım kapanır.</summary>
    [Fact]
    public async Task Hedef_dosya_degisirse_yazilmaz_ve_kapanir()
    {
        _live = true;
        _keys = Keys('e');

        await Run(new HookInput([.. SelectY, "u1"], "e", () => File.AppendAllText(ModelPath, " ")));

        Assert.Equal("m/x", Read()!.Model.ModelId);
        Assert.Equal(ConfigSession.RestartReason, _session!.BlockedReason);
        Assert.Empty(_network.Requests);
    }

    /// <summary>Değiştirmeden önceki kayıt hatasında disk ve oturum aynen kalır.</summary>
    [Fact]
    public async Task Degistirme_oncesi_hata_oturumu_korur()
    {
        _live = true;
        _checkpoint = step => ThrowAt(step, "save:kept:");
        string before = File.ReadAllText(ModelPath);

        await Run(["u1", .. SelectY, "u2"]);

        Assert.Equal(before, File.ReadAllText(ModelPath));
        Assert.Null(_session!.BlockedReason);
        Assert.Equal((1, 4, AgentRole.Analyst), Conversation());
        Assert.Equal(2, _network.Requests.Count);
    }

    /// <summary>
    /// Dosya değiştikten sonraki kayıt hatasında canlı çağrı engellenir, yeniden başlatma istenir ve
    /// aynı oturumda yeni değişiklik uygulanmaz.
    /// </summary>
    [Fact]
    public async Task Degistirme_sonrasi_hata_canliyi_kapatir()
    {
        _live = true;
        _keys = Keys('e');
        _checkpoint = step => ThrowAt(step, "save:replaced:");

        await Run(["u1", .. SelectY, "u2", "/config", "4", "/config", "1"]);

        Assert.Equal("m/y", Read()!.Model.ModelId);
        Assert.Equal(3, Read()!.Policy.MaxCalls);
        Assert.Single(_network.Requests);
        Assert.Contains(ConfigSession.RestartReason, _view.Errors);
        Assert.Contains(_view.Errors, e => e.Contains("yeniden başlatın"));
        Assert.Equal(2, _view.Errors.Count);
        Assert.Contains(ConfigSession.RestartReason, _view.Warnings);
        Assert.Contains("Canlı onay       : yok; istek gönderilmez", _view.Infos);
    }

    /// <summary>Canlı oturumda model değişimi yeniden onaylanır; yeni istek yeni modelle ve geçmişsiz gider.</summary>
    [Fact]
    public async Task Canli_model_degisimi_yeni_modelle_surer()
    {
        _live = true;
        _keys = Keys('e');

        await Run(["u1", .. SelectY, "u2"]);

        Assert.Equal(2, _network.Requests.Count);
        Assert.Contains("\"model\":\"m/x\"", _network.Requests[0].Body);
        Assert.Contains("\"model\":\"m/y\"", _network.Requests[1].Body);
        Assert.DoesNotContain("u1", _network.Requests[1].Body);
        Assert.Contains("Yeni ayarlar canlı oturuma uygulandı.", _view.Infos);
        Assert.Equal(2, _guard.Calls);
        Assert.Equal(0.000246m, _guard.SpentUsd);
    }

    /// <summary>Yalnız uç nokta değişse de yeni konuşma başlar; eski geçmiş yeni sağlayıcıya gitmez (N41).</summary>
    [Fact]
    public async Task Yalniz_uc_nokta_degisimi_gecmisi_tasimaz()
    {
        _live = true;
        _keys = Keys('e');
        // Model, precision ve fiyat aynı kalır; katalogda yalnız sağlayıcı uç noktası değişir.
        HookInput input = new(["u1", .. SelectX, "u2"], "/config", () => _catalog.EndpointsJson = Endpoints
            .Replace("saglayici/fp8", "baska/fp8").Replace("\"Saglayici\"", "\"Baska\""));

        await Run(input);

        Assert.Equal(("m/x", "baska/fp8", "fp8"),
            (Read()!.Model.ModelId, Read()!.Model.Endpoint, Read()!.Model.Precision));
        Assert.Equal(2, _network.Requests.Count);
        Assert.Contains("\"only\":[\"baska/fp8\"]", _network.Requests[1].Body);
        Assert.DoesNotContain("u1", _network.Requests[1].Body);
        Assert.Equal((2, 2, AgentRole.Analyst), Conversation());
        Assert.Contains("Yeni konuşma başlar.", _view.Infos);
    }

    /// <summary>Canlı oturumda parametre değişimi aynı geçmişle yeni sınırı gönderir.</summary>
    [Fact]
    public async Task Canli_parametre_degisimi_gecmisi_tasir()
    {
        _live = true;
        _keys = Keys('e');

        await Run(["u1", .. ShorterOutput, "u2"]);

        Assert.Contains("\"max_tokens\":1024", _network.Requests[1].Body);
        Assert.Contains("u1", _network.Requests[1].Body);
    }

    /// <summary>Yeni onay reddedilirse ayar kayıtlı kalır ve hiçbir istek gönderilmez.</summary>
    [Fact]
    public async Task Canli_onay_reddi_istek_gondermez()
    {
        _live = true;
        _keys = Keys('h');

        await Run([.. MoreCalls, "u1"]);

        Assert.Equal(10, Read()!.Policy.MaxCalls);
        Assert.Empty(_network.Requests);
        Assert.Contains(_view.Warnings, w => w.Contains("Canlı mod onaylanmadı.") && w.Contains("yeniden başlatın"));
        Assert.Null(_session!.BlockedReason);
    }

    /// <summary>Kayıt başarılı ama onay adımı patlarsa canlı çağrı engellenir.</summary>
    [Fact]
    public async Task Uygulama_hatasi_canliyi_kapatir()
    {
        _live = true;
        _keys = new ThrowingKeys();

        await Run([.. MoreCalls, "u1", .. ShorterOutput]);

        Assert.Equal(10, Read()!.Policy.MaxCalls);
        Assert.Equal(8192, Read()!.Model.MaxOutputTokens);
        Assert.Equal(ConfigSession.RestartReason, _session!.BlockedReason);
        Assert.Empty(_network.Requests);
    }

    /// <summary>Konuşma sıfırlanamazsa yeni model onaylanmaz; eski geçmiş yeni modele gitmez.</summary>
    [Fact]
    public async Task Sifirlama_hatasi_canliyi_kapatir()
    {
        _live = true;
        _keys = Keys('e');
        _roles = new FailingReset();

        await Run(["u1", .. SelectY, "u2"]);

        Assert.Equal(ConfigSession.RestartReason, _session!.BlockedReason);
        Assert.Single(_network.Requests);
    }

    /// <summary>Kayıtla onay arasında dosya değişirse değişen ayar onaylanmış sayılmaz.</summary>
    [Fact]
    public async Task Onay_sirasinda_degisen_ayar_uygulanmaz()
    {
        _live = true;
        _keys = new HookKeys(() => File.WriteAllText(ModelPath,
            SettingsDirectory.Model.Replace("8192", "2048")));

        await Run([.. MoreCalls, "u1"]);

        Assert.Equal(ConfigSession.RestartReason, _session!.BlockedReason);
        Assert.Empty(_network.Requests);
    }

    /// <summary>Disk elle değiştiyse konuşma, oturumun modeline göre sıfırlanır.</summary>
    [Fact]
    public async Task Disk_elle_degistiyse_konusma_sifirlanir()
    {
        await Run(new HookInput(["u1", .. ShorterOutput], "/config", () => File.WriteAllText(
            ModelPath, SettingsDirectory.Model.Replace("\"m/x\"", "\"m/y\""))));

        Assert.Equal((2, 0, AgentRole.Analyst), Conversation());
    }

    /// <summary>Çağrı sınırı harcananın altında kalırsa istek gitmez; sayaç sıfırlanmaz.</summary>
    [Fact]
    public async Task Sayaclar_korunur()
    {
        _live = true;
        _keys = Keys('e');
        File.WriteAllText(PolicyPath, SettingsDirectory.Policy.Replace("\"maxCalls\":3", "\"maxCalls\":10"));

        await Run("u1", "u2", "u3", "/config", "4", "2", "1", "e", "u4");

        Assert.Equal(3, _guard.Calls);
        Assert.Equal(3, _network.Requests.Count);
        Assert.Equal("Çağrı sınırı doldu.", _guard.ClosedReason);
    }

    /// <summary>Maliyeti bilinmeyen istekten sonraki blok ayar değişikliğiyle kalkmaz.</summary>
    [Fact]
    public async Task Blok_kalkmaz()
    {
        _live = true;
        _keys = Keys('e');
        _network.Response = RecordingHttpHandler.Success.Replace(",\"cost\":0.000123", string.Empty);

        await Run(["u1", .. SelectY, "u2"]);

        Assert.True(_guard.IsBlocked);
        Assert.Single(_network.Requests);
    }

    /// <summary>İstemci ayarını değiştirmek koruma onayını atlamaz.</summary>
    [Fact]
    public async Task Use_korumayi_atlamaz()
    {
        (LivePlan? plan, _) = await Planner().PrepareAsync(Read()!);
        _guard.Approve(plan!.Options, plan.Policy);
        var (client, http) = LiveChatClientFactory.Create(_guard, plan, "test-anahtari", _network);

        client.Use(plan.Options with { Model = "m/y" });

        await Assert.ThrowsAsync<ExecutionDeniedException>(() =>
            client.GetResponseAsync([new ChatMessage(ChatRole.User, "u")]));
        Assert.Empty(_network.Requests);
        Assert.Equal(0, _guard.Calls);
        Assert.Throws<ArgumentException>(() => client.Use(plan.Options with { Endpoint = " " }));
        http.Dispose();
    }

    /// <summary>Ayar yokken iki dosya birlikte oluşturulur ve yeni konuşma başlar.</summary>
    [Theory]
    [InlineData("2")]
    [InlineData("4")]
    public async Task Ayar_yokken_birlikte_olusturulur(string choice)
    {
        _directory = Path.Combine(_settings.Path, "yeni");

        await Run("u1", "/config", choice, "m/y", "1", "1", "4", "2", "1", "2", "3", "4", "e");

        SeasonSettings saved = Read()!;
        Assert.Equal("m/y", saved.Model.ModelId);
        Assert.Equal(new SeasonPolicy(2, 0.01m, 10, 300, 0, true, 32000), saved.Policy);
        Assert.Equal(2, Directory.GetFiles(_directory).Length);
        Assert.Equal((2, 0, AgentRole.Analyst), Conversation());
    }

    /// <summary>Ayar yokken parametre değişmez; yarıda vazgeçilirse klasör oluşmaz.</summary>
    [Theory]
    [InlineData("3")]
    [InlineData("2|m/y|1|1|4|2|1|")]
    [InlineData("2|m/y|1|1|4|2|1|1|1|1|h")]
    public async Task Ayar_yokken_yarim_kayit_olmaz(string steps)
    {
        _directory = Path.Combine(_settings.Path, "yeni");

        await Run(["/config", .. steps.Split('|')]);

        Assert.False(Directory.Exists(_directory));
    }

    /// <summary>Başka dosya bulunan klasöre sıfırdan yazılmaz.</summary>
    [Fact]
    public async Task Dolu_klasore_olusturulmaz()
    {
        _directory = Path.Combine(_settings.Path, "yeni");
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "not.txt"), "x");

        await Run("/config", "2", "m/y");

        Assert.Single(Directory.GetFileSystemEntries(_directory));
        Assert.Contains(_view.Warnings, w => w.StartsWith("Ayar klasöründe ayar yok", StringComparison.Ordinal));
        Assert.Empty(_catalog.Requests);
    }

    /// <summary>Yalnız bozuk model dosyası yeniden yazılır.</summary>
    [Fact]
    public async Task Bozuk_model_yeniden_yazilir()
    {
        File.WriteAllText(ModelPath, "bozuk");
        string policy = File.ReadAllText(PolicyPath);

        await Run(SelectY);

        Assert.Equal("m/y", Read()!.Model.ModelId);
        Assert.Equal(policy, File.ReadAllText(PolicyPath));
    }

    /// <summary>Politika dosyası yoksa dört alan sorulur ve yalnız politika yazılır.</summary>
    [Fact]
    public async Task Eksik_politika_tamamlanir()
    {
        File.Delete(PolicyPath);
        string model = File.ReadAllText(ModelPath);

        await Run("/config", "4", "2", "2", "2", "2", "e");

        Assert.Equal(new SeasonPolicy(2, 0.10m, 10, 120, 0, true, 8000), Read()!.Policy);
        Assert.Equal(model, File.ReadAllText(ModelPath));
    }

    /// <summary>Korunan klasöre menüden de yazılmaz.</summary>
    [Fact]
    public async Task Korunan_klasore_yazilmaz()
    {
        var before = Snapshot();

        await Run(new ScriptedMessageInput(SelectY), _settings.Path);

        Assert.Equal(before, Snapshot());
        Assert.Contains(_view.Warnings, w => w.Contains("korunan"));
    }

    /// <summary>Sıfırlama seçeneği menüde görünür.</summary>
    [Fact]
    public async Task Sifirlama_menude_gorunur()
    {
        await Run("/config", "");

        Assert.Equal(" 5) Yapılandırmayı sıfırla", Options("Yapılandırma")[4]);
    }

    /// <summary>Negatif: onay verilmezse dosyalar, konuşma ve canlı onay değişmez.</summary>
    [Theory]
    [InlineData("h")]
    [InlineData("")]
    [InlineData("evet")]
    public async Task Sifirlama_reddi_hicbir_seyi_degistirmez(string answer)
    {
        _live = true;
        _keys = Keys('e');
        var before = Snapshot();

        await Run("u1", "/config", "5", answer, "u2");

        Assert.Equal(before, Snapshot());
        Assert.Empty(Backups());
        Assert.False(_session!.ExitRequested);
        Assert.Equal((1, 4, AgentRole.Analyst), Conversation());
        Assert.Equal(2, _network.Requests.Count);
    }

    /// <summary>Negatif: onay sorusunda girdi biterse vazgeçilmiş sayılır.</summary>
    [Fact]
    public async Task Sifirlama_girdi_sonunda_degistirmez()
    {
        var before = Snapshot();

        await Run("/config", "5");

        Assert.Equal(before, Snapshot());
        Assert.Empty(Backups());
    }

    /// <summary>
    /// Pozitif: yedek dosya dosya aynıdır, EP01 değişmez, uygulama kapanır ve yeni istek gönderilemez.
    /// </summary>
    [Fact]
    public async Task Onayli_sifirlama_yedekler_ve_kapatir()
    {
        _live = true;
        _keys = Keys('e');
        File.WriteAllText(Path.Combine(_directory, "model-config.x.bak.json"), "eski yedek");
        var before = Snapshot();
        string[] source = SourceFiles();

        await Run("u1", "/config", "5", "e", "u2", "/context");

        // Döngü kapanmıştır: sonraki komut hiç işlenmez.
        Assert.DoesNotContain(_view.Infos, i => i.StartsWith("Bağlam:", StringComparison.Ordinal));
        string backup = Assert.Single(Backups());
        Assert.False(Directory.Exists(_directory));
        Assert.Equal(before, Directory.GetFiles(backup).Order()
            .Select(f => $"{Path.GetFileName(f)}|{File.ReadAllText(f)}").ToArray());
        Assert.Equal(source, SourceFiles());
        Assert.True(_session!.ExitRequested);
        Assert.Single(_network.Requests);
        await Assert.ThrowsAsync<ExecutionDeniedException>(
            () => _client!.GetResponseAsync([new ChatMessage(ChatRole.User, "u3")]));
        Assert.Single(_network.Requests);
        Assert.Equal((1, 2, AgentRole.Analyst), Conversation());
        Assert.Contains(_view.Infos, i => i == $"Yedek: {backup}");
    }

    /// <summary>Sıfırlamadan sonraki açılışta mevcut başlangıç akışı EP01 aktarımını önerir.</summary>
    [Fact]
    public async Task Sifirlama_sonrasi_acilis_aktarimi_onerir()
    {
        await Run("/config", "5", "e");
        var (console, output) = TextConsole.Create();

        string? notice = await new SettingsStartup(console, Keys('e')).RunAsync(
            _directory, _source.Path, new SettingsStore(_directory, [_source.Path]), interactive: true);

        Assert.Contains("EP01 ayarlarını aktarma", output.ToString());
        Assert.Equal("EP01 ayarları aktarıldı.", notice);
        Assert.NotNull(Read());
    }

    /// <summary>Negatif: EP01 ayarı yoksa veya bozuksa sıfırlanmaz; onay sorulmaz.</summary>
    [Theory]
    [InlineData("model-config.json", null)]
    [InlineData("execution-policy.json", "{")]
    public async Task EP01_gecersizse_sifirlanmaz(string file, string? content)
    {
        string path = Path.Combine(_source.Path, file);

        if (content is null)
        {
            File.Delete(path);
        }
        else
        {
            File.WriteAllText(path, content);
        }

        var before = Snapshot();

        await Run("/config", "5", "e");

        Assert.Equal(before, Snapshot());
        Assert.Empty(Backups());
        Assert.Contains(_view.Warnings, w => w.StartsWith("EP01 ayarı okunamadı", StringComparison.Ordinal));
        Assert.DoesNotContain("Sıfırlansın mı? (e/H)", _view.Warnings);
    }

    /// <summary>Negatif: aktarımın kapalı olduğu klasörde (--config-dir) sıfırlanmaz.</summary>
    [Fact]
    public async Task Aktarim_kapaliysa_sifirlanmaz()
    {
        _importAllowed = false;
        var before = Snapshot();

        await Run("/config", "5", "e");

        Assert.Equal(before, Snapshot());
        Assert.Empty(Backups());
        Assert.Contains(_view.Warnings, w => w.Contains("--config-dir"));
    }

    /// <summary>Taşıma başarısızsa dosyalar, canlı onay ve oturum yerinde kalır.</summary>
    [Fact]
    public async Task Tasima_basarisizsa_oturum_surer()
    {
        _live = true;
        _keys = Keys('e');
        var before = Snapshot();
        FileStream? held = null;
        _checkpoint = step =>
        {
            if (step == "reset:hashed")
            {
                held = new FileStream(ModelPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            }
        };

        await Run("/config", "5", "e", "u1");
        held!.Dispose();

        Assert.Equal(before, Snapshot());
        Assert.Empty(Backups());
        Assert.False(_session!.ExitRequested);
        Assert.Single(_network.Requests);
    }

    /// <summary>Yedek doğrulanamaz ve geri de alınamazsa canlı onay kalkar ve uygulama kapanır.</summary>
    [Fact]
    public async Task Geri_alinamayan_yedekte_uygulama_kapanir()
    {
        _live = true;
        _keys = Keys('e');
        _checkpoint = step =>
        {
            if (step == "reset:moved")
            {
                File.AppendAllText(Path.Combine(Backups().Single(), "model-config.json"), " ");
                Directory.CreateDirectory(_directory);
            }
        };

        await Run("/config", "5", "e", "u1");

        Assert.True(_session!.ExitRequested);
        Assert.Empty(_network.Requests);
        Assert.Contains(_view.Errors, e => e.Contains(Backups().Single()));
    }

    /// <summary>Test klasörünün yedekleri.</summary>
    private string[] Backups() => Directory.GetDirectories(
        Path.GetDirectoryName(_settings.Path)!, Path.GetFileName(_settings.Path) + ".yedek-*");

    /// <summary>Sahte EP01 klasörünün dosya adları ve içerikleri.</summary>
    private string[] SourceFiles() =>
        [.. Directory.GetFiles(_source.Path).Order().Select(f => $"{Path.GetFileName(f)}|{File.ReadAllText(f)}")];

    /// <summary>Menü, arama ve onay soruları giriş alanına kendi ipucunu verir; mesajlar vermez.</summary>
    [Fact]
    public async Task Sorular_secim_ipucuyla_okunur()
    {
        HintInput input = new(["u1", "/config", "2", "m/y", "1", "1", "4", "2", "e", "/config", "5", "h"]);

        await Run(input);

        Assert.Equal("Seçim numarası (1-6) · boş Enter: vazgeç", input.Hints[0]);
        Assert.Contains("Model adından bir parça · boş Enter: vazgeç", input.Hints);
        Assert.Equal(2, input.Hints.Count(h => h == "e: evet · diğer: vazgeç"));
        // Mesaj ve komut satırları (u1 ve iki /config) ipucusuz okunur.
        Assert.Equal(9, input.Hints.Count);
    }

    /// <summary>Seçim okumalarının ipuçlarını kaydeden giriş.</summary>
    private sealed class HintInput(string[] lines) : IMessageInput
    {
        private readonly Queue<string> _lines = new(lines);

        public List<string> Hints { get; } = [];

        /// <summary>Sıradaki satırı döndürür.</summary>
        public Task<string?> ReadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(_lines.TryDequeue(out string? line) ? line : null);

        /// <summary>İpucunu kaydedip sıradaki satırı döndürür.</summary>
        public Task<string?> ReadChoiceAsync(string hint, CancellationToken cancellationToken)
        {
            Hints.Add(hint);
            return ReadAsync(cancellationToken);
        }
    }

    private const string SecretKey = "sk-test-GIZLI-123";

    /// <summary>Menüde API anahtarı seçeneği görünür.</summary>
    [Fact]
    public async Task Anahtar_secenegi_menude_gorunur()
    {
        await Run("/config", "");

        Assert.Equal(" 6) API anahtarını tanımla", Options("Yapılandırma")[5]);
    }

    /// <summary>
    /// Pozitif: doğrulama resmî adrese gider, onaydan sonra ilk istek girilen anahtarla ve DEMO geçmişi
    /// olmadan gider; anahtar ekrana, dosyalara ve istek gövdesine yazılmaz.
    /// </summary>
    [Fact]
    public async Task Onayli_gecis_canli_konusma_acar()
    {
        _activatable = true;
        _keys = Keys('e');
        var files = Snapshot();

        await Activate(SecretKey, "demo-mesaji", "/config", "6", "canli-mesaji", "/usage");

        // Doğrulama, geçiş raporu ve /usage; mesaj göndermek finansal sorgu yapmaz.
        HttpRequestMessage[] keyed = [.. _catalog.Requests.Where(r => r.Headers.Authorization is not null)];
        Assert.Equal(
            ["key", "key", "credits", "key", "credits"],
            keyed.Select(r => r.RequestUri!.AbsoluteUri.Replace("https://openrouter.ai/api/v1/", string.Empty)));
        Assert.All(keyed, r => Assert.Equal((HttpMethod.Get, $"Bearer {SecretKey}"), (r.Method, r.Headers.Authorization!.ToString())));
        Assert.Equal(1, _guard.Calls);
        Assert.Equal(0.000123m, _guard.SpentUsd);
        Assert.False(_guard.IsBlocked);
        var sent = Assert.Single(_network.Requests);
        Assert.Contains("canli-mesaji", sent.Body);
        Assert.DoesNotContain("demo-mesaji", sent.Body);
        Assert.DoesNotContain(SecretKey, sent.Body);
        Assert.Equal($"Bearer {SecretKey}", Assert.Single(_network.Authorizations));
        Assert.NotNull(_opened);
        Assert.Equal((2, 2, AgentRole.Analyst), Conversation());
        Assert.Equal(files, Snapshot());
        Assert.Contains("N/A (bu anahtarın yetkisi yok)", _view.Infos[^1]);
        Assert.Contains("Limit     : sınırsız", _view.Infos[^1]);
        Assert.Contains("Çağrı: 1/", _view.Measured[^1]);
        AssertHidden("ETIKET");
        AssertHidden("HAM-GOVDE");
        Assert.Contains(_view.Infos, i => i.StartsWith("Cevap: 1 ", StringComparison.Ordinal));
        AssertHidden(SecretKey);
    }

    /// <summary>Negatif: vazgeçme ve geçersiz biçimde hiçbir istek gitmez; DEMO ve geçmiş kalır.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("iki parca")]
    [InlineData("anahtar-ç")]
    [InlineData("satir\nsonu")]
    public async Task Vazgecme_ve_gecersiz_bicim_demoda_birakir(string? key)
    {
        _activatable = true;
        _keys = Keys('e');

        await Activate(key, "u1", "/config", "6", "u2");

        Assert.Empty(_catalog.Requests);
        AssertDemo();
    }

    /// <summary>Negatif: çok uzun değer anahtar sayılmaz.</summary>
    [Fact]
    public async Task Cok_uzun_anahtar_reddedilir()
    {
        _activatable = true;

        await Activate(new string('a', 513), "u1", "/config", "6", "u2");

        Assert.Empty(_catalog.Requests);
        AssertDemo();
    }

    /// <summary>
    /// Negatif: doğrulama başarısızsa tek sorgu gider; yönlendirme izlenmez, ham gövde ve anahtar
    /// gösterilmez.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "HTTP 401")]
    [InlineData(HttpStatusCode.Forbidden, "HTTP 403")]
    [InlineData(HttpStatusCode.Redirect, "HTTP 302")]
    [InlineData(HttpStatusCode.InternalServerError, "HTTP 500")]
    [InlineData(null, "bağlantı hatası")]
    public async Task Dogrulanamayan_anahtar_demoda_birakir(HttpStatusCode? status, string reason)
    {
        _activatable = true;
        _keys = Keys('e');
        _catalog.KeyStatus = status;

        await Activate(SecretKey, "u1", "/config", "6", "u2");

        Assert.Single(_catalog.Requests);
        Assert.Contains(_view.Warnings, w => w.Contains(reason) && w.EndsWith("DEMO sürüyor.", StringComparison.Ordinal));
        AssertHidden(SecretKey);
        AssertHidden("HAM-GOVDE");
        AssertDemo();
    }

    /// <summary>Negatif: insan onayı yoksa, katalog uymuyorsa veya ayar bozuksa DEMO kalır.</summary>
    [Theory]
    [InlineData("ret")]
    [InlineData("fiyat")]
    [InlineData("ayar")]
    public async Task Hazirlik_basarisizsa_demo_surer(string failure)
    {
        _activatable = true;
        _keys = Keys(failure == "ret" ? 'h' : 'e');

        if (failure == "fiyat")
        {
            _catalog.EndpointsJson = Endpoints.Replace("0.000000075", "0.0000001");
        }
        else if (failure == "ayar")
        {
            File.WriteAllText(ModelPath, "{");
        }

        await Activate(SecretKey, "u1", "/config", "6", "u2");

        AssertHidden(SecretKey);
        AssertDemo();
    }

    /// <summary>Negatif: onay sırasında ayar değişirse canlıya geçilmez.</summary>
    [Fact]
    public async Task Onay_sirasinda_degisen_ayarla_gecilmez()
    {
        _activatable = true;
        _keys = new HookKeys(() => File.WriteAllText(
            ModelPath, File.ReadAllText(ModelPath).Replace("8192", "4096")));

        await Activate(SecretKey, "u1", "/config", "6", "u2");

        AssertDemo();
    }

    /// <summary>Negatif: onaydan sonraki adım hata verirse istemci geri alınır, DEMO ve geçmiş kalır.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Gecis_yarida_kalirsa_demo_surer(bool resetFails)
    {
        _activatable = true;

        if (resetFails)
        {
            _roles = new FailingReset();
            _keys = Keys('e');
        }
        else
        {
            _keys = new ThrowingKeys();
        }

        await Activate(SecretKey, "u1", "/config", "6", "u2");

        Assert.Contains("Canlı moda geçilemedi; DEMO sürüyor.", _view.Warnings);
        AssertHidden("sahte");
        AssertDemo();
    }

    /// <summary>Yarıda kalan geçişten sonra açılan yeni konuşma da DEMO istemcisini kullanır.</summary>
    [Fact]
    public async Task Yarida_kalan_gecisten_sonra_yeni_konusma_demodur()
    {
        _activatable = true;
        _keys = Keys('e');
        _roles = new FailingReset();

        await Activate(SecretKey, "/config", "6", "/role architect", "u1");

        Assert.Equal(["Mesajınız alındı."], _view.Answers);
        Assert.Empty(_network.Requests);
    }

    /// <summary>Canlı oturumda anahtar sorulmaz ve hiçbir şey değişmez.</summary>
    [Fact]
    public async Task Canli_modda_anahtar_degismez()
    {
        _live = true;
        _keys = Keys('e');

        SecretInput input = await Activate(SecretKey, "u1", "/config", "6", "u2");

        Assert.Equal(0, input.SecretReads);
        Assert.Contains(_view.Warnings, w => w.StartsWith("Canlı modda API anahtarı değiştirilemez", StringComparison.Ordinal));
        Assert.Equal(2, _network.Requests.Count);
        Assert.Contains("u1", _network.Requests[1].Body);
        Assert.Equal(2, _guard.Calls);
    }

    /// <summary>Geçişten sonraki ayar değişikliği aynı canlı oturuma yeniden onayla uygulanır.</summary>
    [Fact]
    public async Task Gecisten_sonra_ayar_degisikligi_canliya_uygulanir()
    {
        _activatable = true;
        _keys = Keys('e');

        await Activate(SecretKey, ["/config", "6", "u1", .. ShorterOutput, "u2"]);

        Assert.Equal(2, _network.Requests.Count);
        Assert.Contains("\"max_tokens\":1024", _network.Requests[1].Body);
        Assert.Contains("u1", _network.Requests[1].Body);
        Assert.Equal(2, _guard.Calls);
        // Sınır değişikliğinde sayaçlar korunur.
        Assert.Contains("Çağrı: 2/", _view.Measured[^1]);
        Assert.Contains("0,000246 / ", _view.Measured[^1]);
    }

    /// <summary>Finansal sorgular başarısız olsa da canlı oturum mesaj göndermeyi sürdürür.</summary>
    [Fact]
    public async Task Basarisiz_finans_sorgusu_oturumu_durdurmaz()
    {
        _live = true;
        _catalog.KeyStatus = null;
        _catalog.CreditStatus = HttpStatusCode.InternalServerError;

        await Run("u1", "/usage", "u2");

        Assert.Equal(2, _network.Requests.Count);
        Assert.Equal(2, _guard.Calls);
        Assert.False(_guard.IsBlocked);
        Assert.Contains(_view.Infos, i => i.Contains("N/A (bağlantı hatası)") && i.Contains("N/A (HTTP 500)"));
        // Açılışta ve /usage'da birer rapor.
        Assert.Equal(4, _catalog.Requests.Count(r => r.Headers.Authorization is not null));
        AssertHidden("HAM-GOVDE");
    }

    /// <summary>DEMO'da /usage finansal sorgu yapmaz ve bütçe veya bakiye göstermez.</summary>
    [Fact]
    public async Task Demo_finans_bilgisi_gostermez()
    {
        _activatable = true;

        await Run("u1", "/usage");

        Assert.Null(await _session!.AccountAsync(CancellationToken.None));
        Assert.Empty(_catalog.Requests);
        Assert.DoesNotContain(_view.Infos, i => i.Contains("bakiye") || i.Contains("Çağrı:"));
        Assert.StartsWith("Girdi: N/A · Çıktı: N/A · Maliyet: N/A · Süre:", _view.Measured[^1]);
    }

    /// <summary>Maskeleyemeyen giriş anahtar okumaz.</summary>
    [Fact]
    public async Task Maskesiz_giris_anahtar_okumaz()
    {
        _activatable = true;

        await Run("u1", "/config", "6", "u2");

        Assert.Empty(_catalog.Requests);
        AssertDemo();
    }

    /// <summary>Canlı oturum kaydının metin dökümü anahtarı içermez.</summary>
    [Fact]
    public void Canli_oturum_dokumu_anahtari_icermez() =>
        Assert.Equal("LiveSession", new LiveSession(null!, null!, null!, SecretKey).ToString());

    /// <summary>Gizli girişi verilen değerle yanıtlayarak uygulamayı yürütür.</summary>
    private async Task<SecretInput> Activate(string? key, params string[] lines)
    {
        SecretInput input = new(lines, key);
        await Run(input);
        return input;
    }

    /// <summary>Hiçbir ücretli istek gitmemiş, DEMO konuşması iki turla sürmüştür.</summary>
    private void AssertDemo()
    {
        Assert.Empty(_network.Requests);
        Assert.Null(_opened);
        Assert.Equal(0, _guard.Calls);
        Assert.Equal(4, _service!.Status.HistoryMessages);
        Assert.Equal(1, _service.Status.Number);
    }

    /// <summary>Metin hiçbir bildirimde, ekranda veya ayar dosyasında yoktur.</summary>
    private void AssertHidden(string text) => Assert.DoesNotContain(
        text,
        string.Join('\n', [.. _view.Infos, .. _view.Warnings, .. _view.Errors, .. _view.Answers, .. _view.Measured,
            _screen?.ToString() ?? string.Empty, .. Snapshot()]));

    /// <summary>Gizli okumayı hazır değerle yanıtlayan giriş.</summary>
    private sealed class SecretInput(string[] lines, string? secret) : IMessageInput
    {
        private readonly Queue<string> _lines = new(lines);

        public int SecretReads { get; private set; }

        /// <summary>Sıradaki satırı döndürür.</summary>
        public Task<string?> ReadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(_lines.TryDequeue(out string? line) ? line : null);

        /// <summary>Hazır gizli değeri döndürür.</summary>
        public Task<string?> ReadSecretAsync(string hint, CancellationToken cancellationToken)
        {
            SecretReads++;
            return Task.FromResult(secret);
        }
    }

    private string ModelPath => Path.Combine(_directory, "model-config.json");

    private string PolicyPath => Path.Combine(_directory, "execution-policy.json");

    /// <summary>Diskteki geçerli ayar.</summary>
    private SeasonSettings? Read() => new SeasonSettingsReader(_directory).Read().Settings;

    /// <summary>Klasördeki dosya adları ve içerikleri.</summary>
    private string[] Snapshot() =>
        [.. Directory.GetFiles(_directory).Order().Select(f => $"{Path.GetFileName(f)}|{File.ReadAllText(f)}")];

    /// <summary>Konuşma numarası, geçmişteki mesaj sayısı ve rol.</summary>
    private (int, int, AgentRole) Conversation() =>
        (_service!.Status.Number, _service.Status.HistoryMessages!.Value, _service.Current);

    /// <summary>Başlığı verilen listenin numaralı satırları.</summary>
    private string[] Options(string title) =>
        [.. _view.Infos.Skip(_view.Infos.LastIndexOf(title) + 1).TakeWhile(i => i.Length > 2 && i[2] == ')')];

    /// <summary>Sahte katalogla planlayıcı.</summary>
    private LivePlanner Planner() => new(new OpenRouterCatalogClient(new HttpClient(_catalog)));

    /// <summary>Verilen satırlarla uygulamayı yürütür.</summary>
    private Task Run(params string[] lines) => Run(new ScriptedMessageInput(lines), _guarded);

    /// <summary>Verilen girişle uygulamayı yürütür.</summary>
    private Task Run(IMessageInput input) => Run(input, _guarded);

    /// <summary>Gerçek konuşma servisi, menü ve oturumla komut döngüsünü kurar.</summary>
    private async Task Run(IMessageInput input, string guarded)
    {
        OpenRouterCatalogClient catalog = new(new HttpClient(_catalog));
        LivePlanner planner = new(catalog);
        IChatClient client = new FakeChatClient();
        LiveSession? live = null;

        if (_live)
        {
            (LivePlan? plan, _) = await Planner().PrepareAsync(Read()!);
            _guard.Approve(plan!.Options, plan.Policy);
            var (liveClient, _) = LiveChatClientFactory.Create(_guard, plan, "test-anahtari", _network);
            client = liveClient;
            LiveModeSetup setup = new(
                TestApprovals.P07, new SeasonSettingsReader(_directory), planner, TextConsole.Create().Console, _keys);
            live = new LiveSession(_guard, liveClient, setup, "test-anahtari");
        }

        _service = new RoleConversationService(
            TestPrompts.Catalog, profile => new MafAgentRuntime(client, profile.Instructions));
        _session = new ConfigSession(
            _directory,
            new SettingsStore(_directory, [guarded], _checkpoint),
            planner,
            new ConfigMenu(_view, input, catalog),
            _view,
            input,
            _roles ?? _service,
            _interactive,
            live,
            _importAllowed ? _source.Path : null,
            _activatable && live is null ? Activation() : null);
        _client = client;

        // Program ile aynı sözleşme: istemci değişir, ağ istemcisi teslim alınır.
        LiveActivation Activation()
        {
            (IAnsiConsole console, StringWriter output) = TextConsole.Create();
            _screen = output;

            return new LiveActivation(
                _guard,
                new LiveModeSetup(TestApprovals.P07, new SeasonSettingsReader(_directory), planner, console, _keys),
                () => _network,
                next =>
                {
                    IChatClient previous = client;
                    client = next;
                    return previous;
                },
                http => _opened = http);
        }

        await new ConsoleConversationAdapter(
                _service, input, _view, closedReason: () => _session.BlockedReason ?? _guard.ClosedReason,
                budget: () => _live || _opened is not null
                    ? new SessionBudget(
                        _guard.Calls, _guard.Policy?.MaxCalls, _guard.SpentUsd,
                        _guard.Policy?.BudgetUsd, _guard.IsBlocked)
                    : null,
                roles: _service, configure: _session.RunAsync, exitRequested: () => _session.ExitRequested,
                account: _session.AccountAsync)
            .RunAsync();
    }

    /// <summary>Her onay sorusunda aynı tuşu veren klavye.</summary>
    private static ScriptedKeyInput Keys(char answer) =>
        new([.. Enumerable.Repeat(new ConsoleKeyInfo(answer, default, false, false, false), 5)]);

    /// <summary>İstenen kayıt adımında yazma hatası üretir.</summary>
    private static void ThrowAt(string step, string prefix)
    {
        if (step.StartsWith(prefix, StringComparison.Ordinal))
        {
            throw new IOException("sahte hata");
        }
    }

    /// <summary>İstenen satır ilk kez okunurken verilen işi yapan giriş.</summary>
    private sealed class HookInput(string[] lines, string at, Action action) : IMessageInput
    {
        private readonly Queue<string> _lines = new(lines);
        private bool _done;

        /// <summary>Sıradaki satırı döndürür.</summary>
        public Task<string?> ReadAsync(CancellationToken cancellationToken)
        {
            if (!_lines.TryDequeue(out string? line))
            {
                return Task.FromResult<string?>(null);
            }

            if (!_done && line == at)
            {
                _done = true;
                action();
            }

            return Task.FromResult<string?>(line);
        }
    }

    /// <summary>Onay tuşu okunurken hata veren klavye.</summary>
    private sealed class ThrowingKeys : IAnsiConsoleInput
    {
        /// <summary>Bekleyen tuş yoktur.</summary>
        public bool IsKeyAvailable() => false;

        /// <summary>Kullanılmaz.</summary>
        public ConsoleKeyInfo? ReadKey(bool intercept) => null;

        /// <summary>Terminal hatası üretir.</summary>
        public Task<ConsoleKeyInfo?> ReadKeyAsync(bool intercept, CancellationToken cancellationToken) =>
            throw new IOException("sahte terminal hatası");
    }

    /// <summary>Onay tuşu verilmeden önce bir iş yapan klavye.</summary>
    private sealed class HookKeys(Action action) : IAnsiConsoleInput
    {
        /// <summary>Bekleyen tuş yoktur.</summary>
        public bool IsKeyAvailable() => false;

        /// <summary>Kullanılmaz.</summary>
        public ConsoleKeyInfo? ReadKey(bool intercept) => null;

        /// <summary>İşi yapıp onay verir.</summary>
        public Task<ConsoleKeyInfo?> ReadKeyAsync(bool intercept, CancellationToken cancellationToken)
        {
            action();
            return Task.FromResult<ConsoleKeyInfo?>(new ConsoleKeyInfo('e', default, false, false, false));
        }
    }

    /// <summary>Sıfırlaması başarısız olan rol seçici.</summary>
    private sealed class FailingReset : IRoleSelector
    {
        public AgentRole Current => AgentRole.Analyst;

        public ConversationStatus Status => new(Current, "2.0.0", 1, 0);

        /// <summary>Kullanılmaz.</summary>
        public bool Select(AgentRole role) => false;

        /// <summary>Her zaman hata verir.</summary>
        public void Reset() => throw new InvalidOperationException("sahte hata");
    }
}
