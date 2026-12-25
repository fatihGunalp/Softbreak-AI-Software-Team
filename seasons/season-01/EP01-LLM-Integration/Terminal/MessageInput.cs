using System.Text;
using Spectre.Console;
using Spectre.Console.Rendering;

/// <summary>
/// İki çizgi arasında, gerçek terminal imleciyle tek satırlık mesaj girişi ve slash menüsü.
/// Yapıştırmayla gelen satır sonu gönderim sayılmaz: gönderim için ayrı bir Enter gerekir.
/// </summary>
/// <param name="refresh">
/// Pencere genişliği değiştiyse üstteki ekranı yeniden çizip true döndürür; yazılan metin burada korunur.
/// </param>
internal sealed class MessageInput(IAnsiConsole console, string? hint = null, Func<bool>? refresh = null)
{
    public const string Placeholder = "Mesajınızı Yazın";
    public const int MaxLength = LiveCallGuard.MaxMessageRunes;

    // Sınırı aşan metin sessizce kırpılıp gönderilmesin diye girişte tutulur ve gönderimde reddedilir.
    // Bu tampon yalnız bellek güvenliği içindir ve sınırın çok üzerindedir.
    private const int BufferLimit = 25 * MaxLength;
    private static readonly TimeSpan PasteWindow = TimeSpan.FromMilliseconds(30);
    private static readonly TimeSpan ResizePoll = TimeSpan.FromMilliseconds(150);

    private readonly List<Rune> text = [];
    private int cursor;
    private int selected;
    private bool menuClosed;
    private bool drawn;
    private int drawnRule;
    private int drawnColumn;
    private int drawnWidth;

    private string Value => string.Concat(text.Select(rune => rune.ToString()));

    private IReadOnlyList<SlashCommand> Menu =>
        !menuClosed && text.Count > 0 && text[0].Value == '/' ? SlashCommands.Matching(Value) : [];

    /// <returns>Gönderilen metin veya menüden seçilen komut.</returns>
    /// <exception cref="OperationCanceledException">Kullanıcı iptali.</exception>
    public async Task<string> ReadAsync(CancellationToken cancellationToken)
    {
        text.Clear();
        cursor = selected = 0;
        menuClosed = drawn = false;
        Draw();
        while (true)
        {
            // Okumadan önce bekleyen tuş varsa yapıştırma veya önceden yazılmış girdidir.
            bool waiting = console.Input.IsKeyAvailable();
            ConsoleKeyInfo? read = await ReadKeyAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (read is not { } key)
            {
                continue;
            }

            if (key.Key == ConsoleKey.Enter || key.KeyChar is '\r' or '\n')
            {
                await Task.Delay(PasteWindow, cancellationToken);
                if (console.Input.IsKeyAvailable())
                {
                    Insert(new Rune(' ')); // Yapıştırılan satır sonu.
                }
                else if (!waiting)
                {
                    IReadOnlyList<SlashCommand> menu = Menu;
                    string result = menu.Count > 0 ? menu[selected].Name : Value;
                    Finish(result);
                    return result;
                }
            }
            else
            {
                Handle(key);
            }

            if (!console.Input.IsKeyAvailable())
            {
                Draw();
            }
        }
    }

    /// <summary>Gönderilen satırın sohbet geçmişindeki görünümü.</summary>
    public static IRenderable Echo(string message) =>
        new Text($"❯ {TerminalUi.Safe(message)}\n", new Style(TerminalUi.Primary));

    // Tuş beklerken pencere genişliği izlenir; genişlik aynı kaldıkça hiçbir şey yeniden çizilmez.
    private async Task<ConsoleKeyInfo?> ReadKeyAsync(CancellationToken cancellationToken)
    {
        Task<ConsoleKeyInfo?> pending = console.Input.ReadKeyAsync(true, cancellationToken);
        while (refresh is not null && !pending.IsCompleted)
        {
            await Task.WhenAny(pending, Task.Delay(ResizePoll, cancellationToken));
            cancellationToken.ThrowIfCancellationRequested();
            if (!pending.IsCompleted && console.Profile.Width != drawnWidth)
            {
                Draw();
            }
        }

        return await pending;
    }

    private void Handle(ConsoleKeyInfo key)
    {
        IReadOnlyList<SlashCommand> menu = Menu;
        switch (key.Key)
        {
            case ConsoleKey.UpArrow when menu.Count > 0:
                selected = (selected + menu.Count - 1) % menu.Count;
                break;
            case ConsoleKey.DownArrow when menu.Count > 0:
                selected = (selected + 1) % menu.Count;
                break;
            case ConsoleKey.Tab when menu.Count > 0:
                Replace(menu[selected].Name);
                break;
            case ConsoleKey.Escape:
                menuClosed = true;
                break;
            case ConsoleKey.LeftArrow:
                cursor = Math.Max(0, cursor - 1);
                break;
            case ConsoleKey.RightArrow:
                cursor = Math.Min(text.Count, cursor + 1);
                break;
            case ConsoleKey.Home:
                cursor = 0;
                break;
            case ConsoleKey.End:
                cursor = text.Count;
                break;
            case ConsoleKey.Backspace when cursor > 0:
                text.RemoveAt(--cursor);
                Changed();
                break;
            case ConsoleKey.Delete when cursor < text.Count:
                text.RemoveAt(cursor);
                Changed();
                break;
            default:
                Type(key.KeyChar);
                break;
        }
    }

    private char highSurrogate;

    private void Type(char character)
    {
        if (char.IsHighSurrogate(character))
        {
            highSurrogate = character;
        }
        else if (char.IsLowSurrogate(character))
        {
            if (highSurrogate != 0)
            {
                Insert(new Rune(highSurrogate, character));
                highSurrogate = '\0';
            }
        }
        else if (character == '\t')
        {
            Insert(new Rune(' '));
        }
        else if (!char.IsControl(character)
            && char.GetUnicodeCategory(character) != System.Globalization.UnicodeCategory.Format)
        {
            Insert(new Rune(character));
        }
    }

    private void Insert(Rune rune)
    {
        if (text.Count < BufferLimit)
        {
            text.Insert(cursor++, rune);
            Changed();
        }
    }

    private void Replace(string value)
    {
        text.Clear();
        text.AddRange(value.EnumerateRunes());
        cursor = text.Count;
        Changed();
    }

    private void Changed()
    {
        menuClosed = false;
        selected = 0;
    }

    private static int Cells(Rune rune) => new Segment(rune.ToString()).CellCount();

    private void Draw()
    {
        if (refresh?.Invoke() == true)
        {
            drawn = false; // Ekran temizlendi; silinecek eski giriş alanı yok.
        }

        drawnWidth = console.Profile.Width;
        int width = Math.Max(10, console.Profile.Width - 1);
        int room = width - 3; // "❯ " ve imleç için bir hücre.

        // İmleç görünür kalacak şekilde satır yatay kaydırılır.
        int start = cursor;
        int before = 0;
        while (start > 0 && before + Cells(text[start - 1]) <= room)
        {
            before += Cells(text[--start]);
        }

        var visible = new StringBuilder();
        for (int i = start, used = 0; i < text.Count && used + Cells(text[i]) <= room; used += Cells(text[i++]))
        {
            visible.Append(text[i].ToString());
        }

        Erase();
        var line = new Style(TerminalUi.Muted);
        console.Write(new Text(new string('─', width) + "\n", line));
        console.Write(new Text("❯ ", new Style(TerminalUi.Success)));
        console.Write(text.Count == 0 ? new Text(Placeholder, line) : new Text(visible.ToString(), new Style(TerminalUi.Value)));
        console.Write(new Text("\n" + new string('─', width) + "\n", line));

        IReadOnlyList<SlashCommand> menu = Menu;
        for (int i = 0; i < menu.Count; i++)
        {
            console.Write(new Text(
                $"{(i == selected ? "❯ " : "  ")}{menu[i].Name,-9} {menu[i].Description}\n",
                new Style(i == selected ? TerminalUi.Primary : TerminalUi.Value)).Overflow(Overflow.Ellipsis));
        }

        if (menu.Count > 0)
        {
            console.Write(new Text("↑ ↓ Seç · Enter Çalıştır · Esc Kapat\n", line).Overflow(Overflow.Ellipsis));
        }

        else if (hint is not null)
        {
            console.Write(new Text(hint + "\n", line).Overflow(Overflow.Ellipsis));
        }

        // Gerçek imleç giriş satırına geri taşınır.
        int up = menu.Count > 0 ? menu.Count + 3 : hint is not null ? 3 : 2;
        (drawnRule, drawnColumn) = (width, 2 + before);
        Ansi($"\u001b[{up}A\r\u001b[{2 + before}C");
        drawn = true;
    }

    // İmleç giriş satırındadır: üst çizgiye çıkıp aşağıdaki her şey silinir.
    private void Erase()
    {
        if (drawn)
        {
            // Pencere daraldıysa terminal üst çizgiyi birkaç satıra bölmüş olabilir.
            int now = Math.Max(1, console.Profile.Width);
            int up = (drawnRule + now - 1) / now + drawnColumn / now;
            Ansi($"\u001b[{up}A\r\u001b[J");
        }
    }

    private void Finish(string result)
    {
        Erase();
        drawn = false;
        if (!string.IsNullOrWhiteSpace(result))
        {
            console.Write(Echo(result));
        }
    }

    private void Ansi(string sequence) => console.Profile.Out.Writer.Write(sequence);
}
