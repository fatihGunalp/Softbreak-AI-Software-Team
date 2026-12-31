using System.Text;
using EP02.Core.Contracts;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace EP02.Cli.Terminal;

/// <summary>
/// Giriş alanının altındaki durum çubuğu için son bildirilen konuşma durumunu tutar ve satırlarını
/// üretir. Mesaj içeriği tutmaz; çizim giriş sınıflarına aittir.
/// </summary>
public sealed class StatusBoard(bool live = false)
{
    /// <summary>Oturum canlıya geçince true yapılır.</summary>
    public bool Live { get; set; } = live;

    private ConversationStatus? _status;
    private bool _includeHistory;

    /// <summary>Gösterilecek durumu günceller.</summary>
    public void Update(ConversationStatus status, bool includeHistory)
    {
        _status = status;
        _includeHistory = includeHistory;
    }

    /// <summary>
    /// Verilen genişliğe sığan renkli satırlar. Geniş terminalde iki satırdır; dar terminalde
    /// bilgi kesilmeden alt satıra geçer. Durum henüz bildirilmediyse boştur.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<(string Text, Style Style)>> Rows(int width)
    {
        if (_status is not { } status)
        {
            return [];
        }

        Style text = new(TerminalTheme.Text);
        Style muted = new(TerminalTheme.Muted);
        Style mode = new(Live ? TerminalTheme.Error : TerminalTheme.Warning, decoration: Decoration.Bold);
        Style context = new(_includeHistory ? TerminalTheme.Success : TerminalTheme.Warning);
        string messages = status.HistoryMessages?.ToString() ?? "bilinmiyor";

        List<IReadOnlyList<(string, Style)>> rows = [];
        Wrap(rows, width,
        [
            (Live ? "CANLI" : "DEMO", mode), ("·", muted),
            (status.Role.ToString(), text), (status.PromptVersion, text), ("·", muted),
            ("Bağlam:", muted), (_includeHistory ? "AÇIK" : "KAPALI", context),
        ]);
        Wrap(rows, width,
        [
            ("Konuşma", muted), ("No:", muted), (status.Number.ToString(), text), ("·", muted),
            ("Geçmişteki", muted), ("mesaj", muted), ("sayısı:", muted), (messages, text),
        ]);
        return rows;
    }

    /// <summary>Sade terminal için renksiz satırlar; yalnız ASCII ayırıcı kullanır.</summary>
    public IReadOnlyList<string> PlainLines() =>
    [
        .. Rows(int.MaxValue).Select(
            row => string.Concat(row.Select(part => part.Text)).Replace('·', '-')),
    ];

    /// <summary>Metnin terminalde kapladığı sütun sayısı.</summary>
    private static int Cells(string text) => new Segment(text).CellCount();

    /// <summary>Sözcükleri genişliği aşmayacak satırlara yerleştirir; tek başına sığmayanı böler.</summary>
    private static void Wrap(
        List<IReadOnlyList<(string, Style)>> rows, int width, (string Word, Style Style)[] words)
    {
        List<(string, Style)> row = [];
        int used = 0;

        foreach ((string word, Style style) in words)
        {
            foreach (string piece in Split(word, width))
            {
                if (used > 0 && used + 1 + Cells(piece) > width)
                {
                    rows.Add(row);
                    row = [];
                    used = 0;
                }

                if (used > 0)
                {
                    row.Add((" ", style));
                    used++;
                }

                row.Add((piece, style));
                used += Cells(piece);
            }
        }

        rows.Add(row);
    }

    /// <summary>Genişlikten uzun sözcüğü parçalara ayırır.</summary>
    private static IEnumerable<string> Split(string word, int width)
    {
        StringBuilder piece = new();
        int used = 0;

        foreach (Rune rune in word.EnumerateRunes())
        {
            int cells = Cells(rune.ToString());

            if (used > 0 && used + cells > width)
            {
                yield return piece.ToString();
                piece.Clear();
                used = 0;
            }

            piece.Append(rune.ToString());
            used += cells;
        }

        yield return piece.ToString();
    }
}
