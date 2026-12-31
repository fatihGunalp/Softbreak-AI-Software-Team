using System.Globalization;
using System.Text;

namespace EP02.Cli.Terminal;

/// <summary>
/// Güvenilmeyen metni terminale yazmadan önce temizler.
/// </summary>
public static class SafeText
{
    /// <summary>
    /// Kontrol karakterlerini (ANSI dizileri dahil) boşluk yapar, görünmez biçim
    /// karakterlerini atar. Satır sonlarını korur.
    /// </summary>
    public static string Clean(string text)
    {
        var builder = new StringBuilder(text.Length);

        foreach (Rune rune in text.ReplaceLineEndings("\n").EnumerateRunes())
        {
            UnicodeCategory category = Rune.GetUnicodeCategory(rune);

            if (category is UnicodeCategory.Format)
            {
                continue;
            }

            bool replace = category is UnicodeCategory.Control && rune.Value != '\n';
            builder.Append(replace ? " " : rune.ToString());
        }

        return builder.ToString();
    }
}
