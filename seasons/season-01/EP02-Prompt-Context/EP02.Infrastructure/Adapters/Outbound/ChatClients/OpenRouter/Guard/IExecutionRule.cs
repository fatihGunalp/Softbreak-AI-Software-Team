namespace EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;

/// <summary>
/// İstek gönderilmeden önce denetlenen tek bir kural.
/// </summary>
public interface IExecutionRule
{
    /// <summary>Kural sağlanmıyorsa ret nedenini, sağlanıyorsa null döndürür.</summary>
    string? Check(ReservationContext context);
}
