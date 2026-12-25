using System.Globalization;
using Spectre.Console;
using Spectre.Console.Rendering;

/// <summary>
/// Çalışma politikasını seçme ve kaydetme ekranları. Buradaki onay yalnız dosya kaydı içindir; ücretli canlı
/// çağrı ayrıca onaylanır.
/// </summary>
internal sealed class ExecutionPolicyFlow(IAnsiConsole console, ExecutionPolicyStore store, CancellationToken cancellationToken)
{
    // İlk kurulumda işaretli gelen değerler; kullanıcı seçmeden kaydedilmez.
    private static readonly ExecutionPolicy Suggested = ExecutionPolicy.Create(0.10m, 20, 120);

    /// <summary>Başlangıç adımı: kayıtlı politikayı kullanır veya yenisini oluşturur.</summary>
    /// <returns>Kullanılacak politika; kullanıcı vazgeçtiyse null.</returns>
    public async Task<ExecutionPolicy?> RunAsync()
    {
        while (true)
        {
            if (!store.Exists)
            {
                return await ChooseAsync(Suggested);
            }

            ExecutionPolicy saved;
            try
            {
                saved = store.Load();
            }
            catch (ConfigurationException exception)
            {
                int invalid = await ListPicker.MenuAsync(
                    console,
                    TerminalUi.ErrorText($"HATA: {exception.Message}\nPolitika kullanılamıyor: {store.FilePath}"),
                    ["Yeni politika oluştur", "Çıkış"], 1, cancellationToken);
                return invalid == 0 ? await ChooseAsync(Suggested) : null;
            }

            int choice = await ListPicker.MenuAsync(
                console,
                TerminalUi.Stack(console, TerminalUi.Heading("Kayıtlı çalışma politikası"), Summary(saved)),
                ["Kayıtlı politikayı kullan", "Politikayı değiştir", "Çıkış"], 2, cancellationToken);
            if (choice == 0)
            {
                return saved;
            }

            if (choice == 2)
            {
                return null;
            }

            if (await ChooseAsync(saved) is { } changed)
            {
                return changed;
            }
        }
    }

    /// <summary>Ayarlardan değiştirme.</summary>
    /// <returns>Yeni politika; vazgeçildiyse null ve kayıt değişmez.</returns>
    public Task<ExecutionPolicy?> ChangeAsync(ExecutionPolicy current) => ChooseAsync(current);

    private async Task<ExecutionPolicy?> ChooseAsync(ExecutionPolicy start)
    {
        decimal budget = start.BudgetUsd;
        int calls = start.MaxCalls;
        int timeout = start.TimeoutSeconds;
        int step = 0;
        string? failure = null;
        while (step >= 0)
        {
            switch (step)
            {
                case 0:
                    if (await PickAsync("Oturum bütçesi (tahmini)", ExecutionPolicy.BudgetOptions, budget,
                        value => string.Create(CultureInfo.InvariantCulture, $"{value:0.00} USD")) is { } pickedBudget)
                    {
                        (budget, step) = (pickedBudget, 1);
                        continue;
                    }

                    return null;
                case 1:
                    if (await PickAsync("Maksimum çağrı denemesi", ExecutionPolicy.CallOptions, calls, value => $"{value} çağrı")
                        is { } pickedCalls)
                    {
                        (calls, step) = (pickedCalls, 2);
                    }
                    else
                    {
                        step = 0;
                    }

                    continue;
                case 2:
                    if (await PickAsync("Timeout", ExecutionPolicy.TimeoutOptions, timeout, value => $"{value} saniye")
                        is { } pickedTimeout)
                    {
                        (timeout, step) = (pickedTimeout, 3);
                    }
                    else
                    {
                        step = 1;
                    }

                    continue;
            }

            ExecutionPolicy candidate = ExecutionPolicy.Create(budget, calls, timeout);
            int choice = await ListPicker.MenuAsync(
                console,
                TerminalUi.Stack(
                    console,
                    TerminalUi.Heading("Çalışma politikasını onayla"),
                    Summary(candidate),
                    new Text("Bu onay yalnız kayıt içindir; ücretli çağrı ayrıca onaylanır.", new Style(TerminalUi.Muted)),
                    failure is null ? null : TerminalUi.ErrorText($"HATA: {failure}")),
                ["Onayla ve kaydet", "Seçimleri düzenle", "İptal et"], 2, cancellationToken, start: 1);
            if (choice == 2)
            {
                return null;
            }

            if (choice == 1)
            {
                (step, failure) = (0, null);
                continue;
            }

            bool overwrite = store.Exists;
            if (overwrite && await ListPicker.MenuAsync(
                    console,
                    new Text($"Mevcut politika var: {TerminalUi.Safe(store.FilePath)}\nÜzerine yazılsın mı? Önceki dosyanın yedeği alınır."),
                    ["Hayır, geri dön", "Evet, üzerine yaz"], 0, cancellationToken) != 1)
            {
                continue;
            }

            try
            {
                store.Save(candidate, overwrite);
                return candidate;
            }
            catch (ConfigurationException exception)
            {
                failure = exception.Message;
            }
        }

        return null;
    }

    // Son seçenek "Geri"dir; null döner.
    private async Task<T?> PickAsync<T>(string title, IReadOnlyList<T> options, T current, Func<T, string> label)
        where T : struct
    {
        int picked = await ListPicker.MenuAsync(
            console,
            TerminalUi.Stack(console, TerminalUi.Heading(title)),
            [.. options.Select(label), "Geri"], options.Count, cancellationToken,
            start: Math.Max(0, options.ToList().IndexOf(current)));
        return picked < options.Count ? options[picked] : null;
    }

    public static IRenderable Summary(ExecutionPolicy policy) => new Text(
        string.Create(CultureInfo.InvariantCulture,
            $"Bütçe      ${policy.BudgetUsd:0.00}\nÇağrı      en çok {policy.MaxCalls} deneme\n"
            + $"Timeout    {policy.TimeoutSeconds} sn\nRetry      {policy.RetryCount}\nİnsan onayı her oturumda gerekir"),
        new Style(TerminalUi.Value));
}
