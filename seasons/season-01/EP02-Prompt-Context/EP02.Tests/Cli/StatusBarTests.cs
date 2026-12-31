using System.Text.RegularExpressions;
using EP02.Cli.Adapters.Inbound;
using EP02.Cli.Terminal;
using EP02.Core.Application.Services;
using EP02.Core.Contracts;
using EP02.Core.Roles;
using EP02.Infrastructure.Adapters.Outbound.Agents;
using EP02.Infrastructure.Adapters.Outbound.ChatClients;
using EP02.Tests.TestDoubles;
using Spectre.Console;

namespace EP02.Tests.Cli;

/// <summary>
/// Giriş alanının altındaki durum çubuğunu gerçek adaptör, görünüm ve giriş sınıflarıyla doğrular.
/// </summary>
public sealed class StatusBarTests
{
    private const string Start = "DEMO - Analyst 2.0.0 - Bağlam: AÇIK\nKonuşma No: 1 - Geçmişteki mesaj sayısı: 0";

    /// <summary>Başlangıç değerleri ilk istemden önce gösterilir.</summary>
    [Fact]
    public async Task Baslangic_degerleri_gosterilir()
    {
        List<string> bars = await Bars();

        Assert.Equal([Start], bars);
    }

    /// <summary>ON mesajı sayıyı artırır; OFF mesajı korur ve çubuk yeniden yazılmaz.</summary>
    [Fact]
    public async Task Mesaj_sayisi_ve_baglam_guncellenir()
    {
        List<string> bars = await Bars("u1", "/context off", "x", "/context on", "u2");

        Assert.Equal(
            [
                "AÇIK 1 0", "AÇIK 1 2", "KAPALI 1 2", "AÇIK 1 2", "AÇIK 1 4",
            ],
            bars.Select(Values));
    }

    /// <summary>Reset numarayı artırıp sayıyı sıfırlar; iptal edilen reset değiştirmez.</summary>
    [Fact]
    public async Task Reset_ve_iptali_dogru_gosterilir()
    {
        List<string> bars = await Bars("u1", "/reset", "h", "/reset", "e");

        Assert.Equal(["AÇIK 1 0", "AÇIK 1 2", "AÇIK 2 0"], bars.Select(Values));
    }

    /// <summary>Rol değişimi rolü, sürümü ve konuşma bilgilerini günceller.</summary>
    [Fact]
    public async Task Rol_degisimi_gosterilir()
    {
        List<string> bars = await Bars("u1", "/role architect");

        Assert.StartsWith("DEMO - Architect 1.0.0 - Bağlam: AÇIK", bars[^1]);
        Assert.EndsWith("Konuşma No: 2 - Geçmişteki mesaj sayısı: 0", bars[^1]);
    }

    /// <summary>Cevapların altında durum satırı veya panel yoktur; cevap ve ölçümler korunur.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cevap_altinda_durum_yazilmaz(bool plain)
    {
        var (console, output) = TextConsole.Create(100);
        StatusBoard board = new();
        IConversationView view = plain
            ? new PlainConversationView(console, board)
            : new SpectreConversationView(console, board: board);

        await Adapter(view, new ScriptedMessageInput("u1", "/context off", "/reset", "e")).RunAsync();

        string text = output.ToString();
        Assert.Contains("Mesajınız alındı.", text);
        Assert.Contains("Girdi: N/A · Çıktı: N/A · Maliyet: N/A · Süre:", text);
        Assert.DoesNotContain("Durum: Konuşma", text);
        Assert.DoesNotContain("Konuşma No", text);
        Assert.DoesNotContain("Çalışma modu", text);
    }

    /// <summary>/clear sonrasında giriş alanı güncel durumu yeniden çizer.</summary>
    [Fact]
    public async Task Clear_sonrasi_dogru_durum_cizilir()
    {
        // Ekran temizleme ANSI destekli konsol ister.
        StringWriter output = new();
        IAnsiConsole console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.Yes,
            ColorSystem = ColorSystemSupport.NoColors,
            Out = new AnsiConsoleOutput(output),
        });
        console.Profile.Width = 100;
        StatusBoard board = new();
        ScriptedKeyInput keys = new(
            [.. Line("u1"), .. Line("/clear"), Enter()]);

        await Adapter(new SpectreConversationView(console, board: board), new PromptMessageInput(console, keys, board))
            .RunAsync();

        string afterClear = output.ToString()[output.ToString().LastIndexOf("Görünüm temizlendi", StringComparison.Ordinal)..];
        Assert.Contains("Geçmişteki mesaj sayısı: 2", afterClear);
    }

    /// <summary>Yönlendirilmiş çıktı kaçış dizisi içermez.</summary>
    [Fact]
    public async Task Yonlendirilmis_cikti_duz_metindir()
    {
        string text = await PlainRun("u1", "/context off");

        Assert.DoesNotContain("\u001b", text, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "·", text[..text.IndexOf("Mesajınızı", StringComparison.Ordinal)], StringComparison.Ordinal);
    }

    /// <summary>Geniş pencerede tam iki satır; dar pencerede hiçbir satır genişliği aşmaz, bilgi kesilmez.</summary>
    [Theory]
    [InlineData(100, 2)]
    [InlineData(56, 2)]
    [InlineData(30, 4)]
    [InlineData(10, 0)]
    public void Satirlar_genislige_sigar(int width, int expected)
    {
        StatusBoard board = new(live: true);
        board.Update(new ConversationStatus(AgentRole.Developer, "10.20.30", 1234, 5678), includeHistory: false);

        string[] rows = [.. board.Rows(width).Select(row => string.Concat(row.Select(p => p.Text)))];

        Assert.All(rows, row => Assert.InRange(row.Length, 1, width));
        Assert.Equal(
            "CANLI·Developer10.20.30·Bağlam:KAPALIKonuşmaNo:1234·Geçmiştekimesajsayısı:5678",
            string.Concat(rows).Replace(" ", string.Empty));

        if (expected > 0)
        {
            Assert.Equal(expected, rows.Length);
        }
    }

    /// <summary>İmleç, durum ve menü satırlarının tamamını aşarak giriş satırına döner.</summary>
    [Theory]
    [InlineData(100, "", 4)]
    [InlineData(30, "", 6)]
    [InlineData(100, "/", 13)]
    [InlineData(20, "/", 0)]
    public async Task Imlec_giris_satirina_doner(int width, string typed, int up)
    {
        var (console, output) = TextConsole.Create(width);
        StatusBoard board = new();
        board.Update(new ConversationStatus(AgentRole.Analyst, "2.0.0", 1, 0), includeHistory: true);
        ScriptedKeyInput keys = new([.. typed.Select(c => new ConsoleKeyInfo(c, default, false, false, false))]);

        await new PromptMessageInput(console, keys, board).ReadAsync(CancellationToken.None);

        // Son çizim: giriş satırından sonraki satır sayısı, yukarı dönüş sayısına eşit olmalıdır.
        string drawn = output.ToString();
        string shown = typed.Length == 0 ? PromptMessageInput.Placeholder : typed;
        string last = drawn[drawn.LastIndexOf($"❯ {shown}\u001b[K", StringComparison.Ordinal)..];
        Match move = Regex.Match(last, "\u001b\\[(\\d+)A");

        Assert.True(move.Success);
        Assert.Equal(last[..move.Index].Count(c => c == '\n'), int.Parse(move.Groups[1].Value));

        if (up > 0)
        {
            Assert.Equal(up, int.Parse(move.Groups[1].Value));
        }
    }

    /// <summary>Gönderimden sonra giriş alanı ve çubuk silinir.</summary>
    [Fact]
    public async Task Gonderimde_cubuk_silinir()
    {
        var (console, output) = TextConsole.Create(100);
        StatusBoard board = new();
        board.Update(new ConversationStatus(AgentRole.Analyst, "2.0.0", 1, 0), includeHistory: true);

        await new PromptMessageInput(console, new ScriptedKeyInput([.. Line("merhaba")]), board)
            .ReadAsync(CancellationToken.None);

        string afterErase = output.ToString()[output.ToString().LastIndexOf("\u001b[J", StringComparison.Ordinal)..];

        Assert.Contains("❯ merhaba", afterErase);
        Assert.DoesNotContain("Bağlam", afterErase);
    }

    /// <summary>Bağlam değeri çubuktan "bağlam konuşma-no sayı" olarak okunur.</summary>
    private static string Values(string bar)
    {
        Match match = Regex.Match(bar, "Bağlam: (\\S+)\nKonuşma No: (\\d+) - Geçmişteki mesaj sayısı: (\\d+)");
        return $"{match.Groups[1].Value} {match.Groups[2].Value} {match.Groups[3].Value}";
    }

    /// <summary>Düz terminalde yazılan durum çubuklarını sırayla döndürür.</summary>
    private static async Task<List<string>> Bars(params string[] lines) =>
    [
        .. Regex.Matches(await PlainRun(lines), "DEMO - [^\n]+\nKonuşma No: [^\n]+").Select(m => m.Value),
    ];

    /// <summary>Satırları düz giriş ve görünümle uçtan uca işler.</summary>
    private static async Task<string> PlainRun(params string[] lines)
    {
        var (console, _) = TextConsole.Create();
        StatusBoard board = new();
        StringWriter written = new();
        PlainMessageInput input = new(
            new StringReader(string.Join('\n', lines)), written, status: board);

        await Adapter(new PlainConversationView(console, board), input).RunAsync();
        return written.ToString().Replace("\r", string.Empty);
    }

    /// <summary>Sahte modelli gerçek konsol adaptörü.</summary>
    private static ConsoleConversationAdapter Adapter(IConversationView view, IMessageInput input)
    {
        RoleConversationService service = new(
            TestPrompts.Catalog, p => new MafAgentRuntime(new FakeChatClient(), p.Instructions));

        return new ConsoleConversationAdapter(service, input, view, roles: service);
    }

    /// <summary>Metni ve Enter tuşunu tuş dizisine çevirir.</summary>
    private static IEnumerable<ConsoleKeyInfo> Line(string text) =>
        text.Select(c => new ConsoleKeyInfo(c, default, false, false, false)).Append(Enter());

    /// <summary>Enter tuşu.</summary>
    private static ConsoleKeyInfo Enter() => new('\r', ConsoleKey.Enter, false, false, false);
}
