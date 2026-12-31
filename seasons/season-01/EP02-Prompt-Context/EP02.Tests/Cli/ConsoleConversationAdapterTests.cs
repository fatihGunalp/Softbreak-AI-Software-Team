using EP02.Cli.Adapters.Inbound;
using EP02.Tests.TestDoubles;

namespace EP02.Tests.Cli;

/// <summary>
/// Konsol döngüsünün girdi davranışını doğrular.
/// </summary>
public sealed class ConsoleConversationAdapterTests
{
    private readonly RecordingConversationService _service = new();
    private readonly RecordingConversationView _view = new();

    /// <summary>
    /// "/exit" komutu veya girdinin bitmesi döngüyü sonlandırır.
    /// </summary>
    [Theory]
    [InlineData("merhaba", "/exit", "gonderilmemeli")]
    [InlineData("merhaba", "  /EXIT  ", "gonderilmemeli")]
    [InlineData("merhaba")]
    public async Task Cikis_komutu_veya_girdi_sonu_donguyu_bitirir(params string[] lines)
    {
        await Run(lines);

        Assert.Equal(["merhaba"], _service.Messages);
        Assert.Equal(["cevap"], _view.Answers);
    }

    /// <summary>
    /// Boş satır uyarı gösterir ve ajana gönderilmez.
    /// </summary>
    [Fact]
    public async Task Bos_satir_uyari_verir_ve_gonderilmez()
    {
        await Run("", "   ");

        Assert.Empty(_service.Messages);
        Assert.Equal(2, _view.Warnings.Count);
    }

    /// <summary>
    /// Yerel ve bilinmeyen komutlar modele gönderilmez.
    /// </summary>
    [Fact]
    public async Task Komutlar_modele_gonderilmez()
    {
        await Run("/help", "/clear", "/yok");

        Assert.Empty(_service.Messages);
        Assert.Equal(1, _view.Clears);
        Assert.Contains(_view.Infos, i => i.StartsWith("/exit"));
        Assert.Single(_view.Warnings);
    }

    /// <summary>
    /// Adaptörü verilen satırlarla çalıştırır.
    /// </summary>
    private Task Run(params string[] lines) =>
        new ConsoleConversationAdapter(_service, new ScriptedMessageInput(lines), _view).RunAsync();
}
