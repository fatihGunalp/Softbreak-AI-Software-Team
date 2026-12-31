namespace EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;

/// <summary>
/// Oturumun onayını, sayaçlarını ve harcamasını tutar. Hiçbir şeyi diske yazmaz.
/// </summary>
public sealed class ExecutionGuard(P07Approval? p07, params IExecutionRule[] additionalRules)
{
    // Temel kurallar çıkarılamaz; dışarıdan yalnız ek kural eklenerek koruma sıkılaştırılır.
    private readonly IExecutionRule[] _rules =
    [
        new CallLimitRule(),
        new InputLimitRule(),
        new ContextCapacityRule(),
        new BudgetRule(),
        .. additionalRules,
    ];

    private readonly Lock _gate = new();
    private (OpenRouterOptions Settings, ExecutionPolicy Policy)? _approval;
    private bool _inFlight;

    public int Calls { get; private set; }

    public decimal SpentUsd { get; private set; }

    /// <summary>Maliyeti bilinmeyen bir denemeden sonra true olur ve oturum boyunca kalır.</summary>
    public bool IsBlocked { get; private set; }

    /// <summary>Onaylı çalışma politikası; onay yoksa null. Yalnız görüntüleme içindir.</summary>
    public ExecutionPolicy? Policy
    {
        get
        {
            lock (_gate)
            {
                return _approval?.Policy;
            }
        }
    }

    /// <summary>
    /// Bu oturumda artık istek gönderilemiyorsa nedeni, gönderilebiliyorsa null.
    /// </summary>
    public string? ClosedReason
    {
        get
        {
            lock (_gate)
            {
                if (IsBlocked)
                {
                    return "İsteğin maliyeti bilinmiyor.";
                }

                return _approval is var (_, policy) && Calls >= policy.MaxCalls
                    ? "Çağrı sınırı doldu."
                    : null;
            }
        }
    }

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
            // Ağdan önceki kesin kapı: P07 kaydı yoksa oturum onayı olsa da istek gitmez.
            if (p07 is null)
            {
                throw new ExecutionDeniedException("P07 onayı kayıtlı değil; canlı model çağrısı kapalı.");
            }

            if (_approval is not var (settings, policy))
            {
                throw new ExecutionDeniedException("Canlı çağrı için onay yok.");
            }

            // P07 kaydı varlığıyla yetmez: oturum ayarı onaylanan sınırların içinde olmalıdır.
            if (p07.Violation(settings, policy) is { } excess)
            {
                throw new ExecutionDeniedException(excess);
            }

            if (IsBlocked)
            {
                throw new ExecutionDeniedException("Önceki isteğin maliyeti bilinmiyor; yeni istek gönderilmez.");
            }

            if (_inFlight)
            {
                throw new ExecutionDeniedException("Süren bir istek var.");
            }

            int input = RequestInspector.Inspect(body, settings);
            ReservationContext context = new(settings, policy, input, Calls, SpentUsd);

            foreach (IExecutionRule rule in _rules)
            {
                if (rule.Check(context) is { } reason)
                {
                    throw new ExecutionDeniedException(reason)
                    {
                        IsSizeLimit = rule is InputLimitRule or ContextCapacityRule,
                    };
                }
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
