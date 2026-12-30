namespace EP02.Tests.TestDoubles;

/// <summary>
/// İsteğin yetki başlığını kaydedip bir sonraki katmana iletir.
/// </summary>
internal sealed class AuthorizationProbe(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    public string? Authorization { get; private set; }

    /// <summary>Başlığı okur ve isteği iletir.</summary>
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        Authorization = request.Headers.Authorization?.ToString();
        return base.SendAsync(request, cancellationToken);
    }
}
