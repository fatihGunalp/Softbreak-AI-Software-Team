using EP02.Cli.Terminal;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;
using EP02.Infrastructure.Adapters.Outbound.Configuration;
using EP02.Tests.TestDoubles;
using Spectre.Console;

namespace EP02.Tests.Cli;

/// <summary>
/// Açılıştaki aktarım ve geri yükleme sorularını geçici klasörlerde sınar.
/// </summary>
public sealed class SettingsStartupTests : IDisposable
{
    private const string Model = SeasonSettingsReader.ModelFile;
    private const string Policy = SeasonSettingsReader.PolicyFile;

    private readonly string _root = Directory.CreateTempSubdirectory("ep02-startup-").FullName;
    private readonly string _target;
    private readonly SettingsDirectory _source = new();
    private string _screen = string.Empty;
    private int _asked;

    /// <summary>Henüz olmayan bir hedef klasör seçer.</summary>
    public SettingsStartupTests() => _target = Path.Combine(_root, "EP02");

    /// <summary>Geçici klasörleri kaldırır.</summary>
    public void Dispose()
    {
        _source.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    /// <summary>Pozitif: "e" ile gösterilen nesne kaydedilir; kaynak değişmez.</summary>
    [Theory]
    [InlineData('e')]
    [InlineData('E')]
    public async Task Onayla_aktarilir(char key)
    {
        Dictionary<string, string> before = Source();

        string? notice = await Run(key);

        Assert.Equal("EP01 ayarları aktarıldı.", notice);
        SeasonSettings saved = new SeasonSettingsReader(_target).Read().Settings!;
        SeasonSettings source = new SeasonSettingsReader(_source.Path).Read().Settings!;
        Assert.Equal(new SeasonSettings(source.Model, source.Policy.ToCurrent()), saved);
        Assert.Equal((2, 4000), (saved.Policy.SchemaVersion, saved.Policy.MaxInputTokens));
        Assert.Equal(before, Source());
    }

    /// <summary>Onay ekranı kaydedilecek bütün alanları gösterir.</summary>
    [Fact]
    public async Task Ekran_butun_alanlari_gosterir()
    {
        await Run('h');

        foreach (string expected in new[]
        {
            "m/x", "saglayici", "saglayici/fp8", "fp8", "kapalı", "zorunlu", "8192", "disabled",
            "0.075", "0.3", "USD", "perMillionTokens", "Katalog zamanı", "Onay zamanı", "0.01 USD",
            "Çağrı sınırı     : 3", "120 sn", "Yeniden deneme   : 0", "gerçek token değil",
            "model 3, politika 2", _target, "Koşullu fiyat    : hayır",
        })
        {
            Assert.Contains(expected, _screen);
        }
    }

    /// <summary>Negatif: "e" dışındaki tuş hiçbir şey yazmaz.</summary>
    [Theory]
    [InlineData('h')]
    [InlineData('\r')]
    [InlineData('y')]
    public async Task Baska_tus_yazmaz(char key)
    {
        Assert.Equal("Aktarım yapılmadı.", await Run(key));
        Assert.Empty(Directory.GetFileSystemEntries(_root));
    }

    /// <summary>Negatif: sorudan önce basılmış "e" onay sayılmaz.</summary>
    [Fact]
    public async Task Onceden_basilan_tus_sayilmaz()
    {
        Queue<char> keys = new(['e', 'h']);

        await Run(new Keys(keys, waiting: 1, onRead: () => { }));

        Assert.False(Directory.Exists(_target));
    }

    /// <summary>F02: soru ekrandayken kaynak değişir veya silinirse hiçbir şey yazılmaz.</summary>
    [Theory]
    [InlineData(Model, false)]
    [InlineData(Policy, false)]
    [InlineData(Policy, true)]
    public async Task Onay_sirasinda_kaynak_degisirse_yazilmaz(string file, bool delete)
    {
        string path = Path.Combine(_source.Path, file);

        void Touch()
        {
            if (delete)
            {
                File.Delete(path);
            }
            else
            {
                File.AppendAllText(path, " ");
            }
        }

        string? notice = await Run(new Keys(new Queue<char>(['e']), 0, Touch));

        Assert.Contains("onay sırasında değişti", notice);
        Assert.Empty(Directory.GetFileSystemEntries(_root));
    }

    /// <summary>F02: onaydan sonra kaynak değişse de onaylanan içerik yazılır.</summary>
    [Fact]
    public async Task Onaydan_sonraki_degisiklik_yazilana_yansimaz()
    {
        SettingsStore store = new(_target, [_source.Path], step =>
        {
            if (step == "create:written")
            {
                File.WriteAllText(Path.Combine(_source.Path, Model),
                    SettingsDirectory.Model.Replace("8192", "77"));
            }
        });

        await Run(new Keys(new Queue<char>(['e']), 0, () => { }), store: store);

        Assert.Equal(8192, new SeasonSettingsReader(_target).Read().Settings!.Model.MaxOutputTokens);
    }

    /// <summary>Negatif: yönlendirilmiş modda soru sorulmaz ve yazılmaz.</summary>
    [Fact]
    public async Task Yonlendirilmis_modda_yazilmaz()
    {
        Assert.Contains("etkileşimli terminal ister", await Run('e', interactive: false));
        Assert.Equal(0, _asked);
        Assert.Empty(Directory.GetFileSystemEntries(_root));
    }

    /// <summary>Aktarım kapalıysa, kaynak yoksa veya boşsa soru sorulmaz.</summary>
    [Fact]
    public async Task Kaynak_yoksa_sessiz()
    {
        Assert.Null(await Run('e', allowImport: false));
        File.Delete(Path.Combine(_source.Path, Model));
        File.Delete(Path.Combine(_source.Path, Policy));
        Assert.Null(await Run('e'));
        Assert.Equal(0, _asked);
    }

    /// <summary>Negatif: geçersiz veya yarım kaynak aktarılmaz ve yönlendirme yapılmaz.</summary>
    [Theory]
    [InlineData("""{"schemaVersion":2}""")]
    [InlineData(null)]
    public async Task Gecersiz_kaynak_aktarilmaz(string? model)
    {
        string path = Path.Combine(_source.Path, Model);

        if (model is null)
        {
            File.Delete(path);
        }
        else
        {
            File.WriteAllText(path, model);
        }

        string notice = (await Run('e'))!;

        Assert.Contains("aktarılamadı", notice);
        Assert.Contains("DEMO sürüyor", notice);
        Assert.DoesNotContain("EP01'de", notice);
        Assert.DoesNotContain("yeniden adlandır", notice);
        Assert.False(Directory.Exists(_target));
    }

    /// <summary>Geçerli ayarla soru sorulmaz.</summary>
    [Fact]
    public async Task Gecerli_ayarda_sessiz()
    {
        await Run('e');
        _asked = 0;

        Assert.Null(await Run('e'));
        Assert.Equal(0, _asked);
    }

    /// <summary>Negatif: ayar olmayan dolu klasöre aktarım yapılmaz.</summary>
    [Fact]
    public async Task Yabanci_dosyali_klasore_aktarilmaz()
    {
        Directory.CreateDirectory(_target);
        File.WriteAllText(Path.Combine(_target, "not.txt"), "kullanıcı");

        Assert.Contains("aktarım yapılmadı", await Run('e'));
        Assert.Equal(0, _asked);
        Assert.Single(Directory.GetFileSystemEntries(_target));
    }

    /// <summary>Bozuk dosya: onayla yedekten döner, aktarım sorulmaz.</summary>
    [Theory]
    [InlineData('e', true)]
    [InlineData('h', false)]
    public async Task Bozuk_dosyada_geri_yukleme_sorulur(char key, bool restored)
    {
        await Run('e');
        BreakPolicy(withBackup: true);

        string notice = (await Run(key))!;

        Assert.Equal(restored, new SeasonSettingsReader(_target).Read().Settings is not null);
        Assert.Contains(restored ? "geri yüklendi" : "Geri yükleme yapılmadı", notice);
        Assert.Contains("Ayar geri yükleme", _screen);
        Assert.Contains("mevcut dosya (değişmez)", _screen);
    }

    /// <summary>Yalnız yedek kaldıysa aktarım değil geri yükleme önerilir.</summary>
    [Fact]
    public async Task Yalniz_yedek_varsa_geri_yukleme()
    {
        await Run('e');

        foreach (string name in new[] { Model, Policy })
        {
            File.Move(Path.Combine(_target, name), Path.Combine(_target,
                $"{Path.GetFileNameWithoutExtension(name)}.20260101T000000000Z.0.bak.json"));
        }

        Assert.Contains("geri yüklendi", await Run('e'));
        Assert.NotNull(new SeasonSettingsReader(_target).Read().Settings);
    }

    /// <summary>Tek dosyanın yedeği kalmışsa da aktarım yapılmaz; eksik yedek bildirilir.</summary>
    [Theory]
    [InlineData(Model, Policy)]
    [InlineData(Policy, Model)]
    public async Task Tek_yedek_kalmissa_aktarim_yok(string backedUp, string lost)
    {
        await Run('e');
        File.Move(Path.Combine(_target, backedUp), Path.Combine(_target,
            $"{Path.GetFileNameWithoutExtension(backedUp)}.20260101T000000000Z.0.bak.json"));
        File.Delete(Path.Combine(_target, lost));
        _asked = 0;

        string notice = (await Run('e'))!;

        Assert.Contains("hiçbir dosya geri yüklenmedi", notice);
        Assert.Equal(0, _asked);
        Assert.Single(Directory.GetFileSystemEntries(_target));
    }

    /// <summary>Yedek yoksa veya mod yönlendirilmişse soru ve yazma yoktur.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Geri_yuklenemeyen_durumda_yazilmaz(bool withBackup, bool interactive)
    {
        await Run('e');
        BreakPolicy(withBackup);
        _asked = 0;

        string notice = (await Run('e', interactive))!;

        Assert.Contains(Policy, notice);
        Assert.Contains("DEMO sürüyor", notice);
        Assert.Equal(0, _asked);
        Assert.Equal("bozuk", File.ReadAllText(Path.Combine(_target, Policy)));
    }

    /// <summary>K10: fiyat uyuşmazlığında plan yoktur ve kullanıcı yönlendirilmez.</summary>
    [Fact]
    public async Task Fiyat_uyusmazliginda_DEMO()
    {
        await Run('e');
        CatalogHttpHandler catalog = new()
        {
            EndpointsJson = CatalogHttpHandler.Endpoints.Replace("0.000000075", "0.000000080"),
        };

        var (plan, problem) = await new LivePlanner(new OpenRouterCatalogClient(new HttpClient(catalog)))
            .PrepareAsync(new SeasonSettingsReader(_target).Read().Settings!);

        Assert.Null(plan);
        Assert.Equal("Fiyat değişmiş veya koşullu. Canlı plan kurulmadı; DEMO sürüyor.", problem);
    }

    /// <summary>Argüman yoksa varsayılan klasör ve aktarım; klasör verilirse aktarım kapalı.</summary>
    [Fact]
    public void Arguman_cozulur()
    {
        Assert.Equal((_target, true, null), SettingsStartup.Resolve([], _target, [_source.Path]));
        Assert.Equal(
            (Path.Combine(_root, "deneme"), false, null),
            SettingsStartup.Resolve(["--config-dir", Path.Combine(_root, "deneme")], _target, [_source.Path]));
    }

    /// <summary>Negatif: eksik, bilinmeyen argüman veya korunan klasör uygulamayı başlatmaz.</summary>
    [Theory]
    [InlineData("--config-dir")]
    [InlineData("--config-dir", " ")]
    [InlineData("--baska", "x")]
    [InlineData("--config-dir", "a", "b")]
    [InlineData("--config-dir", "KORUNAN")]
    public void Gecersiz_arguman_reddedilir(params string[] args)
    {
        string[] resolved = [.. args.Select(a => a == "KORUNAN" ? _source.Path : a)];

        var (_, allowImport, problem) = SettingsStartup.Resolve(resolved, _target, [_source.Path]);

        Assert.False(allowImport);
        Assert.NotNull(problem);
    }

    /// <summary>Hedefteki politikayı bozar; istenirse önce yedeğini bırakır.</summary>
    private void BreakPolicy(bool withBackup)
    {
        string path = Path.Combine(_target, Policy);

        if (withBackup)
        {
            File.Copy(path, Path.Combine(_target, "execution-policy.20260101T000000000Z.0.bak.json"));
        }

        File.WriteAllText(path, "bozuk");
    }

    /// <summary>Kaynak dosyaların içeriği.</summary>
    private Dictionary<string, string> Source() =>
        Directory.GetFiles(_source.Path).ToDictionary(p => p, File.ReadAllText);

    /// <summary>Tek tuşla açılış denetimini çalıştırır.</summary>
    private Task<string?> Run(char key, bool interactive = true, bool allowImport = true) =>
        Run(new Keys(new Queue<char>([key]), 0, () => { }), interactive, allowImport);

    /// <summary>Verilen klavyeyle açılış denetimini çalıştırır ve ekranı saklar.</summary>
    private async Task<string?> Run(
        Keys keys, bool interactive = true, bool allowImport = true, SettingsStore? store = null)
    {
        var (console, output) = TextConsole.Create(300);
        string? notice = await new SettingsStartup(console, keys).RunAsync(
            _target,
            allowImport ? _source.Path : null,
            store ?? new SettingsStore(_target, [_source.Path]),
            interactive);
        _screen = output.ToString();
        _asked += keys.Asked;

        return notice;
    }

    /// <summary>Bekleyen tuşları ve okuma anını denetlenebilir kılan sahte klavye.</summary>
    private sealed class Keys(Queue<char> keys, int waiting, Action onRead) : IAnsiConsoleInput
    {
        private int _waiting = waiting;

        public int Asked { get; private set; }

        /// <summary>Sorudan önce basılmış tuş sayısı bitene kadar true.</summary>
        public bool IsKeyAvailable() => _waiting > 0;

        /// <summary>Bekleyen tuşu tüketir.</summary>
        public ConsoleKeyInfo? ReadKey(bool intercept)
        {
            _waiting--;
            return Next();
        }

        /// <summary>Soru anında verilen işi yapar ve cevabı döndürür.</summary>
        public Task<ConsoleKeyInfo?> ReadKeyAsync(bool intercept, CancellationToken cancellationToken)
        {
            Asked++;
            onRead();
            return Task.FromResult<ConsoleKeyInfo?>(Next());
        }

        /// <summary>Sıradaki tuş.</summary>
        private ConsoleKeyInfo Next() => new(keys.Dequeue(), ConsoleKey.NoName, false, false, false);
    }
}
