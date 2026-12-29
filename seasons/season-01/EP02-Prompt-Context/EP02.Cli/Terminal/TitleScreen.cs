using Spectre.Console;

namespace EP02.Cli.Terminal;

/// <summary>
/// Açılışta bir kez gösterilen başlık ekranı.
/// </summary>
public static class TitleScreen
{
    private const string Title = "CLI AGENT";
    private const string Identity = "SOFTBREAK AI SOFTWARE TEAM · SEASON 01 · EP02";
    private const string Subtitle = "Prompt & Context";
    private const string Mode = "Mod: DEMO (sahte model, gerçek çağrı yapılmaz)";

    /// <summary>Kontur ve gölge, ana rengin bu oranda koyusudur.</summary>
    private const double ShadowFactor = 0.55;

    /// <summary>"CLI AGENT" blok harfleri.</summary>
    private static readonly string[] BlockTitle =
    [
        " ██████╗██╗     ██╗    █████╗  ██████╗ ███████╗███╗   ██╗████████╗",
        "██╔════╝██║     ██║   ██╔══██╗██╔════╝ ██╔════╝████╗  ██║╚══██╔══╝",
        "██║     ██║     ██║   ███████║██║  ███╗█████╗  ██╔██╗ ██║   ██║   ",
        "██║     ██║     ██║   ██╔══██║██║   ██║██╔══╝  ██║╚██╗██║   ██║   ",
        "╚██████╗███████╗██║   ██║  ██║╚██████╔╝███████╗██║ ╚████║   ██║   ",
        " ╚═════╝╚══════╝╚═╝   ╚═╝  ╚═╝ ╚═════╝ ╚══════╝╚═╝  ╚═══╝   ╚═╝   ",
    ];

    /// <summary>Soldan sağa: cyan, mor, pembe, mercan, sarı, mint.</summary>
    private static readonly (byte R, byte G, byte B)[] Gradient =
    [
        (0x8D, 0xE4, 0xDB), (0xA1, 0x8A, 0xF4), (0xE9, 0x82, 0xD4),
        (0xE9, 0xA5, 0x7D), (0xD8, 0xEA, 0x85), (0x8D, 0xE4, 0xB4),
    ];

    /// <summary>
    /// Başlığı çizer. Sade modda renksiz ve düz metin kullanır; dar pencerede
    /// blok harfler yerine tek satır yazar.
    /// </summary>
    public static void Show(IAnsiConsole console, bool plain)
    {
        if (plain)
        {
            console.WriteLine(Title);
            console.WriteLine(Identity.Replace('·', '-'));
            console.WriteLine(Subtitle);
            console.WriteLine(Mode);
            return;
        }

        console.WriteLine();

        string[] lines = console.Profile.Width > BlockTitle[0].Length ? BlockTitle : [Title];

        foreach (string line in lines)
        {
            console.Write(Colorize(line));
            console.WriteLine();
        }

        console.WriteLine();
        console.Write(new Text(Identity + "\n", new Style(TerminalTheme.Muted)));
        console.Write(new Rule { Style = new Style(TerminalTheme.Border) });
        console.Write(new Text(Subtitle + "\n", new Style(decoration: Decoration.Bold)));
        console.Write(new Text(Mode + "\n", new Style(TerminalTheme.Warning)));
    }

    /// <summary>Satırı sütun konumuna göre renklendirir.</summary>
    private static Paragraph Colorize(string line)
    {
        var paragraph = new Paragraph();

        for (int column = 0; column < line.Length; column++)
        {
            char cell = line[column];
            double brightness = cell is '█' || char.IsLetter(cell) ? 1.0 : ShadowFactor;
            Color color = GradientAt(column / (double)(line.Length - 1), brightness);
            paragraph.Append(cell.ToString(), new Style(color));
        }

        return paragraph;
    }

    /// <summary>0-1 aralığındaki konum için geçiş rengini hesaplar.</summary>
    private static Color GradientAt(double position, double brightness)
    {
        double scaled = position * (Gradient.Length - 1);
        int index = Math.Min((int)scaled, Gradient.Length - 2);
        double ratio = scaled - index;
        var (from, to) = (Gradient[index], Gradient[index + 1]);

        byte Mix(byte a, byte b) => (byte)Math.Round((a + (b - a) * ratio) * brightness);

        return new Color(Mix(from.R, to.R), Mix(from.G, to.G), Mix(from.B, to.B));
    }
}
