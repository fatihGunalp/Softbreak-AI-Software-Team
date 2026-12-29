using System.Xml.Linq;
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
    /// <summary>
    /// Her projenin başvuruları mimarinin izin verdiği listeyle aynı olmalıdır.
    /// Kullanılmayan başvuruları da yakalar.
    /// </summary>
    [Theory]
    [InlineData("EP02.Core", "")]
    [InlineData("EP02.Infrastructure", "EP02.Core,Microsoft.Agents.AI")]
    [InlineData("EP02.Cli", "EP02.Core,EP02.Infrastructure,Spectre.Console")]
    public void Proje_basvurulari_mimari_kurala_uyar(string project, string expected)
    {
        var actual = XDocument.Load(ProjectFile(project))
            .Descendants()
            .Where(e => e.Name.LocalName is "ProjectReference" or "PackageReference")
            .Select(e => e.Attribute("Include")!.Value)
            .Select(v => v.EndsWith(".csproj") ? Path.GetFileNameWithoutExtension(v.Replace('\\', '/')) : v)
            .Order(StringComparer.Ordinal);

        Assert.Equal(expected.Split(',', StringSplitOptions.RemoveEmptyEntries), actual);
    }

    /// <summary>
    /// Solution klasörünü yukarı doğru arayıp proje dosyasının yolunu bulur.
    /// </summary>
    private static string ProjectFile(string project)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null &&
               !File.Exists(Path.Combine(directory.FullName, "EP02-Prompt-Context.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, project, $"{project}.csproj");
    }
}
