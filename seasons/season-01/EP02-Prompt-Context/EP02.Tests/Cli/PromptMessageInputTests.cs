using EP02.Cli.Terminal;
using EP02.Tests.TestDoubles;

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
}
