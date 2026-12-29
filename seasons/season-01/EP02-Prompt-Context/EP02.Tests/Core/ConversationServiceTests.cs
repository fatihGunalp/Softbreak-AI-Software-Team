using EP02.Core.Application.Services;
using EP02.Core.Contracts;
using EP02.Tests.TestDoubles;

namespace EP02.Tests.Core;

/// <summary>
/// Konuşma servisinin kurallarını doğrular.
/// </summary>
public sealed class ConversationServiceTests
{
    /// <summary>
    /// İstek ve iptal belirteci ajana değiştirilmeden gider; cevap aynen döner.
    /// </summary>
    [Fact]
    public async Task Istek_ve_iptal_belirteci_aynen_iletilir()
    {
        RecordingAgentRuntime runtime = new();
        using CancellationTokenSource cancellation = new();
        AgentRequest request = new("merhaba");

        AgentResult result = await new ConversationService(runtime)
            .SendAsync(request, cancellation.Token);

        var call = Assert.Single(runtime.Calls);
        Assert.Same(request, call.Request);
        Assert.Equal(cancellation.Token, call.Token);
        Assert.Same(runtime.Result, result);
    }

    /// <summary>
    /// Boş mesaj hata verir ve ajan hiç çağrılmaz.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Bos_mesaj_reddedilir_ve_ajan_cagrilmaz(string? message)
    {
        RecordingAgentRuntime runtime = new();
        ConversationService service = new(runtime);

        await Assert.ThrowsAnyAsync<ArgumentException>(
            () => service.SendAsync(new AgentRequest(message!)));

        Assert.Empty(runtime.Calls);
    }

    /// <summary>
    /// İstek verilmezse (null) hata oluşur.
    /// </summary>
    [Fact]
    public async Task Null_istek_reddedilir()
    {
        ConversationService service = new(new RecordingAgentRuntime());

        await Assert.ThrowsAsync<ArgumentNullException>(
            () => service.SendAsync(null!));
    }
}
