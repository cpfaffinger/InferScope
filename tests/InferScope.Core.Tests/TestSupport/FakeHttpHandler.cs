using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace InferScope.Core.Tests.TestSupport;

/// <summary>A request as seen by <see cref="FakeHttpHandler"/> (headers and body are captured before the response is produced).</summary>
public sealed class RecordedRequest
{
    public required HttpMethod Method { get; init; }

    public required Uri Uri { get; init; }

    public required IReadOnlyDictionary<string, string> Headers { get; init; }

    public string? ContentType { get; init; }

    public byte[] BodyBytes { get; init; } = [];

    public string Body => Encoding.UTF8.GetString(BodyBytes);

    public string Path => Uri.AbsolutePath;

    public JsonObject JsonBody => JsonNode.Parse(Body)!.AsObject();

    public string? Header(string name) => Headers.TryGetValue(name, out var v) ? v : null;

    public override string ToString() => $"{Method} {Uri}";
}

/// <summary>Records requests and returns scripted responses; tracks the maximum number of concurrent requests.</summary>
public sealed class FakeHttpHandler : HttpMessageHandler
{
    private readonly Func<RecordedRequest, CancellationToken, Task<HttpResponseMessage>> responder;
    private readonly List<RecordedRequest> requests = [];
    private int inFlight;
    private int maxInFlight;

    public FakeHttpHandler(Func<RecordedRequest, CancellationToken, Task<HttpResponseMessage>> responder)
    {
        this.responder = responder;
    }

    public FakeHttpHandler(Func<RecordedRequest, HttpResponseMessage> responder)
        : this((r, _) => Task.FromResult(responder(r)))
    {
    }

    public IReadOnlyList<RecordedRequest> Requests
    {
        get
        {
            lock (requests)
            {
                return requests.ToList();
            }
        }
    }

    public int MaxInFlight => Volatile.Read(ref maxInFlight);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var h in request.Headers)
        {
            headers[h.Key] = string.Join(", ", h.Value);
        }

        byte[] body = [];
        if (request.Content is not null)
        {
            foreach (var h in request.Content.Headers)
            {
                headers[h.Key] = string.Join(", ", h.Value);
            }

            body = await request.Content.ReadAsByteArrayAsync(cancellationToken);
        }

        var recorded = new RecordedRequest
        {
            Method = request.Method,
            Uri = request.RequestUri!,
            Headers = headers,
            ContentType = request.Content?.Headers.ContentType?.ToString(),
            BodyBytes = body,
        };
        lock (requests)
        {
            requests.Add(recorded);
        }

        var now = Interlocked.Increment(ref inFlight);
        int snapshot;
        do
        {
            snapshot = Volatile.Read(ref maxInFlight);
            if (now <= snapshot)
            {
                break;
            }
        }
        while (Interlocked.CompareExchange(ref maxInFlight, now, snapshot) != snapshot);

        try
        {
            var response = await responder(recorded, cancellationToken);
            response.RequestMessage ??= request;
            return response;
        }
        finally
        {
            Interlocked.Decrement(ref inFlight);
        }
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Bytes(byte[] bytes, string mediaType, HttpStatusCode status = HttpStatusCode.OK)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        return new HttpResponseMessage(status) { Content = content };
    }

    public static HttpResponseMessage Text(string text, string mediaType = "text/plain", HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(text, Encoding.UTF8, mediaType) };

    public static HttpResponseMessage NoRoute(RecordedRequest r) =>
        Json($$$"""{"error":{"message":"No route for {{{r.Method}}} {{{r.Uri}}}"}}""", HttpStatusCode.NotFound);
}
