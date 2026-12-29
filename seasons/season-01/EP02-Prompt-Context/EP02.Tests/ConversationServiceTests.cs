using EP02.Core.Application.Services;
using EP02.Core.Contracts;

namespace EP02.Tests;

public sealed class ConversationServiceTests
{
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

    [Fact]
    public async Task Null_istek_reddedilir()
    {
        ConversationService service = new(new RecordingAgentRuntime());

        await Assert.ThrowsAsync<ArgumentNullException>(
            () => service.SendAsync(null!));
    }

    [Fact]
    public void Core_yalniz_System_derlemelerine_bagimlidir()
    {
        var references = typeof(ConversationService).Assembly
            .GetReferencedAssemblies();

        Assert.All(references, r => Assert.StartsWith("System.", r.Name));
    }
}
