using System.Globalization;
using Spectre.Console;
using Spectre.Console.Rendering;

/// <summary>Sağlayıcı listesi alınamadığında kullanıcının seçimi.</summary>
internal enum RecoveryChoice
{
    Retry,
    Back,
    Exit,
}

/// <summary>Uygulamanın terminal görünümü.</summary>
internal static class TerminalUi
{
    private const string Title = "CLI AGENT";
    private const string Identity = "SOFTBREAK AI SOFTWARE TEAM · SEASON 01 · EP01";
    private const string Subtitle = "LLM Integration";

    /// <summary>Kontur ve gölge, ana rengin bu oranda koyulaştırılmış hâlidir.</summary>
    private const double ShadowFactor = 0.55;

    /// <summary>
    /// "CLI AGENT" blok harfleri. Dolu hücreler (█) ana gövde, çizgi karakterleri kontur ve gölgedir.
    /// Tek renkli FigletText katmanlı gölge veremediği için elle yazılmıştır.
    /// </summary>
    private static readonly string[] BlockTitle =
    [
        " ██████╗██╗     ██╗    █████╗  ██████╗ ███████╗███╗   ██╗████████╗",
        "██╔════╝██║     ██║   ██╔══██╗██╔════╝ ██╔════╝████╗  ██║╚══██╔══╝",
        "██║     ██║     ██║   ███████║██║  ███╗█████╗  ██╔██╗ ██║   ██║   ",
        "██║     ██║     ██║   ██╔══██║██║   ██║██╔══╝  ██║╚██╗██║   ██║   ",
        "╚██████╗███████╗██║   ██║  ██║╚██████╔╝███████╗██║ ╚████║   ██║   ",
        " ╚═════╝╚══════╝╚═╝   ╚═╝  ╚═╝ ╚═════╝ ╚══════╝╚═╝  ╚═══╝   ╚═╝   ",
    ];

    /// <summary>Soldan sağa: cyan, mor, pembe, mercan, sarı, mint.</summary>
    private static readonly (byte R, byte G, byte B)[] Gradient =
    [
        (0x8D, 0xE4, 0xDB), (0xA1, 0x8A, 0xF4), (0xE9, 0x82, 0xD4),
        (0xE9, 0xA5, 0x7D), (0xD8, 0xEA, 0x85), (0x8D, 0xE4, 0xB4),
    ];

    public static readonly Color Stage = new(0x8D, 0xE4, 0xDB);
    public static readonly Color Value = new(0xE6, 0xED, 0xF3);
    public static readonly Color Success = new(0x3F, 0xB9, 0x50);
    public static readonly Color Muted = new(0x8B, 0x94, 0x9E);
    public static readonly Color Ai = new(0xD2, 0xA8, 0xFF);
    public static readonly Color Surface = new(0x16, 0x1B, 0x22);
    private static readonly Color Border = new(0x30, 0x36, 0x3D);
    public static readonly Color Primary = new(0x58, 0xA6, 0xFF);
    public static readonly Color Warning = new(0xD2, 0x99, 0x22);
    private static readonly Color Error = new(0xF8, 0x51, 0x49);

    /// <summary>Öğretici açıklama. İtalik desteklemeyen terminal metni normal yazıyla gösterir.</summary>
    public static readonly Style Explanation = new(new Color(0xB1, 0xBA, 0xC4), decoration: Decoration.Italic);

    /// <summary>
    /// Teknik değerin stili. Anlam renge bağlı değildir: "Destekleniyor", "Listelenmiyor" ve "N/A" yazıyla okunur.
    /// </summary>
    public static Style ValueStyle(string value) => new(value switch
    {
        "Destekleniyor" => Success,
        "N/A" or "Listelenmiyor" => Muted,
        _ => Value,
    });

    /// <summary>Açılış ekranını bir kez çizer.</summary>
    /// <param name="console">Çıktının yazılacağı konsol.</param>
    /// <param name="plain">Yönlendirilmiş çıktı veya ANSI/Unicode desteği yoksa düz ASCII kullanılır.</param>
    public static void ShowTitleScreen(IAnsiConsole console, bool plain)
    {
        if (plain)
        {
            console.WriteLine(Title);
            console.WriteLine(Identity.Replace('·', '-'));
            console.WriteLine(new string('-', Math.Min(Identity.Length, console.Profile.Width - 1)));
            console.WriteLine(Subtitle);
            return;
        }

        console.WriteLine();

        // Sağ kenarda satır kaymasını önlemek için bir sütun boş bırakılır.
        string[] title = console.Profile.Width > BlockTitle.Max(line => line.Length) ? BlockTitle : [Title];
        foreach (string line in title)
        {
            console.Write(Colorize(line));
            console.WriteLine();
        }

        console.WriteLine();
        console.Write(new Text(Identity, new Style(Muted)));
        console.WriteLine();
        console.Write(new Rule { Style = new Style(Border) });
        console.Write(new Text(Subtitle, new Style(decoration: Decoration.Bold)));
        console.WriteLine();
    }

    /// <summary>Kataloğu alırken bekleme durumunu gösterir.</summary>
    public static async Task<T> WithStatusAsync<T>(IAnsiConsole console, bool plain, string message, Func<Task<T>> action)
    {
        if (plain)
        {
            console.WriteLine(message);
            return await action();
        }

        return await console.Status().StartAsync(message, _ => action());
    }

    public const string ModelDescription = "Model; cevap kalitesini, muhakeme yeteneğini ve maliyeti etkiler.";
    public const string ProviderDescription =
        "Aynı model, farklı sağlayıcılarda farklı fiyat ve çalışma koşullarına sahip olabilir.";
    public const string PrecisionDescription =
        "Precision, modelin sayısal hassasiyetini ifade eder; hız, kaynak tüketimi ve çıktı kalitesini etkileyebilir.";
    public const string EndpointDescription = "Endpoint; aynı sağlayıcıda fiyatı ve çalışma koşullarını belirler.";

    private const string ShortIdentity = "SOFTBREAK AI SOFTWARE TEAM · S01 / EP01";

    /// <summary>Bölümler arasında boş satır bırakılacak kadar yüksek pencere.</summary>
    private const int RoomyHeight = 36;

    /// <summary>Yeni bir ana ekran açar. Tuş hareketlerinde çağrılmaz; yönlendirilmiş çıktıya kod yazmaz.</summary>
    public static void NewScreen(IAnsiConsole console)
    {
        if (console.Profile.Capabilities is { Ansi: true, Interactive: true })
        {
            console.Clear(true);
        }
    }

    /// <summary>Ara ekranların kompakt kimliği; alçak pencerede tek satırdır.</summary>
    public static IRenderable Brand(IAnsiConsole console) => console.Profile.Height >= RoomyHeight
        ? new Rows(Colorize(Title), new Text(ShortIdentity, new Style(Muted)), new Rule { Style = new Style(Border) })
        : new Rows(Colorize($"{Title} · S01 / EP01"));

    /// <summary>Bölümleri alt alta dizer; yer varsa aralarına boşluk koyar. null bölümler atlanır.</summary>
    public static IRenderable Stack(IAnsiConsole console, params IRenderable?[] sections)
    {
        var lines = new List<IRenderable>();
        foreach (IRenderable section in sections.OfType<IRenderable>())
        {
            if (lines.Count > 0 && console.Profile.Height >= RoomyHeight)
            {
                lines.Add(new Text(" "));
            }

            lines.Add(section);
        }

        return new Rows(lines);
    }

    public static IRenderable Heading(string title) => new Text(Safe(title), new Style(Stage, decoration: Decoration.Bold));

    /// <summary>Seçim ekranlarında şimdiye kadarki seçimler, tek satırda.</summary>
    public static IRenderable Context(CatalogModel model, ProviderGroup? provider = null, PrecisionOption? precision = null)
    {
        var parts = new List<string> { Safe(model.Name) };
        if (provider is not null)
        {
            parts.Add(Safe(provider.Name));
        }

        if (precision is not null)
        {
            parts.Add(PrecisionLabel(precision.Quantization));
        }

        return new Text(string.Join(" · ", parts), new Style(Value));
    }

    public static string PrecisionLabel(string? quantization) => Precision(quantization).ToUpperInvariant();

    /// <summary>
    /// Precision için genel kullanım rehberi. Yalnız FP4, FP8 ve FP16 için metin vardır; diğer türlerde null.
    /// </summary>
    /// <param name="quantization">Uç noktanın bildirdiği precision.</param>
    /// <param name="width">Terminal genişliği; dar terminalde maddeler yer kazanmak için akan metin olur.</param>
    public static IRenderable? PrecisionGuide(string? quantization, int width)
    {
        (string Heading, string[] Uses)? guide = quantization switch
        {
            "fp4" => ("FP4 — Düşük bellek tüketimi ve yüksek işlem hacmi",
                ["Basit sohbet", "Metin sınıflandırma", "Özetleme", "Veri etiketleme", "Yerel model çalıştırma"]),
            "fp8" => ("FP8 — Performans ve sayısal hassasiyet dengesi",
                ["AI ajanları", "Kod üretimi", "Gereksinim analizi", "Görev planlama", "Tool Calling"]),
            "fp16" => ("FP16 — Sayısal hassasiyet öncelikli",
                ["Karmaşık matematiksel muhakeme", "Bilimsel analiz", "Model kalite değerlendirmesi",
                    "Hassasiyet kaybının azaltılmasının istendiği görevler"]),
            _ => null,
        };
        if (guide is not { } found)
        {
            return null;
        }

        IRenderable uses;
        if (width < 80)
        {
            uses = new Text(string.Join("  ", found.Uses.Select(use => "• " + use)), new Style(Value));
        }
        else
        {
            var grid = new Grid().AddColumn(new GridColumn().PadRight(3)).AddColumn();
            for (int i = 0; i < found.Uses.Length; i += 2)
            {
                grid.AddRow(
                    new Text("• " + found.Uses[i], new Style(Value)),
                    new Text(i + 1 < found.Uses.Length ? "• " + found.Uses[i + 1] : string.Empty, new Style(Value)));
            }

            uses = grid;
        }

        return new Rows(
            new Text(found.Heading, new Style(Ai, decoration: Decoration.Bold)),
            uses,
            new Text("Genel tercih rehberidir; kalite, hız veya fiyat garantisi değildir.", Explanation));
    }

    private static readonly string[] Steps = ["Model", "Provider", "Precision", "Onay"];

    /// <summary>
    /// Yapılandırma ilerlemesi. Durum renkle birlikte işaretle de okunur: ✓ tamamlandı, ● aktif, ○ bekliyor.
    /// </summary>
    /// <param name="active">Aktif adımın sırası; adım sayısına eşitse hepsi tamamlanmıştır.</param>
    public static IRenderable Progress(int active)
    {
        var line = new Paragraph();
        for (int step = 0; step < Steps.Length; step++)
        {
            if (step > 0)
            {
                line.Append(" → ", new Style(Muted));
            }

            (string mark, Color color) = step < active ? ("✓", Success) : step == active ? ("●", Primary) : ("○", Muted);
            line.Append($"{mark} {Steps[step]}", new Style(color));
        }

        return line;
    }

    /// <summary>Tek precision olduğu için liste açılmadığında kullanıcıya bildirir.</summary>
    public static IRenderable AutoPrecisionNotice(string? quantization)
    {
        if (quantization is null)
        {
            return new Text("Bu sağlayıcı precision bildirmiyor (N/A); tahmin edilmedi.", new Style(Muted));
        }

        string name = Safe(quantization).ToUpperInvariant();
        return new Rows(
            new Text($"{name} otomatik seçildi.", new Style(Value, decoration: Decoration.Bold)),
            new Text($"Bu sağlayıcı, seçilen model için yalnızca {name} sunuyor.", Explanation));
    }

    public const string AllowFallbacksDescription = "Alternatif sağlayıcıya otomatik geçiş kapalı.";
    public const string RequireParametersDescription = "İstenen parametreleri destekleyen sağlayıcılar kullanılabilir.";

    /// <summary>Kayıtlı yapılandırmanın kısa özeti; ayrıntılar istek üzerine gösterilir.</summary>
    public static IRenderable ConfigurationSummary(ModelConfiguration configuration) => new Rows(
        new Text(Safe(configuration.ModelName), new Style(Value, decoration: Decoration.Bold)),
        new Text($"{Safe(configuration.Provider)} · {PrecisionLabel(configuration.Precision)}", new Style(Muted)),
        new Text($"Maksimum çıktı: {OutputLimit(configuration.MaxOutputTokens)}", new Style(Muted)),
        new Text($"Muhakeme: {ReasoningLabel(configuration.ReasoningMode)}", new Style(Muted)));

    /// <summary>Karar için gereken bilgiler: model, sağlayıcı, precision, endpoint, fiyat ve yönlendirme.</summary>
    /// <param name="heading">Ekranın talimatı veya durumu.</param>
    /// <param name="changes">Kayıtlı değerlerle güncel katalog arasındaki farklar.</param>
    /// <param name="autoPrecision">Tek seçenek olduğu için precision listesi açılmadıysa true.</param>
    public static IRenderable ConfigurationReview(
        IAnsiConsole console, ModelConfiguration configuration, string heading, IReadOnlyList<string>? changes = null,
        bool autoPrecision = false)
    {
        ModelPricing pricing = configuration.Pricing;
        IRenderable? warning = changes is { Count: > 0 }
            ? new Rows(
            [
                new Text("Katalogdaki değerler değişmiş; yeniden onay gerekiyor:", new Style(Warning)),
                .. changes.Select(change => new Text("• " + Safe(change), new Style(Warning))),
            ])
            : null;

        var model = new Rows(
            new Text("MODEL", new Style(Muted, decoration: Decoration.Bold)),
            new Text(Safe(configuration.ModelName), new Style(Ai, decoration: Decoration.Bold)),
            Field("Provider", configuration.Provider),
            Field("Precision", PrecisionLabel(configuration.Precision)
                + (!autoPrecision ? string.Empty
                    : configuration.Precision is null ? " (sağlayıcı bildirmiyor)" : " (tek seçenek, otomatik)")),
            Field("Endpoint", configuration.Endpoint),
            Field("Max çıktı", OutputLimit(configuration.MaxOutputTokens)),
            Field("Muhakeme", ReasoningLabel(configuration.ReasoningMode)));

        var price = new List<IRenderable>
        {
            new Text("FİYATLANDIRMA", new Style(Muted, decoration: Decoration.Bold)),
            Field("Girdi", PricePerMillion(pricing.Input)),
            Field("Çıktı", PricePerMillion(pricing.Output)),
            new Text("Katalog fiyatı; çağrı maliyeti değildir.", new Style(Muted)),
        };
        if (pricing.IsConditional)
        {
            price.Add(new Text("! Koşullu fiyat var; gösterilen taban fiyattır.", new Style(Warning)));
        }

        var routing = new Rows(
            new Text("ROUTING", new Style(Muted, decoration: Decoration.Bold)),
            new Text(configuration.AllowFallbacks ? "! Otomatik fallback açık" : "✓ Otomatik fallback kapalı", new Style(Value)),
            new Text(configuration.RequireParameters ? "✓ Require Parameters açık" : "! Require Parameters kapalı", new Style(Value)),
            new Text("! Kesin endpoint yönlendirmesi doğrulanmadı.", new Style(Warning)));

        return Stack(console, Heading(heading), warning, model, new Rows(price), routing);
    }

    /// <summary>İkincil bilgiler: kimlik, açıklamalar, kayıt yolu ve precision rehberi.</summary>
    public static IRenderable ConfigurationDetails(ModelConfiguration configuration, string path, int width)
    {
        var lines = new List<IRenderable>
        {
            new Text("AYRINTILAR", new Style(Muted, decoration: Decoration.Bold)),
            Field("Model ID", configuration.ModelId),
            new Text($"Maksimum çıktı token: {OutputLimit(configuration.MaxOutputTokens)}", new Style(Value)),
            new Text($"Muhakeme: {ReasoningLabel(configuration.ReasoningMode)}", new Style(Value)),
            new Text(
                $"Endpoint kapasitesi: {configuration.OutputCapacity?.ToString("N0", CultureInfo.GetCultureInfo("tr-TR")) ?? "N/A"}"
                + $" · parametre: {configuration.OutputParameter ?? "N/A"}",
                new Style(Muted)),
            new Text($"Fallback: {AllowFallbacksDescription}", Explanation),
            new Text($"Require Parameters: {RequireParametersDescription}", Explanation),
            new Text($"Kayıt yolu: {Safe(path)}", new Style(Muted)),
        };
        if (PrecisionGuide(configuration.Precision, width) is { } guide)
        {
            lines.Add(guide);
        }

        return new Rows(lines);
    }

    private static IRenderable Field(string label, string value)
    {
        var line = new Paragraph();
        line.Append($"{label,-10} ", new Style(Muted));
        line.Append(Safe(value), ValueStyle(value));
        return line;
    }

    private static string OutputLimit(int? tokens) => tokens is null ? "seçilmedi" : $"{tokens} token";

    public static string ReasoningLabel(string? mode) => mode switch
    {
        ModelConfiguration.DisabledReasoning => "Kapalı",
        ModelConfiguration.ProviderDefaultReasoning => "Sağlayıcı varsayılanı",
        _ => "seçilmedi",
    };

    private static string PricePerMillion(decimal? price) =>
        price is null ? "N/A" : $"{CatalogPricing.FormatPrice(price)} / 1M token";

    /// <summary>Canlı görünüm içinde gösterilen hata satırları.</summary>
    public static IRenderable ErrorText(string message) =>
        new Text(string.Join('\n', message.Split('\n').Select(Safe)), new Style(Error));

    public static void ShowSuccess(IAnsiConsole console, string message) =>
        console.Write(new Text($"{Safe(message)}\n", new Style(Success)));

    public static string Precision(string? quantization) => quantization is null ? "N/A" : Safe(quantization);

    public static string PriceRange(IEnumerable<decimal?> prices, string currency = "", string separator = "–") =>
        CatalogPricing.PriceRange(prices, currency, separator);

    /// <summary>Sağlayıcı listesi alınamadığında ne yapılacağını sorar. Esc model seçimine döner.</summary>
    public static async Task<RecoveryChoice> AskRecoveryAsync(
        IAnsiConsole console, CatalogModel model, string problem, CancellationToken cancellationToken)
    {
        NewScreen(console);
        console.Write(Brand(console));

        var prompt = new SelectionPrompt<RecoveryChoice>()
            .Title(Markup.Escape($"{Safe(model.Name)}\nHATA: {Safe(problem)}"))
            .HighlightStyle(new Style(Primary))
            .UseConverter(choice => choice switch
            {
                RecoveryChoice.Retry => "Yeniden dene",
                RecoveryChoice.Back => "Model seçimine dön",
                _ => "Çıkış",
            })
            .AddCancelResult(RecoveryChoice.Back)
            .AddChoices(RecoveryChoice.Retry, RecoveryChoice.Back, RecoveryChoice.Exit);

        return await prompt.ShowAsync(console, cancellationToken);
    }

    public static void ShowError(IAnsiConsole console, string message) =>
        console.Write(new Text($"HATA: {Safe(message)}\n", new Style(Error)));

    public static void ShowWarning(IAnsiConsole console, string message) =>
        console.Write(new Text($"UYARI: {Safe(message)}\n", new Style(Warning)));

    public static string Safe(string text) => SafeText.Clean(text);

    public static string Price(decimal? perToken) => CatalogPricing.Price(perToken);

    /// <summary>Satırı sütun konumuna göre renklendirir.</summary>
    private static Paragraph Colorize(string line)
    {
        var paragraph = new Paragraph();
        for (int column = 0; column < line.Length; column++)
        {
            char cell = line[column];
            // Blok harflerde dolu hücre ve sade başlık tam renk, kontur koyu renk alır.
            double brightness = cell is '█' || char.IsLetter(cell) ? 1.0 : ShadowFactor;
            Color color = GradientAt(column / (double)Math.Max(1, line.Length - 1), brightness);
            paragraph.Append(cell.ToString(), new Style(color));
        }

        return paragraph;
    }

    /// <summary>0-1 aralığındaki konum için geçiş rengini hesaplar.</summary>
    private static Color GradientAt(double position, double brightness)
    {
        double scaled = position * (Gradient.Length - 1);
        int index = Math.Min((int)scaled, Gradient.Length - 2);
        double ratio = scaled - index;
        var (from, to) = (Gradient[index], Gradient[index + 1]);

        byte Mix(byte a, byte b) => (byte)Math.Round((a + (b - a) * ratio) * brightness);

        return new Color(Mix(from.R, to.R), Mix(from.G, to.G), Mix(from.B, to.B));
    }
}
