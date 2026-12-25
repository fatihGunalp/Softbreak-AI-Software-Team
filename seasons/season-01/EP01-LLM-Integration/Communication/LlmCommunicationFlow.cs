using System.Globalization;
using Spectre.Console;
using Spectre.Console.Rendering;

/// <summary>Onaylanmış yapılandırma üzerinden mesaj döngüsü. Canlı onay olmadan mesaj alınmaz.</summary>
internal sealed class LlmCommunicationFlow(
    IAnsiConsole console, bool plain, ApiKeyEnvironment environment, Func<string, bool> openUrl,
    CancellationToken cancellationToken,
    ExecutionPolicyStore policies, Func<HttpMessageHandler>? liveTransport = null,
    Func<ModelConfiguration, Task<ConfigurationFlowResult>>? changeConfiguration = null)
{
    // Yalnız bellekte; /clear görünümü temizler, ayarlar ölçümleri sıfırlamaz.
    private readonly SessionTelemetry telemetry = new();

    // Sohbet ekranında başlıktan sonra yazılanlar; pencere genişliği değişince yeniden çizilir.
    private readonly List<Action> history = [];

    // Tek denetleyici: istemci yeniden kurulsa da çağrı sayısı, harcama ve maliyet engeli korunur.
    private readonly LiveCallGuard guard = new();

    private ExecutionPolicy policy = null!;
    private ModelConfiguration configuration = null!;
    private string? key;
    private LlmClient? client; // Yalnız açık onaydan sonra vardır.
    private int drawnWidth;

    /// <returns>Uygulama çıkış kodu. Ready dışındaki sonuçta iletişim başlamaz.</returns>
    public async Task<int> RunAsync(ConfigurationFlowResult result)
    {
        if (result.Status != ConfigurationFlowStatus.Ready || result.Configuration is not { } ready)
        {
            return result.ExitCode;
        }

        if (ready.Validate() is { } invalid)
        {
            TerminalUi.ShowError(console, $"Yapılandırma geçersiz: {invalid}");
            return 1;
        }

        var apiKeys = new ApiKeyFlow(console, environment, openUrl, cancellationToken);
        ApiKeyChoice choice = await apiKeys.RunAsync(result.Notices);
        if (choice.Exit)
        {
            return 0;
        }

        (configuration, key) = (ready, choice.Key);
        if (await new ExecutionPolicyFlow(console, policies, cancellationToken).RunAsync() is not { } selected)
        {
            return 0;
        }

        policy = selected;
        try
        {
            return await ChatAsync(apiKeys);
        }
        finally
        {
            client?.Dispose();
        }
    }

    private async Task<int> ChatAsync(ApiKeyFlow apiKeys)
    {
        var input = new MessageInput(console, "/help Komutlar · /settings Ayarlar · /exit Çıkış", RefreshIfResized);
        bool redraw = true;
        while (true)
        {
            if (client is null)
            {
                if (!await ApproveAsync(apiKeys))
                {
                    return 0;
                }

                redraw = true;
            }

            if (redraw)
            {
                ShowScreen();
                redraw = false;
            }

            string message = await input.ReadAsync(cancellationToken);
            if (!string.IsNullOrWhiteSpace(message))
            {
                history.Add(() => console.Write(MessageInput.Echo(message))); // Ekrana girdi alanı yazdı.
            }

            switch (SlashCommands.Classify(message))
            {
                case InputKind.Empty:
                    break;
                case InputKind.Help:
                    Show(() =>
                    {
                        foreach (SlashCommand command in SlashCommands.All)
                        {
                            console.Write(new Text($"{command.Name,-9} {command.Description}\n", new Style(TerminalUi.Value)));
                        }
                    });
                    break;
                case InputKind.Model:
                    ModelConfiguration shown = configuration;
                    Show(() => ShowModel(shown));
                    break;
                case InputKind.Clear:
                    history.Clear();
                    ShowScreen(); // Yalnız görünüm; yapılandırma ve oturum değişmez.
                    break;
                case InputKind.Exit:
                    return 0;
                case InputKind.Usage:
                    IRenderable usage = TelemetryUi.Session(telemetry);
                    Show(() =>
                    {
                        console.Write(usage);
                        console.WriteLine();
                    });
                    break;
                case InputKind.Settings:
                    await SettingsAsync(apiKeys);
                    redraw = true;
                    break;
                case InputKind.Unknown:
                    Show(() => TerminalUi.ShowError(console, "Bilinmeyen komut. Komutlar için /help yazın."));
                    break;
                default:
                    await SendAsync(message);
                    break;
            }
        }
    }

    private async Task SettingsAsync(ApiKeyFlow apiKeys)
    {
        string status = string.Empty;
        while (true)
        {
            IRenderable header = TerminalUi.Stack(
                console,
                TerminalUi.Heading("Ayarlar"),
                new Text(
                    $"{TerminalUi.Safe(configuration.ModelName)} · {TerminalUi.Safe(configuration.Provider)} · "
                    + $"{TerminalUi.PrecisionLabel(configuration.Precision)} · {(client is null ? "Onay bekliyor" : "CANLI")}",
                    new Style(TerminalUi.Muted)),
                status.Length == 0 ? null : new Text(status, new Style(TerminalUi.Primary)));
            int picked = await ListPicker.MenuAsync(
                console, header,
                ["API Key yönetimi", "Model yapılandırmasını değiştir", "Çalışma politikası", "Sohbete dön"], 3,
                cancellationToken);
            switch (picked)
            {
                case 0:
                    status = await ManageKeyAsync(apiKeys);
                    break;
                case 1:
                    status = await ChangeConfigurationAsync();
                    break;
                case 2:
                    status = await ChangePolicyAsync();
                    break;
                default:
                    return;
            }
        }
    }

    private async Task<string> ManageKeyAsync(ApiKeyFlow apiKeys)
    {
        int revision = apiKeys.Revision;
        ApiKeyChoice choice = await apiKeys.RunAsync(returning: true);

        // Vazgeçildiyse mevcut anahtar korunur; bu arada kaldırıldıysa artık kullanılmaz.
        string? next = !choice.Exit ? choice.Key : key is not null && apiKeys.IsDefined(key) ? key : null;
        bool changed = next != key || apiKeys.Revision != revision;
        key = next;
        if (!changed)
        {
            return choice.Exit ? "Değişiklik yapılmadı." : "API anahtarı seçildi.";
        }

        Revoke();
        return key is null
            ? "API anahtarı kullanımdan çıkarıldı; canlı onay iptal edildi."
            : "API anahtarı değişti; canlı çağrı için yeniden onay gerekir.";
    }

    private async Task<string> ChangeConfigurationAsync()
    {
        if (changeConfiguration is null)
        {
            return "Yapılandırma değiştirme bu oturumda kullanılamıyor.";
        }

        ConfigurationFlowResult result = await changeConfiguration(configuration);
        if (result.Configuration is not { } next || next.Validate() is not null)
        {
            return "Yapılandırma değişmedi.";
        }

        bool sameTarget = next.ModelId == configuration.ModelId && next.ProviderSlug == configuration.ProviderSlug
            && next.Endpoint == configuration.Endpoint && next.Precision == configuration.Precision
            && next.MaxOutputTokens == configuration.MaxOutputTokens && next.OutputParameter == configuration.OutputParameter
            && next.ReasoningMode == configuration.ReasoningMode
            && next.Pricing.Input == configuration.Pricing.Input && next.Pricing.Output == configuration.Pricing.Output
            && next.Pricing.IsConditional == configuration.Pricing.IsConditional;
        configuration = next;
        if (!sameTarget)
        {
            Revoke();
        }

        string notice = $"✓ Yapılandırma güncellendi: {TerminalUi.Safe(next.ModelName)} · {TerminalUi.Safe(next.Provider)}";
        history.Add(() => TerminalUi.ShowSuccess(console, notice));
        return notice;
    }

    private async Task<string> ChangePolicyAsync()
    {
        ExecutionPolicy? next = await new ExecutionPolicyFlow(console, policies, cancellationToken).ChangeAsync(policy);
        if (next is null || next == policy)
        {
            return "Çalışma politikası değişmedi.";
        }

        policy = next;
        Revoke();
        return "Çalışma politikası güncellendi; canlı çağrı için yeniden onay gerekir.";
    }

    // Verilmiş onay iptal edilir; yeni çağrı yeni onay ister. Sayaçlar, harcama ve maliyet engeli korunur.
    private void Revoke()
    {
        guard.Revoke();
        client?.Dispose();
        client = null;
    }

    // Sınırlar gösterilir ve açık onay istenir; varsayılan seçenek reddir.
    /// <returns>Onay verildiyse true; kullanıcı uygulamadan çıkmayı seçtiyse false.</returns>
    private async Task<bool> ApproveAsync(ApiKeyFlow apiKeys)
    {
        while (client is null)
        {
            string? problem = LiveCallGuard.Problem(configuration, policy, key);
            IRenderable header = TerminalUi.Stack(
                console,
                Limits(),
                guard.SessionBlock(policy) is { } block ? new Text(block, new Style(TerminalUi.Warning)) : null,
                new Text(
                    problem is null
                        ? "Bu sınırlarla ücretli canlı çağrıyı onaylıyor musunuz?"
                        : $"Canlı iletişim başlatılamaz: {problem}",
                    new Style(TerminalUi.Warning)));
            string[] options = problem is null
                ? ["Hayır, ayarlara dön", "Evet, canlı çağrıyı onayla", "Uygulamadan çık"]
                : ["Ayarlara dön", "Uygulamadan çık"];
            int picked = await ListPicker.MenuAsync(console, header, options, 0, cancellationToken);
            if (picked == options.Length - 1)
            {
                return false;
            }

            if (problem is null && picked == 1)
            {
                guard.Approve(new LiveApproval(configuration, policy, key!));
                client = LlmClient.Live(key!, guard, liveTransport?.Invoke() ?? LlmClient.CreateLiveHandler());
            }
            else
            {
                await SettingsAsync(apiKeys);
            }
        }

        return true;
    }

    private Rows Limits()
    {
        static string Money(decimal? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "N/A";
        string[] lines =
        [
            $"Model      {TerminalUi.Safe(configuration.ModelId)}",
            $"Sağlayıcı  {TerminalUi.Safe(configuration.ProviderSlug)} · {TerminalUi.PrecisionLabel(configuration.Precision)}",
            $"Endpoint   {TerminalUi.Safe(configuration.Endpoint)}",
            $"Çıktı      en çok {configuration.MaxOutputTokens} token",
            $"Muhakeme   {TerminalUi.ReasoningLabel(configuration.ReasoningMode)}",
            $"Fiyat      girdi ${Money(configuration.Pricing.Input)} · çıktı ${Money(configuration.Pricing.Output)} (1M token)",
            $"Çağrı      en çok {policy.MaxCalls} deneme · kullanılan {guard.Calls}",
            $"Bütçe      ${Money(policy.BudgetUsd)} · harcanan ${Money(guard.Spent)}",
            $"Timeout    {policy.TimeoutSeconds} sn",
            $"Mesaj      en çok {LiveCallGuard.MaxMessageRunes} karakter (Unicode)",
            $"Tahmin     girdi = UTF-8 bayt + {LiveCallGuard.InputOverheadTokens}; çıktı = seçilen sınır",
            "Retry yok · fallback kapalı · streaming kapalı",
            "Başarısız ve zaman aşımına uğrayan denemeler de sayılır.",
            "Tahmindir; kesin token sayımı veya fatura garantisi değildir.",
            "Maliyet bildirilmezse sonraki çağrılar engellenir.",
            "Sayaçlar uygulama kapanınca sıfırlanır.",
        ];
        return new Rows(
        [
            new Text("Canlı çağrı sınırları", new Style(TerminalUi.Stage, decoration: Decoration.Bold)),
            .. lines.Select(line => new Text(line, new Style(TerminalUi.Value))),
        ]);
    }

    private void Show(Action draw)
    {
        history.Add(draw);
        draw();
    }

    // Sohbet ekranını bağımsız açar ve geçmişi güncel genişlikte yeniden yazar.
    private void ShowScreen()
    {
        drawnWidth = console.Profile.Width;
        ShowHeader();
        foreach (Action draw in history)
        {
            draw();
        }
    }

    // Ekranı temizleyemeyen çıktıda yeniden çizim geçmişi çoğaltırdı.
    private bool RefreshIfResized()
    {
        if (console.Profile.Width == drawnWidth
            || console.Profile.Capabilities is not { Ansi: true, Interactive: true })
        {
            return false;
        }

        ShowScreen();
        return true;
    }

    private async Task SendAsync(string message)
    {
        LlmResponse response = await TerminalUi.WithStatusAsync(
            console, plain, "Cevap bekleniyor...",
            () => client!.SendAsync(configuration, message, cancellationToken));
        telemetry.Record(response);
        Show(() => ShowResponse(response));
        if (response.Attempted && guard.SessionBlock(policy) is { } block)
        {
            Show(() => TerminalUi.ShowWarning(console, block));
        }
    }

    private void ShowResponse(LlmResponse response)
    {
        if (!response.IsSuccess)
        {
            TerminalUi.ShowError(console, response.Error!);
            if (response.Attempted && response.Cost is { } spent)
            {
                console.Write(TelemetryUi.FailedCost(spent));
                console.WriteLine();
            }

            return;
        }

        console.WriteLine();
        console.Write(new Text(
            "AI [CANLI]\n",
            new Style(TerminalUi.Ai, decoration: Decoration.Bold)));

        // Satır yapısı korunur; her satır kontrol karakterlerinden ayrıca temizlenir.
        foreach (string line in response.Content!.ReplaceLineEndings("\n").Split('\n'))
        {
            console.Write(new Text(TerminalUi.Safe(line) + "\n", new Style(TerminalUi.Value)));
        }

        if (response.FinishReason == "length")
        {
            TerminalUi.ShowWarning(console, "Cevap token sınırında kesildi.");
        }

        if (response.Attempted)
        {
            console.WriteLine();
            console.Write(TelemetryUi.Response(response));
            console.WriteLine();
        }

        console.WriteLine();
    }

    // Sohbet ekranı bağımsız açılır: önceki aşamaların çıktıları taşınmaz.
    private void ShowHeader()
    {
        TerminalUi.NewScreen(console);
        TerminalUi.ShowTitleScreen(console, plain);

        var rule = new Rule { Style = new Style(TerminalUi.Muted) };
        var identity = new Grid { Expand = true }.AddColumn().AddColumn(new GridColumn().NoWrap().RightAligned());
        identity.AddRow(
            new Text(TerminalUi.Safe(configuration.ModelName), new Style(TerminalUi.Ai, decoration: Decoration.Bold)),
            new Text("CANLI", new Style(TerminalUi.Warning, decoration: Decoration.Bold)));

        console.Write(identity);
        console.Write(new Text(
            $"{TerminalUi.Safe(configuration.Provider)} · {TerminalUi.PrecisionLabel(configuration.Precision)} · HttpClient\n",
            new Style(TerminalUi.Muted)));
        console.Write(rule);
        console.Write(new Text("\nMesaj göndermeye hazır.\n", new Style(TerminalUi.Value)));
        console.Write(new Text("Canlı çağrılar ücretlendirilebilir.\n", new Style(TerminalUi.Muted)));
        console.Write(new Text(
            $"Mesaj en çok {LiveCallGuard.MaxMessageRunes} karakter. Maliyet denetimi tahmine dayanır.\n",
            new Style(TerminalUi.Muted)));

        console.Write(new Text("Her mesaj bağımsızdır; önceki mesajlar modele gönderilmez.\n\n", new Style(TerminalUi.Muted)));
    }

    private void ShowModel(ModelConfiguration configuration)
    {
        string precision = configuration.Precision is null
            ? $"N/A (filtre: {LlmRequest.UnknownPrecision})"
            : TerminalUi.Safe(configuration.Precision);
        console.Write(new Text(
            $"Model ID         : {TerminalUi.Safe(configuration.ModelId)}\n"
            + $"Endpoint filtresi: {TerminalUi.Safe(configuration.Endpoint)}\n"
            + $"Precision filtresi: {precision}\n"
            + $"Maks. çıktı token : {configuration.MaxOutputTokens}\n"
            + $"Muhakeme          : {TerminalUi.ReasoningLabel(configuration.ReasoningMode)}\n"
            + "Fallback kapalı. Gerçekte kullanılan endpoint henüz canlı çağrıyla doğrulanmadı.\n"
            + "Filtreler gerçekte kullanılan precision garantisi vermez.\n",
            new Style(TerminalUi.Value)));
    }
}
