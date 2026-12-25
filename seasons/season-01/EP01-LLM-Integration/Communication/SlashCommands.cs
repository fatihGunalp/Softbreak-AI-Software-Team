internal enum InputKind
{
    Empty,
    Message,
    Help,
    Model,
    Clear,
    Exit,
    Usage,
    Settings,
    Unknown,
}

internal sealed record SlashCommand(string Name, string Description, InputKind Kind);

/// <summary>Slash komutları C# tarafından yerel işlenir; modele gönderilmez.</summary>
internal static class SlashCommands
{
    public static readonly IReadOnlyList<SlashCommand> All =
    [
        new("/help", "Kullanılabilir komutlar", InputKind.Help),
        new("/model", "Mevcut yapılandırma", InputKind.Model),
        new("/usage", "Oturum kullanımı", InputKind.Usage),
        new("/settings", "Ayarlar", InputKind.Settings),
        new("/clear", "Görünümü temizle", InputKind.Clear),
        new("/exit", "Uygulamadan çık", InputKind.Exit),
    ];

    /// <summary>Yalnız başta duran "/" komuttur; mesaj ortasındaki "/" normal metindir.</summary>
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

        return All.FirstOrDefault(command => string.Equals(command.Name, text, StringComparison.OrdinalIgnoreCase))?.Kind
            ?? InputKind.Unknown;
    }

    public static IReadOnlyList<SlashCommand> Matching(string prefix) =>
        [.. All.Where(command => command.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))];
}
