using System.Net;

namespace EP02.Tests.TestDoubles;

/// <summary>
/// Katalog isteklerine hazır JSON dönen sahte HTTP katmanı.
/// </summary>
internal sealed class CatalogHttpHandler : HttpMessageHandler
{
    public const string Endpoints = """
        {"data":{"endpoints":[{"tag":"saglayici/fp8","quantization":"fp8","context_length":100000,
         "max_completion_tokens":32000,"supported_parameters":["max_tokens","reasoning"],
         "pricing":{"prompt":"0.000000075","completion":"0.0000003"}}]}}
        """;

    public const string Models = """{"data":[{"id":"m/x","reasoning":{"mandatory":false}}]}""";

    public string EndpointsJson { get; set; } = Endpoints;

    public string ModelsJson { get; set; } = Models;

    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

    public List<HttpRequestMessage> Requests { get; } = [];

    /// <summary>Anahtar doğrulama sorgusunun durum kodu; null ise bağlantı hatası üretilir.</summary>
    public HttpStatusCode? KeyStatus { get; set; } = HttpStatusCode.OK;

    public string KeyBody { get; set; } =
        """{"data":{"label":"sk-or-v1-ETIKET","limit":null,"limit_remaining":null,"usage":0.42}}""";

    /// <summary>Kredi sorgusunun durum kodu; varsayılan sıradan anahtarın aldığı 403'tür.</summary>
    public HttpStatusCode CreditStatus { get; set; } = HttpStatusCode.Forbidden;

    public string CreditBody { get; set; } = "HAM-GOVDE";

    /// <summary>Yola göre uç nokta veya model listesini döndürür.</summary>
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        Requests.Add(request);

        if (request.RequestUri!.AbsolutePath.EndsWith("/credits", StringComparison.Ordinal))
        {
            return Task.FromResult(new HttpResponseMessage(CreditStatus) { Content = new StringContent(CreditBody) });
        }

        if (request.RequestUri!.AbsolutePath.EndsWith("/key", StringComparison.Ordinal))
        {
            return KeyStatus is { } status
                ? Task.FromResult(new HttpResponseMessage(status)
                {
                    Content = new StringContent(status == HttpStatusCode.OK ? KeyBody : "HAM-GOVDE"),
                })
                : throw new HttpRequestException("HAM-GOVDE");
        }

        string json = request.RequestUri!.AbsolutePath.EndsWith("/endpoints", StringComparison.Ordinal)
            ? EndpointsJson
            : ModelsJson;

        return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(json) });
    }
}
