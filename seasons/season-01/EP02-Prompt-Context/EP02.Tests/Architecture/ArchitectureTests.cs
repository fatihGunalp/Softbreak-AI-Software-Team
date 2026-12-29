using EP02.Core.Application.Services;

namespace EP02.Tests.Architecture;

/// <summary>
/// Katmanlar arası bağımlılık kurallarını doğrular.
/// </summary>
public sealed class ArchitectureTests
{
    /// <summary>
    /// Core katmanı dış kütüphanelere bağımlı olmamalıdır.
    /// </summary>
    [Fact]
    public void Core_yalniz_System_derlemelerine_bagimlidir()
    {
        var references = typeof(ConversationService).Assembly
            .GetReferencedAssemblies();

        Assert.All(references, r => Assert.StartsWith("System.", r.Name));
    }
}
