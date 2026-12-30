using System.Globalization;
using System.Text;

namespace EP02.Cli.Terminal;

/// <summary>
/// Yazılan satırın ve slash menüsünün durumunu tutar. Ekrana çizim yapmaz.
/// </summary>
public sealed class LineEditor(bool commandMenu = true)
{
    private readonly List<Rune> _text = [];
    private bool _menuClosed;
    private char _highSurrogate;

    public IReadOnlyList<Rune> Text => _text;

    public int Cursor { get; private set; }

    public int Selected { get; private set; }

    public string Value => string.Concat(_text.Select(r => r.ToString()));

    public IReadOnlyList<SlashCommand> Menu =>
        commandMenu && !_menuClosed && _text.Count > 0 && _text[0].Value == '/' ? SlashCommands.Matching(Value) : [];

    /// <summary>Enter'da gönderilecek değer: menü açıksa seçili komut, değilse metin.</summary>
    public string Submission => Menu is { Count: > 0 } menu ? menu[Selected].Name : Value;

    /// <summary>Ok, silme, menü ve karakter tuşlarını işler.</summary>
    public void Handle(ConsoleKeyInfo key)
    {
        IReadOnlyList<SlashCommand> menu = Menu;

        switch (key.Key)
        {
            case ConsoleKey.UpArrow when menu.Count > 0:
                Selected = (Selected + menu.Count - 1) % menu.Count;
                break;
            case ConsoleKey.DownArrow when menu.Count > 0:
                Selected = (Selected + 1) % menu.Count;
                break;
            case ConsoleKey.Tab when menu.Count > 0:
                Replace(menu[Selected].Name);
                break;
            case ConsoleKey.Escape:
                _menuClosed = true;
                break;
            case ConsoleKey.LeftArrow:
                Cursor = Math.Max(0, Cursor - 1);
                break;
            case ConsoleKey.RightArrow:
                Cursor = Math.Min(_text.Count, Cursor + 1);
                break;
            case ConsoleKey.Home:
                Cursor = 0;
                break;
            case ConsoleKey.End:
                Cursor = _text.Count;
                break;
            case ConsoleKey.Backspace when Cursor > 0:
                _text.RemoveAt(--Cursor);
                Changed();
                break;
            case ConsoleKey.Delete when Cursor < _text.Count:
                _text.RemoveAt(Cursor);
                Changed();
                break;
            default:
                Type(key.KeyChar);
                break;
        }
    }

    /// <summary>İmlecin bulunduğu yere karakter koyar.</summary>
    public void Insert(Rune rune)
    {
        _text.Insert(Cursor++, rune);
        Changed();
    }

    /// <summary>Yazılan karakteri ekler; kontrol ve görünmez karakterleri yok sayar.</summary>
    private void Type(char character)
    {
        if (char.IsHighSurrogate(character))
        {
            _highSurrogate = character;
        }
        else if (char.IsLowSurrogate(character))
        {
            if (_highSurrogate != 0)
            {
                Insert(new Rune(_highSurrogate, character));
                _highSurrogate = '\0';
            }
        }
        else if (character == '\t')
        {
            Insert(new Rune(' '));
        }
        else if (!char.IsControl(character)
            && char.GetUnicodeCategory(character) != UnicodeCategory.Format)
        {
            Insert(new Rune(character));
        }
    }

    /// <summary>Satırın tamamını verilen metinle değiştirir.</summary>
    private void Replace(string value)
    {
        _text.Clear();
        _text.AddRange(value.EnumerateRunes());
        Cursor = _text.Count;
        Changed();
    }

    /// <summary>Metin değişince menüyü yeniden açar.</summary>
    private void Changed()
    {
        _menuClosed = false;
        Selected = 0;
    }
}
