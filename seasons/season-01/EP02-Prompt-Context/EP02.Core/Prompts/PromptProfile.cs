namespace EP02.Core.Prompts;

/// <summary>
/// Sürümlü, değiştirilemez bir sistem talimatı.
/// </summary>
public sealed record PromptProfile
{
    /// <summary>Kimlik, sürüm ve talimat boş olamaz.</summary>
    public PromptProfile(string id, string version, string instructions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        ArgumentException.ThrowIfNullOrWhiteSpace(instructions);

        Id = id;
        Version = version;
        Instructions = instructions;
    }

    /// <summary>Katalogda profili seçmek için kullanılan kimlik.</summary>
    public string Id { get; }

    /// <summary>Talimat metninin sürümü.</summary>
    public string Version { get; }

    /// <summary>Modele verilen sistem talimatı.</summary>
    public string Instructions { get; }
}
