using Spectre.Console;
using Spectre.Console.Rendering;

/// <summary>Liste ve menülerin terminal görünümünü oluşturur.</summary>
internal sealed class ListRenderer
{
    private const int MaxTableWidth = 100;
    private const int TwoColumnWidth = 80;
    private const string InputHeader = "Girdi $";
    private const string OutputHeader = "Çıktı $";
    private const string PrecisionHeader = "Precision";

    private readonly IReadOnlyList<ListEntry> entries;
    private readonly int inputWidth;
    private readonly int outputWidth;
    private readonly int longestName;
    private readonly int longestPrecision;

    public ListRenderer(IReadOnlyList<ListEntry> entries)
    {
        this.entries = entries;
        // Sütunlar arama sırasında yer değiştirmesin diye tüm satırlardan ölçülür.
        inputWidth = entries.Select(entry => Cells(entry.Input)).Append(Cells(InputHeader)).Max();
        outputWidth = entries.Select(entry => Cells(entry.Output)).Append(Cells(OutputHeader)).Max();
        longestName = entries.Select(entry => Cells(entry.Name + entry.Suffix)).Append(40).Max();
        longestPrecision = entries.Select(entry => Cells(string.Join(", ", entry.Precisions ?? []))).Append(Cells(PrecisionHeader)).Max();
    }

    public IRenderable Render(IAnsiConsole console, IRenderable? header, ListLabels labels,
        ListSelectionState state, IRenderable? guide)
    {
        // Pencere boyutu değiştiğinde precision sütunu yeniden uyarlanır.
        int precisionWidth = state.Filterable
            ? Math.Clamp(longestPrecision, Cells(PrecisionHeader), console.Profile.Width >= TwoColumnWidth ? 24 : 12)
            : 0;
        int precisionSpace = state.Filterable ? precisionWidth + 2 : 0;
        // İşaret (2), iki sütun aralığı (2 × 2) ve son sütunda boş bırakılan hücre (1).
        int room = Math.Min(console.Profile.Width, MaxTableWidth) - inputWidth - outputWidth - precisionSpace - 7;
        int nameWidth = Math.Max(8, Math.Min(room, longestName));
        var muted = new Style(TerminalUi.Muted);
        var separator = Line(new string('─', nameWidth + inputWidth + outputWidth + precisionSpace + 6), muted);

        var above = new List<IRenderable>
        {
            TerminalUi.Stack(
                console,
                TerminalUi.Brand(console),
                TerminalUi.Progress(labels.Step),
                TerminalUi.Heading(labels.Title),
                new Text(labels.Description, TerminalUi.Explanation),
                header),
        };
        if (console.Profile.Height >= 36)
        {
            above.Add(new Text(" "));
        }

        if (state.Choosing)
        {
            return FilterMenu(console, above, state);
        }

        if (state.Filter is not null)
        {
            int filtered = entries.Count(entry => entry.Precisions?.Contains(state.Filter) == true);
            above.Add(new Text(
                $"Filtre: {state.Filter} · {filtered}/{entries.Count} sağlayıcı · fiyatlar tüm precision'ları kapsar",
                new Style(TerminalUi.Primary)));
        }

        above.Add(Line(state.Search.Length == 0 ? labels.Count : $"{state.Matches.Count} / {labels.Count}", muted));
        above.Add(state.Search.Length == 0
            ? Line("Ara: yazmaya başlayın", muted)
            : Line($"Ara: {state.Search}", new Style(TerminalUi.Value)));
        above.Add(separator);

        var below = new List<IRenderable> { separator };
        if (state.Matches.Count > 0)
        {
            below.Add(new Text(labels.InfoTitle, new Style(TerminalUi.Ai, decoration: Decoration.Bold)));
            ListEntry shown = entries[state.Matches[state.Cursor]];
            if (shown.Comparison is { } rows)
            {
                below.Add(ComparisonTable(rows));
            }

            below.Add(InfoArea(shown.Info, console.Profile.Width, labels.Hints));
            if (shown.Notice is { } notice)
            {
                below.Add(new Text(notice, muted));
            }

            if (TerminalUi.PrecisionGuide(entries[state.Matches[state.Cursor]].Quantization, console.Profile.Width) is { } precisionGuide)
            {
                below.Add(separator);
                below.Add(precisionGuide);
            }

            if (labels.InfoNote.Length > 0)
            {
                below.Add(new Text(labels.InfoNote, TerminalUi.Explanation));
            }

            below.Add(separator);
        }

        below.Add(new Text("Fiyatlar USD / 1M token · Katalog fiyatı", muted));
        if (labels.Note.Length > 0)
        {
            below.Add(new Text(labels.Note, muted));
        }
        below.Add(Line(SortLine(state.Sort, state.HasSpeed, state.Filterable), muted));

        // Liste, pencerede kalan yere göre kısalır (sütun adları ve yardım satırı dahil).
        int used = Height(console, new Rows(above)) + Height(console, new Rows(below)) + 2;

        // Rehber, listede en az üç satır kalıyorsa gösterilir; kalmıyorsa sonuç ekranında görünür.
        if (guide is not null)
        {
            int extra = Height(console, guide);
            if (console.Profile.Height - used - extra - 1 >= Math.Min(3, state.Matches.Count))
            {
                above.Add(guide);
                used += extra;
            }
        }

        state.SetViewport(console.Profile.Height - used - 1);

        var table = new Grid().AddColumn(Column(2 + nameWidth, Justify.Left, 2));
        if (state.Filterable)
        {
            table.AddColumn(Column(precisionWidth, Justify.Left, 2));
        }

        table.AddColumn(Column(inputWidth, Justify.Right, 2)).AddColumn(Column(outputWidth, Justify.Right, 0));

        void AddRow(Text name, Text precision, Text input, Text output) =>
            table.AddRow(state.Filterable ? [name, precision, input, output] : [name, input, output]);

        AddRow(
            Line("  " + labels.Column, muted), Line(PrecisionHeader, muted),
            Line(InputHeader, muted), Line(OutputHeader, muted));

        for (int row = state.Top; row < Math.Min(state.Top + state.Visible, state.Matches.Count); row++)
        {
            bool active = row == state.Cursor;
            ListEntry entry = entries[state.Matches[row]];
            var selected = new Style(TerminalUi.Primary, TerminalUi.Surface);
            Style Cell(string value) => active ? selected : TerminalUi.ValueStyle(value);
            string precisions = string.Join(", ", entry.Precisions ?? []);
            AddRow(
                Line((active ? "❯ " : "  ") + Fit(entry, nameWidth), Cell(entry.Name)),
                Line(Shorten(precisions, precisionWidth), Cell(precisions)),
                Line(entry.Input, Cell(entry.Input)),
                Line(entry.Output, Cell(entry.Output)));
        }

        string range = state.Matches.Count == 0
            ? "Eşleşme yok"
            : $"{state.Top + 1}–{Math.Min(state.Top + state.Visible, state.Matches.Count)} / {state.Matches.Count}";
        var help = new Text($"{range} · ↑↓ gez · Enter seç · {labels.Escape}", muted);

        return new Rows([.. above, table, .. below, help]);
    }

    private static IRenderable FilterMenu(IAnsiConsole console, List<IRenderable> above, ListSelectionState state)
    {
        var muted = new Style(TerminalUi.Muted);
        above.Add(new Text("Precision filtresi", new Style(TerminalUi.Ai, decoration: Decoration.Bold)));

        int room = Math.Clamp(console.Profile.Height - Height(console, new Rows(above)) - 2, 1, state.Choices.Count);
        int first = Math.Clamp(state.Choice - room + 1, 0, state.Choices.Count - room);
        for (int i = first; i < first + room; i++)
        {
            above.Add(Line(
                (i == state.Choice ? "❯ " : "  ") + state.Choices[i],
                i == state.Choice ? new Style(TerminalUi.Primary, TerminalUi.Surface) : TerminalUi.ValueStyle(state.Choices[i])));
        }

        above.Add(Line("↑↓ gez · Enter uygula · Esc vazgeç", muted));
        return new Rows(above);
    }

    /// <param name="details">F1 ile açılan ikincil bilgiler; kapalıyken null.</param>
    public static IRenderable RenderMenu(IAnsiConsole console, IRenderable header, IReadOnlyList<string> options,
        int escape, int cursor, bool brand, bool hasDetails, IRenderable? details, IRenderable? note = null)
    {
        var muted = new Style(TerminalUi.Muted);
        var choices = new List<IRenderable>();
        for (int i = 0; i < options.Count; i++)
        {
            choices.Add(Line(
                (i == cursor ? "❯ " : "  ") + options[i],
                i == cursor ? new Style(TerminalUi.Primary, TerminalUi.Surface) : new Style(TerminalUi.Value)));
        }

        // escape seçeneklerin dışındaysa (-1) Esc bir satır seçmez, geri döner.
        string back = escape < 0 ? "Geri" : options[escape];
        string help = hasDetails
            ? $"↑↓ gez · Enter seç · F1 Ayrıntı · Esc: {back}"
            : $"↑↓ gez · Enter seç · Esc: {back}";
        return TerminalUi.Stack(
            console,
            brand ? TerminalUi.Brand(console) : null,
            header,
            details,
            new Rows(choices),
            note,
            new Text(help, muted));
    }

    private static string SortLine(ListSortMode sort, bool hasSpeed, bool filterable)
    {
        string current = sort switch
        {
            ListSortMode.Input => "girdi ↑ (en düşük)",
            ListSortMode.Output => "çıktı ↑ (en düşük)",
            ListSortMode.Throughput => "hız ↓ (en düşük p50)",
            _ => "varsayılan",
        };
        string filtering = filterable ? " F4 filtre" : string.Empty;
        return $"Sıra: {current} · F1 F2 girdi F3 çıktı{filtering}{(hasSpeed ? " F5 hız" : string.Empty)}";
    }

    /// <summary>İlk satır tam genişlikte; kalanlar geniş terminalde iki sütuna yerleşir.</summary>
    private static IRenderable InfoArea(
        IReadOnlyList<(string Label, string Value)> info, int width, IReadOnlyDictionary<string, string>? hints)
    {
        var muted = new Style(TerminalUi.Muted);
        var first = new Grid().AddColumn(new GridColumn().NoWrap().PadRight(2)).AddColumn();
        first.AddRow(new Text(info[0].Label, muted), new Text(info[0].Value, TerminalUi.ValueStyle(info[0].Value)));

        bool two = width >= TwoColumnWidth;

        // Geniş terminalde açıklamalı alanlar tek sütunda, her biri açıklamasıyla yazılır.
        if (hints is not null && two)
        {
            var explained = new Grid()
                .AddColumn(new GridColumn().NoWrap().PadRight(2))
                .AddColumn(new GridColumn().NoWrap().PadRight(2))
                .AddColumn();
            foreach ((string label, string value) in info.Skip(1))
            {
                explained.AddRow(
                    new Text(label, muted),
                    new Text(value, TerminalUi.ValueStyle(value)),
                    new Text(hints.GetValueOrDefault(label, string.Empty), TerminalUi.Explanation));
            }

            return new Rows(first, explained);
        }

        var rest = new Grid().AddColumn(new GridColumn().NoWrap().PadRight(2)).AddColumn(new GridColumn().PadRight(3));
        if (two)
        {
            rest.AddColumn(new GridColumn().NoWrap().PadRight(2)).AddColumn();
        }

        for (int i = 1; i < info.Count; i += two ? 2 : 1)
        {
            var cells = new List<IRenderable>
            {
                new Text(info[i].Label, muted),
                new Text(info[i].Value, TerminalUi.ValueStyle(info[i].Value)),
            };
            if (two)
            {
                bool pair = i + 1 < info.Count;
                cells.Add(new Text(pair ? info[i + 1].Label : string.Empty, muted));
                cells.Add(pair ? new Text(info[i + 1].Value, TerminalUi.ValueStyle(info[i + 1].Value)) : new Text(string.Empty));
            }

            rest.AddRow([.. cells]);
        }

        return new Rows(first, rest);
    }

    /// <summary>Sağlayıcının precision seçeneklerini yan yana karşılaştıran küçük tablo.</summary>
    private static IRenderable ComparisonTable(IReadOnlyList<PrecisionRow> rows)
    {
        var muted = new Style(TerminalUi.Muted);
        var table = new Grid()
            .AddColumn(new GridColumn().NoWrap().PadRight(2))
            .AddColumn(new GridColumn().NoWrap().PadRight(2).RightAligned())
            .AddColumn(new GridColumn().NoWrap().PadRight(2).RightAligned())
            .AddColumn(new GridColumn().NoWrap().RightAligned());
        table.AddRow(
            new Text("Precision", muted), new Text("Endpoint", muted),
            new Text(InputHeader, muted), new Text(OutputHeader, muted));
        foreach (PrecisionRow row in rows)
        {
            table.AddRow(
                new Text(row.Name, TerminalUi.ValueStyle(row.Name)), new Text(row.Count, TerminalUi.ValueStyle(row.Count)),
                new Text(row.Input, TerminalUi.ValueStyle(row.Input)), new Text(row.Output, TerminalUi.ValueStyle(row.Output)));
        }

        return table;
    }

    /// <summary>
    /// Görünümün satır sayısı. Konsolun çizim hattından geçirilmez: Live açıkken o hat canlı alanın
    /// kendisini de ölçüme ekler.
    /// </summary>
    private static int Height(IAnsiConsole console, IRenderable renderable) =>
        Segment.SplitLines(renderable.Render(
            RenderOptions.Create(console, console.Profile.Capabilities), console.Profile.Width)).Count;

    /// <summary>
    /// Uzun adı ortadan kısaltır; "(batch)" gibi sondaki farklar ve ayırt edici ek görünür kalır.
    /// Genişlik terminal hücresiyle ölçülür (geniş karakterler iki hücredir).
    /// </summary>
    private static string Fit(ListEntry entry, int width)
    {
        string label = entry.Name + entry.Suffix;
        if (Cells(label) <= width)
        {
            return label;
        }

        List<string> runes = [.. label.EnumerateRunes().Select(rune => rune.ToString())];
        int tailBudget = Math.Min(Math.Max(Cells(entry.Suffix), width / 3), width - 1);

        int tailStart = runes.Count;
        int tailCells = 0;
        while (tailStart > 0 && tailCells + Cells(runes[tailStart - 1]) <= tailBudget)
        {
            tailCells += Cells(runes[--tailStart]);
        }

        int headEnd = 0;
        int headCells = 0;
        while (headEnd < tailStart && headCells + Cells(runes[headEnd]) <= width - tailCells - 1)
        {
            headCells += Cells(runes[headEnd++]);
        }

        return string.Concat(runes.Take(headEnd)) + "…" + string.Concat(runes.Skip(tailStart));
    }

    /// <summary>Sığmayan metnin sonunu "…" ile keser; tablo hücresi ikinci satıra sarmasın.</summary>
    private static string Shorten(string text, int width)
    {
        if (Cells(text) <= width)
        {
            return text;
        }

        var kept = new System.Text.StringBuilder();
        foreach (System.Text.Rune rune in text.EnumerateRunes())
        {
            if (Cells(kept.ToString() + rune) > width - 1)
            {
                break;
            }

            kept.Append(rune.ToString());
        }

        return kept + "…";
    }

    private static int Cells(string text) => new Segment(text).CellCount();

    private static GridColumn Column(int width, Justify alignment, int gap) =>
        new() { Width = width, Alignment = alignment, NoWrap = true, Padding = new Padding(0, 0, gap, 0) };

    /// <summary>Tek satırda kalan metin; sığmazsa sonu kısaltılır.</summary>
    private static Text Line(string text, Style style) => new Text(text, style).Overflow(Overflow.Ellipsis);
}
