using System.Text;
using System.Text.Json.Nodes;
using InferScope.Core.Models;
using InferScope.Core.Providers;
using InferScope.Core.Tests.TestSupport;

namespace InferScope.Core.Tests.Providers;

public class ProviderSupportTests
{
    [Theory]
    [InlineData("a.png", "image/png")]
    [InlineData("a.JPEG", "image/jpeg")]
    [InlineData("a.jpg", "image/jpeg")]
    [InlineData("a.gif", "image/gif")]
    [InlineData("a.webp", "image/webp")]
    [InlineData("a.bmp", "image/bmp")]
    [InlineData("a.tiff", "application/octet-stream")]
    public void GuessImageMime(string path, string expected) => Assert.Equal(expected, ProviderSupport.GuessImageMime(path));

    [Theory]
    [InlineData("a.mp3", "audio/mpeg")]
    [InlineData("a.wav", "audio/wav")]
    [InlineData("a.ogg", "audio/ogg")]
    [InlineData("a.oga", "audio/ogg")]
    [InlineData("a.flac", "audio/flac")]
    [InlineData("a.M4A", "audio/mp4")]
    [InlineData("a.webm", "audio/webm")]
    [InlineData("a.aac", "audio/aac")]
    [InlineData("a.mid", "application/octet-stream")]
    public void GuessAudioMime(string path, string expected) => Assert.Equal(expected, ProviderSupport.GuessAudioMime(path));

    [Theory]
    [InlineData(null, "audio/mpeg")]
    [InlineData("MP3", "audio/mpeg")]
    [InlineData("wav", "audio/wav")]
    [InlineData("opus", "audio/ogg")]
    [InlineData("ogg", "audio/ogg")]
    [InlineData("flac", "audio/flac")]
    [InlineData("aac", "audio/aac")]
    [InlineData("pcm", "audio/pcm")]
    [InlineData("amr", "application/octet-stream")]
    public void AudioMimeForFormat(string? format, string expected) => Assert.Equal(expected, ProviderSupport.AudioMimeForFormat(format));

    [Fact]
    public void FromDataUriOrUrl()
    {
        Assert.Null(ProviderSupport.FromDataUriOrUrl(null, "image/png"));
        Assert.Null(ProviderSupport.FromDataUriOrUrl(" ", "image/png"));
        Assert.Null(ProviderSupport.FromDataUriOrUrl("data:image/png;base64", "image/png"));

        var data = ProviderSupport.FromDataUriOrUrl("DATA:image/gif;base64,R0lG", "image/png")!;
        Assert.Equal("image/gif", data.MimeType);
        Assert.Equal("R0lG", data.Base64Data);
        Assert.Null(data.Url);

        var url = ProviderSupport.FromDataUriOrUrl("https://x.test/a.png", "image/webp")!;
        Assert.Equal("image/webp", url.MimeType);
        Assert.Equal("https://x.test/a.png", url.Url);
        Assert.Null(url.Base64Data);
    }

    [Fact]
    public async Task DownloadMedia_SkipsWhenNothingToDownload()
    {
        var handler = new FakeHttpHandler(FakeHttpHandler.NoRoute);
        var http = new HttpClient(handler);
        var sink = new List<HttpExchange>();

        await ProviderSupport.DownloadMediaAsync(http, new MediaArtifact { Base64Data = "AA==", Url = "https://x.test/a" }, sink, CancellationToken.None);
        await ProviderSupport.DownloadMediaAsync(http, new MediaArtifact(), sink, CancellationToken.None);
        await ProviderSupport.DownloadMediaAsync(http, new MediaArtifact { Url = "relative/path.png" }, sink, CancellationToken.None);

        Assert.Empty(handler.Requests);
        Assert.Empty(sink);
    }

    [Fact]
    public void JsonRequest_ElidesBodyForLog()
    {
        var body = new JsonObject { ["model"] = "m", ["input"] = new string('A', 2000) };

        using var request = ProviderSupport.JsonRequest(HttpMethod.Post, "https://x.test/v1/embeddings", body, out var log);

        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);
        Assert.Contains("chars elided", log);
        Assert.Same(InferScope.Core.Persistence.JsonDefaults.Options, ProviderSupport.Options);
    }

    [Fact]
    public void SetBearer_IgnoresBlankKeys()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://x.test");

        ProviderSupport.SetBearer(request, "  ");
        Assert.Null(request.Headers.Authorization);

        ProviderSupport.SetBearer(request, "k");
        Assert.Equal("Bearer k", request.Headers.Authorization!.ToString());
    }

    [Fact]
    public void ExtractError_EmptyBody()
    {
        var response = new CapturedResponse(new HttpExchange { StatusCode = 503, ReasonPhrase = "Service Unavailable" }, [], "text/plain");

        Assert.Equal("HTTP 503 Service Unavailable: (no error message)", ProviderSupport.ExtractError(response));
        Assert.False(response.IsSuccess);
    }

    [Theory]
    [InlineData("application/json; charset=utf-8", true)]
    [InlineData("text/event-stream", true)]
    [InlineData("application/xml", true)]
    [InlineData("application/javascript", true)]
    [InlineData("application/x-www-form-urlencoded", true)]
    [InlineData("audio/wav", false)]
    [InlineData("image/png", false)]
    [InlineData("video/mp4", false)]
    [InlineData("application/octet-stream", false)]
    public void IsTextual_ByMediaType(string mediaType, bool expected) =>
        Assert.Equal(expected, HttpCapture.IsTextual(mediaType, [0, 1, 2]));

    [Fact]
    public void IsTextual_SniffsUnknownTypes()
    {
        Assert.True(HttpCapture.IsTextual(null, Encoding.UTF8.GetBytes("hello")));
        Assert.True(HttpCapture.IsTextual("application/vnd.custom", Encoding.UTF8.GetBytes("hello")));
        Assert.False(HttpCapture.IsTextual(null, [0x49, 0x00, 0x33]));
    }

    [Fact]
    public void DescribeBody()
    {
        Assert.Equal(string.Empty, HttpCapture.DescribeBody([], "application/json"));
        Assert.Equal("plain text", HttpCapture.DescribeBody(Encoding.UTF8.GetBytes("plain text"), "text/plain"));
        Assert.Equal("{\n  \"a\": 1\n}", HttpCapture.DescribeBody(Encoding.UTF8.GetBytes("""{"a":1}"""), "application/json").ReplaceLineEndings("\n"));
        Assert.Equal("<binary payload: 3 bytes, unknown type>", HttpCapture.DescribeBody([0, 0, 0], null));
    }

    [Fact]
    public async Task HttpCapture_RecordsContentHeadersAndRedactsQueryKeys()
    {
        var handler = new FakeHttpHandler(_ => FakeHttpHandler.Json("{}"));
        var http = new HttpClient(handler);
        var sink = new List<HttpExchange>();
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://g.test/v1/models?key=AIzaSyABCDEFGHIJKLMNOP")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("x-goog-api-key", "AIzaSyABCDEFGHIJKLMNOP");

        var response = await HttpCapture.SendAsync(http, request, "{}", sink, CancellationToken.None);

        Assert.True(response.IsSuccess);
        Assert.Equal("application/json", response.MediaType);
        Assert.Equal("{}", response.BodyText);
        var exchange = Assert.Single(sink);
        Assert.Equal("https://g.test/v1/models?key=AIza…MNOP", exchange.Url);
        Assert.Equal("AIza…MNOP", exchange.RequestHeaders["x-goog-api-key"]);
        Assert.StartsWith("application/json", exchange.RequestHeaders["Content-Type"]);
        Assert.StartsWith("application/json", exchange.ResponseContentType);
        Assert.Equal(2, exchange.ResponseBytes);
        Assert.Equal("OK", exchange.ReasonPhrase);
        Assert.Equal("{}", exchange.RequestBody);
        Assert.True(exchange.StartedAt > DateTimeOffset.MinValue);
    }
}
