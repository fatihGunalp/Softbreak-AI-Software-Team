using EP02.Cli.Adapters.Inbound;
using EP02.Cli.Terminal;
using EP02.Core.Application.Services;
using EP02.Core.Contracts;
using EP02.Core.Prompts;
using EP02.Core.Roles;
using EP02.Infrastructure.Adapters.Outbound.Agents;
using EP02.Tests.TestDoubles;
using Spectre.Console;

namespace EP02.Tests.Cli;

/// <summary>
/// /role komutunu ve aktif rolün terminalde gösterilmesini doğrular.
/// </summary>
public sealed class RoleCommandTests
{
    private readonly RecordingChatClient _client = new();
    private readonly RecordingConversationView _view = new();
    private readonly RoleConversationService _service;

    /// <summary>Sahte modelli rol servisini kurar.</summary>
    public RoleCommandTests() =>
        _service = new(TestPrompts.Catalog, p => new MafAgentRuntime(_client, p.Instructions));

    /// <summary>Komut ve argüman ayrılır; argümanı yalnız /role alır.</summary>
    [Theory]
    [InlineData("/role", InputKind.Role, "")]
    [InlineData("  /ROLE   Architect  ", InputKind.Role, "Architect")]
    [InlineData("/role\tdeveloper", InputKind.Role, "developer")]
    [InlineData("/roles", InputKind.Unknown, "")]
    [InlineData("/help me", InputKind.Unknown, "me")]
    [InlineData("rol /role", InputKind.Message, "/role")]
    public void Rol_komutu_taninir(string line, InputKind kind, string argument)
    {
        Assert.Equal(kind, SlashCommands.Classify(line));
        Assert.Equal(argument, SlashCommands.Argument(line));
    }

    /// <summary>Argümansız komut aktif rolü ve seçenekleri gösterir.</summary>
    [Fact]
    public async Task Rol_komutu_aktif_rolu_gosterir()
    {
        await Run("/role");

        string info = Assert.Single(_view.Infos);
        Assert.Contains("Aktif rol: Analyst", info);
        Assert.Contains("Analyst, Architect, Developer", info);
    }

    /// <summary>Geçerli ad rolü değiştirir; komut modele gönderilmez.</summary>
    [Fact]
    public async Task Gecerli_ad_rolu_degistirir()
    {
        await Run("/role architect");

        Assert.Equal(AgentRole.Architect, _service.Current);
        Assert.Contains("Yeni konuşma başladı", Assert.Single(_view.Infos));
        Assert.Empty(_client.Calls);
    }

    /// <summary>Negatif ve sınır: geçersiz ad rolü ve geçmişi değiştirmez.</summary>
    [Theory]
    [InlineData("tester")]
    [InlineData("1")]
    [InlineData("analyst,developer")]
    [InlineData("architect fazla")]
    [InlineData("Arch")]
    public async Task Gecersiz_ad_hicbir_seyi_degistirmez(string name)
    {
        await Run("bir", $"/role {name}", "iki");

        Assert.Equal(AgentRole.Analyst, _service.Current);
        Assert.Contains("Geçersiz rol", Assert.Single(_view.Warnings));
        Assert.Equal(2, _client.Calls.Count);
        Assert.Equal(3, _client.Calls[1].Count);
    }

    /// <summary>Aktif rol yeniden seçilirse konuşmanın korunduğu bildirilir.</summary>
    [Fact]
    public async Task Ayni_rol_bildirilir()
    {
        await Run("/role analyst");

        Assert.Contains("zaten Analyst", Assert.Single(_view.Infos));
    }

    /// <summary>Düz girişte istem, değişen aktif rolü gösterir.</summary>
    [Fact]
    public async Task Duz_istem_aktif_rolu_gosterir()
    {
        StringWriter output = new();
        PlainMessageInput input = new(
            new StringReader("/role developer\n/exit\n"), output, () => _service.Current.ToString());

        await new ConsoleConversationAdapter(_service, input, _view, roles: _service).RunAsync();

        Assert.Contains("[Analyst] Mesajınızı yazın", output.ToString());
        Assert.Contains("[Developer] Mesajınızı yazın", output.ToString());
    }

    /// <summary>Giriş alanı aktif rolü durum çubuğunda gösterir; üst çizgide tekrar etmez.</summary>
    [Theory]
    [InlineData(80)]
    [InlineData(18)]
    public async Task Giris_alani_aktif_rolu_gosterir(int width)
    {
        (IAnsiConsole console, StringWriter output) = TextConsole.Create(width);
        ScriptedKeyInput keys = new(new ConsoleKeyInfo('\r', ConsoleKey.Enter, false, false, false));

        StatusBoard board = new();
        board.Update(new ConversationStatus(AgentRole.Architect, "1.0.0", 1, 0), includeHistory: true);

        await new PromptMessageInput(console, keys, board).ReadAsync(CancellationToken.None);

        Assert.Contains("Architect", output.ToString());
        Assert.DoesNotContain("Rol:", output.ToString());
    }

    /// <summary>Satırları rol seçimi bağlı adaptörde çalıştırır.</summary>
    private Task Run(params string[] lines) =>
        new ConsoleConversationAdapter(
            _service, new ScriptedMessageInput(lines), _view, roles: _service).RunAsync();
}
