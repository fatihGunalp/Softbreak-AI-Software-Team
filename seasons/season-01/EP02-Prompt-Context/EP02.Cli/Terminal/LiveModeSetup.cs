using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;
using EP02.Infrastructure.Adapters.Outbound.Configuration;
using Spectre.Console;

namespace EP02.Cli.Terminal;

/// <summary>
/// Canlı mod hazırlığının sonucu.
/// </summary>
/// <param name="Approved">İnsanın onayladığı plan; DEMO modunda null.</param>
/// <param name="Notice">DEMO modunda kalınma nedeni.</param>
public sealed record LiveModeResult(LivePlan? Approved, string? Notice);

/// <summary>
/// Ayarları ve kataloğu denetler, planı gösterir ve insan onayını alır.
/// </summary>
public sealed class LiveModeSetup(
    P07Approval? p07,
    SeasonSettingsReader settings,
    LivePlanner planner,
    IAnsiConsole console,
    IAnsiConsoleInput input)
{
    /// <summary>
    /// Her koşul sağlanır ve kullanıcı "e" derse planı döndürür; aksi hâlde DEMO'da kalınır.
    /// </summary>
    public async Task<LiveModeResult> RunAsync(string? apiKey, CancellationToken cancellationToken = default)
    {
        // P07 yoksa plan hazırlanmaz, kataloğa gidilmez, onay sorulmaz.
        if (p07 is null)
        {
            return new(null, "P07 onayı kayıtlı değil; canlı model çağrısı kapalı.");
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return new(null, "API anahtarı yok; DEMO modundasınız. Canlı mod için /config → 6.");
        }

        (SeasonSettings? saved, string? problem) = settings.Read();

        if (saved is null)
        {
            return new(null, problem);
        }

        (LivePlan? plan, problem) = await planner.PrepareAsync(saved, cancellationToken);

        if (plan is null)
        {
            return new(null, problem);
        }

        // Onay dışı sınırlarla kullanıcıya onay sorulmaz.
        if (p07.Violation(plan.Options, plan.Policy) is { } excess)
        {
            return new(null, excess);
        }

        Show(plan);

        // Önceden basılmış tuş onay sayılmaz.
        while (input.IsKeyAvailable())
        {
            input.ReadKey(true);
        }

        ConsoleKeyInfo? answer = await input.ReadKeyAsync(true, cancellationToken);

        bool approved = answer?.KeyChar is 'e' or 'E';
        // Basılan karar ekranda görünsün; soru satırı açık kalmasın.
        console.Write(new Text(approved ? "e" : "H", new Style(TerminalTheme.Text)));

        return approved
            ? new(plan, null)
            : new(null, "Canlı mod onaylanmadı.");
    }

    /// <summary>Onaylanacak seçimi ve sınırları yazar.</summary>
    private void Show(LivePlan plan)
    {
        var (options, policy) = plan;
        decimal? worst = policy.MaxInputTokens * policy.PromptPrice
            + options.MaxOutputTokens * policy.CompletionPrice;

        string[] rows =
        [
            string.Empty,
            "Canlı mod onayı",
            $"Model            : {options.Model}",
            $"Sağlayıcı        : {options.Endpoint} ({options.Quantization})",
            $"Girdi / çıktı    : {Measurements.Cost(policy.PromptPrice * 1_000_000m)} / "
                + $"{Measurements.Cost(policy.CompletionPrice * 1_000_000m)} (1M token)",
            $"Çağrı sınırı     : {policy.MaxCalls}",
            $"Bütçe            : {Measurements.Cost(policy.BudgetUsd)}",
            $"Girdi sınırı     : {Measurements.Count(policy.MaxInputTokens)} "
                + "(tahmini, UTF-8 bayt; gerçek token değil)",
            $"Çıktı sınırı     : {Measurements.Count(options.MaxOutputTokens)}",
            $"Bekleme süresi   : {policy.Timeout.TotalSeconds:0} sn",
            $"En pahalı istek  : {Measurements.Cost(worst)} (tahmin, fatura garantisi değil)",
            .. worst > policy.BudgetUsd
                ? ["Uyarı            : en pahalı istek bütçeyi aşıyor; böyle istekler engellenecek."]
                : Array.Empty<string>(),
            "Onaylarsanız mesajlarınız OpenRouter'a gönderilir ve ücret oluşur.",
        ];

        foreach (string row in rows)
        {
            console.Write(new Text(SafeText.Clean(row) + "\n", new Style(TerminalTheme.Text)));
        }

        console.Write(new Text("Canlı moda geçilsin mi? (e/H) ", new Style(TerminalTheme.Warning)));
    }
}
