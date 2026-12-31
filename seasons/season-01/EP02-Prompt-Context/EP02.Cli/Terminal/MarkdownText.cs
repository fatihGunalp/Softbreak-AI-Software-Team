using System.Text.RegularExpressions;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace EP02.Cli.Terminal;

/// <summary>
/// Model cevabındaki yaygın Markdown biçimlerini terminal görünümüne çevirir. Yalnız başlık, kalın,
/// satır içi kod, kod bloğu, liste, alıntı, çizgi ve tablo tanınır; tanınmayan satır olduğu gibi yazılır.
/// Metin hiçbir zaman Spectre biçim komutu olarak yorumlanmaz. Girdi önceden SafeText ile temizlenmelidir.
/// </summary>
public static partial class MarkdownText
{
    /// <summary>Geniş terminalde okunabilir en uzun satır.</summary>
    public const int MaxWidth = 100;

    /// <summary>Tabloda sütun başına gereken en az genişlik; sığmayan tablo ham yazılır.</summary>
    private const int MinColumnWidth = 8;

    /// <summary>Metni en çok <see cref="MaxWidth"/> sütun genişliğinde yazar.</summary>
    public static void Write(IAnsiConsole console, string text)
    {
        int width = console.Profile.Width;
        console.Profile.Width = Math.Min(width, MaxWidth);

        try
        {
            foreach (IRenderable block in Blocks(text.TrimEnd('\n').Split('\n'), console.Profile.Width))
            {
                console.Write(block);

                // Metin satır sonu yazmaz; tablo ve liste satırları kendi satırını kapatır.
                if (block is Paragraph)
                {
                    console.WriteLine();
                }
            }
        }
        finally
        {
            console.Profile.Width = width;
        }
    }

    /// <summary>Satırları sırayla çizilecek parçalara ayırır.</summary>
    private static IEnumerable<IRenderable> Blocks(string[] lines, int width)
    {
        bool code = false;
        bool blank = true;

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];

            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                code = !code;
                continue;
            }

            if (code)
            {
                yield return Plain("  " + line, new Style(TerminalTheme.Success));
                blank = false;
                continue;
            }

            if (Heading().Match(line) is { Success: true } heading)
            {
                if (!blank)
                {
                    yield return Plain(string.Empty, Style.Plain);
                }

                yield return Plain(
                    heading.Groups[1].Value.Replace("**", string.Empty, StringComparison.Ordinal),
                    new Style(TerminalTheme.Primary, decoration: Decoration.Bold));
                blank = false;
                continue;
            }

            if (Table(lines, i, width, out int used) is { } table)
            {
                yield return table;
                i += used - 1;
                blank = false;
                continue;
            }

            blank = line.Trim().Length == 0;

            if (Rule().IsMatch(line))
            {
                yield return Plain(new string('─', width - 1), new Style(TerminalTheme.Muted));
            }
            else if (Item().Match(line) is { Success: true } item)
            {
                string marker = item.Groups[2].Value;
                yield return Hanging(
                    item.Groups[1].Value + (char.IsDigit(marker[0]) ? marker : "•") + " ", item.Groups[3].Value);
            }
            else if (line.StartsWith('>'))
            {
                yield return Hanging("│ ", line[1..].TrimStart());
            }
            else
            {
                yield return Inline(line);
            }
        }
    }

    /// <summary>Tek biçimli satır.</summary>
    private static Paragraph Plain(string text, Style style) => new Paragraph().Append(text, style);

    /// <summary>İşareti solda tutup taşan metni girintili sürdürür.</summary>
    private static Grid Hanging(string marker, string text)
    {
        Grid grid = new();
        grid.AddColumn(new GridColumn { Padding = new Padding(0), NoWrap = true });
        grid.AddColumn(new GridColumn { Padding = new Padding(0) });
        grid.AddRow(new Text(marker, new Style(TerminalTheme.Muted)), Inline(text));
        return grid;
    }

    /// <summary>**kalın** ve `kod` parçalarını biçimler; eşi olmayan işaret metinde kalır.</summary>
    private static Paragraph Inline(string text)
    {
        Paragraph paragraph = new();
        Style normal = new(TerminalTheme.Text);
        int last = 0;

        foreach (Match match in Marked().Matches(text))
        {
            paragraph.Append(text[last..match.Index], normal);

            if (match.Groups[1].Success)
            {
                paragraph.Append(match.Groups[1].Value, new Style(TerminalTheme.Success));
            }
            else
            {
                paragraph.Append(
                    match.Groups[2].Value.Replace("`", string.Empty, StringComparison.Ordinal),
                    new Style(TerminalTheme.Text, decoration: Decoration.Bold));
            }

            last = match.Index + match.Length;
        }

        paragraph.Append(text[last..], normal);
        return paragraph;
    }

    /// <summary>
    /// Verilen satırdan başlayan tablo; başlık ayırıcısı yoksa, hücre sayısı taşıyorsa veya ekrana
    /// sığmıyorsa null döner ve satırlar ham yazılır.
    /// </summary>
    private static Table? Table(string[] lines, int start, int width, out int used)
    {
        used = 0;

        if (!IsRow(lines[start]) || start + 1 >= lines.Length || !Separator().IsMatch(lines[start + 1]))
        {
            return null;
        }

        string[] header = Cells(lines[start]);
        List<string[]> rows = [];
        int end = start + 2;

        while (end < lines.Length && IsRow(lines[end]))
        {
            rows.Add(Cells(lines[end++]));
        }

        // Fazla hücre sessizce atılmaz.
        if (header.Length * MinColumnWidth > width || rows.Any(row => row.Length > header.Length))
        {
            return null;
        }

        Table table = new() { Border = TableBorder.Square, BorderStyle = new Style(TerminalTheme.Muted) };

        foreach (string cell in header)
        {
            table.AddColumn(new TableColumn(Inline(cell)));
        }

        foreach (string[] row in rows)
        {
            table.AddRow(header.Select((_, column) => Inline(column < row.Length ? row[column] : string.Empty)));
        }

        used = end - start;
        return table;
    }

    /// <summary>Satır "|" ile başlayıp bitiyor mu.</summary>
    private static bool IsRow(string line) => line.Trim() is ['|', .., '|'];

    /// <summary>Tablo satırının hücreleri; "\|" hücre ayırmaz.</summary>
    private static string[] Cells(string line) =>
        [.. CellBreak().Split(line.Trim()[1..^1]).Select(c => c.Trim().Replace("\\|", "|", StringComparison.Ordinal))];

    [GeneratedRegex(@"^\s{0,3}#{1,6}\s+(.+?)\s*$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^(\s*)([-*+]|\d{1,3}[.)])\s+(.*)$")]
    private static partial Regex Item();

    [GeneratedRegex(@"^\s{0,3}(-{3,}|\*{3,}|_{3,})\s*$")]
    private static partial Regex Rule();

    [GeneratedRegex(@"^\s*\|(\s*:?-{1,}:?\s*\|)+\s*$")]
    private static partial Regex Separator();

    [GeneratedRegex(@"(?<!\\)\|")]
    private static partial Regex CellBreak();

    [GeneratedRegex(@"`([^`]+)`|\*\*(?=\S)(.+?)(?<=\S)\*\*")]
    private static partial Regex Marked();
}
