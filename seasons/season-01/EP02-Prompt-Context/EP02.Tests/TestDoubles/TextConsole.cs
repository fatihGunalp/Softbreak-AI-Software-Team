using Spectre.Console;

namespace EP02.Tests.TestDoubles;

/// <summary>
/// Çıktıyı bellekteki metne yazan konsol üretir.
/// </summary>
internal static class TextConsole
{
    /// <summary>Verilen genişlikte, renksiz bir konsol oluşturur.</summary>
    public static (IAnsiConsole Console, StringWriter Output) Create(int width = 100)
    {
        StringWriter output = new();
        IAnsiConsole console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors,
            Out = new AnsiConsoleOutput(output),
        });
        console.Profile.Width = width;

        return (console, output);
    }
}
