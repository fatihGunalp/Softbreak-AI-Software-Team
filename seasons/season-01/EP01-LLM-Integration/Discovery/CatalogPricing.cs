using System.Globalization;

/// <summary>Katalog fiyatı birimleri, bilinmeyen fiyat kuralları ve ortak gösterim.</summary>
internal static class CatalogPricing
{
    private const decimal MaxPricePerToken = 1_000m;
    public const decimal MaxPricePerMillion = MaxPricePerToken * 1_000_000m;
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    private static bool IsKnown(decimal? value) => value is >= 0 and <= MaxPricePerToken;

    public static decimal? Lowest(IEnumerable<decimal?> prices) => prices.Where(IsKnown).Min();

    /// <summary>Token başına fiyatı 1M token fiyatına çevirir; değişken veya gerçek dışı değer bilinmiyor sayılır.</summary>
    public static decimal? ToPerMillion(decimal? perToken) => IsKnown(perToken)
        ? perToken!.Value * 1_000_000m / 1.0000000000000000000000000000m // Sondaki sıfırları atar.
        : null;

    /// <summary>1 milyon token fiyatı; bilinmiyorsa "N/A". Sıfır "$0,00" olarak yazılır.</summary>
    public static string FormatPrice(decimal? perMillion) => perMillion is null
        ? "N/A"
        : "$" + perMillion.Value.ToString("#,##0.00####", Turkish);

    /// <summary>Token başına fiyatı 1M token fiyatı olarak yazar.</summary>
    public static string Price(decimal? perToken) => perToken switch
    {
        null => "N/A",
        < 0 => "değişken",
        > MaxPricePerToken => "N/A", // Gerçek dışı değer; çarpımda taşmayı da önler.
        _ => (perToken.Value * 1_000_000m).ToString("#,##0.00####", Turkish),
    };

    /// <summary>Bilinen fiyatların en düşük–en yüksek aralığı. Hiç sabit fiyat yoksa "değişken" veya "N/A".</summary>
    public static string PriceRange(IEnumerable<decimal?> prices, string currency = "", string separator = "–")
    {
        List<decimal?> all = [.. prices];
        List<decimal> known = [.. all.Where(IsKnown).Select(price => price!.Value)];
        if (known.Count == 0)
        {
            return all.Any(price => price < 0) ? "değişken" : "N/A";
        }

        (decimal low, decimal high) = (known.Min(), known.Max());
        return low == high
            ? currency + Price(low)
            : currency + Price(low) + separator + currency + Price(high);
    }
}
