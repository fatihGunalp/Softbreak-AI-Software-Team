using System.Text;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace EP02.Cli.Terminal;

/// <summary>
/// İki çizgi arasında mesaj girişini okur ve çizer.
/// Yapıştırmayla gelen satır sonu gönderim sayılmaz.
/// </summary>
public sealed class PromptMessageInput(IAnsiConsole console, IAnsiConsoleInput input) : IMessageInput
{
    public const string Placeholder = "Mesajınızı Yazın";

    private static readonly TimeSpan PasteWindow = TimeSpan.FromMilliseconds(30);
    private static readonly TimeSpan ResizePoll = TimeSpan.FromMilliseconds(150);

    private LineEditor _editor = new();
    private bool _drawn;
    private int _drawnRule;
    private int _drawnColumn;
    private int _drawnWidth;

    /// <summary>Enter'a basılana kadar tuşları okur; metni veya seçilen komutu döndürür.</summary>
    public async Task<string?> ReadAsync(CancellationToken cancellationToken)
    {
        _editor = new LineEditor();
        _drawn = false;
        Draw();

        try
        {
            return await ReadLineAsync(cancellationToken);
        }
        finally
        {
            Erase();
            _drawn = false;
        }
    }

    /// <summary>Tuşları gönderime veya girdi sonuna kadar işler.</summary>
    private async Task<string?> ReadLineAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            // Okumadan önce bekleyen tuş varsa yapıştırma veya önceden yazılmış girdidir.
            bool waiting = input.IsKeyAvailable();
            ConsoleKeyInfo? read = await ReadKeyAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            if (read is not { } key)
            {
                return null;
            }

            if (key.Key == ConsoleKey.Enter || key.KeyChar is '\r' or '\n')
            {
                await Task.Delay(PasteWindow, cancellationToken);

                if (input.IsKeyAvailable())
                {
                    _editor.Insert(new Rune(' '));
                }
                else if (!waiting)
                {
                    string result = _editor.Submission;
                    Finish(result);
                    return result;
                }
            }
            else
            {
                _editor.Handle(key);
            }

            if (!input.IsKeyAvailable())
            {
                Draw();
            }
        }
    }

    /// <summary>Tuş beklerken pencere genişliği değişirse giriş alanını yeniden çizer.</summary>
    private async Task<ConsoleKeyInfo?> ReadKeyAsync(CancellationToken cancellationToken)
    {
        Task<ConsoleKeyInfo?> pending = input.ReadKeyAsync(true, cancellationToken);

        while (!pending.IsCompleted)
        {
            await Task.WhenAny(pending, Task.Delay(ResizePoll, cancellationToken));
            cancellationToken.ThrowIfCancellationRequested();

            if (!pending.IsCompleted && console.Profile.Width != _drawnWidth)
            {
                Draw();
            }
        }

        return await pending;
    }

    /// <summary>Karakterin terminalde kapladığı sütun sayısı.</summary>
    private static int Cells(Rune rune) => new Segment(rune.ToString()).CellCount();

    /// <summary>Giriş alanını ve açıksa menüyü çizer, imleci yerine koyar.</summary>
    private void Draw()
    {
        _drawnWidth = console.Profile.Width;
        int width = Math.Max(10, console.Profile.Width - 1);
        int room = width - 3;
        IReadOnlyList<Rune> text = _editor.Text;

        // İmleç görünür kalacak şekilde satır yatay kaydırılır.
        int start = _editor.Cursor;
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
        var muted = new Style(TerminalTheme.Muted);
        console.Write(new Text(new string('─', width) + "\n", muted));
        console.Write(new Text("❯ ", new Style(TerminalTheme.Success)));
        console.Write(text.Count == 0
            ? new Text(Placeholder, muted)
            : new Text(visible.ToString(), new Style(TerminalTheme.Text)));
        console.Write(new Text("\n" + new string('─', width) + "\n", muted));

        IReadOnlyList<SlashCommand> menu = _editor.Menu;

        for (int i = 0; i < menu.Count; i++)
        {
            bool selected = i == _editor.Selected;
            console.Write(new Text(
                $"{(selected ? "❯ " : "  ")}{menu[i].Name,-9} {menu[i].Description}\n",
                new Style(selected ? TerminalTheme.Primary : TerminalTheme.Text)).Overflow(Overflow.Ellipsis));
        }

        if (menu.Count > 0)
        {
            console.Write(new Text("↑ ↓ Seç · Enter Çalıştır · Esc Kapat\n", muted).Overflow(Overflow.Ellipsis));
        }

        int up = menu.Count > 0 ? menu.Count + 3 : 2;
        (_drawnRule, _drawnColumn) = (width, 2 + before);
        Ansi($"\u001b[{up}A\r\u001b[{2 + before}C");
        _drawn = true;
    }

    /// <summary>Önceki giriş alanını siler.</summary>
    private void Erase()
    {
        if (!_drawn)
        {
            return;
        }

        // Pencere daraldıysa terminal üst çizgiyi birkaç satıra bölmüş olabilir.
        int now = Math.Max(1, console.Profile.Width);
        int up = (_drawnRule + now - 1) / now + _drawnColumn / now;
        Ansi($"\u001b[{up}A\r\u001b[J");
    }

    /// <summary>Giriş alanını kaldırır ve gönderilen satırı sohbete yazar.</summary>
    private void Finish(string result)
    {
        Erase();
        _drawn = false;

        if (!string.IsNullOrWhiteSpace(result))
        {
            console.Write(new Text($"❯ {SafeText.Clean(result)}\n", new Style(TerminalTheme.Primary)));
        }
    }

    /// <summary>İmleç kontrol dizisini doğrudan terminale yazar.</summary>
    private void Ansi(string sequence) => console.Profile.Out.Writer.Write(sequence);
}
