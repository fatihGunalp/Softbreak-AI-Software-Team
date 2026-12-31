using System.Text;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace EP02.Cli.Terminal;

/// <summary>
/// İki çizgi arasında mesaj girişini okur ve çizer.
/// Yapıştırmayla gelen satır sonu gönderim sayılmaz.
/// </summary>
public sealed class PromptMessageInput(
    IAnsiConsole console,
    IAnsiConsoleInput input,
    StatusBoard? status = null) : IMessageInput
{
    public const string Placeholder = "Mesajınızı yazın";

    private static readonly TimeSpan PasteWindow = TimeSpan.FromMilliseconds(30);
    private static readonly TimeSpan ResizePoll = TimeSpan.FromMilliseconds(150);

    private LineEditor _editor = new();
    private string? _hint;
    private bool _secret;
    private bool _drawn;
    private int _drawnRule;
    private int _drawnColumn;
    private int _drawnWidth;

    /// <summary>Enter'a basılana kadar tuşları okur; metni veya seçilen komutu döndürür.</summary>
    public Task<string?> ReadAsync(CancellationToken cancellationToken) => ReadFieldAsync(null, cancellationToken);

    /// <summary>
    /// Seçim veya onay cevabı okur: alanda "?" işareti ve ipucu görünür, komut menüsü açılmaz.
    /// </summary>
    public Task<string?> ReadChoiceAsync(string hint, CancellationToken cancellationToken) =>
        ReadFieldAsync(hint, cancellationToken);

    /// <summary>
    /// Gizli değer okur: karakterler "•" görünür, gönderilen değer sohbete yazılmaz, Esc vazgeçer.
    /// </summary>
    public async Task<string?> ReadSecretAsync(string hint, CancellationToken cancellationToken)
    {
        _secret = true;

        try
        {
            return await ReadFieldAsync(hint, cancellationToken);
        }
        finally
        {
            _secret = false;
            // Yazılan değer alan nesnesinde tutulmaz.
            _editor = new LineEditor();
        }
    }

    /// <summary>Giriş alanını mesaj veya seçim görünümünde açar, okur ve kaldırır.</summary>
    private async Task<string?> ReadFieldAsync(string? hint, CancellationToken cancellationToken)
    {
        _hint = hint;
        _editor = new LineEditor(commandMenu: hint is null && !_secret);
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

            if (_secret && key.Key == ConsoleKey.Escape)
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
        int seenWidth = _drawnWidth;

        while (!pending.IsCompleted)
        {
            await Task.WhenAny(pending, Task.Delay(ResizePoll, cancellationToken));
            cancellationToken.ThrowIfCancellationRequested();

            // Sürükleme sırasında çizmek imleç hesabını şaşırtır; genişlik iki okumada aynı kalınca çizilir.
            int width = console.Profile.Width;
            if (!pending.IsCompleted && width == seenWidth && width != _drawnWidth)
            {
                Draw();
            }

            seenWidth = width;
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
        IReadOnlyList<Rune> text = _secret ? [.. _editor.Text.Select(_ => new Rune('•'))] : _editor.Text;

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

        // Önce silip sonra çizmek titremeye yol açar; eski alanın üzerine yazılır.
        Ansi("\u001b[?25l");

        if (_drawn)
        {
            MoveToTop();
        }

        var muted = new Style(TerminalTheme.Muted);
        console.Write(new Text(new string('─', width), muted));
        EndLine();
        console.Write(_hint is null
            ? new Text("❯ ", new Style(TerminalTheme.Success))
            : new Text("? ", new Style(TerminalTheme.Warning)));
        console.Write(text.Count == 0
            ? new Text(_hint is null ? Placeholder : Fit(_hint, room), muted)
            : new Text(visible.ToString(), new Style(TerminalTheme.Text)));
        EndLine();
        console.Write(new Text(new string('─', width), muted));
        EndLine();

        // Durum çubuğu giriş alanının parçasıdır; onunla birlikte yerinde güncellenir ve silinir.
        var bar = status?.Rows(width) ?? [];

        foreach (var row in bar)
        {
            var paragraph = new Paragraph();

            foreach ((string part, Style style) in row)
            {
                paragraph.Append(part, style);
            }

            console.Write(paragraph);
            EndLine();
        }

        IReadOnlyList<SlashCommand> menu = _editor.Menu;

        for (int i = 0; i < menu.Count; i++)
        {
            bool selected = i == _editor.Selected;
            console.Write(new Text(
                Fit($"{(selected ? "❯ " : "  ")}{menu[i].Name,-9} {menu[i].Description}", width),
                new Style(selected ? TerminalTheme.Primary : TerminalTheme.Text)));
            EndLine();
        }

        if (menu.Count > 0)
        {
            console.Write(new Text(Fit("↑ ↓ Seç · Enter Çalıştır · Esc Kapat", width), muted));
            EndLine();
        }

        // Menü kapandıysa altta kalan eski satırlar temizlenir.
        Ansi("\u001b[J");

        int up = (menu.Count > 0 ? menu.Count + 3 : 2) + bar.Count;
        (_drawnRule, _drawnColumn) = (width, 2 + before);
        Ansi($"\u001b[{up}A\r\u001b[{2 + before}C\u001b[?25h");
        _drawn = true;
    }

    /// <summary>Satırı tek terminal satırında kalacak şekilde "…" ile kısaltır.</summary>
    private static string Fit(string line, int width)
    {
        if (new Segment(line).CellCount() <= width)
        {
            return line;
        }

        var result = new StringBuilder();
        int used = 0;

        foreach (Rune rune in line.EnumerateRunes())
        {
            if (used + Cells(rune) > width - 1)
            {
                break;
            }

            result.Append(rune.ToString());
            used += Cells(rune);
        }

        return result.Append('…').ToString();
    }

    /// <summary>Önceki giriş alanını siler.</summary>
    private void Erase()
    {
        if (!_drawn)
        {
            return;
        }

        MoveToTop();
        Ansi("\u001b[J");
    }

    /// <summary>İmleci çizili giriş alanının ilk satırına taşır.</summary>
    private void MoveToTop()
    {
        // Pencere daraldıysa terminal üst çizgiyi birkaç satıra bölmüş olabilir.
        int now = Math.Max(1, console.Profile.Width);
        int up = (_drawnRule + now - 1) / now + _drawnColumn / now;
        Ansi($"\u001b[{up}A\r");
    }

    /// <summary>Satırda kalan eski karakterleri temizleyip alt satıra geçer.</summary>
    private void EndLine() => Ansi("\u001b[K\r\n");

    /// <summary>Giriş alanını kaldırır ve gönderilen satırı sohbete yazar.</summary>
    private void Finish(string result)
    {
        Erase();
        _drawn = false;

        if (!_secret && !string.IsNullOrWhiteSpace(result))
        {
            console.Write(new Text($"❯ {SafeText.Clean(result)}\n", new Style(TerminalTheme.Primary)));
        }
    }

    /// <summary>İmleç kontrol dizisini doğrudan terminale yazar.</summary>
    private void Ansi(string sequence) => console.Profile.Out.Writer.Write(sequence);
}
