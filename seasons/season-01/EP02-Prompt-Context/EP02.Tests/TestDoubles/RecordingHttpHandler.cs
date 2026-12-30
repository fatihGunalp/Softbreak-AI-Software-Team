using System.Net;
using System.Text;

namespace EP02.Tests.TestDoubles;

/// <summary>
/// Ağa çıkmadan istekleri kaydeden ve hazır cevap dönen sahte HTTP katmanı.
/// </summary>
internal sealed class RecordingHttpHandler : HttpMessageHandler
{
    public const string Success = """
        {"id":"gen-1","model":"m/x","provider":"P",
         "choices":[{"finish_reason":"stop","message":{"role":"assistant","content":"cevap"}}],
         "usage":{"prompt_tokens":11,"completion_tokens":7,"total_tokens":18,
                  "completion_tokens_details":{"reasoning_tokens":2},"cost":0.000123}}
        """;

    public List<(HttpMethod Method, Uri? Uri, string Body)> Requests { get; } = [];

    public List<string?> Authorizations { get; } = [];

    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

    public string Response { get; set; } = Success;

    public Exception? Failure { get; set; }

    public TimeSpan Delay { get; set; }

    /// <summary>İsteği kaydeder, sonra hata fırlatır veya hazır cevabı döndürür.</summary>
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        string body = await request.Content!.ReadAsStringAsync(cancellationToken);
        Requests.Add((request.Method, request.RequestUri, body));
        Authorizations.Add(request.Headers.Authorization?.ToString());

        await Task.Delay(Delay, cancellationToken);

        if (Failure is not null)
        {
            throw Failure;
        }

        return new HttpResponseMessage(Status)
        {
            Content = new StringContent(Response, Encoding.UTF8, "application/json"),
        };
    }
}
