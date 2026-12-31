using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;

namespace EP02.Tests.TestDoubles;

/// <summary>
/// Yalnız sahte ağla çalışan testlerde kullanılan P07 kaydı; gerçek onay değildir.
/// </summary>
internal static class TestApprovals
{
    public static readonly P07Approval P07 = new("TEST-YALNIZ-SAHTE-AG");
}
