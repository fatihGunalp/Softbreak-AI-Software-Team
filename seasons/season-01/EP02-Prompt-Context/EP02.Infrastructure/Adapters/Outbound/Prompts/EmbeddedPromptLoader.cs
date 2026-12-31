using System.Security.Cryptography;
using System.Text;
using EP02.Core.Prompts;

namespace EP02.Infrastructure.Adapters.Outbound.Prompts;

/// <summary>
/// Derlemeye gömülü prompt kaynaklarını okur, SHA256 ile doğrular ve katalog üretir.
/// Bir kaynak bile doğrulanamazsa katalog oluşmaz. Bu yöntem EP02'ye özgüdür.
/// </summary>
public static class EmbeddedPromptLoader
{
    private static readonly (string Id, string Version, string Resource, string Sha256)[] Entries =
    [
        (PromptCatalog.AnalystId, PromptCatalog.BaselineVersion,
            "Prompts/Analyst/1.0.0.md",
            "870504369e3d15d1e225f76ef7b08837bd83c3e2c2d1c75878ebed06a12c218b"),
        (PromptCatalog.AnalystId, PromptCatalog.ProfessionalVersion,
            "Prompts/Analyst/2.0.0.md",
            "cbe9fcb840d713fd2a761193c6c3ab91b9f92c0aed3f23c6b150fb1896326dec"),
        (PromptCatalog.ArchitectId, PromptCatalog.BaselineVersion,
            "Prompts/Architect/1.0.0.md",
            "c3bef680cea729c6042411ed8007b83017b8da04802beb3db6dc5be248ba7f46"),
        (PromptCatalog.DeveloperId, PromptCatalog.BaselineVersion,
            "Prompts/Developer/1.0.0.md",
            "a64088d44db3d6ff23f3eb8176102c07726ebdce5d18eb506facad43953863f6"),
    ];

    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Bu derlemedeki kaynaklardan doğrulanmış katalog üretir.</summary>
    public static PromptCatalog Load() =>
        Load(typeof(EmbeddedPromptLoader).Assembly.GetManifestResourceStream);

    /// <summary>Kaynakları verilen işlevle açar; testler eksik veya bozuk kaynak verebilir.</summary>
    public static PromptCatalog Load(Func<string, Stream?> open)
    {
        ArgumentNullException.ThrowIfNull(open);

        return new PromptCatalog([.. Entries.Select(
            e => new PromptProfile(e.Id, e.Version, Read(open, e.Resource, e.Sha256)))]);
    }

    /// <summary>Tek kaynağı okuyup kanonik metnin hash'ini doğrular.</summary>
    private static string Read(Func<string, Stream?> open, string resource, string sha256)
    {
        using Stream stream = open(resource)
            ?? throw new PromptIntegrityException($"Prompt kaynağı yok: {resource}");
        using MemoryStream buffer = new();
        stream.CopyTo(buffer);

        string text = Canonical(Decode(buffer.ToArray(), resource));

        if (string.IsNullOrWhiteSpace(text))
        {
            throw new PromptIntegrityException($"Prompt kaynağı boş: {resource}");
        }

        string actual = Convert.ToHexStringLower(SHA256.HashData(StrictUtf8.GetBytes(text)));

        return actual == sha256
            ? text
            : throw new PromptIntegrityException($"Prompt kaynağı değiştirilmiş: {resource}");
    }

    /// <summary>Geçersiz bayt dizisini düzeltmeden reddeder.</summary>
    private static string Decode(byte[] bytes, string resource)
    {
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException exception)
        {
            throw new PromptIntegrityException($"Prompt kaynağı geçerli UTF-8 değil: {resource}", exception);
        }
    }

    /// <summary>
    /// Yalnız BOM, LF/CRLF ve sondaki satır sonu farkını giderir; başka hiçbir karakteri değiştirmez.
    /// </summary>
    private static string Canonical(string text) =>
        (text.StartsWith('\uFEFF') ? text[1..] : text)
            .Replace("\r\n", "\n")
            .TrimEnd('\n')
            .Replace("\n", "\r\n");
}
