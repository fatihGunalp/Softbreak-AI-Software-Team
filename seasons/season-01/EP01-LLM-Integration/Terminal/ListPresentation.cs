internal enum ListSortMode
{
    Default,
    Input,
    Output,
    Throughput,
}

internal sealed record ListEntry(string Name, IReadOnlyList<string> Keys)
{
    /// <summary>Aynı adlı satırları ayırmakta kullanılan kimlik.</summary>
    public string Id { get; init; } = Name;

    public required string Input { get; init; }
    public required string Output { get; init; }

    /// <summary>Sıralama için bilinen en düşük fiyat; yoksa null.</summary>
    public required decimal? InputSort { get; init; }

    public required decimal? OutputSort { get; init; }

    /// <summary>Karşılaştırılabilir throughput; yoksa null.</summary>
    public double? Speed { get; init; }

    public required IReadOnlyList<(string Label, string Value)> Info { get; init; }

    public string Suffix { get; init; } = string.Empty;

    /// <summary>Satırın benzersiz precision değerleri; yalnız sağlayıcı listesinde sütun ve filtre olur.</summary>
    public IReadOnlyList<string>? Precisions { get; init; }

    /// <summary>Bilgi alanının sonunda gösterilen, satıra özel tek cümle.</summary>
    public string? Notice { get; init; }

    /// <summary>Birden fazla precision sunan sağlayıcının karşılaştırma satırları.</summary>
    public IReadOnlyList<PrecisionRow>? Comparison { get; init; }

    /// <summary>Bilgi alanının altında gösterilen precision rehberi için değer.</summary>
    public string? Quantization { get; init; }
}

internal sealed record PrecisionRow(string Name, string Count, string Input, string Output);

internal sealed record ListLabels(string Title, string Description, string Count, string Column, string Escape)
{
    /// <summary>İlerleme göstergesindeki aktif adım.</summary>
    public required int Step { get; init; }

    /// <summary>Teknik alan adının yanındaki öğretici açıklamalar.</summary>
    public IReadOnlyDictionary<string, string>? Hints { get; init; }

    public string InfoTitle { get; init; } = string.Empty;
    public string InfoNote { get; init; } = string.Empty;
    /// <summary>Fiyat işaretlerinin açıklaması; işaret yoksa boş.</summary>
    public string Note { get; init; } = string.Empty;
}

internal sealed record ListPresentation(IReadOnlyList<ListEntry> Entries, ListLabels Labels);
