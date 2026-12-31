# EP02 — Prompt & Context

**Softbreak AI Software Team · Season 01 · Orion**

**Bölümün temel sorusu: Aynı model, aynı cümle: neden üç farklı cevap?**

▶ [Bölüm videosu](https://youtu.be/gYp8vQWUeaI)

Modele bir görev tanımı (talimat) ve bağlam (konuşma geçmişi) veriyoruz. Ajan, Microsoft Agent Framework ile oluşturulur.

## Özellikler

- Üç rol: Analyst, Architect, Developer (`/role`). Rol değişince yeni konuşma başlar.
- Konuşma geçmişini modele gönderme ya da göndermeme (`/context on`, `/context off`).
- Onay isteyen geçmiş silme (`/reset`).
- Oturum bütçesi, çağrı sayısı ve diğer sınırlar C# tarafında uygulanır.
- Her cevap için girdi ve çıktı token sayısı, süre ve maliyet.

## Gereksinimler

- [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet)
- Windows 11 ve Unicode destekli etkileşimli terminal
- [OpenRouter](https://openrouter.ai/) API anahtarı (`OPENROUTER_API_KEY`)

## Çalıştırma

Depo kökünde:

```powershell
dotnet run --project seasons/season-01/EP02-Prompt-Context/EP02.Cli
```

> [!WARNING]
> Canlı model çağrıları ücretlendirilebilir. Uygulamadaki bütçe denetimi kesin fatura üst sınırı değildir.

## Komutlar

| Komut | İş |
|---|---|
| `/help` | Komut listesi |
| `/role <ad>` | Rolü gösterir veya değiştirir |
| `/context on`, `/context off` | Geçmişin modele gönderilmesini açar veya kapatır |
| `/reset` | Konuşma geçmişini siler (onay ister) |
| `/usage` | Token ve maliyet bilgisi |
| `/config` | Model, sağlayıcı ve çalışma politikası ayarları |
| `/clear` | Görünümü temizler |
| `/exit` | Çıkış |

## Proje düzeni

| Proje | Sorumluluk |
|---|---|
| `EP02.Core` | Kurallar ve arayüzler |
| `EP02.Infrastructure` | Model, ayar ve dosya bağlantıları |
| `EP02.Cli` | Terminal uygulaması |
| `EP02.Tests` | Testler |

## Temel ilke

Model önerir, C# kuralları uygular, kararı insan verir. Talimat modele bir ricadır; garanti istenen sınırlar koda yazılır.
