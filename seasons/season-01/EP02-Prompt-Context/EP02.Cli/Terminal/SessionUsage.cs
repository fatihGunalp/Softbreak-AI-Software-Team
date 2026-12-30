using EP02.Core.Contracts;

namespace EP02.Cli.Terminal;

/// <summary>
/// Oturumdaki cevapların toplam ölçümlerini tutar. Diske yazılmaz.
/// </summary>
public sealed class SessionUsage
{
    private readonly List<AgentResult> _results = [];
    private int _failed;

    /// <summary>Başarılı cevabı ekler.</summary>
    public void Add(AgentResult result) => _results.Add(result);

    /// <summary>Cevap alınamayan isteği sayar; maliyeti bilinmez.</summary>
    public void AddFailure() => _failed++;

    /// <summary>Toplamları sıfırlar; DEMO ve canlı ölçümleri karışmasın diye mod geçişinde kullanılır.</summary>
    public void Clear()
    {
        _results.Clear();
        _failed = 0;
    }

    /// <summary>
    /// Toplamları satır satır döndürür. Eksik ölçüm varsa kaç cevapta bildirilmediği yazılır.
    /// </summary>
    public IReadOnlyList<string> Summary(bool live = false) =>
    [
        $"Cevap: {_results.Count} · Başarısız istek: {_failed}",
        "Girdi token : " + Total(r => r.Usage?.InputTokens, v => Measurements.Count((long)v)),
        "Çıktı token : " + Total(r => r.Usage?.OutputTokens, v => Measurements.Count((long)v)),
        // Canlıda harcama korumadan gösterilir; ikinci bir maliyet toplamı yazılmaz.
        .. live
            ? (string[])["Başarısız isteklerin tokenları toplamlara dahil değildir."]
            : ["Maliyet     : " + Total(r => r.CostUsd, v => Measurements.Cost(v)),
                "Başarısız isteklerin token ve maliyeti toplamlara dahil değildir."],
    ];

    /// <summary>Bildirilen değerleri toplar; hiçbiri bildirilmediyse N/A döner.</summary>
    private string Total(Func<AgentResult, decimal?> select, Func<decimal, string> format)
    {
        List<decimal> known = [.. _results.Select(select).OfType<decimal>()];
        int missing = _results.Count - known.Count;

        if (known.Count == 0)
        {
            return "N/A";
        }

        string total = format(known.Sum());
        return missing == 0 ? total : $"{total} ({missing} cevapta bildirilmedi)";
    }
}
