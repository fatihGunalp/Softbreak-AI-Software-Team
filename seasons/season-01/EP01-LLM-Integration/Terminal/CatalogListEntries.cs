using System.Globalization;

/// <summary>Katalog verilerini eğitim amaçlı liste satırlarına dönüştürür.</summary>
internal static class CatalogListEntries
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    public static ListPresentation Model(IReadOnlyList<CatalogModel> models)
    {
        List<ListEntry> entries = [.. models.Select(model => new ListEntry(TerminalUi.Safe(model.Name).Trim(), [model.Name, model.Id])
        {
            Id = model.Id,
            Input = TerminalUi.Price(model.InputPrice),
            Output = TerminalUi.Price(model.OutputPrice),
            InputSort = CatalogPricing.Lowest([model.InputPrice]),
            OutputSort = CatalogPricing.Lowest([model.OutputPrice]),
            Info =
            [
                ("Model ID", TerminalUi.Safe(model.Id)),
                ("Context Window", Tokens(model.ContextLength)),
                ("Reasoning", Support(model.SupportedParameters, "reasoning")),
                ("Tool Calling", Support(model.SupportedParameters, "tools")),
                ("Structured Output", Support(model.SupportedParameters, "structured_outputs")),
            ],
        })];
        Disambiguate(entries, id => id[(id.LastIndexOf('/') + 1)..]);
        Disambiguate(entries, id => id);

        var labels = new ListLabels(
            "Modelini seç",
            TerminalUi.ModelDescription,
            $"{models.Count} model",
            "Model",
            "Esc temizle/çık")
        {
            Step = 0,
            Hints = new Dictionary<string, string>
            {
                ["Context Window"] = "Modelin işleyebildiği bağlam kapasitesi.",
                ["Reasoning"] = "Muhakeme parametresi desteği.",
                ["Tool Calling"] = "Harici araçlarla etkileşim desteği.",
                ["Structured Output"] = "Şemaya uygun çıktı desteği.",
            },
            InfoTitle = "Seçili model hakkında",
            InfoNote = "Parametre desteği kalite göstergesi değildir.",
            Note = string.Empty,
        };
        return new ListPresentation(entries, labels);
    }

    public static ListPresentation Provider(IReadOnlyList<ProviderGroup> providers)
    {
        List<ListEntry> entries = [.. providers.Select(ProviderEntry)];

        // Adı aynı olup birleştirilmeyen sağlayıcılar etiket kısaltmasıyla ayrılır.
        Disambiguate(entries, slug => slug);
        Mark(entries, [.. providers.Select(provider => provider.Endpoints)]);

        var labels = new ListLabels(
            "Sağlayıcını seç",
            TerminalUi.ProviderDescription,
            $"{providers.Count} sağlayıcı",
            "Sağlayıcı",
            "Esc temizle/geri")
        {
            Step = 1,
            InfoTitle = "Seçili sağlayıcı hakkında",
            InfoNote = providers.SelectMany(provider => provider.Endpoints).Any(endpoint => endpoint.Throughput is not null)
                ? "Throughput: p50, son 30 dakika."
                : string.Empty,
            Note = MarkNote(providers.SelectMany(provider => provider.Endpoints)),
        };
        return new ListPresentation(entries, labels);
    }

    public static ListPresentation Precision(IReadOnlyList<PrecisionOption> options)
    {
        List<ListEntry> entries = [.. options.Select(option =>
        {
            string name = TerminalUi.Precision(option.Quantization);
            return Priced(name, [name, .. option.Endpoints.Select(endpoint => endpoint.Tag)], option.Endpoints,
            [
                ("Endpoint sayısı", option.Endpoints.Count.ToString(Turkish)),
                ("Context Window", ContextRange(option.Endpoints)),
                ("Uptime (30 dk)", UptimeRange(option.Endpoints)),
            ]) with
            {
                Quantization = option.Quantization,
            };
        })];
        Mark(entries, [.. options.Select(option => option.Endpoints)]);

        var labels = new ListLabels(
            "Precision seç",
            TerminalUi.PrecisionDescription,
            $"{options.Count} seçenek",
            "Precision",
            "Esc temizle/geri")
        {
            Step = 2,
            InfoTitle = "Seçili precision hakkında",
            InfoNote = options.Any(option => option.Quantization is null)
                ? "N/A: sağlayıcı precision bildirmemiş; tahmin edilmez."
                : string.Empty,
            Note = MarkNote(options.SelectMany(option => option.Endpoints)),
        };
        return new ListPresentation(entries, labels);
    }

    public static ListPresentation Endpoint(IReadOnlyList<ProviderEndpoint> endpoints)
    {
        List<ListEntry> entries = [.. endpoints.Select(endpoint =>
        {
            var info = new List<(string, string)>
            {
                ("Endpoint", TerminalUi.Safe(endpoint.Tag)),
                ("Context Window", Tokens(endpoint.ContextLength)),
                ("Reasoning", Support(endpoint.SupportedParameters, "reasoning")),
                ("Tool Calling", Support(endpoint.SupportedParameters, "tools")),
                ("Structured Output", Support(endpoint.SupportedParameters, "structured_outputs")),
                ("Uptime (30 dk)", UptimeRange([endpoint])),
            };
            if (endpoint.Status != 0)
            {
                info.Add(("Durum kodu", $"{endpoint.Status} (anlamı belgelenmemiş)"));
            }

            return Priced(TerminalUi.Safe(endpoint.Tag), [endpoint.Tag], [endpoint], info);
        })];

        // API 0 dışındaki durum kodlarının anlamını belgelemediği için kod olduğu gibi gösterilir.
        for (int i = 0; i < entries.Count; i++)
        {
            if (endpoints[i].Status != 0)
            {
                entries[i] = entries[i] with { Suffix = $" [durum {endpoints[i].Status}]" };
            }
        }

        Mark(entries, [.. endpoints.Select(endpoint => (IReadOnlyList<ProviderEndpoint>)[endpoint])]);

        var labels = new ListLabels(
            "Endpoint seç",
            TerminalUi.EndpointDescription,
            $"{endpoints.Count} endpoint",
            "Endpoint",
            "Esc temizle/geri")
        {
            Step = 2, // Endpoint seçimi precision aşamasının alt adımıdır.
            InfoTitle = "Seçili endpoint hakkında",
            Note = MarkNote(endpoints),
        };
        return new ListPresentation(entries, labels);
    }

    private static ListEntry ProviderEntry(ProviderGroup provider)
    {
        IReadOnlyList<ProviderEndpoint> endpoints = provider.Endpoints;
        IReadOnlyList<PrecisionOption> options = OpenRouterCatalog.PrecisionOptions(provider);

        // Tek precision kompakt alanda, birden fazlası karşılaştırma tablosunda gösterilir.
        var info = new List<(string, string)>();
        if (options.Count == 1)
        {
            info.Add(("Precision", TerminalUi.Precision(options[0].Quantization)));
            info.Add(("Endpoint sayısı", endpoints.Count.ToString(Turkish)));
        }

        // İkisi de yoksa iki boş alan yerine tek cümle yazılır. Latency için güvenilir değer hiç yoktur.
        bool measured = endpoints.Any(endpoint => endpoint.Throughput is not null);
        if (measured)
        {
            info.Add(("Throughput (token/sn)", ThroughputRange(endpoints)));
            info.Add(("Latency (ilk token)", "N/A")); // Şemada birim çelişkili ve anahtarsız istekte değer yok.
        }

        info.Add(("Uptime (30 dk)", UptimeRange(endpoints)));

        return Priced(
            TerminalUi.Safe(provider.Name).Trim(),
            [provider.Name, .. endpoints.Select(endpoint => endpoint.Tag)],
            endpoints,
            info) with
        {
            Id = provider.Slug,
            Precisions = [.. options.Select(option => TerminalUi.Precision(option.Quantization))],
            Notice = measured ? null : "Hız ve gecikme verisi mevcut değil.",
            Comparison = options.Count > 1 ? [.. options.Select(Row)] : null,

            // Bütün uç noktaların ölçümü yoksa karşılaştırılamaz; varsa en düşük p50 esas alınır.
            Speed = endpoints.All(endpoint => endpoint.Throughput is not null)
                ? endpoints.Min(endpoint => endpoint.Throughput)
                : null,
        };
    }

    private static PrecisionRow Row(PrecisionOption option)
    {
        ListEntry priced = Priced(TerminalUi.Precision(option.Quantization), [], option.Endpoints, []);
        List<ListEntry> marked = [priced];
        Mark(marked, [option.Endpoints]);
        return new PrecisionRow(
            marked[0].Name + marked[0].Suffix, option.Endpoints.Count.ToString(Turkish), priced.Input, priced.Output);
    }

    private static ListEntry Priced(
        string name, IReadOnlyList<string> keys, IReadOnlyList<ProviderEndpoint> endpoints,
        IReadOnlyList<(string, string)> info) =>
        new(name, keys)
        {
            Input = TerminalUi.PriceRange(endpoints.Select(endpoint => endpoint.InputPrice)),
            Output = TerminalUi.PriceRange(endpoints.Select(endpoint => endpoint.OutputPrice)),
            InputSort = CatalogPricing.Lowest(endpoints.Select(endpoint => endpoint.InputPrice)),
            OutputSort = CatalogPricing.Lowest(endpoints.Select(endpoint => endpoint.OutputPrice)),
            Speed = endpoints.Count == 1 ? endpoints[0].Throughput : null,
            Info = info,
        };

    /// <summary>Koşullu (*) ve eksik (†) fiyat işaretlerini satırlara ekler.</summary>
    private static void Mark(List<ListEntry> entries, IReadOnlyList<IReadOnlyList<ProviderEndpoint>> endpoints)
    {
        for (int i = 0; i < entries.Count; i++)
        {
            string conditional = endpoints[i].Any(endpoint => endpoint.HasPriceOverrides) ? " *" : string.Empty;
            string missing = endpoints[i].Any(endpoint => endpoint.InputPrice is null || endpoint.OutputPrice is null)
                ? " †"
                : string.Empty;
            entries[i] = entries[i] with { Suffix = entries[i].Suffix + conditional + missing };
        }
    }

    private static string MarkNote(IEnumerable<ProviderEndpoint> endpoints)
    {
        var parts = new List<string>();
        if (endpoints.Any(endpoint => endpoint.HasPriceOverrides))
        {
            parts.Add("* koşullu (taban)");
        }

        if (endpoints.Any(endpoint => endpoint.InputPrice is null || endpoint.OutputPrice is null))
        {
            parts.Add("† eksik fiyat");
        }

        return string.Join(" · ", parts);
    }

    private static string Tokens(long? count) => count is null ? "N/A" : $"{count.Value.ToString("N0", Turkish)} token";

    private static string Support(IReadOnlyList<string>? parameters, string name) =>
        parameters is null ? "N/A" : parameters.Contains(name, StringComparer.Ordinal) ? "Destekleniyor" : "Listelenmiyor";

    private static string ContextRange(IReadOnlyList<ProviderEndpoint> endpoints) =>
        Range([.. endpoints.Select(endpoint => (double?)endpoint.ContextLength)], value => value.ToString("N0", Turkish));

    private static string UptimeRange(IReadOnlyList<ProviderEndpoint> endpoints) =>
        Range([.. endpoints.Select(endpoint => endpoint.Uptime)], value => "%" + value.ToString("0.#", Turkish));

    private static string ThroughputRange(IReadOnlyList<ProviderEndpoint> endpoints) =>
        Range([.. endpoints.Select(endpoint => endpoint.Throughput)], value => value.ToString("0.#", Turkish));

    /// <summary>Farklı uç noktaların ölçümleri tek değer gibi değil, aralık olarak yazılır.</summary>
    private static string Range(IReadOnlyList<double?> values, Func<double, string> format)
    {
        List<double> known = [.. values.OfType<double>()];
        if (known.Count == 0)
        {
            return "N/A";
        }

        (string low, string high) = (format(known.Min()), format(known.Max()));
        string text = low == high ? low : $"{low}–{high}";
        return known.Count < values.Count ? $"{text} ({values.Count - known.Count} endpoint N/A)" : text;
    }

    /// <summary>Aynı adı taşıyan satırlara kimliğin ayırt edici parçasını ekler.</summary>
    private static void Disambiguate(List<ListEntry> entries, Func<string, string> distinguisher)
    {
        var clashes = entries
            .Select((entry, index) => (entry, index))
            .GroupBy(item => item.entry.Name + item.entry.Suffix, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .SelectMany(group => group)
            .ToList();

        foreach (var (entry, index) in clashes)
        {
            entries[index] = entry with { Suffix = $" ({TerminalUi.Safe(distinguisher(entry.Id))})" };
        }
    }
}
