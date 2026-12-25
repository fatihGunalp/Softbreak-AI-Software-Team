/// <summary>Bir ölçümün durumu: bildirilmemiş, kullanılabilir veya kabul edilmeyen.</summary>
internal enum MetricState
{
    Missing,
    Valid,
    Invalid,
}

/// <summary>Cevap ekranı ve oturum hesaplarının ortak doğrulama kuralları.</summary>
internal static class Measurement
{
    // Uygulamanın bozuk veri eşikleridir; sağlayıcının resmî limiti değildir.
    public const long MaxTokens = 1_000_000_000_000;
    public const decimal MaxCost = 1_000_000_000m;

    public static MetricState Tokens(long? value) =>
        value is null ? MetricState.Missing : value is >= 0 and <= MaxTokens ? MetricState.Valid : MetricState.Invalid;

    public static MetricState Cost(decimal? value) =>
        value is null ? MetricState.Missing : value is >= 0 and <= MaxCost ? MetricState.Valid : MetricState.Invalid;
}

/// <summary>
/// Oturum boyunca gerçek çağrıların ölçümleri; yalnız bellektedir. Gönderilmeyen (yerel engellenen)
/// istekler sayılmaz. Eksik ve geçersiz ölçüm sıfır sayılmaz, ayrı ayrı izlenir.
/// </summary>
internal sealed class SessionTelemetry
{
    // Toplamlar decimal'dir: tek değer sınırlı olduğu için birikim taşmaz veya sarmalanmaz.
    private decimal cost;
    private decimal successfulCost;
    private decimal successfulTicks;
    private int validCosts;

    public int Attempts { get; private set; }
    public int Succeeded { get; private set; }
    public int Failed => Attempts - Succeeded;

    /// <summary>API'nin bildirdiği toplam; alt kırılımlar buna ayrıca eklenmez.</summary>
    public TokenTotal Total { get; } = new();

    public TokenTotal Prompt { get; } = new();
    public TokenTotal Completion { get; } = new();
    public TokenTotal Reasoning { get; } = new();
    public TokenTotal Cached { get; } = new();

    /// <summary>Maliyet bildirmeyen deneme sayısı.</summary>
    public int MissingCosts { get; private set; }

    /// <summary>Maliyeti geçersiz olan deneme sayısı.</summary>
    public int InvalidCosts { get; private set; }

    public int SuccessfulWithCost { get; private set; }

    public decimal? KnownCost => validCosts > 0 ? cost : null;

    /// <summary>Maliyeti bilinen başarılı cevapların ortalaması; başarısız çağrıların maliyeti girmez.</summary>
    public decimal? AverageCost => SuccessfulWithCost > 0 ? successfulCost / SuccessfulWithCost : null;

    public decimal? MinimumCost { get; private set; }
    public decimal? MaximumCost { get; private set; }

    public TimeSpan? AverageDuration =>
        Succeeded > 0 ? TimeSpan.FromTicks((long)(successfulTicks / Succeeded)) : null;

    /// <summary>Oturum ortalamasına dayalı tahmin; ortalama bilinmiyorsa null.</summary>
    public decimal? Projection(int answers) => AverageCost * answers;

    public void Record(LlmResponse response)
    {
        if (!response.Attempted)
        {
            return;
        }

        Attempts++;
        if (response.IsSuccess)
        {
            Succeeded++;
            successfulTicks += response.Duration.Ticks;
        }

        // Muhakeme ve cache alt kırılımdır; yalnız kendi toplamlarında izlenir.
        Total.Add(response.TotalTokens);
        Prompt.Add(response.PromptTokens);
        Completion.Add(response.CompletionTokens);
        Reasoning.Add(response.ReasoningTokens);
        Cached.Add(response.CachedTokens);

        MetricState state = Measurement.Cost(response.Cost);
        if (state == MetricState.Valid)
        {
            decimal amount = response.Cost!.Value;
            validCosts++;
            cost += amount;
            if (response.IsSuccess)
            {
                successfulCost += amount;
                SuccessfulWithCost++;
                MinimumCost = MinimumCost is { } low ? Math.Min(low, amount) : amount;
                MaximumCost = MaximumCost is { } high ? Math.Max(high, amount) : amount;
            }
        }
        else if (state == MetricState.Invalid)
        {
            InvalidCosts++;
        }
        else
        {
            MissingCosts++;
        }
    }
}

/// <summary>Bir token alanının oturum toplamı. Yalnız geçerli değerler toplanır.</summary>
internal sealed class TokenTotal
{
    private decimal sum;
    private int reported;

    public int Missing { get; private set; }
    public int Invalid { get; private set; }

    /// <summary>Hiçbir çağrı bildirmediyse null.</summary>
    public decimal? Known => reported > 0 ? sum : null;

    public void Add(long? value)
    {
        switch (Measurement.Tokens(value))
        {
            case MetricState.Valid:
                sum += value!.Value;
                reported++;
                break;
            case MetricState.Invalid:
                Invalid++;
                break;
            default:
                Missing++;
                break;
        }
    }
}
