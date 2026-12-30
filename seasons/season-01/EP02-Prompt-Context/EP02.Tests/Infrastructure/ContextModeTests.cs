using EP02.Core.Application.Services;
using EP02.Core.Contracts;
using EP02.Core.Roles;
using EP02.Infrastructure.Adapters.Outbound.Agents;
using EP02.Tests.TestDoubles;
using Microsoft.Extensions.AI;

namespace EP02.Tests.Infrastructure;

/// <summary>
/// Bağlam açık ve kapalıyken MAF'ın modele verdiği mesajları doğrular.
/// </summary>
public sealed class ContextModeTests
{
    private readonly RecordingChatClient _client = new();
    private readonly RoleConversationService _service;
    private int _answer;

    /// <summary>Her çağrıda numaralı cevap veren sahte modelle rol servisini kurar.</summary>
    public ContextModeTests()
    {
        _client.Respond = () => new ChatResponse(new ChatMessage(ChatRole.Assistant, $"c{++_answer}"));
        _service = new(TestPrompts.Catalog, p => new MafAgentRuntime(_client, p.Instructions));
    }

    /// <summary>Sözleşme: geçmiş varsayılan olarak gönderilir.</summary>
    [Fact]
    public void Varsayilan_gecmis_aciktir() => Assert.True(new AgentRequest("a").IncludeHistory);

    /// <summary>Açıkken geçmiş sıralı ve eksiksiz gider.</summary>
    [Fact]
    public async Task Acikken_gecmis_sirali_gider()
    {
        await On("u1");
        await On("u2");
        await On("u3");

        Assert.Equal("user:u1|assistant:c1|user:u2|assistant:c2|user:u3", Sent());
    }

    /// <summary>Kapalıyken yalnız güncel kullanıcı mesajı gider.</summary>
    [Fact]
    public async Task Kapaliyken_yalniz_guncel_mesaj_gider()
    {
        await On("u1");
        await Off("bagimsiz");

        Assert.Equal("user:bagimsiz", Sent());
    }

    /// <summary>Kapalı turlar asıl geçmişi ne siler ne de ona eklenir.</summary>
    [Fact]
    public async Task Tekrar_acinca_asil_gecmis_surer()
    {
        await On("u1");
        await Off("bagimsiz");
        await On("u2");

        Assert.Equal("user:u1|assistant:c1|user:u2", Sent());
    }

    /// <summary>Art arda kapalı mesajlar birbirini görmez.</summary>
    [Fact]
    public async Task Kapali_mesajlar_birbirinden_bagimsizdir()
    {
        await Off("x");
        await Off("y");

        Assert.Equal("user:y", Sent());
    }

    /// <summary>Sınır: ilk mesaj kapalıysa sonraki açık tur boş geçmişle başlar.</summary>
    [Fact]
    public async Task Ilk_mesaj_kapaliysa_acik_oturum_bos_baslar()
    {
        await Off("x");
        await On("u1");

        Assert.Equal("user:u1", Sent());
    }

    /// <summary>Talimat iki modda da her istekte bir kez gider ve geçmişe karışmaz.</summary>
    [Fact]
    public async Task Talimat_her_istekte_bir_kez_gider()
    {
        await On("u1");
        await Off("x");
        await On("u2");

        string instructions = TestPrompts.Catalog.For(AgentRole.Analyst).Instructions;
        Assert.Equal([instructions, instructions, instructions], _client.Instructions);
        Assert.All(_client.Calls, call => Assert.DoesNotContain(call, m => m.Role == ChatRole.System));
    }

    /// <summary>Kapalı turda hata veya iptal asıl geçmişi etkilemez.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Kapali_turda_hata_ve_iptal_gecmisi_etkilemez(bool cancel)
    {
        await On("u1");
        Func<ChatResponse> answer = _client.Respond;
        _client.Respond = () => throw (cancel ? new OperationCanceledException() : new InvalidOperationException());

        Assert.NotNull(await Record.ExceptionAsync(() => Off("bozuk")));
        _client.Respond = answer;
        await On("u2");

        Assert.Equal("user:u1|assistant:c1|user:u2", Sent());
    }

    /// <summary>Sınır: çağrıdan önce iptal edilmiş istek modele gitmez.</summary>
    [Fact]
    public async Task Onceden_iptal_edilen_kapali_istek_gitmez()
    {
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _service.SendAsync(new AgentRequest("x", IncludeHistory: false), cancellation.Token));

        Assert.Empty(_client.Calls);
    }

    /// <summary>Rol değişiminde talimat değişir; eski rolün geçmişi iki modda da taşınmaz.</summary>
    [Fact]
    public async Task Rol_gecmisleri_karismaz()
    {
        await On("analyst-bilgisi");
        _service.Select(AgentRole.Architect);
        await Off("x");

        Assert.Equal("user:x", Sent());
        Assert.Equal(TestPrompts.Catalog.For(AgentRole.Architect).Instructions, _client.Instructions[^1]);

        await On("u1");
        Assert.Equal("user:u1", Sent());
    }

    /// <summary>Boş mesaj kapalı modda da reddedilir.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Kapaliyken_bos_mesaj_reddedilir(string message)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Off(message));

        Assert.Empty(_client.Calls);
    }

    /// <summary>Geçmişle gönderir.</summary>
    private Task<AgentResult> On(string message) => _service.SendAsync(new AgentRequest(message));

    /// <summary>Geçmişsiz gönderir.</summary>
    private Task<AgentResult> Off(string message) =>
        _service.SendAsync(new AgentRequest(message, IncludeHistory: false));

    /// <summary>Son çağrıda modele giden mesajlar.</summary>
    private string Sent() => string.Join("|", _client.Calls[^1].Select(m => $"{m.Role.Value}:{m.Text}"));
}
