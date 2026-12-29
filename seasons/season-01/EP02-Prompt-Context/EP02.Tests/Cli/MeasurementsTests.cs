using EP02.Cli.Adapters.Inbound;
using EP02.Cli.Terminal;
using EP02.Core.Contracts;
using EP02.Tests.TestDoubles;

namespace EP02.Tests.Cli;

/// <summary>
/// Ölçüm satırını ve oturum toplamını doğrular.
/// </summary>
public sealed class MeasurementsTests
{
    /// <summary>
    /// Bildirilen değerler yazılır; muhakeme token'ı ayrı gösterilir.
    /// </summary>
    [Fact]
    public void Olcum_satiri_bildirilen_degerleri_yazar()
    {
        AgentResult result = new("c", new TokenUsage(11, 7, 18, 2), "stop")
        {
            CostUsd = 0.000123m,
            Duration = TimeSpan.FromSeconds(1.5),
        };

        Assert.Equal(
            "Girdi: 11 · Çıktı: 7 (muhakeme 2) · Maliyet: 0,000123 $ · Süre: 1,50 sn",
            Measurements.Line(result));
    }

    /// <summary>
    /// Ölçülmeyen değer sıfır değil N/A yazılır.
    /// </summary>
    [Fact]
    public void Olculmeyen_deger_NA_yazilir() =>
        Assert.Equal(
            "Girdi: N/A · Çıktı: N/A · Maliyet: N/A · Süre: N/A",
            Measurements.Line(new AgentResult("c", null, null)));

    /// <summary>
    /// Toplamda eksik ölçüm ve başarısız istek gizlenmez.
    /// </summary>
    [Fact]
    public void Toplam_eksik_olcumu_belirtir()
    {
        SessionUsage usage = new();
        usage.Add(new AgentResult("a", new TokenUsage(10, 5, 15, null), null) { CostUsd = 0.5m });
        usage.Add(new AgentResult("b", null, null));
        usage.AddFailure();

        IReadOnlyList<string> rows = usage.Summary();

        Assert.Equal("Cevap: 2 · Başarısız istek: 1", rows[0]);
        Assert.Equal("Girdi token : 10 (1 cevapta bildirilmedi)", rows[1]);
        Assert.Equal("Maliyet     : 0,500000 $ (1 cevapta bildirilmedi)", rows[3]);
    }

    /// <summary>
    /// Cevabın altına ölçüm yazılır ve /usage modele gitmeden toplamı gösterir.
    /// </summary>
    [Fact]
    public async Task Olcum_satiri_ve_usage_komutu()
    {
        RecordingConversationService service = new();
        RecordingConversationView view = new();

        await new ConsoleConversationAdapter(
            service, new ScriptedMessageInput("merhaba", "/usage"), view).RunAsync();

        Assert.Single(service.Messages);
        Assert.Single(view.Measured);
        Assert.Contains("Cevap: 1 · Başarısız istek: 0", view.Infos);
        Assert.Contains("Maliyet     : N/A", view.Infos);
    }
}
