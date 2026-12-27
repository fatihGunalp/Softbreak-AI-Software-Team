# EP01 — LLM Integration

**Softbreak AI Software Team · Season 01 · Orion**

C# ile kendi yapay zekâ uygulamanı sıfırdan kur. Bir dil modelini terminalden kullan, model ve sağlayıcı seçimini yönet, her cevabın token tüketimini, süresini ve maliyetini gör.

**Bölümün temel sorusu: Bir cevap kaç para?**

▶ [Bölüm videosu](https://youtu.be/DSgWU0Kqm2o)

Bu proje, Orion'a giden beş bölümlük serinin ilk adımıdır. Model eğitmek yerine mevcut büyük dil modellerini (LLM) C# uygulamasına entegre etmeyi öğretir. Her bölüm bağımsız bir proje olarak geliştirilecektir.

## Özellikler

- OpenRouter üzerinden güncel model ve sağlayıcı kataloğu, arama ve sıralama.
- Sağlayıcı, precision (ör. FP8), endpoint ve maksimum çıktı token seçimi.
- Destekleyen modellerde muhakeme (reasoning) ayarı.
- Güvenli API anahtarı yönetimi.
- Kullanıcı tarafından belirlenen çağrı sayısı, bütçe ve zaman aşımı.
- Açık insan onayıyla gerçek model çağrıları.
- Her cevap için token, süre, bildirilen sağlayıcı ve maliyet bilgisi.
- Oturum toplamları, ortalama cevap maliyeti ve maliyet projeksiyonu.
- Season 01’in sonraki bölümlerinde kullanılmak üzere sürümlü JSON yapılandırmaları.

## Teknolojiler ve gereksinimler

| Bileşen | Kullanım |
| --- | --- |
| C# / .NET 11 | Console uygulaması |
| Spectre.Console 0.57.2 | Etkileşimli terminal arayüzü |
| HttpClient | OpenRouter API iletişimi |
| System.Text.Json | JSON yapılandırma ve API sözleşmeleri |

- [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet) (geliştirmede kullanılan sürüm: 11.0.101).
- Windows 11 ve ANSI/Unicode destekli etkileşimli terminal. Geliştirme ve kullanıcı denemeleri Windows üzerinde yapılmıştır; diğer platformlar için uyumluluk doğrulanmamıştır.
- Visual Studio (isteğe bağlı), .NET 11 ve `.slnx` desteğiyle.
- İnternet bağlantısı ve canlı kullanım için [OpenRouter](https://openrouter.ai/) hesabı, API anahtarı ve gerektiğinde kredi.

## Hızlı başlangıç

Proje dosyalarını edindikten sonra terminali `seasons/season-01/EP01-LLM-Integration/` klasöründe açın.

```powershell
$ErrorActionPreference = "Stop"
$project = Join-Path (Get-Location).Path "EP01-LLM-Integration.csproj"
if (-not (Test-Path -LiteralPath $project)) { throw "EP01 proje dosyası bulunamadı." }
dotnet --version
if ($LASTEXITCODE -ne 0) { throw ".NET SDK kontrolü başarısız." }
dotnet build $project
if ($LASTEXITCODE -ne 0) { throw "Derleme başarısız." }
dotnet run --project $project --no-build
```

Visual Studio kullanıyorsanız [EP01-LLM-Integration.slnx](./EP01-LLM-Integration.slnx) dosyasını açıp uygulamayı çalıştırabilirsiniz (F5 veya Ctrl+F5).

> [!WARNING]
> Canlı model çağrıları ücretlendirilebilir. Uygulama açık kullanıcı onayı olmadan çağrı göndermez. Onay ekranındaki sınırları okuyun; uygulamadaki bütçe denetimi kesin fatura üst sınırı değildir.

## Kullanım

1. **Model seçin:** OpenRouter kataloğunda arama yapın; model bilgilerini ve girdi/çıktı fiyatlarını inceleyin.
2. **Sağlayıcı ve precision seçin:** ilgili endpoint'leri, bildirilen hassasiyet ve fiyat seçeneklerini karşılaştırın.
3. **Muhakeme ve çıktı sınırını belirleyin:** destekleniyorsa muhakeme ayarını seçin, endpoint kapasitesine uygun bir maksimum çıktı token sınırı belirleyin.
4. **Yapılandırmayı onaylayın:** seçimlerinizi JSON olarak kaydedin.
5. **API anahtarını tanımlayın:** mevcut anahtarı kullanın veya [API Keys](https://openrouter.ai/settings/keys) sayfasından oluşturup maskeli giriş alanına girin.
6. **Çalışma politikasını seçin:** oturum bütçesi, çağrı sayısı ve timeout değerlerini belirleyip kaydedin.
7. **Canlı kullanımı onaylayın:** örneğin `SOLID nedir?` mesajını gönderin. Cevabın altında bildirilen ölçümleri inceleyin.
8. **Oturumu analiz edin:** `/usage` ile toplam kullanım ve ortalama cevap maliyetini görün.

Ok tuşlarıyla menülerde gezinebilir, Enter ile seçim yapabilir, Esc ile önceki seçimlere dönebilir ve uygun ekranlarda F1 ile ayrıntıları görüntüleyebilirsiniz.

### Terminal komutları

| Komut | İşlev |
| --- | --- |
| `/help` | Kullanılabilir komutları listeler. |
| `/model` | Mevcut model yapılandırmasını gösterir. |
| `/usage` | Oturumun token, süre ve maliyet analizini gösterir. |
| `/settings` | API anahtarı, model yapılandırması ve çalışma politikasını yönetir. |
| `/clear` | Ekran görünümünü temizler; kullanım sayaçlarını sıfırlamaz. |
| `/exit` | Uygulamadan çıkar. |

Slash komutları yerelde işlenir; modele gönderilmez ve model çağrısı oluşturmaz.

## Telemetry ve maliyet hesabı

Her canlı çağrıda API tarafından bildirilen girdi, çıktı, toplam, muhakeme ve cache token bilgileri (mevcutsa), yanıt süresi, sağlayıcı ve maliyet gösterilir. Eksik ölçümler `N/A`, geçersiz ölçümler `Geçersiz` olarak belirtilir.

`/usage` komutu maliyeti bilinen başarılı cevapların ortalamasını hesaplar. Bu ortalama ile 100, 1.000, 10.000 ve 100.000 cevap için tahmini maliyet projeksiyonu sunar.

**Projeksiyon = cevap başına ortalama maliyet × hedef cevap sayısı.**

Bu tahmin, mevcut oturumun örneklemine dayanır. Gelecekteki isteklerin maliyeti model, sağlayıcı, mesaj boyutu, çıktı uzunluğu ve muhakeme kullanımına bağlı olarak değişebilir. Katalog fiyatı, gerçekleşen çağrı maliyeti değildir.

## Güvenlik ve çalışma sınırları

- API anahtarı `OPENROUTER_API_KEY` ortam değişkeninden okunabilir veya maskeli girişle yalnız oturum belleğine alınabilir. JSON dosyalarına yazılmaz.
- Kaydedilmiş yapılandırma ve çalışma politikası tek başına canlı çağrı yetkisi vermez. Her oturumda açık onay gerekir.
- Bütçe seçimi: 0,01 / 0,10 / 0,50 / 1,00 USD.
- Çağrı denemesi seçimi: 3 / 10 / 20 / 100; başarısız denemeler de sayılır.
- Timeout seçimi: 60 / 120 / 300 saniye.
- Mesaj başına en fazla 4.000 Unicode karakter. Bu bir token sınırı değildir.
- Tahmini girdi ve seçilen maksimum çıktı maliyeti, gönderim öncesi bütçeye karşı denetlenir. Gerçek harcama API'nin bildirdiği maliyetle güncellenir.
- Maliyet eksik veya geçersizse yeni canlı çağrılar engellenir.
- Otomatik retry, sağlayıcı fallback ve istemci tarafında streaming kapalıdır.
- Ayar değişiklikleri gerektiğinde mevcut çağrı onayını geçersiz kılar; oturum harcaması ve sayaçlar korunur. Uygulama yeniden açıldığında sayaçlar sıfırlanır.

> [!NOTE]
> Timeout sonrasında sağlayıcı isteği tamamlamış ve ücretlendirmiş olabilir. Uygulama tahmini bütçe kontrolü uygular; kesin harcama sınırı için OpenRouter hesabınızın kullanım ve kredi ayarlarını ayrıca yönetin.

## Season 01 yapılandırması

Model ve çalışma politikası, Windows'ta kullanıcıya özel aşağıdaki klasörde saklanır:

```text
%LOCALAPPDATA%\Softbreak\AI-Software-Team\Season01\
├── model-config.json
└── execution-policy.json
```

| Dosya | Şema | İçerik |
| --- | --- | --- |
| `model-config.json` | 3 | Model, sağlayıcı, precision, endpoint, katalog fiyatları, maksimum çıktı token sınırı, muhakeme ve routing tercihleri. |
| `execution-policy.json` | 1 | Bütçe, maksimum çağrı denemesi, timeout, retry ve insan onayı politikası. |

Dosyalar onaydan sonra kaydedilir; mevcut kaydın üzerine yazılması halinde yedek alınır. Eski EP01 kaydı varsa ve sezon model kaydı yoksa, kullanıcıya aktarım seçeneği sunulur.

**EP02 için hedef:** ayrı bir Console projesinin bu sürümlü dosyaları okuyarak aynı model ve çalışma politikasıyla başlayabilmesi. API anahtarı, canlı oturum onayı, mesaj geçmişi ve kullanım sayaçları dosyalara kaydedilmez. EP02 uyumluluğu henüz doğrulanmamıştır.

## Kaynak kod yapısı

```text
EP01-LLM-Integration/
├── Program.cs
├── EP01-LLM-Integration.csproj
├── EP01-LLM-Integration.slnx
├── Discovery/       # Model ve endpoint kataloğu, fiyatlar
├── Configuration/  # Model ve çalışma politikası, JSON kayıtları
├── Communication/  # API anahtarı, HTTP, çağrı onayı, telemetry
├── Terminal/       # Spectre.Console ekranları ve mesaj girişi
└── Utilities/      # Harici metinlerin güvenli gösterimi
```

Bölüm tek bir Console projesidir. Katalog keşfi, yapılandırma, iletişim ve terminal sorumlulukları ayrı dosya ve klasörlerde tutulur.

## Sınırlar ve sorun giderme

- **Model seçilemiyor:** etkileşimli, Unicode ve ANSI destekli bir terminal kullanın; yönlendirilmiş çıktı yalnız katalog bilgisini gösterir.
- **Canlı çağrı engelleniyor:** API anahtarını, endpoint kapasitesini, fiyat bilgisini ve çalışma politikasını kontrol edin.
- **Cevap kesiliyor:** `finish_reason=length` uyarısı çıktı sınırına ulaşıldığını belirtir. Gerekirse bütçeyi dikkate alarak çıktı sınırını veya desteklenen muhakeme ayarını değiştirin.
- **Çağrı sayısı doldu:** yeni çağrı yapılmaz. `/usage` ile mevcut sonucu inceleyin; yeni bir oturum ayrıca onay gerektirir.

EP01'de her mesaj bağımsızdır; geçmiş mesajlar ve sistem prompt'u modele gönderilmez. MAF, araç çalıştırma, konuşma hafızası ve otonom ajan davranışı bu bölümün kapsamında değildir. Model ve endpoint filtreleri, gerçekte çalıştırılan hassasiyetin veya endpoint'in kesin kanıtı olarak değerlendirilmemelidir.

Build, regresyon ve canlı kullanıcı kabulü ayrı doğrulama adımlarıdır. Hızlı başlangıçtaki derleme komutuyla kendi ortamınızda build kontrolünü yapabilirsiniz. Canlı maliyet örnekleri bu belgeye henüz eklenmemiştir.

## Sonraki bölüm

**EP02 — Prompt & Context:** Yapay zekânın davranışını rol, talimat ve bağlam ile yönetmek. Bu bölümde oluşturulan sezon yapılandırması sonraki adım için başlangıç noktasıdır.

## Kaynaklar ve iletişim

- [OpenRouter dokümantasyonu](https://openrouter.ai/docs)
- [.NET](https://dotnet.microsoft.com/)
- [Spectre.Console](https://spectreconsole.net/)
- [Softbreak — YouTube](https://www.youtube.com/@softbreak)

Proje geliştiricisi ve eğitim içeriği: **Fatih Günalp — Softbreak**.

Lisans: [MIT](../../../LICENSE).
