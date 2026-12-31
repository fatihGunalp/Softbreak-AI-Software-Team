using EP02.Core.Roles;

namespace EP02.Core.Prompts;

/// <summary>
/// Prompt profillerini kimlik ve sürüme göre sunar. Bilinmeyen kimlik veya sürüm için başka profil döndürmez.
/// </summary>
public sealed class PromptCatalog
{
    /// <summary>Analyst profilinin kimliği.</summary>
    public const string AnalystId = "analyst";

    /// <summary>Architect profilinin kimliği.</summary>
    public const string ArchitectId = "architect";

    /// <summary>Developer profilinin kimliği.</summary>
    public const string DeveloperId = "developer";

    /// <summary>Kısa deney talimatlarının sürümü; karşılaştırma için korunur.</summary>
    public const string BaselineVersion = "1.0.0";

    /// <summary>Profesyonel iş analisti talimatının sürümü.</summary>
    public const string ProfessionalVersion = "2.0.0";

    private readonly Dictionary<(string Id, string Version), PromptProfile> _profiles = [];

    /// <summary>En az bir profil ister; aynı kimlik ve sürüm iki kez eklenemez.</summary>
    public PromptCatalog(params IReadOnlyList<PromptProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);

        if (profiles.Count == 0)
        {
            throw new ArgumentException("Katalog boş olamaz.", nameof(profiles));
        }

        foreach (PromptProfile profile in profiles)
        {
            ArgumentNullException.ThrowIfNull(profile, nameof(profiles));

            if (!_profiles.TryAdd((profile.Id, profile.Version), profile))
            {
                throw new ArgumentException(
                    $"Prompt yineleniyor: {profile.Id} {profile.Version}", nameof(profiles));
            }
        }
    }

    /// <summary>Rolün uygulamada kullanılan profilini döndürür; tanımsız rol için hata verir.</summary>
    public PromptProfile For(AgentRole role) => role switch
    {
        AgentRole.Analyst => Get(AnalystId, ProfessionalVersion),
        AgentRole.Architect => Get(ArchitectId, BaselineVersion),
        AgentRole.Developer => Get(DeveloperId, BaselineVersion),
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, "Tanımsız rol."),
    };

    /// <summary>Kimliği ve sürümü birebir eşleşen profili döndürür; yoksa hata verir.</summary>
    public PromptProfile Get(string id, string version)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);

        return _profiles.TryGetValue((id, version), out PromptProfile? profile)
            ? profile
            : throw new KeyNotFoundException($"Bilinmeyen prompt: {id} {version}");
    }
}
