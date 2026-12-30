using System.Text;
using System.Text.Json;
using EP02.Cli.Adapters.Inbound;
using EP02.Cli.Terminal;
using EP02.Core.Application.Services;
using EP02.Core.Contracts;
using EP02.Core.Ports.Outbound;
using EP02.Core.Prompts;
using EP02.Core.Roles;
using EP02.Infrastructure.Adapters.Outbound.Agents;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;
using EP02.Tests.TestDoubles;
using Microsoft.Extensions.AI;

namespace EP02.Tests.Cli;

/// <summary>
/// /reset onayını ve durum göstergelerini kaydedici sahte istemciyle; güvenlik ve sayaç
/// davranışını korumalı sahte HTTP ağıyla doğrular.
/// </summary>
public sealed class SessionCommandTests : IDisposable
{
    private readonly RecordingChatClient _client = new();
    private readonly RecordingHttpHandler _network = new();
    private readonly RecordingConversationView _view = new();
    private HttpClient? _http;

    /// <summary>Sahte ağ istemcisini kapatır.</summary>
    public void Dispose() => _http?.Dispose();

    /// <summary>/reset argüman almaz; yardımda listelenir.</summary>
    [Theory]
    [InlineData("/reset", InputKind.Reset)]
    [InlineData("  /RESET ", InputKind.Reset)]
    [InlineData("/reset e", InputKind.Unknown)]
    [InlineData("/resett", InputKind.Unknown)]
    [InlineData("reset", InputKind.Message)]
    public void Reset_komutu_taninir(string line, InputKind kind) =>
        Assert.Equal(kind, SlashCommands.Classify(line));

    /// <summary>Yardım /reset komutunu gösterir.</summary>
    [Fact]
    public async Task Yardim_reset_komutunu_listeler()
    {
        await Run("/help");

        Assert.Contains(_view.Infos, i => i.StartsWith("/reset", StringComparison.Ordinal));
    }

    /// <summary>Başlangıç: Analyst 2.0.0, konuşma 1, geçmiş 0, bağlam açık.</summary>
    [Fact]
    public async Task Baslangic_durumu_dogrudur()
    {
        await Run();

        var (status, includeHistory, compact) = Assert.Single(_view.Statuses);
        Assert.Equal(new ConversationStatus(AgentRole.Analyst, "2.0.0", 1, 0), status);
        Assert.True(includeHistory);
        Assert.False(compact);
    }

    /// <summary>Onaylanan reset eski geçmişi göndermez; numara artar, sayı sıfırlanır.</summary>
    [Theory]
    [InlineData("e")]
    [InlineData("E")]
    public async Task Onaylanan_reset_gecmisi_siler(string answer)
    {
        await Run("u1", "/reset", answer, "u2");

        Assert.Equal(["user:u2"], Sent(1));
        Assert.Equal(2, _client.Calls.Count);
        Assert.Contains("Konuşma geçmişi silinecek. Onaylıyor musunuz? (e/H)", _view.Warnings);
        Assert.Equal([(1, 0), (1, 2), (2, 0), (2, 2)], Numbers());
    }

    /// <summary>Negatif ve sınır: başka her cevap iptaldir; cevap modele gitmez.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("h")]
    [InlineData("H")]
    [InlineData("evet")]
    [InlineData(" e")]
    [InlineData("e ")]
    [InlineData("ee")]
    [InlineData("y")]
    [InlineData("/exit")]
    [InlineData("/reset")]
    public async Task Onaylanmayan_reset_gecmisi_korur(string answer)
    {
        await Run("u1", "/reset", answer, "u2");

        Assert.Equal(["user:u1", "assistant:cevap", "user:u2"], Sent(1));
        Assert.Equal(2, _client.Calls.Count);
        Assert.Contains(_view.Infos, i => i.StartsWith("Sıfırlama iptal edildi", StringComparison.Ordinal));
        Assert.Equal([(1, 0), (1, 2), (1, 4)], Numbers());
    }

    /// <summary>Sınır: onay beklerken girdi biterse hiçbir şey silinmez.</summary>
    [Fact]
    public async Task Girdi_biterse_reset_yapilmaz()
    {
        await Run("u1", "/reset");

        Assert.Equal([(1, 0), (1, 2)], Numbers());
    }

    /// <summary>Art arda reset güvenlidir ve model çağrısı oluşturmaz.</summary>
    [Fact]
    public async Task Art_arda_reset_guvenlidir()
    {
        await Run("/reset", "e", "/reset", "e", "/reset", "e");

        Assert.Empty(_client.Calls);
        Assert.Equal([(1, 0), (2, 0), (3, 0), (4, 0)], Numbers());
    }

    /// <summary>Reset aktif rolü, promptu ve bağlam tercihini korur.</summary>
    [Fact]
    public async Task Reset_rol_prompt_ve_tercihi_korur()
    {
        await Run("/role architect", "u1", "/context off", "/reset", "e", "x", "/context on", "u2");

        Assert.Equal(["user:x"], Sent(1));
        Assert.Equal(["user:u2"], Sent(2));
        Assert.All(_client.Instructions,
            i => Assert.Equal(TestPrompts.Catalog.For(AgentRole.Architect).Instructions, i));
        var (status, includeHistory, _) = _view.Statuses[^3];
        Assert.Equal(new ConversationStatus(AgentRole.Architect, "1.0.0", 3, 0), status);
        Assert.False(includeHistory);
    }

    /// <summary>OFF turları sayıyı değiştirmez; ON, OFF, ON geçişleri tutarlıdır.</summary>
    [Fact]
    public async Task Off_turlari_mesaj_sayisini_degistirmez()
    {
        await Run("u1", "/context off", "x", "y", "/context on", "u2");

        Assert.Equal([0, 2, 2, 2, 4], _view.Statuses.Select(s => s.Status.HistoryMessages!.Value));
        Assert.All(_view.Statuses, s => Assert.Equal(1, s.Status.Number));
    }

    /// <summary>Gösterilen sayı modele sonraki turda giden geçmişle aynıdır; talimat sayılmaz.</summary>
    [Fact]
    public async Task Sayi_gonderilen_gecmisle_tutarlidir()
    {
        await Run("u1", "u2", "u3", "u4");

        int[] shown = [.. _view.Statuses.Select(s => s.Status.HistoryMessages!.Value)];

        for (int i = 0; i < _client.Calls.Count; i++)
        {
            Assert.Equal(_client.Calls[i].Count - 1, shown[i]);
            Assert.DoesNotContain(_client.Calls[i], m => m.Role == ChatRole.System);
        }
    }

    /// <summary>/clear ve diğer komutlar numarayı ve sayıyı değiştirmez, geçmişi silmez.</summary>
    [Fact]
    public async Task Clear_ve_komutlar_durumu_degistirmez()
    {
        await Run("u1", "/clear", "/usage", "/help", "/role", "/role analyst", "/context", "/context on",
            "/bilinmeyen", "u2");

        Assert.Equal(["user:u1", "assistant:cevap", "user:u2"], Sent(1));
        Assert.Equal(1, _view.Clears);
        Assert.Equal([(1, 0), (1, 2), (1, 2), (1, 4)], Numbers());
    }

    /// <summary>Rol değişimi numarayı artırır ve sayıyı sıfırlar; aynı rol değiştirmez.</summary>
    [Fact]
    public async Task Rol_degisimi_numarayi_artirir()
    {
        await Run("u1", "/role developer", "/role developer");

        Assert.Equal([(1, 0), (1, 2), (2, 0)], Numbers());
        Assert.Equal("1.0.0", _view.Statuses[^1].Status.PromptVersion);
    }

    /// <summary>Model hatası veya iptali numarayı ve sayıyı değiştirmez.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Basarisiz_tur_durumu_degistirmez(bool cancel)
    {
        RoleConversationService service = Service(_client);
        await service.SendAsync(new AgentRequest("u1"));
        ConversationStatus before = service.Status;
        _client.Respond = () => throw (cancel ? new OperationCanceledException() : new InvalidOperationException());

        Assert.NotNull(await Record.ExceptionAsync(() => service.SendAsync(new AgentRequest("u2"))));

        Assert.Equal(before, service.Status);
        Assert.Equal(2, before.HistoryMessages);
    }

    /// <summary>Yeni ajan kurulamazsa eski konuşma, numara ve sayı korunur.</summary>
    [Fact]
    public async Task Kurulum_hatasinda_eski_konusma_korunur()
    {
        int created = 0;
        RoleConversationService service = new(TestPrompts.Catalog, p => ++created == 1
            ? new MafAgentRuntime(_client, p.Instructions)
            : throw new InvalidOperationException("gizli ayrinti"));

        await Run(service, "u1", "/reset", "e", "u2");

        Assert.Equal(["user:u1", "assistant:cevap", "user:u2"], Sent(1));
        string error = Assert.Single(_view.Errors);
        Assert.Contains("sıfırlanamadı", error);
        Assert.DoesNotContain("gizli", error);
        Assert.Equal([(1, 0), (1, 2), (1, 4)], Numbers());
    }

    /// <summary>Model cevabındaki /reset komut olarak çalışmaz.</summary>
    [Fact]
    public async Task Model_cevabindaki_reset_calismaz()
    {
        _client.Respond = () => new ChatResponse(new ChatMessage(ChatRole.Assistant, "/reset"));

        await Run("u1", "e", "u2");

        Assert.Equal(["user:u1", "assistant:/reset", "user:e", "assistant:/reset", "user:u2"], Sent(2));
        Assert.DoesNotContain(_view.Warnings, w => w.Contains("silinecek"));
    }

    /// <summary>Reset çağrı sınırını açmaz; sayaçlar ve kullanım özeti korunur.</summary>
    [Fact]
    public async Task Reset_cagri_sinirini_ve_sayaclari_sifirlamaz()
    {
        ExecutionGuard guard = new(TestApprovals.P07);

        await RunGuarded(guard, maxCalls: 1, budget: 1m, "u1", "/usage", "/reset", "e", "/usage", "u2");

        Assert.Single(_network.Requests);
        Assert.Equal(1, guard.Calls);
        Assert.Equal(0.000123m, guard.SpentUsd);
        Assert.Contains("Çağrı sayısı sınırına", Assert.Single(_view.Errors));
        string[] usage = [.. _view.Infos.Where(i => i.Contains("oken") || i.Contains('$'))];
        Assert.Equal(usage[..(usage.Length / 2)], usage[(usage.Length / 2)..]);
    }

    /// <summary>Reset bütçe sınırını açmaz.</summary>
    [Fact]
    public async Task Reset_butceyi_sifirlamaz()
    {
        ExecutionGuard guard = new(TestApprovals.P07);

        // İlk istek sığar; harcama işlendikten sonra aynı büyüklükteki istek sığmaz.
        decimal first = (Estimate("u1") * 0.000001m) + (100 * 0.000002m);

        await RunGuarded(guard, maxCalls: 10, budget: first, "u1", "/reset", "e", "u1");

        Assert.Single(_network.Requests);
        Assert.Equal(0.000123m, guard.SpentUsd);
        Assert.Contains("İstek gönderilmedi", Assert.Single(_view.Errors));
    }

    /// <summary>Maliyeti bilinmeyen istekten sonraki blok reset ile kalkmaz.</summary>
    [Fact]
    public async Task Reset_maliyet_blogunu_kaldirmaz()
    {
        ExecutionGuard guard = new(TestApprovals.P07);
        _network.Response = RecordingHttpHandler.Success.Replace(",\"cost\":0.000123", "");

        await RunGuarded(guard, maxCalls: 10, budget: 1m, "u1", "/reset", "e", "u2");

        Assert.True(guard.IsBlocked);
        Assert.Single(_network.Requests);
        Assert.Contains("maliyeti bilinmiyor", _view.Errors[^1]);
    }

    /// <summary>P07 kaydı yoksa reset sonrasında da istek gitmez.</summary>
    [Fact]
    public async Task Reset_P07_kapisini_acmaz()
    {
        ExecutionGuard guard = new(null);

        await RunGuarded(guard, maxCalls: 10, budget: 1m, "u1", "/reset", "e", "u2");

        Assert.Empty(_network.Requests);
        Assert.All(_view.Errors, e => Assert.Contains("P07", e));
        Assert.Equal(2, _view.Errors.Count);
        Assert.Equal(0, guard.Calls);
    }

    /// <summary>Korumalı zincirde reset sonrası HTTP gövdesi eski geçmişi taşımaz.</summary>
    [Fact]
    public async Task Reset_sonrasi_http_govdesi_temizdir()
    {
        ExecutionGuard guard = new(TestApprovals.P07);

        await RunGuarded(guard, maxCalls: 10, budget: 1m, "gizli-bilgi", "/reset", "e", "u2");

        using JsonDocument body = JsonDocument.Parse(_network.Requests[1].Body);
        Assert.Equal(2, body.RootElement.GetProperty("messages").GetArrayLength());
        Assert.DoesNotContain("gizli-bilgi", _network.Requests[1].Body);
    }

    /// <summary>Durum çubuğu gerçek değerleri iki giriş türünde de gösterir.</summary>
    [Theory]
    [InlineData(true, false, "DEMO", "AÇIK")]
    [InlineData(true, true, "CANLI", "KAPALI")]
    [InlineData(false, false, "DEMO", "KAPALI")]
    [InlineData(false, true, "CANLI", "AÇIK")]
    public async Task Panel_gercek_durumu_yazar(bool plain, bool live, string mode, string context)
    {
        StatusBoard board = new(live);
        board.Update(new ConversationStatus(AgentRole.Developer, "9.9.9", 7, 12), context == "AÇIK");

        string text = await Draw(plain, board, width: 80);
        string dot = plain ? "-" : "·";

        Assert.Contains($"{mode} {dot} Developer 9.9.9 {dot} Bağlam: {context}", text);
        Assert.Contains($"Konuşma No: 7 {dot} Geçmişteki mesaj sayısı: 12", text);
    }

    /// <summary>Sınır: bilinmeyen sayı tahmin edilmez; dar pencerede çizim hata vermez.</summary>
    [Theory]
    [InlineData(100)]
    [InlineData(20)]
    public async Task Bilinmeyen_sayi_tahmin_edilmez(int width)
    {
        StatusBoard board = new();
        board.Update(new ConversationStatus(AgentRole.Analyst, "2.0.0", 1, null), includeHistory: true);

        Assert.Contains("bilinmiyor", await Draw(plain: false, board, width));
    }

    /// <summary>Başlık mod bilgisini tekrar etmez; mod yalnız panelde yazar.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Mod_yalniz_panelde_yazar(bool plain)
    {
        var (console, output) = TextConsole.Create();

        TitleScreen.Show(console, plain);

        Assert.DoesNotContain("DEMO", output.ToString());
        Assert.Contains("Prompt & Context", output.ToString());
    }

    /// <summary>Durum çubuğunu gerçek giriş sınıfıyla çizip çıktıyı döndürür.</summary>
    private static async Task<string> Draw(bool plain, StatusBoard board, int width)
    {
        if (plain)
        {
            StringWriter written = new();
            await new PlainMessageInput(new StringReader("x"), written, status: board)
                .ReadAsync(CancellationToken.None);
            return written.ToString();
        }

        var (console, output) = TextConsole.Create(width);
        ScriptedKeyInput keys = new(new ConsoleKeyInfo('\r', ConsoleKey.Enter, false, false, false));
        await new PromptMessageInput(console, keys, board).ReadAsync(CancellationToken.None);
        return output.ToString();
    }

    /// <summary>Kaydedilen panellerin konuşma numarası ve mesaj sayısı.</summary>
    private List<(int, int)> Numbers() =>
        [.. _view.Statuses.Select(s => (s.Status.Number, s.Status.HistoryMessages!.Value))];

    /// <summary>Sahte modele giden mesajlar.</summary>
    private string[] Sent(int call) => [.. _client.Calls[call].Select(m => $"{m.Role.Value}:{m.Text}")];

    /// <summary>Verilen istemciyle rol servisi kurar.</summary>
    private static RoleConversationService Service(IChatClient client) =>
        new(TestPrompts.Catalog, p => new MafAgentRuntime(client, p.Instructions));

    /// <summary>Satırları kaydedici istemciyle işler.</summary>
    private Task Run(params string[] lines) => Run(Service(_client), lines);

    /// <summary>Satırları gerçek konsol adaptörüyle işler.</summary>
    private Task Run(RoleConversationService service, params string[] lines) =>
        new ConsoleConversationAdapter(service, new ScriptedMessageInput(lines), _view, roles: service)
            .RunAsync();

    /// <summary>Satırları korumalı istemci ve sahte ağla işler.</summary>
    private Task RunGuarded(ExecutionGuard guard, int maxCalls, decimal budget, params string[] lines)
    {
        LivePlan plan = new(
            new OpenRouterOptions(
                "m/x", "saglayici/turbo", "fp8", OutputLimitParameter.MaxTokens, 100, ReasoningMode.Disabled),
            new ExecutionPolicy(
                maxCalls, budget, 100_000, 200_000, 0.000001m, 0.000002m, TimeSpan.FromSeconds(5)));
        guard.Approve(plan.Options, plan.Policy);
        (var client, _http) = LiveChatClientFactory.Create(guard, plan, "anahtar", _network);

        return Run(Service(client), lines);
    }

    /// <summary>Korumanın girdi tahmini.</summary>
    private static int Estimate(string message) =>
        Encoding.UTF8.GetByteCount(TestPrompts.Catalog.For(AgentRole.Analyst).Instructions) +
        Encoding.UTF8.GetByteCount(message) + 32;
}
