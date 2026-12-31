# Softbreak AI Software Team

C# / .NET ile bir yapay zekâ yazılım ekibini adım adım kuran eğitim projesi. YouTube serisi: **Kendi Yapay Zekâ Yazılım Ekibini Kur**.

**EP01 sorusu: Bir cevap kaç para?** C# konsol uygulamasından OpenRouter üzerinden bir dil modeline bağlanıyor, her cevabın token tüketimini, süresini ve maliyetini ölçüyoruz. Sınırları biz koyuyoruz; her oturumda canlı çağrı açık insan onayı ister.

▶ Video: [EP01 — Kendi Yapay Zekâ Ekibini Kur: İlk Adım API Bağlantısı](https://youtu.be/DSgWU0Kqm2o)

**EP02 sorusu: Aynı model, aynı cümle: neden üç farklı cevap?** Modele Analist, Mimar ve Geliştirici görev tanımları veriyor, konuşma geçmişini açıp kapatıyor, ajanı Microsoft Agent Framework ile oluşturuyoruz.

▶ Video: [EP02 — Prompt & Context](https://youtu.be/gYp8vQWUeaI)

Ayrıntılar: [EP02 README](seasons/season-01/EP02-Prompt-Context/README.md).

## Hızlı başlangıç

Gereksinimler: [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet), Windows 11 ve Unicode destekli terminal, [OpenRouter](https://openrouter.ai/) API anahtarı.

```powershell
git clone https://github.com/fatihGunalp/Softbreak-AI-Software-Team.git
```

```powershell
dotnet run --project Softbreak-AI-Software-Team/seasons/season-01/EP01-LLM-Integration
```

> [!WARNING]
> Canlı model çağrıları ücretlendirilebilir. Uygulamadaki bütçe denetimi kesin fatura üst sınırı değildir.

Kullanım, güvenlik sınırları ve yapılandırma dosyaları: [EP01 README](seasons/season-01/EP01-LLM-Integration/README.md).

## Temel ilke

- Yapay zekâ önerir ve üretir.
- İnsan karar verir ve onaylar.
- C# deterministik kuralları uygular.
- EP02'den itibaren model etkileşimi Microsoft Agent Framework üzerinden yapılır (EP01'de kullanılmıyor).

## Season 01 — Orion

Hedef, beş bölüm sonunda gereksinim analizi ve görev planlama yapan Orion ajanını ortaya çıkarmaktır.

| Bölüm | Konu | Durum |
|---|---|---|
| EP01 | [LLM Integration](seasons/season-01/EP01-LLM-Integration/) | Tamamlandı |
| EP02 | [Prompt & Context](seasons/season-01/EP02-Prompt-Context/) | Tamamlandı |
| EP03 | Structured Output | Sırada |
| EP04 | Human-in-the-Loop | Planlandı |
| EP05 | Orion | Planlandı |

## Depo düzeni

Her bölüm `seasons/season-XX/EPXX-Title/` altında kendi solution'ı ve README dosyasıyla yer alır ve diğer bölümlere bağlı olmadan derlenip çalıştırılır.

## Güvenlik

API anahtarları ve gizli yapılandırmalar depoya eklenmez.

## Lisans

[MIT](LICENSE)
