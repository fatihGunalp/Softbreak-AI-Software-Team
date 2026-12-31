using EP02.Core.Contracts;
using EP02.Core.Roles;
using EP02.Cli.Terminal;
using EP02.Tests.TestDoubles;
using Spectre.Console;

namespace EP02.Tests.Cli;

/// <summary>
/// Mesaj giriş alanının tuş davranışlarını doğrular.
/// </summary>
public sealed class PromptMessageInputTests
{
    /// <summary>
    /// Yazılan Türkçe metin, silme tuşu uygulanmış hâliyle döner.
    /// </summary>
    [Fact]
    public async Task Yazilan_metin_doner()
    {
        string? result = await Read([.. Typed("çığx"), Key(ConsoleKey.Backspace), Key(ConsoleKey.Enter, '\r')]);

        Assert.Equal("çığ", result);
    }

    /// <summary>
    /// Menüde ok tuşuyla seçilen komut Enter ile döner.
    /// </summary>
    [Fact]
    public async Task Menuden_secilen_komut_doner()
    {
        string? result = await Read([.. Typed("/"), Key(ConsoleKey.DownArrow), Key(ConsoleKey.Enter, '\r')]);

        Assert.Equal("/clear", result);
    }

    /// <summary>
    /// Esc menüyü kapatır; Enter yazılan metni döndürür.
    /// </summary>
    [Fact]
    public async Task Esc_menuyu_kapatir()
    {
        string? result = await Read([.. Typed("/"), Key(ConsoleKey.Escape), Key(ConsoleKey.Enter, '\r')]);

        Assert.Equal("/", result);
    }

    /// <summary>
    /// Girdi biterse null döner.
    /// </summary>
    [Fact]
    public async Task Girdi_biterse_null_doner() => Assert.Null(await Read([]));

    /// <summary>
    /// Yeniden çizimde alan önce silinmez; silme titremeye yol açar.
    /// </summary>
    [Fact]
    public async Task Yeniden_cizimde_alan_once_silinmez()
    {
        (IAnsiConsole console, StringWriter output) = TextConsole.Create();
        ScriptedKeyInput keys = new([.. Typed("/ab"), Key(ConsoleKey.Backspace), Key(ConsoleKey.Enter, '\r')]);

        await new PromptMessageInput(console, keys).ReadAsync(CancellationToken.None);

        Assert.DoesNotMatch("\u001b\\[J[^\u001b]*─", output.ToString());
    }

    /// <summary>
    /// Pencere sürüklenirken alan her adımda çizilmez; genişlik durulunca çizilir ve yazılan metin korunur.
    /// </summary>
    [Fact]
    public async Task Surukleme_bitince_yeniden_cizilir()
    {
        (IAnsiConsole console, StringWriter output) = TextConsole.Create(100);
        WaitingKeyInput keys = new([.. Typed("merhaba")]);
        Task<string?> reading = new PromptMessageInput(console, keys).ReadAsync(CancellationToken.None);
        int before = Draws(output);

        for (int width = 99; width >= 60; width--)
        {
            console.Profile.Width = width;
            await Task.Delay(15);
        }

        await Task.Delay(700);
        int redraws = Draws(output) - before;
        keys.Press(Key(ConsoleKey.Enter, '\r'));

        // Yük altında bir ara okuma aynı genişliği görebilir; her okumada çizim ise en az dört olur.
        Assert.InRange(redraws, 1, 2);
        Assert.Equal("merhaba", await reading);
    }

    /// <summary>
    /// Seçim alanında "?" ve ipucu görünür; mesaj işareti ve yer tutucusu görünmez.
    /// </summary>
    [Fact]
    public async Task Secim_alani_ipucunu_gosterir()
    {
        (IAnsiConsole console, StringWriter output) = TextConsole.Create(100);
        ScriptedKeyInput keys = new(Key(ConsoleKey.Enter, '\r'));

        await new PromptMessageInput(console, keys).ReadChoiceAsync("e: evet", CancellationToken.None);

        Assert.Contains("? ", output.ToString());
        Assert.Contains("e: evet", output.ToString());
        Assert.DoesNotContain("❯", output.ToString());
        Assert.DoesNotContain(PromptMessageInput.Placeholder, output.ToString());
    }

    /// <summary>
    /// Seçim alanında "/" komut menüsü açmaz; yazılan metin olduğu gibi döner.
    /// </summary>
    [Fact]
    public async Task Secim_alaninda_komut_menusu_acilmaz()
    {
        (IAnsiConsole console, StringWriter output) = TextConsole.Create(100);
        ScriptedKeyInput keys = new([.. Typed("/c"), Key(ConsoleKey.Enter, '\r')]);

        string? result = await new PromptMessageInput(console, keys)
            .ReadChoiceAsync("e: evet", CancellationToken.None);

        Assert.Equal("/c", result);
        Assert.DoesNotContain("Esc Kapat", output.ToString());
    }

    /// <summary>
    /// Seçimden sonraki okuma yeniden mesaj alanıdır ve komut menüsü çalışır.
    /// </summary>
    [Fact]
    public async Task Secimden_sonra_mesaj_alani_geri_gelir()
    {
        (IAnsiConsole console, StringWriter output) = TextConsole.Create(100);
        ScriptedKeyInput keys = new(
            [Key(ConsoleKey.Enter, '\r'), .. Typed("/"), Key(ConsoleKey.DownArrow), Key(ConsoleKey.Enter, '\r')]);
        PromptMessageInput input = new(console, keys);
        await input.ReadChoiceAsync("e: evet", CancellationToken.None);
        int choice = output.ToString().Length;

        string? result = await input.ReadAsync(CancellationToken.None);

        Assert.Equal("/clear", result);
        Assert.Contains(PromptMessageInput.Placeholder, output.ToString()[choice..]);
    }

    /// <summary>
    /// Dar pencerede ipucu tek satıra sığacak şekilde kısaltılır; imleç hesabı bozulmaz.
    /// </summary>
    [Fact]
    public async Task Dar_pencerede_ipucu_kisaltilir()
    {
        (IAnsiConsole console, StringWriter output) = TextConsole.Create(20);
        ScriptedKeyInput keys = new(Key(ConsoleKey.Enter, '\r'));

        await new PromptMessageInput(console, keys)
            .ReadChoiceAsync("Model adından bir parça · boş Enter: vazgeç", CancellationToken.None);

        Assert.Contains("Model adından b…", output.ToString());
        Assert.DoesNotContain("vazgeç", output.ToString());
    }

    /// <summary>
    /// Gizli girişte karakterler "•" görünür; değer döner ama ekrana ve sohbete yazılmaz.
    /// </summary>
    [Fact]
    public async Task Gizli_giris_maskelenir_ve_yankilanmaz()
    {
        (IAnsiConsole console, StringWriter output) = TextConsole.Create(100);
        ScriptedKeyInput keys = new([.. Typed("/QZX9"), Key(ConsoleKey.Enter, '\r')]);

        string? result = await new PromptMessageInput(console, keys)
            .ReadSecretAsync("API anahtarı", CancellationToken.None);

        Assert.Equal("/QZX9", result);
        Assert.Contains("•••••", output.ToString());
        Assert.DoesNotContain("QZX", output.ToString());
        Assert.DoesNotContain("Esc Kapat", output.ToString());
    }

    /// <summary>
    /// Gizli girişte Esc yazılanı bırakır ve null döner.
    /// </summary>
    [Fact]
    public async Task Gizli_giriste_esc_vazgecer()
    {
        (IAnsiConsole console, StringWriter output) = TextConsole.Create(100);
        ScriptedKeyInput keys = new(
            [.. Typed("QZX9"), Key(ConsoleKey.Escape), Key(ConsoleKey.Enter, '\r')]);

        Assert.Null(await new PromptMessageInput(console, keys)
            .ReadSecretAsync("API anahtarı", CancellationToken.None));
        Assert.DoesNotContain("QZX", output.ToString());
    }

    /// <summary>
    /// Gizli girişten sonraki mesaj yeniden açık görünür ve sohbete yazılır.
    /// </summary>
    [Fact]
    public async Task Gizli_giristen_sonra_mesaj_acik_gorunur()
    {
        (IAnsiConsole console, StringWriter output) = TextConsole.Create(100);
        ScriptedKeyInput keys = new(
            [.. Typed("QZX9"), Key(ConsoleKey.Enter, '\r'), .. Typed("merhaba"), Key(ConsoleKey.Enter, '\r')]);
        PromptMessageInput input = new(console, keys);
        await input.ReadSecretAsync("API anahtarı", CancellationToken.None);

        Assert.Equal("merhaba", await input.ReadAsync(CancellationToken.None));
        Assert.Contains("❯ merhaba", output.ToString());
    }

    /// <summary>
    /// Durum çubuğu ve cevap başlığı oturum içinde CANLI'ya geçer.
    /// </summary>
    [Fact]
    public void Mod_etiketleri_canliya_gecer()
    {
        (IAnsiConsole console, StringWriter output) = TextConsole.Create(100);
        StatusBoard board = new();
        board.Update(new ConversationStatus(AgentRole.Analyst, "2.0.0", 1, 0), includeHistory: true);
        SpectreConversationView view = new(console, board: board);

        board.Live = true;
        view.Live = true;
        view.ShowAnswer("cevap");

        Assert.Contains("CANLI", board.PlainLines()[0]);
        Assert.Contains("AI [CANLI]", output.ToString());
    }

    /// <summary>
    /// Giriş alanının kaç kez çizildiğini sayar.
    /// </summary>
    private static int Draws(StringWriter output) => output.ToString().Split("\u001b[?25l").Length - 1;

    /// <summary>
    /// Giriş alanını verilen tuşlarla çalıştırır.
    /// </summary>
    private static Task<string?> Read(ConsoleKeyInfo[] keys) =>
        new PromptMessageInput(TextConsole.Create().Console, new ScriptedKeyInput(keys))
            .ReadAsync(CancellationToken.None);

    /// <summary>
    /// Metni tuş dizisine çevirir.
    /// </summary>
    private static IEnumerable<ConsoleKeyInfo> Typed(string text) =>
        text.Select(c => Key(default, c));

    /// <summary>
    /// Tek bir tuş basışı oluşturur.
    /// </summary>
    private static ConsoleKeyInfo Key(ConsoleKey key, char character = '\0') =>
        new(character, key, shift: false, alt: false, control: false);

    /// <summary>
    /// Verilen tuşlardan sonra, sıradaki tuşa basılana kadar bekleyen sahte klavye.
    /// </summary>
    private sealed class WaitingKeyInput(ConsoleKeyInfo[] typed) : IAnsiConsoleInput
    {
        private readonly Queue<ConsoleKeyInfo> _typed = new(typed);
        private readonly TaskCompletionSource<ConsoleKeyInfo?> _next = new();

        /// <summary>Bekleyen tuşu verir.</summary>
        public void Press(ConsoleKeyInfo key) => _next.SetResult(key);

        /// <summary>Elle yazımda okumadan önce bekleyen tuş yoktur.</summary>
        public bool IsKeyAvailable() => false;

        /// <summary>Kullanılmaz; giriş alanı eşzamansız okur.</summary>
        public ConsoleKeyInfo? ReadKey(bool intercept) => throw new NotSupportedException();

        /// <summary>Yazılmış tuşları, bitince basılacak tuşu bekleyen görevi döndürür.</summary>
        public Task<ConsoleKeyInfo?> ReadKeyAsync(bool intercept, CancellationToken cancellationToken) =>
            _typed.TryDequeue(out ConsoleKeyInfo key) ? Task.FromResult<ConsoleKeyInfo?>(key) : _next.Task;
    }
}
