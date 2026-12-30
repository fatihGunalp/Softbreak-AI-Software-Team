using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using EP02.Infrastructure.Adapters.Outbound.Configuration;
using EP02.Tests.TestDoubles;

namespace EP02.Tests.Infrastructure;

/// <summary>
/// Ayar yazımını geçici klasörlerde sınar; gerçek kullanıcı klasörleri hiç açılmaz.
/// </summary>
public sealed class SettingsStoreTests : IDisposable
{
    private const string Model = SeasonSettingsReader.ModelFile;
    private const string Policy = SeasonSettingsReader.PolicyFile;

    private readonly string _root = Directory.CreateTempSubdirectory("ep02-store-").FullName;
    private readonly string _target;
    private readonly string _guarded;

    /// <summary>Boş bir hedef adı ve sahte bir korunan klasör hazırlar.</summary>
    public SettingsStoreTests()
    {
        _target = Path.Combine(_root, "Ayar klasörü");
        _guarded = Directory.CreateDirectory(Path.Combine(_root, "Season01")).FullName;
    }

    /// <summary>Önce bağlantıları, sonra geçici kökü kaldırır.</summary>
    public void Dispose()
    {
        foreach (string directory in Directory.GetDirectories(_root))
        {
            if (File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint))
            {
                Directory.Delete(directory);
            }
        }

        foreach (string file in Directory.GetFiles(_root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_root, recursive: true);
    }

    /// <summary>Pozitif: iki dosya birlikte oluşur, okunan değerler aynıdır ve yalnız şema alanları vardır.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Create_iki_dosyayi_yazar(bool emptyFolderExists)
    {
        if (emptyFolderExists)
        {
            Directory.CreateDirectory(_target);
        }

        Assert.Null(Store().Create(Sample()));

        Assert.Equal(Sample(), new SeasonSettingsReader(_target).Read().Settings);
        Assert.Equal([Policy, Model], Names(_target));
        Assert.Equal([Path.GetFileName(_target)!, "Season01"], Directory.GetDirectories(_root).Select(d => Path.GetFileName(d)!));
        Assert.Empty(Directory.GetFiles(_root));
        string policy = File.ReadAllText(Path.Combine(_target, Policy));
        Assert.Contains("\"maxInputTokens\": 4000", policy);
        Assert.DoesNotContain("apiKey", policy + File.ReadAllText(Path.Combine(_target, Model)));
    }

    /// <summary>Negatif: klasörde herhangi bir şey varsa oluşturulmaz ve hiçbir dosyaya dokunulmaz.</summary>
    [Theory]
    [InlineData(Model)]
    [InlineData("not.txt")]
    [InlineData("model-config.x.bak.json")]
    public void Create_dolu_klasore_yazmaz(string existing)
    {
        Directory.CreateDirectory(_target);
        File.WriteAllText(Path.Combine(_target, existing), "eski");
        Dictionary<string, string> before = Snapshot(_root);

        Assert.Contains("boş değil", Store().Create(Sample()));

        Assert.Equal(before, Snapshot(_root));
    }

    /// <summary>Negatif: geçersiz model veya şema 1 politika yazılmaz.</summary>
    [Fact]
    public void Create_gecersiz_ayari_yazmaz()
    {
        SeasonSettings sample = Sample();

        Assert.Contains("Ayar geçersiz", Store().Create(sample with { Model = sample.Model with { ModelId = "x" } }));
        Assert.Contains("Ayar geçersiz", Store().Create(sample with { Policy = V1() }));
        Assert.False(Directory.Exists(_target));
    }

    /// <summary>Kesinti: taşımadan önceki her hatada hiçbir ayar ve hazırlık klasörü kalmaz.</summary>
    [Theory]
    [InlineData("create:written")]
    [InlineData("create:verified")]
    [InlineData("create:cleared")]
    public void Create_tasima_oncesi_hata(string step)
    {
        string? problem = Store(FailAt(step)).Create(Sample());

        Assert.Contains("hiçbir ayar yazılmadı", problem);
        Assert.False(Directory.Exists(_target));
        Assert.Single(Directory.GetDirectories(_root));
    }

    /// <summary>Hata: taşımadan sonraki sorun "yazılmadı" diye bildirilmez.</summary>
    [Fact]
    public void Create_tasima_sonrasi_hata()
    {
        Assert.Contains("yazıldı ancak doğrulama tamamlanamadı", Store(FailAt("create:moved")).Create(Sample()));
        Assert.Equal(Sample(), new SeasonSettingsReader(_target).Read().Settings);
    }

    /// <summary>Negatif: hazırlık dosyası onaylanan nesneden farklıysa hedef oluşmaz.</summary>
    [Fact]
    public void Create_hazirlik_farkini_yakalar()
    {
        void Tamper(string step)
        {
            if (step == "create:written")
            {
                Change(Path.Combine(Directory.GetDirectories(_root, "*.staging-*").Single(), Policy));
            }
        }

        Assert.Contains("Hazırlık dosyaları doğrulanamadı", Store(Tamper).Create(Sample()));
        Assert.False(Directory.Exists(_target));
    }

    /// <summary>Negatif: taşımadan sonra farklı okunan içerik başarı sayılmaz.</summary>
    [Fact]
    public void Create_tasima_sonrasi_farki_bildirir()
    {
        void Tamper(string step)
        {
            if (step == "create:moved")
            {
                Change(Path.Combine(_target, Policy));
            }
        }

        Assert.Contains("yazıldı ancak doğrulanamadı", Store(Tamper).Create(Sample()));
    }

    /// <summary>Pozitif: güncelleme eski byte'ları yedekler; geçici ve kilit dosyası kalmaz.</summary>
    [Fact]
    public void Save_yedek_alir()
    {
        Create();
        byte[] before = File.ReadAllBytes(Path.Combine(_target, Policy));
        SeasonPolicy changed = Sample().Policy with { MaxCalls = 10, MaxInputTokens = 8000 };

        Assert.Null(Store().Save(changed, PolicyHash()));
        Assert.Null(Store().Save(Sample().Model with { MaxOutputTokens = 100 }, ModelHash()));

        Assert.Equal(changed, new SeasonSettingsReader(_target).Read().Settings!.Policy);
        Assert.Equal(100, new SeasonSettingsReader(_target).Read().Settings!.Model.MaxOutputTokens);
        string backup = Directory.GetFiles(_target, "execution-policy.*.bak.json").Single();
        Assert.Matches(@"^execution-policy\.\d{8}T\d{9}Z\.[0-9a-f]{32}\.bak\.json$", Path.GetFileName(backup));
        Assert.Equal(before, File.ReadAllBytes(backup));
        Assert.Empty(Directory.GetFiles(_target, "*.tmp"));
        Assert.Empty(Directory.GetFiles(_root));
    }

    /// <summary>Negatif: geçersiz nesne ve şema 1 politika dosyaya ulaşmaz.</summary>
    [Fact]
    public void Save_gecersiz_nesneyi_yazmaz()
    {
        Create();
        Dictionary<string, string> before = Snapshot(_root);

        Assert.Contains("Ayar geçersiz", Store().Save(Sample().Model with { AllowFallbacks = true }, ModelHash()));
        Assert.Contains("Ayar geçersiz", Store().Save(V1(), PolicyHash()));
        Assert.Contains("Ayar geçersiz", Store().Save(Sample().Policy with { MaxCalls = 4 }, PolicyHash()));
        Assert.Equal(before, Snapshot(_root));
    }

    /// <summary>Eş zamanlılık: yüklemeden sonra değişen dosyaya geçici dosya bile yazılmaz.</summary>
    [Fact]
    public void Save_eski_ozetle_yazmaz()
    {
        Create();
        string loaded = PolicyHash();
        Change(Path.Combine(_target, Policy));
        Dictionary<string, string> before = Snapshot(_root);
        List<string> steps = [];

        Assert.Contains("bu arada değişti", Store(steps.Add).Save(Sample().Policy with { MaxCalls = 20 }, loaded));
        Assert.Empty(steps);
        Assert.Equal(before, Snapshot(_root));
    }

    /// <summary>Eş zamanlılık: doğrulama sırasında değişen hedefin üzerine yazılmaz.</summary>
    [Fact]
    public void Save_ikinci_ozet_denetimi()
    {
        Create();

        void Tamper(string step)
        {
            if (step == $"save:verified:{Policy}")
            {
                Change(Path.Combine(_target, Policy));
            }
        }

        Assert.Contains("bu arada değişti", Store(Tamper).Save(Sample().Policy with { MaxCalls = 20 }, PolicyHash()));
        Assert.Equal(100, new SeasonSettingsReader(_target).Read().Settings!.Policy.MaxCalls);
    }

    /// <summary>Negatif: geçici dosya yazılan nesneden farklıysa hedef değişmez.</summary>
    [Fact]
    public void Save_gecici_dosyayi_dogrular()
    {
        Create();
        Dictionary<string, string> before = Snapshot(_root);

        void Tamper(string step)
        {
            if (step == $"save:written:{Policy}")
            {
                Change(Directory.GetFiles(_target, "*.tmp").Single());
            }
        }

        Assert.Contains("geçici dosya doğrulanamadı",
            Store(Tamper).Save(Sample().Policy with { MaxCalls = 20 }, PolicyHash()));
        Assert.Equal(before, Snapshot(_root));
    }

    /// <summary>Hata: taşımadan önceki her adımda hedef byte düzeyinde eski kalır.</summary>
    [Theory]
    [InlineData("save:written")]
    [InlineData("save:verified")]
    [InlineData("save:kept")]
    public void Save_tasima_oncesi_hata(string step)
    {
        Create();
        byte[] before = File.ReadAllBytes(Path.Combine(_target, Policy));

        string? problem = Store(FailAt($"{step}:{Policy}"))
            .Save(Sample().Policy with { MaxCalls = 20 }, PolicyHash());

        Assert.Contains("mevcut dosya değiştirilmedi", problem);
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(_target, Policy)));
        Assert.Empty(Directory.GetFiles(_target, "*.tmp"));
    }

    /// <summary>Hata: taşımadan sonra dosyanın değiştiği ve yedeğin adı bildirilir.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Save_tasima_sonrasi_hata(bool throws)
    {
        Create();

        void Break(string step)
        {
            if (step != $"save:replaced:{Policy}")
            {
                return;
            }

            if (throws)
            {
                throw new IOException("sınama");
            }

            Change(Path.Combine(_target, Policy));
        }

        string? problem = Store(Break).Save(Sample().Policy with { MaxCalls = 20 }, PolicyHash());

        Assert.Contains("yeni dosya yazıldı ancak doğrulanamadı", problem);
        Assert.Contains(Path.GetFileName(Directory.GetFiles(_target, "*.bak.json").Single()), problem);
    }

    /// <summary>Negatif: salt okunur veya başka süreçte açık hedef değişmez.</summary>
    [Fact]
    public void Save_yazilamayan_hedefi_korur()
    {
        Create();
        string path = Path.Combine(_target, Policy);
        string hash = PolicyHash();
        byte[] before = File.ReadAllBytes(path);
        SeasonPolicy changed = Sample().Policy with { MaxCalls = 20 };
        File.SetAttributes(path, FileAttributes.ReadOnly);

        Assert.Contains("mevcut dosya değiştirilmedi", Store().Save(changed, hash));

        File.SetAttributes(path, FileAttributes.Normal);

        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Contains("mevcut dosya değiştirilmedi", Store().Save(changed, hash));
        }

        Assert.Equal(before, File.ReadAllBytes(path));
    }

    /// <summary>Eş zamanlılık: bir örnek yazarken ikincisi kilidi alamaz.</summary>
    [Fact]
    public void Kilit_ikinci_yazani_durdurur()
    {
        Create();
        string? second = null;

        void Concurrent(string step)
        {
            if (step == $"save:written:{Policy}")
            {
                second = Store().Save(Sample().Policy with { MaxCalls = 10 }, PolicyHash());
            }
        }

        Assert.Null(Store(Concurrent).Save(Sample().Policy with { MaxCalls = 20 }, PolicyHash()));
        Assert.Contains("kilidi alınamadı", second);
    }

    /// <summary>Geri yükleme: gösterilen nesne yazılır; bozuk dosya korunur.</summary>
    [Fact]
    public void Restore_tek_dosyayi_geri_yukler()
    {
        Create();
        Backup(Model, "20260101T000000000Z", File.ReadAllText(Path.Combine(_target, Model)));
        File.WriteAllText(Path.Combine(_target, Model), "bozuk");

        RestorePlan plan = Plan();
        Assert.Null(plan.PolicyBackup);
        Assert.Null(Store().Restore(plan));

        Assert.Equal(Sample(), new SeasonSettingsReader(_target).Read().Settings);
        Assert.Equal("bozuk", File.ReadAllText(Directory.GetFiles(_target, "model-config.*.rejected.json").Single()));
    }

    /// <summary>Geri yükleme: geçerli en yeni yedek seçilir, bozuk yedek atlanır, şema 1 şema 2 olur.</summary>
    [Fact]
    public void Restore_sema_1_yedegini_donusturur()
    {
        Directory.CreateDirectory(_target);
        File.WriteAllText(Path.Combine(_target, Model), SettingsDirectory.Model);
        Backup(Policy, "20260101T000000000Z", SettingsDirectory.Policy.Replace("\"maxCalls\":3", "\"maxCalls\":100"));
        Backup(Policy, "20260201T000000000Z", SettingsDirectory.Policy.Replace("\"maxCalls\":3", "\"maxCalls\":10"));
        Backup(Policy, "20260301T000000000Z", "bozuk");

        RestorePlan plan = Plan();
        Assert.Equal((2, 4000, 10),
            (plan.Settings.Policy.SchemaVersion, plan.Settings.Policy.MaxInputTokens, plan.Settings.Policy.MaxCalls));
        Assert.Null(Store().Restore(plan));

        Assert.Equal(plan.Settings, new SeasonSettingsReader(_target).Read().Settings);
        Assert.Contains("\"schemaVersion\": 2", File.ReadAllText(Path.Combine(_target, Policy)));
    }

    /// <summary>Geri yükleme: onaydan sonra yedek değişse de onaylanan içerik yazılır.</summary>
    [Fact]
    public void Restore_onaylanan_icerigi_yazar()
    {
        BothBroken();
        RestorePlan plan = Plan();

        foreach (string backup in Directory.GetFiles(_target, "*.bak.json"))
        {
            Change(backup);
        }

        Assert.Null(Store().Restore(plan));

        Assert.Equal(Sample(), new SeasonSettingsReader(_target).Read().Settings);
        Assert.Equal(2, Directory.GetFiles(_target, "*.rejected.json").Length);
    }

    /// <summary>F01: bozuk dosyalardan birinin yedeği yoksa hiçbiri geri yüklenmez.</summary>
    [Theory]
    [InlineData(Model)]
    [InlineData(Policy)]
    public void Restore_eksik_yedekte_plan_yok(string withoutBackup)
    {
        BothBroken();
        File.Delete(Directory.GetFiles(_target, $"{Path.GetFileNameWithoutExtension(withoutBackup)}.*.bak.json").Single());
        Dictionary<string, string> before = Snapshot(_root);

        (RestorePlan? plan, string? problem) = Store().FindRestore();

        Assert.Null(plan);
        Assert.Contains(withoutBackup, problem);
        Assert.Contains("hiçbir dosya geri yüklenmedi", problem);
        Assert.Equal(before, Snapshot(_root));
    }

    /// <summary>Her şey sağlamsa geri yükleme önerilmez; okunamayan dosyada plan yoktur.</summary>
    [Fact]
    public void FindRestore_saglam_ve_okunamayan()
    {
        Create();
        Assert.Equal((null, null), Store().FindRestore());

        using (File.Open(Path.Combine(_target, Policy), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal("Ayar dosyası okunamadı; geri yükleme yapılamaz.", Store().FindRestore().Problem);
        }
    }

    /// <summary>Eş zamanlılık: onay sırasında herhangi bir dosya değiştiyse hiçbiri yazılmaz.</summary>
    [Theory]
    [InlineData(Model)]
    [InlineData(Policy)]
    public void Restore_degisen_dosyada_yazmaz(string changed)
    {
        BothBroken();
        RestorePlan plan = Plan();
        File.WriteAllText(Path.Combine(_target, changed), "başka");
        Dictionary<string, string> before = Snapshot(_root);

        Assert.Contains("hiçbir dosya geri yüklenmedi", Store().Restore(plan));
        Assert.Equal(before, Snapshot(_root));
    }

    /// <summary>Eş zamanlılık: eksik sanılan dosya kilitli olarak belirmişse üzerine yazılmaz.</summary>
    [Fact]
    public void Restore_beliren_kilitli_dosyayi_ezmez()
    {
        BothBroken();
        File.Delete(Path.Combine(_target, Model));
        RestorePlan plan = Plan();

        using (new FileStream(Path.Combine(_target, Model), FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            Assert.Contains("bu arada değişti", Store().Restore(plan));
        }
    }

    /// <summary>Kesinti: ikinci dosya yazılamazsa birincinin yazıldığı bildirilir ve yeniden sorulabilir.</summary>
    [Fact]
    public void Restore_ikinci_dosya_hatasi()
    {
        BothBroken();

        string? problem = Store(FailAt($"save:verified:{Policy}")).Restore(Plan());

        Assert.StartsWith($"{Model} geri yüklendi.", problem);
        Assert.Contains($"{Policy}: yazılamadı", problem);
        Assert.Null(new SeasonSettingsReader(_target).Read().Settings);
        Assert.Null(Plan().ModelBackup);
        Assert.Null(Store().Restore(Plan()));
    }

    /// <summary>Negatif: geri yükleme sonunda çift onaylanandan farklıysa başarı bildirilmez.</summary>
    [Fact]
    public void Restore_sonunda_cifti_dogrular()
    {
        BothBroken();

        void Tamper(string step)
        {
            if (step == $"save:replaced:{Policy}")
            {
                Change(Path.Combine(_target, Model));
            }
        }

        Assert.Contains("Geri yükleme sonrası ayarlar doğrulanamadı", Store(Tamper).Restore(Plan()));
    }

    /// <summary>F03: korunan klasörün bütün yazımları, hiçbir iz bırakmadan reddedilir.</summary>
    [Theory]
    [InlineData("ayni")]
    [InlineData("alt")]
    [InlineData("ust")]
    [InlineData("buyuk")]
    [InlineData("noktali")]
    [InlineData("kisa")]
    [InlineData("junction")]
    [InlineData("junction-alt")]
    [InlineData("aygit")]
    [InlineData("unc")]
    [InlineData("gecersiz")]
    public void Korunan_klasore_yazilmaz(string form)
    {
        File.WriteAllText(Path.Combine(_guarded, Model), "EP01");
        Backup(Model, "20260101T000000000Z", SettingsDirectory.Model, _guarded);
        string path = Form(form);
        Dictionary<string, string> before = Snapshot(_root);
        SettingsStore store = new(path, [_guarded]);
        SeasonSettings sample = Sample();

        Assert.NotNull(SettingsStore.Refusal(path, [_guarded]));
        Assert.Contains("korunan", store.Create(sample));
        Assert.Contains("korunan", store.Save(sample.Model, "x"));
        Assert.Contains("korunan", store.Save(sample.Policy, "x"));
        Assert.Contains("korunan", store.Restore(new RestorePlan(sample, "a", "b", null, null)));
        Assert.Equal(before, Snapshot(_root));
    }

    /// <summary>Sınır: adı yalnız önekte benzeyen kardeş klasör ve henüz olmayan klasör kabul edilir.</summary>
    [Fact]
    public void Kardes_klasor_kabul_edilir()
    {
        Assert.Null(SettingsStore.Refusal(_guarded + "-deneme", [_guarded]));
        Assert.Null(SettingsStore.Refusal(Path.Combine(_target, "a", "b"), [_guarded]));
    }

    /// <summary>Negatif: henüz olmayan korunan klasör de harf farkıyla aşılamaz.</summary>
    [Fact]
    public void Olmayan_korunan_yol_harf_duyarsiz() =>
        Assert.NotNull(SettingsStore.Refusal(Path.Combine(_root, "yok"), [Path.Combine(_root, "YOK")]));

    /// <summary>Negatif: korunan yol çözülemiyorsa güvenli taraf seçilir.</summary>
    [Fact]
    public void Cozulemeyen_korunan_yol_reddeder() =>
        Assert.NotNull(SettingsStore.Refusal(_target, ["\0"]));

    /// <summary>Korunan klasörler EP01'in iki kayıt klasörüdür; EP02 klasörü bunlardan biri değildir.</summary>
    [Fact]
    public void Korunan_klasor_listesi()
    {
        Assert.Equal(["Season01", "EP01"], SeasonSettingsReader.ProtectedDirectories.Select(Path.GetFileName));
        Assert.Equal("EP02", Path.GetFileName(SeasonSettingsReader.DefaultDirectory));
        Assert.Equal("Season01", Path.GetFileName(SeasonSettingsReader.ImportDirectory));
    }

    /// <summary>Korunan klasöre giden alternatif yazımı üretir.</summary>
    private string Form(string form)
    {
        if (form.StartsWith("junction", StringComparison.Ordinal))
        {
            string link = Path.Combine(_root, "kisayol");
            using Process process = Process.Start(new ProcessStartInfo("cmd", $"/c mklink /J \"{link}\" \"{_guarded}\"")
            {
                RedirectStandardOutput = true,
            })!;
            process.WaitForExit();
            Assert.True(Directory.Exists(link));

            return form == "junction" ? link : Path.Combine(link, "yeni");
        }

        StringBuilder shortName = new(1024);
        _ = GetShortPathName(_guarded, shortName, shortName.Capacity);

        return form switch
        {
            "ayni" => _guarded,
            "alt" => Path.Combine(_guarded, "alt"),
            "ust" => _root,
            "buyuk" => _guarded.ToUpperInvariant().Replace('\\', '/') + "/",
            "noktali" => Path.Combine(_guarded, "x", "..") + ".",
            "kisa" => shortName.ToString(),
            // Korunan olmayan bir yol bile aygıt önekiyle kabul edilmez.
            "aygit" => @"\\?\" + _target,
            "unc" => $@"\\localhost\{_guarded[0]}${_guarded[2..]}",
            _ => "a\0b",
        };
    }

    /// <summary>Windows'un 8.3 yazımı.</summary>
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetShortPathName(string longPath, StringBuilder shortPath, int length);

    /// <summary>Geçici hedefi yazan depo.</summary>
    private SettingsStore Store(Action<string>? checkpoint = null) => new(_target, [_guarded], checkpoint);

    /// <summary>Pozitif: klasör yedek adına taşınır; alt klasör dahil bütün içerik aynıdır.</summary>
    [Fact]
    public void Reset_klasoru_yedege_tasir()
    {
        Assert.Null(Store().Create(Sample()));
        Directory.CreateDirectory(Path.Combine(_target, "alt"));
        File.WriteAllText(Path.Combine(_target, "alt", "not.txt"), "kalmalı");
        Dictionary<string, string> before = Snapshot(_target).ToDictionary(
            e => Path.GetRelativePath(_target, e.Key), e => e.Value);

        var (backup, problem) = Store().Reset();

        Assert.Null(problem);
        Assert.StartsWith(_target + ".yedek-", backup);
        Assert.False(Directory.Exists(_target));
        Assert.Equal(before, Snapshot(backup!).ToDictionary(
            e => Path.GetRelativePath(backup!, e.Key), e => e.Value));
    }

    /// <summary>Negatif: klasör yoksa veya korunan klasörse hiçbir şey değişmez.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reset_gecersiz_hedefte_degistirmez(bool guarded)
    {
        File.WriteAllText(Path.Combine(_guarded, "ep01.json"), "dokunulmaz");
        var before = Snapshot(_root);

        var (backup, problem) = (guarded ? new SettingsStore(_guarded, [_guarded]) : Store()).Reset();

        Assert.Null(backup);
        Assert.NotNull(problem);
        Assert.Equal(before, Snapshot(_root));
    }

    /// <summary>Taşımadan sonra içerik tutmazsa veya okunamazsa klasör eski adına döner.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reset_dogrulanamazsa_geri_alir(bool throws)
    {
        Assert.Null(Store().Create(Sample()));

        var (backup, problem) = Store(step =>
        {
            if (step != "reset:moved")
            {
                return;
            }

            if (throws)
            {
                throw new IOException("sahte hata");
            }

            File.AppendAllText(Path.Combine(Directory.GetDirectories(_root, "*.yedek-*").Single(), Model), " ");
        }).Reset();

        Assert.Null(backup);
        Assert.Contains("eski adına döndürüldü", problem);
        Assert.Equal([Policy, Model], Names(_target));
        Assert.Empty(Directory.GetDirectories(_root, "*.yedek-*"));
    }

    /// <summary>Verilen adımda hata fırlatır.</summary>
    private static Action<string> FailAt(string step) => current =>
    {
        if (current == step)
        {
            throw new IOException("sınama");
        }
    };

    /// <summary>Örnek ayarlar: şema 2 politika.</summary>
    private static SeasonSettings Sample()
    {
        using SettingsDirectory directory = new();
        SeasonSettings read = new SeasonSettingsReader(directory.Path).Read().Settings!;

        return read with { Policy = read.Policy.ToCurrent() };
    }

    /// <summary>Şema 1 politika nesnesi.</summary>
    private static SeasonPolicy V1() => Sample().Policy with { SchemaVersion = 1, MaxInputTokens = null };

    /// <summary>Başlangıç ayarlarını oluşturur.</summary>
    private void Create() => Assert.Null(Store().Create(Sample()));

    /// <summary>İki dosyası bozuk, ikisinin de yedeği olan klasör.</summary>
    private void BothBroken()
    {
        Create();

        foreach (string name in new[] { Model, Policy })
        {
            Backup(name, "20260101T000000000Z", File.ReadAllText(Path.Combine(_target, name)));
            File.WriteAllText(Path.Combine(_target, name), "bozuk");
        }
    }

    /// <summary>Verilen zaman damgasıyla yedek dosyası yazar.</summary>
    private void Backup(string name, string stamp, string content, string? directory = null) => File.WriteAllText(
        Path.Combine(directory ?? _target, $"{Path.GetFileNameWithoutExtension(name)}.{stamp}.0.bak.json"), content);

    /// <summary>Geri yükleme planını döndürür.</summary>
    private RestorePlan Plan()
    {
        (RestorePlan? plan, string? problem) = Store().FindRestore();
        Assert.True(plan is not null, problem);

        return plan;
    }

    /// <summary>Model dosyasının güncel özeti.</summary>
    private string ModelHash() => new SeasonSettingsReader(_target).ReadModel().Hash!;

    /// <summary>Politika dosyasının güncel özeti.</summary>
    private string PolicyHash() => new SeasonSettingsReader(_target).ReadPolicy().Hash!;

    /// <summary>Dosyayı geçerli ama farklı bir içerikle değiştirir.</summary>
    private static void Change(string path)
    {
        string text = File.ReadAllText(path);
        string changed = text.Contains("maxCalls", StringComparison.Ordinal)
            ? System.Text.RegularExpressions.Regex.Replace(text, "(\"maxCalls\":\\s*)\\d+", "${1}100")
            : System.Text.RegularExpressions.Regex.Replace(text, "(\"maxOutputTokens\":\\s*)\\d+", "${1}77");
        Assert.NotEqual(text, changed);
        File.WriteAllText(path, changed);
    }

    /// <summary>Klasördeki dosya adları.</summary>
    private static string[] Names(string directory) =>
        [.. Directory.GetFiles(directory).Select(p => Path.GetFileName(p)).Order(StringComparer.Ordinal)];

    /// <summary>Bağlantılar izlenmeden bütün dosyaların içeriği ve klasör adları.</summary>
    private static Dictionary<string, string> Snapshot(string root)
    {
        EnumerationOptions options = new() { RecurseSubdirectories = true, AttributesToSkip = 0 };

        return Directory.EnumerateFileSystemEntries(root, "*", options)
            .Where(path => !path.Contains(@"\kisayol", StringComparison.Ordinal))
            .ToDictionary(path => path, path => File.Exists(path) ? Convert.ToHexString(File.ReadAllBytes(path)) : "klasör");
    }
}
