using EP02.Core.Prompts;
using EP02.Infrastructure.Adapters.Outbound.Prompts;

namespace EP02.Tests.TestDoubles;

/// <summary>Testlerin kullandığı, uygulamayla aynı gömülü kaynaklardan yüklenen katalog.</summary>
internal static class TestPrompts
{
    public static readonly PromptCatalog Catalog = EmbeddedPromptLoader.Load();
}
