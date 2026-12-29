namespace EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;

/// <summary>
/// Oturumun onayını, sayaçlarını ve harcamasını tutar. Hiçbir şeyi diske yazmaz.
/// </summary>
public sealed class ExecutionGuard
{
    private readonly Lock _gate = new();
    private (OpenRouterOptions Settings, ExecutionPolicy Policy)? _approval;
    private bool _inFlight;

    public int Calls { get; private set; }

    public decimal SpentUsd { get; private set; }

    /// <summary>Maliyeti bilinmeyen bir denemeden sonra true olur ve oturum boyunca kalır.</summary>
    public bool IsBlocked { get; private set; }

    /// <summary>Onaylanan bekleme süresi.</summary>
    internal TimeSpan Timeout => _approval?.Policy.Timeout ?? TimeSpan.Zero;

    /// <summary>
    /// İnsan onayını kaydeder; oturum başında bir kez çağrılır. Seçim veya sınır değişirse
    /// yeniden onay gerekir. Sayaçlar ve blok korunur.
    /// </summary>
    public void Approve(OpenRouterOptions settings, ExecutionPolicy policy)
    {
        settings.Validate();
        policy.Validate();

        lock (_gate)
        {
            _approval = (settings, policy);
        }
    }

    /// <summary>Onayı kaldırır.</summary>
    public void Revoke()
    {
        lock (_gate)
        {
            _approval = null;
        }
    }

    /// <summary>
    /// Bütün kurallar sağlanırsa bir çağrı hakkı ayırır; sağlanmazsa hata verir.
    /// </summary>
    internal void Reserve(ReadOnlyMemory<byte> body)
    {
        lock (_gate)
        {
            if (_approval is not var (settings, policy))
            {
                throw new ExecutionDeniedException("Canlı çağrı için onay yok.");
            }

            if (IsBlocked)
            {
                throw new ExecutionDeniedException("Önceki isteğin maliyeti bilinmiyor; yeni istek gönderilmez.");
            }

            if (_inFlight)
            {
                throw new ExecutionDeniedException("Süren bir istek var.");
            }

            if (Calls >= policy.MaxCalls)
            {
                throw new ExecutionDeniedException("Çağrı sayısı sınırına ulaşıldı.");
            }

            int input = RequestInspector.Inspect(body, settings);

            if (input > policy.MaxInputTokens)
            {
                throw new ExecutionDeniedException("Girdi sınırı aşılıyor.");
            }

            if (policy.ContextLength is not { } context || (long)input + settings.MaxOutputTokens > context)
            {
                throw new ExecutionDeniedException("Bağlam kapasitesi bilinmiyor veya yetersiz.");
            }

            if (policy.PromptPrice is not { } prompt || policy.CompletionPrice is not { } completion)
            {
                throw new ExecutionDeniedException("Fiyat bilinmiyor.");
            }

            if (SpentUsd + input * prompt + settings.MaxOutputTokens * completion > policy.BudgetUsd)
            {
                throw new ExecutionDeniedException("Bütçe aşılabilir.");
            }

            Calls++;
            _inFlight = true;
        }
    }

    /// <summary>Denemenin maliyetini işler; bilinmiyorsa sonraki istekleri bloke eder.</summary>
    internal void Report(decimal? cost)
    {
        lock (_gate)
        {
            _inFlight = false;

            if (cost is { } value and >= 0)
            {
                SpentUsd += value;
            }
            else
            {
                IsBlocked = true;
            }
        }
    }
}
