using Spectre.Console;

namespace EP02.Cli.Terminal;

/// <summary>
/// Softbreak TUI Design v1.1 renk paleti.
/// </summary>
internal static class TerminalTheme
{
    public static readonly Color Text = new(0xE6, 0xED, 0xF3);
    public static readonly Color Primary = new(0x58, 0xA6, 0xFF);
    public static readonly Color Ai = new(0xD2, 0xA8, 0xFF);
    public static readonly Color Success = new(0x3F, 0xB9, 0x50);
    public static readonly Color Warning = new(0xD2, 0x99, 0x22);
    public static readonly Color Error = new(0xF8, 0x51, 0x49);
    public static readonly Color Muted = new(0x8B, 0x94, 0x9E);
    public static readonly Color Border = new(0x30, 0x36, 0x3D);
}
