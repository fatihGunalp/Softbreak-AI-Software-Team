using EP02.Cli.Adapters.Inbound;
using EP02.Cli.Terminal;
using EP02.Tests.TestDoubles;

namespace EP02.Tests.Cli;

/// <summary>
/// Hata ve iptal (Ctrl+C) davranışını doğrular.
/// </summary>
public sealed class ErrorHandlingTests
{
    private readonly RecordingConversationView _view = new();

    /// <summary>
    /// Hata bildirilir, program sonraki mesajı işlemeye devam eder; hata ayrıntısı yazılmaz.
    /// </summary>
    [Theory]
    [InlineData(typeof(HttpRequestException), "bağlantı hatası")]
    [InlineData(typeof(TaskCanceledException), "zaman aşımı")]
    [InlineData(typeof(InvalidOperationException), "beklenmeyen hata")]
    public async Task Hata_bildirilir_ve_dongu_surer(Type type, string expected)
    {
        FailingConversationService service = new(
            () => throw (Exception)Activator.CreateInstance(type, "gizli-ayrinti")!);

        await Run(service, new ScriptedMessageInput("bir", "iki"));

        string error = Assert.Single(_view.Errors);
        Assert.Contains(expected, error);
        Assert.DoesNotContain("gizli-ayrinti", error);
        Assert.Equal(2, service.Calls);
        Assert.Equal(["cevap"], _view.Answers);
    }

    /// <summary>
    /// Cevap beklenirken iptal edilirse hata gösterilmez ve döngü kapanır.
    /// </summary>
    [Fact]
    public async Task Cevap_beklerken_iptal_donguyu_kapatir()
    {
        using CancellationTokenSource cancellation = new();
        FailingConversationService service = new(() =>
        {
            cancellation.Cancel();
            cancellation.Token.ThrowIfCancellationRequested();
        });

        await Run(service, new ScriptedMessageInput("bir", "iki"), cancellation.Token);

        Assert.Equal(1, service.Calls);
        Assert.Empty(_view.Errors);
        Assert.Contains("Çıkılıyor.", _view.Infos);
    }

    /// <summary>
    /// Girdi beklenirken iptal, takılmadan döngüyü kapatır.
    /// </summary>
    [Fact]
    public async Task Girdi_beklerken_iptal_donguyu_kapatir()
    {
        BlockingTextReader reader = new();
        using CancellationTokenSource cancellation = new(TimeSpan.FromMilliseconds(100));

        try
        {
            await Run(
                    new RecordingConversationService(),
                    new PlainMessageInput(reader, TextWriter.Null),
                    cancellation.Token)
                .WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            reader.Release();
        }

        Assert.Contains("Çıkılıyor.", _view.Infos);
    }

    /// <summary>
    /// Adaptörü verilen servis ve girişle çalıştırır.
    /// </summary>
    private Task Run(
        EP02.Core.Ports.Inbound.IConversationService service,
        IMessageInput input,
        CancellationToken cancellationToken = default) =>
        new ConsoleConversationAdapter(service, input, _view).RunAsync(cancellationToken);
}
