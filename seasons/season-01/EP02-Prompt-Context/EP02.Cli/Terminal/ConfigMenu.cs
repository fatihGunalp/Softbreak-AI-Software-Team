using System.Globalization;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;
using EP02.Infrastructure.Adapters.Outbound.Configuration;

namespace EP02.Cli.Terminal;

/// <summary>
/// /config sorularını sorar ve aday ayarı kurar; hiçbir şeyi kaydetmez veya uygulamaz. Bütün
/// sorularda boş satır, "iptal", "/" ile başlayan satır ve girdi sonu vazgeçer.
/// </summary>
public sealed class ConfigMenu(IConversationView view, IMessageInput input, OpenRouterCatalogClient catalog)
{
    private const int MaxListed = 20;
    private const decimal Million = 1_000_000m;
    private const decimal MaxPricePerToken = 1_000m;

    private static readonly int[] OutputLimits = [1024, 2048, 4096, 8192, 16384];

    /// <summary>Numaralı seçenek sorar; seçilen sırayı veya vazgeçildiyse null döner.</summary>
    public async Task<int?> PickAsync(
        string title, IReadOnlyList<string> options, CancellationToken cancellationToken)
    {
        view.ShowInfo(title);

        for (int i = 0; i < options.Count; i++)
        {
            view.ShowInfo(SafeText.Clean($"{i + 1,2}) {options[i]}"));
        }

        while (await AskAsync(
            $"Numara (1-{options.Count}), vazgeçmek için boş satır:",
            $"Seçim numarası (1-{options.Count}) · boş Enter: vazgeç", cancellationToken) is { } line)
        {
            if (int.TryParse(line, NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                && number >= 1 && number <= options.Count)
            {
                return number - 1;
            }

            view.ShowWarning("Geçersiz numara.");
        }

        return null;
    }

    /// <summary>Model, uç nokta, çıktı sınırı ve muhakeme seçtirir.</summary>
    public async Task<SeasonModel?> ChooseModelAsync(int inputLimit, CancellationToken cancellationToken)
    {
        IReadOnlyList<CatalogModel> models = await catalog.ListModelsAsync(cancellationToken);
        CatalogModel? model = null;

        while (model is null)
        {
            if (await AskAsync(
                    "Model adı veya kimliğinden bir parça yazın:",
                    "Model adından bir parça · boş Enter: vazgeç", cancellationToken) is not { } filter)
            {
                return null;
            }

            CatalogModel[] found = [.. models.Where(m =>
                m.Id.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || m.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))];

            if (found.Length == 0)
            {
                view.ShowWarning("Eşleşen model yok.");
                continue;
            }

            if (found.Length > MaxListed)
            {
                view.ShowInfo($"{found.Length} eşleşme; ilk {MaxListed} gösteriliyor. Daraltmak için vazgeçip yeniden arayın.");
            }

            if (await PickAsync("Model", [.. found.Take(MaxListed).Select(m => $"{m.Id} - {m.Name}")],
                    cancellationToken) is not { } index)
            {
                return null;
            }

            model = found[index];
        }

        EndpointCapabilities[] endpoints = await EligibleAsync(model.Id, inputLimit, cancellationToken);

        if (endpoints.Length == 0)
        {
            view.ShowWarning("Bu model için seçilebilir uç nokta yok.");
            return null;
        }

        if (await PickAsync("Sağlayıcı / uç nokta (fiyat: 1M token, USD)", [.. endpoints.Select(Label)],
                cancellationToken) is not { } chosen)
        {
            return null;
        }

        EndpointCapabilities endpoint = endpoints[chosen];

        if (await ChooseOutputAsync(endpoint, inputLimit, null, cancellationToken) is not { } output
            || await ChooseReasoningAsync(endpoint, cancellationToken) is not { } reasoning)
        {
            return null;
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;

        return new SeasonModel(
            3,
            model.Id,
            model.Name,
            endpoint.ProviderName,
            endpoint.Tag.Split('/')[0],
            endpoint.Tag,
            endpoint.Quantization,
            false,
            true,
            output,
            reasoning,
            new SeasonPricing(
                "USD", "perMillionTokens", endpoint.PromptPrice * Million, endpoint.CompletionPrice * Million, now, false),
            now);
    }

    /// <summary>Kayıtlı modelin çıktı sınırını veya muhakeme ayarını değiştirir.</summary>
    public async Task<SeasonModel?> ChooseParametersAsync(
        SeasonModel current, int inputLimit, CancellationToken cancellationToken)
    {
        if (await PickAsync("Model parametreleri", ["Çıktı sınırı", "Muhakeme"], cancellationToken) is not { } field)
        {
            return null;
        }

        EndpointCapabilities? endpoint = await catalog.FindAsync(current.ModelId, current.Endpoint, cancellationToken);

        if (endpoint is null)
        {
            view.ShowWarning("Kayıtlı sağlayıcı katalogda yok; Model ve sağlayıcı seçeneğini kullanın.");
            return null;
        }

        SeasonModel changed;

        if (field == 0)
        {
            if (await ChooseOutputAsync(endpoint, inputLimit, current.MaxOutputTokens, cancellationToken)
                is not { } output)
            {
                return null;
            }

            changed = current with { MaxOutputTokens = output };
        }
        else
        {
            if (await ChooseReasoningAsync(endpoint, cancellationToken) is not { } reasoning)
            {
                return null;
            }

            changed = current with { ReasoningMode = reasoning };
        }

        return changed with { ApprovedAtUtc = DateTimeOffset.UtcNow };
    }

    /// <summary>
    /// Politikanın bir alanını değiştirir; kayıtlı politika yoksa dört alanın hepsini sorar.
    /// </summary>
    public async Task<SeasonPolicy?> ChoosePolicyAsync(SeasonPolicy? current, CancellationToken cancellationToken)
    {
        SeasonPolicy policy = current
            ?? new SeasonPolicy(2, SeasonPolicy.Budgets[0], SeasonPolicy.Calls[0], SeasonPolicy.Timeouts[0],
                0, true, SeasonPolicy.DefaultMaxInputTokens);
        int[] fields = [0, 1, 2, 3];

        if (current is not null)
        {
            if (await PickAsync("Çalışma politikası",
                    ["Bütçe", "Çağrı sınırı", "Bekleme süresi", "Girdi sınırı (tahmini, UTF-8 bayt)"],
                    cancellationToken) is not { } field)
            {
                return null;
            }

            fields = [field];
        }

        foreach (int field in fields)
        {
            SeasonPolicy? next = field switch
            {
                0 => await ValueAsync("Bütçe (USD)", SeasonPolicy.Budgets,
                    v => policy with { BudgetUsd = v }, cancellationToken),
                1 => await ValueAsync("Çağrı sınırı", SeasonPolicy.Calls,
                    v => policy with { MaxCalls = v }, cancellationToken),
                2 => await ValueAsync("Bekleme süresi (sn)", SeasonPolicy.Timeouts,
                    v => policy with { TimeoutSeconds = v }, cancellationToken),
                _ => await ValueAsync("Girdi sınırı (tahmini, UTF-8 bayt)", SeasonPolicy.InputLimits,
                    v => policy with { MaxInputTokens = v }, cancellationToken),
            };

            if (next is null)
            {
                return null;
            }

            policy = next;
        }

        return policy;
    }

    /// <summary>Soruyu yazar ve bir satır okur; vazgeçme satırlarında null döner.</summary>
    private async Task<string?> AskAsync(string question, string hint, CancellationToken cancellationToken)
    {
        view.ShowInfo(question);
        string? line = (await input.ReadChoiceAsync(hint, cancellationToken))?.Trim();

        return string.IsNullOrEmpty(line) || line[0] == '/'
            || string.Equals(line, "iptal", StringComparison.OrdinalIgnoreCase)
                ? null
                : line;
    }

    /// <summary>Onaylı listeden bir politika değeri seçtirir.</summary>
    private async Task<SeasonPolicy?> ValueAsync<T>(
        string title, IReadOnlyList<T> values, Func<T, SeasonPolicy> apply, CancellationToken cancellationToken) =>
        await PickAsync(title, [.. values.Select(v => Convert.ToString(v, CultureInfo.InvariantCulture)!)],
            cancellationToken) is { } index
            ? apply(values[index])
            : null;

    /// <summary>
    /// Modelin uç noktalarından güvenle kullanılabilenleri döndürür; elenenlerin sayısını ve nedenini yazar.
    /// </summary>
    private async Task<EndpointCapabilities[]> EligibleAsync(
        string modelId, int inputLimit, CancellationToken cancellationToken)
    {
        IReadOnlyList<EndpointCapabilities> all = await catalog.ListEndpointsAsync(modelId, cancellationToken);
        var reasons = all.Select(e => (Endpoint: e, Reason: Ineligible(e, inputLimit))).ToArray();

        foreach (var group in reasons.Where(r => r.Reason is not null).GroupBy(r => r.Reason))
        {
            view.ShowInfo($"{group.Count()} uç nokta listelenmedi: {group.Key}.");
        }

        return [.. reasons.Where(r => r.Reason is null).Select(r => r.Endpoint)];
    }

    /// <summary>Uç nokta seçilemiyorsa nedeni, seçilebiliyorsa null.</summary>
    private static string? Ineligible(EndpointCapabilities endpoint, int inputLimit) =>
        endpoint.PromptPrice is not <= MaxPricePerToken || endpoint.CompletionPrice is not <= MaxPricePerToken
            ? "fiyat eksik veya güvenli sınırın üstünde"
        : endpoint.HasConditionalPrice ? "koşullu fiyat"
        : endpoint.UnsupportedCharge is { } charge ? $"desteklenmeyen ücret ({charge})"
        : endpoint.Quantization is { } precision && !OpenRouterOptions.IsKnownQuantization(precision)
            ? "tanınmayan precision"
        : !endpoint.SupportedParameters.Contains("max_tokens")
            && !endpoint.SupportedParameters.Contains("max_completion_tokens") ? "çıktı sınırı desteklenmiyor"
        : endpoint.MaxCompletionTokens is null || endpoint.ContextLength is null ? "kapasite bilinmiyor"
        : Fitting(endpoint, inputLimit, null).Length == 0 ? "girdi sınırıyla birlikte context'e sığmıyor"
        : null;

    /// <summary>Uç noktanın kapasitesine ve girdi sınırıyla birlikte context'e sığan çıktı sınırları.</summary>
    private static int[] Fitting(EndpointCapabilities endpoint, int inputLimit, int? current) =>
    [
        .. OutputLimits.Concat(current is { } value ? [value] : [])
            .Distinct()
            .Order()
            .Where(o => o <= endpoint.MaxCompletionTokens && (long)inputLimit + o <= endpoint.ContextLength),
    ];

    /// <summary>Uç noktanın listede gösterilen satırı.</summary>
    private static string Label(EndpointCapabilities endpoint) => string.Create(CultureInfo.InvariantCulture,
        $"{endpoint.ProviderName} [{endpoint.Tag}] - {endpoint.Quantization ?? "precision bilinmiyor"} - girdi {endpoint.PromptPrice * Million:0.######} / çıktı {endpoint.CompletionPrice * Million:0.######} - context {endpoint.ContextLength}");

    /// <summary>Sığan çıktı sınırlarından birini seçtirir.</summary>
    private async Task<int?> ChooseOutputAsync(
        EndpointCapabilities endpoint, int inputLimit, int? current, CancellationToken cancellationToken)
    {
        int[] values = Fitting(endpoint, inputLimit, current);

        if (values.Length == 0)
        {
            view.ShowWarning("Sığan çıktı sınırı yok; önce girdi sınırını düşürün.");
            return null;
        }

        return await PickAsync("Çıktı sınırı (token)",
                [.. values.Select(v => v.ToString(CultureInfo.InvariantCulture))], cancellationToken) is { } index
            ? values[index]
            : null;
    }

    /// <summary>Muhakeme ayarını seçtirir; kapatma yalnız doğrulanabiliyorsa sunulur.</summary>
    private async Task<string?> ChooseReasoningAsync(
        EndpointCapabilities endpoint, CancellationToken cancellationToken)
    {
        string[] values = endpoint.ReasoningMandatory == false && endpoint.SupportedParameters.Contains("reasoning")
            ? ["providerDefault", "disabled"]
            : ["providerDefault"];

        return await PickAsync("Muhakeme", values, cancellationToken) is { } index ? values[index] : null;
    }
}
