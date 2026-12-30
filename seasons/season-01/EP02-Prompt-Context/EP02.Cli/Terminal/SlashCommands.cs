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
        new("/role", "Rolü göster veya değiştir: /role <ad>", InputKind.Role),
        new("/context", "Konuşma geçmişi kullanımı: /context [on|off]", InputKind.Context),
        new("/reset", "Konuşma geçmişini sil (onay ister)", InputKind.Reset),
        new("/config", "Model, sağlayıcı ve çalışma politikası ayarları", InputKind.Config),
        new("/exit", "Uygulamadan çık", InputKind.Exit),
    ];

    private static readonly char[] Separators = [' ', '\t'];

    /// <summary>
    /// Satırın türünü belirler. Yalnız başta duran "/" komuttur; argümanı yalnız /role ve /context alır.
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

        string argument = Argument(text);
        string name = argument.Length == 0 ? text : text[..text.IndexOfAny(Separators)];
        InputKind kind = All.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))?.Kind
            ?? InputKind.Unknown;

        return argument.Length > 0 && kind is not (InputKind.Role or InputKind.Context) ? InputKind.Unknown : kind;
    }

    /// <summary>Komuttan sonra yazılan metni döndürür; yoksa boş metin.</summary>
    public static string Argument(string input)
    {
        string text = input.Trim();
        int split = text.IndexOfAny(Separators);
        return split < 0 ? string.Empty : text[(split + 1)..].Trim();
    }

    /// <summary>Yazılan önekle başlayan komutları listeler.</summary>
    public static IReadOnlyList<SlashCommand> Matching(string prefix) =>
        [.. All.Where(c => c.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))];
}
