using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;
using EP02.Cli.Terminal;
using EP02.Core.Contracts;
using EP02.Core.Ports.Inbound;
using EP02.Core.Roles;

namespace EP02.Cli.Adapters.Inbound;

/// <summary>
/// Kullanıcı ile uygulama arasındaki
/// terminal etkileşimini yönetir.
/// </summary>
public sealed class ConsoleConversationAdapter(
    IConversationService conversationService,
    IMessageInput input,
    IConversationView view,
    Func<SessionBudget?>? budget = null,
    Func<string?>? closedReason = null,
    IRoleSelector? roles = null,
    Func<CancellationToken, Task<bool>>? configure = null,
    Func<bool>? exitRequested = null,
    Func<CancellationToken, Task<AccountInfo?>>? account = null)
{
    private readonly SessionUsage _usage = new();

    // Kullanıcının tercihi; rol değişse de korunur.
    private bool _includeHistory = true;

    // Aktif rolün asıl konuşmasında en az bir başarılı tur var; yalnız öneri metni için tutulur.
    private bool _hasHistory;

    /// <summary>
    /// Çıkış komutu, girdi sonu veya iptale kadar konuşma döngüsünü yürütür.
    /// İptal (Ctrl+C) hata sayılmaz; döngü düzgün kapanır.
    /// </summary>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            ShowStatus();

            if (budget?.Invoke() is not null)
                await ShowBudgetAsync(cancellationToken);

            await LoopAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }

        if (cancellationToken.IsCancellationRequested)
        {
            view.ShowInfo("Çıkılıyor.");
        }
    }

    /// <summary>Satırları okur ve komut veya mesaj olarak yönlendirir.</summary>
    private async Task LoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            string? line = await input.ReadAsync(cancellationToken);

            if (line is null)
                break;

            switch (SlashCommands.Classify(line))
            {
                case InputKind.Exit:
                    return;
                case InputKind.Empty:
                    view.ShowWarning("Mesaj boş olamaz.");
                    break;
                case InputKind.Help:
                    ShowHelp();
                    break;
                case InputKind.Clear:
                    view.Clear();
                    view.ShowInfo("Görünüm temizlendi; konuşma geçmişi korunur.");
                    ShowStatus();
                    break;
                case InputKind.Usage:
                    foreach (string row in _usage.Summary(budget?.Invoke() is not null))
                        view.ShowInfo(row);
                    await ShowBudgetAsync(cancellationToken);
                    break;
                case InputKind.Role:
                    HandleRole(SlashCommands.Argument(line));
                    break;
                case InputKind.Context:
                    HandleContext(SlashCommands.Argument(line));
                    break;
                case InputKind.Reset:
                    await ResetAsync(cancellationToken);
                    break;
                case InputKind.Config:
                    await ConfigureAsync(cancellationToken);

                    if (exitRequested?.Invoke() == true)
                    {
                        return;
                    }

                    break;
                case InputKind.Unknown:
                    view.ShowWarning("Bilinmeyen komut. Komutlar için /help yazın.");
                    break;
                default:
                    await SendAsync(line, cancellationToken);
                    break;
            }
        }
    }

    /// <summary>
    /// Mesajı gönderir ve cevabı gösterir. Hata olursa bildirir ve döngü sürer.
    /// </summary>
    private async Task SendAsync(string message, CancellationToken cancellationToken)
    {
        AgentRequest request = new(message, _includeHistory);

        try
        {
            AgentResult result = await view.WaitAsync(
                () => conversationService.SendAsync(request, cancellationToken));

            _hasHistory |= request.IncludeHistory;
            _usage.Add(result);
            view.ShowAnswer(result.Text);
            view.ShowMeasurements(budget?.Invoke() is { } now
                ? Measurements.Live(result, now)
                : Measurements.Line(result));

            if (request.IncludeHistory)
                ShowStatus(compact: true);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            _usage.AddFailure();
            view.ShowError(ErrorMessages.For(
                exception, closedReason?.Invoke(), request.IncludeHistory && _hasHistory));

            // Başarısız istek de çağrı hakkı harcayabilir.
            if (budget?.Invoke() is { } now)
                view.ShowMeasurements(Measurements.Budget(now));
        }
    }

    /// <summary>
    /// Argüman yoksa aktif rolü ve seçenekleri gösterir; geçerli rol adı verilirse rolü değiştirir.
    /// Geçersiz ad hiçbir şeyi değiştirmez.
    /// </summary>
    private void HandleRole(string name)
    {
        if (roles is null)
        {
            view.ShowWarning("Rol seçimi kullanılamıyor.");
            return;
        }

        string options = string.Join(", ", Enum.GetNames<AgentRole>());

        if (name.Length == 0)
        {
            view.ShowInfo($"Aktif rol: {roles.Current}. Seçmek için /role <ad> ({options}).");
            return;
        }

        // Enum.TryParse sayıları ve virgüllü listeleri de kabul ettiği için ad birebir aranır.
        AgentRole[] matches = [.. Enum.GetValues<AgentRole>()
            .Where(r => string.Equals(r.ToString(), name, StringComparison.OrdinalIgnoreCase))];

        if (matches.Length == 0)
        {
            view.ShowWarning($"Geçersiz rol: {SafeText.Clean(name)}. Seçenekler: {options}. Aktif rol: {roles.Current}.");
            return;
        }

        if (!roles.Select(matches[0]))
        {
            view.ShowInfo($"Aktif rol zaten {roles.Current}; konuşma korunur.");
            return;
        }

        _hasHistory = false;
        view.ShowInfo($"Aktif rol: {roles.Current}. Yeni konuşma başladı; önceki geçmiş taşınmaz.");
        ShowStatus();
    }

    /// <summary>
    /// Açık insan onayıyla aktif konuşmayı sıfırlar. Yalnız "e" veya "E" onaydır; cevap modele
    /// gitmez. Harcama koruması ve sayaçlar bu işlemin dışındadır.
    /// </summary>
    private async Task ResetAsync(CancellationToken cancellationToken)
    {
        if (roles is null)
        {
            view.ShowWarning("Konuşma sıfırlama kullanılamıyor.");
            return;
        }

        view.ShowWarning("Konuşma geçmişi silinecek. Onaylıyor musunuz? (e/H)");

        if (await input.ReadAsync(cancellationToken) is not ("e" or "E"))
        {
            view.ShowInfo("Sıfırlama iptal edildi; konuşma korunur.");
            return;
        }

        try
        {
            roles.Reset();
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            view.ShowError("Konuşma sıfırlanamadı; mevcut konuşma korunur.");
            return;
        }

        _hasHistory = false;
        view.ShowInfo("Konuşma geçmişi silindi; yeni konuşma başladı.");
        ShowStatus();
    }

    /// <summary>
    /// Yapılandırma akışını çalıştırır. Akış yeni konuşma başlattıysa durum yeniden gösterilir.
    /// </summary>
    private async Task ConfigureAsync(CancellationToken cancellationToken)
    {
        if (configure is null)
        {
            view.ShowWarning("Yapılandırma kullanılamıyor.");
            return;
        }

        bool demo = budget?.Invoke() is null;

        if (await configure(cancellationToken))
        {
            // Bütçe yeni belirdiyse oturum canlıya geçmiştir.
            if (demo && budget?.Invoke() is not null)
            {
                _usage.Clear();
                await ShowBudgetAsync(cancellationToken);
            }

            _hasHistory = false;
            ShowStatus();
        }
    }

    /// <summary>Gerçek rol, sürüm, geçmiş ve bağlam durumunu görünüme verir.</summary>
    /// <summary>
    /// Canlıda bütçeyi, anahtar limitini ve hesap bakiyesini yazar; sorgu başarısız olsa da oturum sürer.
    /// DEMO'da hiçbir şey yazmaz ve sorgulamaz.
    /// </summary>
    private async Task ShowBudgetAsync(CancellationToken cancellationToken)
    {
        if (budget?.Invoke() is null)
            return;

        AccountInfo? info = null;

        try
        {
            if (account is not null)
                info = await account(cancellationToken);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Bilgi N/A gösterilir.
        }

        if (budget.Invoke() is { } now)
            view.ShowReport(Measurements.Report(now, info));
    }

    private void ShowStatus(bool compact = false)
    {
        if (roles is not null)
            view.ShowStatus(roles.Status, _includeHistory, compact);
    }

    /// <summary>
    /// Argüman yoksa bağlam durumunu gösterir; on veya off durumu değiştirir. Komut modele gitmez,
    /// geçmişi silmez; geçersiz argüman hiçbir şeyi değiştirmez.
    /// </summary>
    private void HandleContext(string argument)
    {
        bool changed = false;

        if (argument.Length > 0)
        {
            bool on = string.Equals(argument, "on", StringComparison.OrdinalIgnoreCase);

            if (!on && !string.Equals(argument, "off", StringComparison.OrdinalIgnoreCase))
            {
                view.ShowWarning(
                    $"Geçersiz seçenek: {SafeText.Clean(argument)}. Kullanım: /context, /context on, /context off. " +
                    "Durum değişmedi.");
                return;
            }

            changed = _includeHistory != on;
            _includeHistory = on;
        }

        view.ShowInfo(_includeHistory
            ? "Bağlam: AÇIK. Aktif rolün önceki konuşması modele gönderilir."
            : "Bağlam: KAPALI. Yalnız sistem talimatı ve güncel mesaj gönderilir; " +
              "bu sırada yazılanlar geçmişe eklenmez, asıl konuşma korunur.");

        if (changed)
            ShowStatus();
    }

    /// <summary>Komut listesini gösterir.</summary>
    private void ShowHelp()
    {
        foreach (SlashCommand command in SlashCommands.All)
        {
            view.ShowInfo($"{command.Name,-9} {command.Description}");
        }
    }
}
