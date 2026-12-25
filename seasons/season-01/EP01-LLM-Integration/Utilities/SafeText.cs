using System.Globalization;
using System.Text;

internal static class SafeText
{
    /// <summary>
    /// Harici metni tek satıra indirir: kontrol karakterleri (ANSI dizileri dahil) boşluk olur,
    /// yön değiştirme gibi görünmez biçim karakterleri atılır. Markup kaçışı ayrıca yapılır.
    /// </summary>
    public static string Clean(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (Rune rune in text.EnumerateRunes())
        {
            UnicodeCategory category = Rune.GetUnicodeCategory(rune);
            if (category is UnicodeCategory.Format)
            {
                continue;
            }

            bool breaks = category is UnicodeCategory.Control
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
            builder.Append(breaks ? " " : rune.ToString());
        }

        return builder.ToString();
    }
}
