namespace EP02.Cli.Terminal;

/// <summary>
/// Slash komutları yerel olarak işlenir; modele gönderilmez.
/// </summary>
public static class SlashCommands
{
    public static readonly IReadOnlyList<SlashCommand> All =
    [
        new("/help", "Kullanılabilir komutlar", InputKind.Help),
        new("/clear", "Görünümü temizle", InputKind.Clear),
        new("/usage", "Token ve maliyet bilgileri", InputKind.Usage),
        new("/exit", "Uygulamadan çık", InputKind.Exit),
    ];

    /// <summary>
    /// Satırın türünü belirler. Yalnız başta duran "/" komuttur.
    /// </summary>
    public static InputKind Classify(string input)
    {
        string text = input.Trim();

        if (text.Length == 0)
        {
            return InputKind.Empty;
        }

        if (text[0] != '/')
        {
            return InputKind.Message;
        }

        return All.FirstOrDefault(c => string.Equals(c.Name, text, StringComparison.OrdinalIgnoreCase))?.Kind
            ?? InputKind.Unknown;
    }

    /// <summary>Yazılan önekle başlayan komutları listeler.</summary>
    public static IReadOnlyList<SlashCommand> Matching(string prefix) =>
        [.. All.Where(c => c.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))];
}
