using System.Globalization;
using Spectre.Console;
using Spectre.Console.Rendering;

/// <summary>
/// Cevap altı ölçümleri ve oturum kullanımı görünümü. Eksik değer N/A, kabul edilmeyen değer "Geçersiz",
/// sıfır sıfırdır.
/// </summary>
internal static class TelemetryUi
{
    private const string InvalidText = "Geçersiz";

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>Canlı cevabın altındaki kompakt ölçüm satırları.</summary>
    public static IRenderable Response(LlmResponse response)
    {
        var tokens = new List<(string, string)>
        {
            ("girdi", Reported(response.PromptTokens)),
            ("çıktı", Reported(response.CompletionTokens)),
            ("toplam", Reported(response.TotalTokens)),
        };
        var details = new List<(string, string)>();
        if (response.ReasoningTokens is not null)
        {
            details.Add(("muhakeme", Reported(response.ReasoningTokens)));
        }

        if (response.CachedTokens is not null)
        {
            details.Add(("cache", Reported(response.CachedTokens)));
        }

        var lines = new List<IRenderable> { Line("Token   ", tokens) };
        if (details.Count > 0)
        {
            lines.Add(Line("        ", details));
        }

        string provider = string.IsNullOrWhiteSpace(response.Provider) ? "N/A" : TerminalUi.Safe(response.Provider);
        lines.Add(Line("Süre    ", [(string.Empty, Duration(response.Duration))]));
        lines.Add(Line("Gerçekleşen sağlayıcı ", [(string.Empty, provider)]));
        lines.Add(Line("Maliyet ", [(string.Empty, Reported(response.Cost))]));
        return new Rows(lines);
    }

    /// <summary>Başarısız çağrı ücret bildirdiyse gizlenmez.</summary>
    public static IRenderable FailedCost(decimal cost) =>
        Line("Başarısız çağrı için bildirilen maliyet ", [(string.Empty, Reported(cost))]);

    public static IRenderable Session(SessionTelemetry session)
    {
        var lines = new List<IRenderable> { TerminalUi.Heading("Oturum kullanımı") };
        lines.Add(Line("Gerçek çağrı denemesi  ", [(string.Empty, session.Attempts.ToString(Turkish))]));
        lines.Add(Line("Başarılı / başarısız   ", [(string.Empty, $"{session.Succeeded} / {session.Failed}")]));
        Section(lines, "Token kullanımı ve yanıt süresi");
        lines.Add(Tokens("Girdi token            ", session.Prompt));
        lines.Add(Tokens("Çıktı token            ", session.Completion));
        lines.Add(Line("Bilinen toplam token   ", [(string.Empty, Count(session.Total.Known))]));
        AddMissing(lines, "Token toplamı", session.Total.Missing);
        AddInvalid(lines, session.Total.Invalid);
        lines.Add(Tokens("Muhakeme token         ", session.Reasoning));
        lines.Add(Tokens("Cache token            ", session.Cached));
        lines.Add(Line("Ortalama yanıt süresi  ",
            [(string.Empty, session.AverageDuration is { } average ? Duration(average) : "N/A")]));

        Section(lines, "Maliyet analizi");
        lines.Add(Line("Bilinen toplam maliyet ", [(string.Empty, Cost(session.KnownCost))]));
        AddMissing(lines, "Maliyet toplamı", session.MissingCosts);
        AddInvalid(lines, session.InvalidCosts);
        lines.Add(Line("Maliyeti bilinen başarılı cevap  ", [(string.Empty, session.SuccessfulWithCost.ToString(Turkish))]));
        lines.Add(Line("Başarılı cevap başına ortalama   ", [(string.Empty, Average(session.AverageCost))]));
        lines.Add(Line("En düşük cevap maliyeti          ", [(string.Empty, Cost(session.MinimumCost))]));
        lines.Add(Line("En yüksek cevap maliyeti         ", [(string.Empty, Cost(session.MaximumCost))]));

        Section(lines, "Maliyet projeksiyonu");
        lines.Add(new Text("Tahmindir: oturum ortalaması × cevap sayısı.", new Style(TerminalUi.Muted)));
        lines.Add(new Text($"Örneklem: {session.SuccessfulWithCost} cevap.", new Style(TerminalUi.Muted)));
        foreach (int answers in (int[])[100, 1_000, 10_000, 100_000])
        {
            // Hesap yuvarlanmamış ortalamayla yapılır; yuvarlama yalnız gösterimdedir.
            string label = $"{answers.ToString("N0", Turkish)} cevap";
            lines.Add(Line($"{label,-15}", [(string.Empty, Average(session.Projection(answers)))]));
        }

        return new Rows(lines);
    }

    private static void Section(List<IRenderable> lines, string title)
    {
        lines.Add(new Text(" "));
        lines.Add(new Text(title, new Style(TerminalUi.Value, decoration: Decoration.Bold)));
    }

    private static void AddInvalid(List<IRenderable> lines, int invalid)
    {
        if (invalid > 0)
        {
            lines.Add(InvalidNotice(invalid));
        }
    }

    private static IRenderable InvalidNotice(int invalid) =>
        new Text($"! {InvalidText}: {invalid} çağrı (hesaba katılmadı).", new Style(TerminalUi.Warning));

    private static IRenderable Tokens(string label, TokenTotal total)
    {
        var line = new Paragraph();
        line.Append(label, new Style(TerminalUi.Muted));
        line.Append(Count(total.Known), TerminalUi.ValueStyle(Count(total.Known)));
        if (total.Missing > 0)
        {
            line.Append($"  ! eksik: {total.Missing} çağrı", new Style(TerminalUi.Warning));
        }

        return total.Invalid > 0 ? new Rows(line, InvalidNotice(total.Invalid)) : line;
    }

    private static void AddMissing(List<IRenderable> lines, string name, int missing)
    {
        if (missing > 0)
        {
            lines.Add(new Text(
                $"! {name} eksik: {missing} çağrıda bildirilmedi.", new Style(TerminalUi.Warning)));
        }
    }

    private static IRenderable Line(string label, IReadOnlyList<(string Name, string Value)> items)
    {
        var line = new Paragraph();
        line.Append(label, new Style(TerminalUi.Muted));
        for (int i = 0; i < items.Count; i++)
        {
            (string name, string value) = items[i];
            if (i > 0)
            {
                line.Append(" · ", new Style(TerminalUi.Muted));
            }

            if (name.Length > 0)
            {
                line.Append(name + " ", new Style(TerminalUi.Muted));
            }

            line.Append(value, value == InvalidText ? new Style(TerminalUi.Warning) : TerminalUi.ValueStyle(value));
        }

        return line;
    }

    // Tekil ölçümler oturumla aynı kurallardan geçer; oturum toplamlarına bu sınırlar uygulanmaz.
    private static string Reported(long? value) =>
        Measurement.Tokens(value) == MetricState.Invalid ? InvalidText : Count(value);

    private static string Reported(decimal? value) =>
        Measurement.Cost(value) == MetricState.Invalid ? InvalidText : Cost(value);

    private static string Count(decimal? value) => value?.ToString("N0", Turkish) ?? "N/A";

    private static string Duration(TimeSpan duration) => duration.TotalSeconds < 1
        ? $"{duration.TotalMilliseconds.ToString("0", Turkish)} ms"
        : $"{duration.TotalSeconds.ToString("0.00", Turkish)} sn";

    /// <summary>Bildirilen tutar yuvarlanmadan yazılır: küçük maliyet sıfır görünmez.</summary>
    private static string Cost(decimal? value) =>
        value is { } amount ? "$" + amount.ToString("0.00##########################", Turkish) : "N/A";

    // Bölme sonucu uzun olabilir; altı anlamlı basamağa indirilir, sıfırdan büyük değer sıfır olmaz.
    private static string Average(decimal? value)
    {
        if (value is not { } amount || amount == 0m)
        {
            return Cost(value);
        }

        int decimals = 6;
        for (decimal probe = amount; probe < 1m && decimals < 28; probe *= 10m)
        {
            decimals++;
        }

        return Cost(Math.Round(amount, decimals));
    }
}
