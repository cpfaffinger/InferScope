using System.Diagnostics;
using System.Text;
using InferScope.Core.Models;
using InferScope.Core.Util;

namespace InferScope.Core.Providers;

/// <summary>A fully read HTTP response together with its captured exchange.</summary>
public sealed record CapturedResponse(HttpExchange Exchange, byte[] Body, string? MediaType)
{
    public bool IsSuccess => Exchange.StatusCode is >= 200 and < 300;

    public string BodyText => Encoding.UTF8.GetString(Body);
}

/// <summary>Sends requests and records them as <see cref="HttpExchange"/> objects.</summary>
public static class HttpCapture
{
    /// <summary>
    /// Sends <paramref name="request"/>, reads the full body and appends the exchange to <paramref name="sink"/>
    /// before sending, so even failed transports are visible in the debug view.
    /// </summary>
    public static async Task<CapturedResponse> SendAsync(
        HttpClient http,
        HttpRequestMessage request,
        string? requestBodyForLog,
        ICollection<HttpExchange> sink,
        CancellationToken cancellationToken)
    {
        var headers = request.Headers.Select(h => new KeyValuePair<string, string>(h.Key, string.Join(", ", h.Value))).ToList();
        if (request.Content is not null)
        {
            headers.AddRange(request.Content.Headers.Select(h => new KeyValuePair<string, string>(h.Key, string.Join(", ", h.Value))));
        }

        var exchange = new HttpExchange
        {
            Method = request.Method.Method,
            Url = Redactor.RedactUrl(request.RequestUri?.ToString() ?? string.Empty),
            RequestHeaders = Redactor.RedactHeaders(headers),
            RequestContentType = request.Content?.Headers.ContentType?.ToString(),
            RequestBody = requestBodyForLog,
            StartedAt = DateTimeOffset.Now,
        };
        lock (sink)
        {
            sink.Add(exchange);
        }

        var stopwatch = Stopwatch.StartNew();
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            exchange.HeadersMs = stopwatch.Elapsed.TotalMilliseconds;
            exchange.StatusCode = (int)response.StatusCode;
            exchange.ReasonPhrase = response.ReasonPhrase;

            var responseHeaders = response.Headers.Concat(response.Content.Headers)
                .Select(h => new KeyValuePair<string, string>(h.Key, string.Join(", ", h.Value)));
            exchange.ResponseHeaders = Redactor.RedactHeaders(responseHeaders);

            var body = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            exchange.DurationMs = stopwatch.Elapsed.TotalMilliseconds;
            exchange.ResponseBytes = body.LongLength;

            var mediaType = response.Content.Headers.ContentType?.MediaType;
            exchange.ResponseContentType = response.Content.Headers.ContentType?.ToString();
            exchange.ResponseBody = DescribeBody(body, mediaType);
            return new CapturedResponse(exchange, body, mediaType);
        }
        catch (Exception ex)
        {
            exchange.DurationMs = stopwatch.Elapsed.TotalMilliseconds;
            exchange.Error = ex is OperationCanceledException ? "Request was cancelled or timed out." : $"{ex.GetType().Name}: {ex.Message}";
            throw;
        }
    }

    internal static string DescribeBody(byte[] body, string? mediaType)
    {
        if (body.Length == 0)
        {
            return string.Empty;
        }

        if (IsTextual(mediaType, body))
        {
            var text = Encoding.UTF8.GetString(body);
            return JsonTools.IsValidJson(text) ? JsonTools.Elide(text) : text;
        }

        return $"<binary payload: {body.Length:N0} bytes, {mediaType ?? "unknown type"}>";
    }

    internal static bool IsTextual(string? mediaType, byte[] body)
    {
        if (mediaType is not null)
        {
            var mt = mediaType.ToLowerInvariant();
            if (mt.StartsWith("text/") || mt.Contains("json") || mt.Contains("xml") || mt.Contains("javascript") || mt.Contains("x-www-form-urlencoded"))
            {
                return true;
            }

            if (mt.StartsWith("audio/") || mt.StartsWith("image/") || mt.StartsWith("video/") || mt == "application/octet-stream")
            {
                return false;
            }
        }

        // Sniff: no NUL bytes in the first KB => text.
        var span = body.AsSpan(0, Math.Min(body.Length, 1024));
        return !span.Contains((byte)0);
    }
}
