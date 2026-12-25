/// <summary>Liste seçiminin Spectre.Console bağımsız durumu ve tuş geçişleri.</summary>
internal sealed class ListSelectionState
{
    private const int MaxVisible = 8;
    private const string AllPrecisions = "Tümü";
    private readonly IReadOnlyList<ListEntry> entries;

    public string Search { get; private set; } = string.Empty;
    public ListSortMode Sort { get; private set; }
    public string? Filter { get; private set; }
    public IReadOnlyList<int> Matches { get; private set; }
    public int Cursor { get; private set; }
    public int Top { get; private set; }
    public int Visible { get; private set; } = MaxVisible;
    public int Result { get; private set; } = -1;
    public bool HasSpeed { get; }
    private readonly List<string> choices;
    public IReadOnlyList<string> Choices => choices;
    public bool Filterable => Choices.Count > 1;
    public bool Choosing { get; private set; }
    public int Choice { get; private set; }

    public ListSelectionState(IReadOnlyList<ListEntry> entries, int start)
    {
        this.entries = entries;
        Matches = Arrange(entries, Search, Sort, Filter);
        Cursor = Math.Clamp(start, 0, Math.Max(0, Matches.Count - 1));
        HasSpeed = entries.Any(entry => entry.Speed is not null);
        choices =
        [
            AllPrecisions,
            .. entries.SelectMany(entry => entry.Precisions ?? [])
                .Distinct(StringComparer.Ordinal)
                .OrderBy(value => value == "N/A")
                .ThenBy(value => value, StringComparer.Ordinal),
        ];
    }

    public void SetViewport(int availableRows)
    {
        Visible = Math.Clamp(availableRows, 1, MaxVisible);
        Top = Math.Clamp(Top, Math.Max(0, Cursor - Visible + 1), Cursor);
        Top = Math.Clamp(Top, 0, Math.Max(0, Matches.Count - Visible));
    }

    /// <summary>Liste yeniden kurulur; seçili satır hâlâ listedeyse imleç onda kalır.</summary>
    private void Rearrange()
    {
        int selected = Matches.Count > 0 ? Matches[Cursor] : -1;
        List<int> arranged = Arrange(entries, Search, Sort, Filter);
        Matches = arranged;
        Cursor = Math.Max(0, arranged.IndexOf(selected));
    }

    /// <returns>Seçim veya çıkış tamamlandıysa true; yeniden çizilecekse false.</returns>
    public bool HandleKey(ConsoleKeyInfo key)
    {
        string previous = Search;
        ListSortMode previousSort = Sort;

        if (Choosing)
        {
            switch (key.Key)
            {
                case ConsoleKey.UpArrow:
                    Choice = (Choice + Choices.Count - 1) % Choices.Count;
                    break;
                case ConsoleKey.DownArrow:
                    Choice = (Choice + 1) % Choices.Count;
                    break;
                case ConsoleKey.Enter:
                    Filter = Choice == 0 ? null : Choices[Choice];
                    Choosing = false;
                    Rearrange();
                    break;
                case ConsoleKey.Escape or ConsoleKey.F4:
                    Choosing = false;
                    break;
            }

            return false;
        }

        switch (key.Key)
        {
            case ConsoleKey.UpArrow:
                Cursor = Cursor == 0 ? Matches.Count - 1 : Cursor - 1;
                break;
            case ConsoleKey.DownArrow:
                Cursor = Cursor >= Matches.Count - 1 ? 0 : Cursor + 1;
                break;
            case ConsoleKey.PageUp:
                Cursor -= Visible;
                break;
            case ConsoleKey.PageDown:
                Cursor += Visible;
                break;
            case ConsoleKey.Home:
                Cursor = 0;
                break;
            case ConsoleKey.End:
                Cursor = Matches.Count - 1;
                break;
            case ConsoleKey.F1:
                Sort = ListSortMode.Default;
                break;
            case ConsoleKey.F2:
                Sort = ListSortMode.Input;
                break;
            case ConsoleKey.F3:
                Sort = ListSortMode.Output;
                break;
            case ConsoleKey.F4 when Filterable:
                Choosing = true;
                Choice = Filter is null ? 0 : choices.IndexOf(Filter);
                break;
            case ConsoleKey.F5:
                Sort = HasSpeed ? ListSortMode.Throughput : Sort;
                break;
            case ConsoleKey.Enter:
                if (Matches.Count > 0)
                {
                    Result = Matches[Cursor];
                    return true;
                }

                break;
            case ConsoleKey.Escape:
                // Önce arama, sonra filtre temizlenir; ikisi de yoksa geri dönülür.
                if (Search.Length > 0)
                {
                    Search = string.Empty;
                }
                else if (Filter is not null)
                {
                    Filter = null;
                    Rearrange();
                }
                else
                {
                    return true;
                }

                break;
            case ConsoleKey.Backspace:
                Search = Search.Length > 0 ? Search[..^1] : Search;
                break;
            default:
                // AltGr ile yazılan karakterler için değiştirici tuşlara bakılmaz.
                if (!char.IsControl(key.KeyChar) && Search.Length < 100)
                {
                    Search += key.KeyChar;
                }

                break;
        }

        if (Search != previous)
        {
            Matches = Arrange(entries, Search, Sort, Filter);
            Cursor = 0;
        }
        else if (Sort != previousSort)
        {
            Rearrange(); // Sıralama değişince imleç aynı satırda kalır.
        }

        Cursor = Math.Clamp(Cursor, 0, Math.Max(0, Matches.Count - 1));
        return false;
    }

    /// <summary>Aramaya uyan satırlar; bilinmeyen veya karşılaştırılamayan değerler sıralamada sona kalır.</summary>
    private static List<int> Arrange(IReadOnlyList<ListEntry> entries, string search, ListSortMode sort, string? filter)
    {
        IEnumerable<int> found = Enumerable.Range(0, entries.Count).Where(index =>
            (filter is null || entries[index].Precisions?.Contains(filter) == true)
            && (entries[index].Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || entries[index].Keys.Any(key => key.Contains(search, StringComparison.OrdinalIgnoreCase))));

        return sort switch
        {
            ListSortMode.Input => [.. found.OrderBy(index => entries[index].InputSort is null).ThenBy(index => entries[index].InputSort)],
            ListSortMode.Output => [.. found.OrderBy(index => entries[index].OutputSort is null).ThenBy(index => entries[index].OutputSort)],
            ListSortMode.Throughput => [.. found.OrderByDescending(index => entries[index].Speed ?? double.MinValue)],
            _ => [.. found],
        };
    }
}
