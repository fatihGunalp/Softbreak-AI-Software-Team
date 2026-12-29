using EP02.Cli.Adapters.Inbound;

namespace EP02.Tests;

public sealed class ConsoleConversationAdapterTests
{
    [Theory]
    [InlineData("merhaba\n/exit\ngonderilmemeli\n")]
    [InlineData("merhaba\n  /EXIT  \ngonderilmemeli\n")]
    [InlineData("merhaba\n")]
    public async Task Cikis_komutu_veya_girdi_sonu_donguyu_bitirir(string input)
    {
        var (service, output) = await Run(input);

        Assert.Equal(["merhaba"], service.Messages);
        Assert.Contains("Ajan: cevap", output);
    }

    [Fact]
    public async Task Bos_satir_uyari_verir_ve_gonderilmez()
    {
        var (service, output) = await Run("\n   \n/exit\n");

        Assert.Empty(service.Messages);
        Assert.Equal(2, output.Split("Mesaj boş olamaz.").Length - 1);
    }

    private static async Task<(RecordingConversationService Service, string Output)> Run(
        string input)
    {
        TextReader originalIn = Console.In;
        TextWriter originalOut = Console.Out;
        using StringWriter output = new();
        RecordingConversationService service = new();

        try
        {
            Console.SetIn(new StringReader(input));
            Console.SetOut(output);
            await new ConsoleConversationAdapter(service).RunAsync();
        }
        finally
        {
            Console.SetIn(originalIn);
            Console.SetOut(originalOut);
        }

        return (service, output.ToString());
    }
}
