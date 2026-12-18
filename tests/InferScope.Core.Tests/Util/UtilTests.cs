using InferScope.Core.Util;

namespace InferScope.Core.Tests.Util;

public class RedactorTests
{
    [Theory]
    [InlineData("Authorization", true)]
    [InlineData("proxy-authorization", true)]
    [InlineData("X-API-Key", true)]
    [InlineData("x-goog-api-key", true)]
    [InlineData("api-key", true)]
    [InlineData("Cookie", true)]
    [InlineData("Set-Cookie", true)]
    [InlineData("OpenAI-Organization", true)]
    [InlineData("x-auth-token", true)]
    [InlineData("x-session-token", true)]
    [InlineData("x-client-secret", true)]
    [InlineData("x-custom-api-key", true)]
    [InlineData("x-ratelimit-remaining-tokens", false)]
    [InlineData("x-ratelimit-limit-tokens", false)]
    [InlineData("anthropic-ratelimit-tokens-remaining", false)]
    [InlineData("Content-Type", false)]
    [InlineData("x-request-id", false)]
    public void IsSensitiveHeader(string name, bool expected) => Assert.Equal(expected, Redactor.IsSensitiveHeader(name));

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("abc", "••••")]
    [InlineData("123456789012", "••••")]
    [InlineData("Bearer short", "Bearer ••••")]
    [InlineData("Bearer sk-1234567890abcdef", "Bearer sk-1…cdef")]
    [InlineData("sk-ant-api03-abcdefghijklmnop", "sk-a…mnop")]
    [InlineData("averyveryverylongscheme token-value", "aver…alue")]
    public void MaskSecret(string? value, string expected) => Assert.Equal(expected, Redactor.MaskSecret(value));

    [Fact]
    public void RedactHeaders_MasksOnlySensitiveValues()
    {
        var redacted = Redactor.RedactHeaders(
        [
            new("Authorization", "Bearer sk-1234567890abcdef"),
            new("x-ratelimit-remaining-tokens", "149984"),
            new("Content-Type", "application/json"),
            new("x-api-key", "sk-ant-1234567890"),
        ]);

        Assert.Equal("Bearer sk-1…cdef", redacted["authorization"]);
        Assert.Equal("149984", redacted["X-RateLimit-Remaining-Tokens"]);
        Assert.Equal("application/json", redacted["content-type"]);
        Assert.Equal("sk-a…7890", redacted["x-api-key"]);
    }

    [Theory]
    [InlineData("https://g.test/v1beta/models?key=AIzaSyABCDEFGHIJKLMNOP&alt=json", "https://g.test/v1beta/models?key=AIza…MNOP&alt=json")]
    [InlineData("https://x.test/a?api_key=short", "https://x.test/a?api_key=••••")]
    [InlineData("https://x.test/a?x=1&ApiKey=0123456789abcdef#frag", "https://x.test/a?x=1&ApiKey=0123…cdef#frag")]
    [InlineData("https://x.test/a?api-key=s&token=t&access_token=u", "https://x.test/a?api-key=••••&token=••••&access_token=••••")]
    [InlineData("https://x.test/a?monkey=1&mykey=2", "https://x.test/a?monkey=1&mykey=2")]
    [InlineData("https://x.test/key=1", "https://x.test/key=1")]
    public void RedactUrl(string url, string expected) => Assert.Equal(expected, Redactor.RedactUrl(url));
}

public class UrlBuilderTests
{
    [Theory]
    [InlineData("https://api.test/v1", "models", "https://api.test/v1/models")]
    [InlineData("https://api.test/v1/", "/models", "https://api.test/v1/models")]
    [InlineData("  https://api.test/v1//  ", "  /chat/completions ", "https://api.test/v1/chat/completions")]
    [InlineData("https://api.test/v1", "", "https://api.test/v1")]
    [InlineData("https://api.test/v1", null, "https://api.test/v1")]
    public void Combine(string baseUrl, string? path, string expected) => Assert.Equal(expected, UrlBuilder.Combine(baseUrl, path!));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Combine_EmptyBase_Throws(string? baseUrl) =>
        Assert.Throws<ArgumentException>(() => UrlBuilder.Combine(baseUrl!, "models"));

    [Theory]
    [InlineData("https://api.openai.com/v1", true)]
    [InlineData("http://localhost:11434/v1", true)]
    [InlineData("  https://x.test  ", true)]
    [InlineData("https://", false)]
    [InlineData("ftp://files.test", false)]
    [InlineData("file:///c:/temp/x.png", false)]
    [InlineData("not a url", false)]
    [InlineData("/relative/path", false)]
    [InlineData(null, false)]
    public void IsValidHttpUrl(string? url, bool expected) => Assert.Equal(expected, UrlBuilder.IsValidHttpUrl(url));
}

public class TextDiffTests
{
    [Fact]
    public void Diff_WordLevel()
    {
        var segments = TextDiff.Diff("the cat sat", "the dog sat");

        Assert.Equal(
            new[]
            {
                new DiffSegment(DiffKind.Equal, "the "),
                new DiffSegment(DiffKind.Deleted, "cat"),
                new DiffSegment(DiffKind.Inserted, "dog"),
                new DiffSegment(DiffKind.Equal, " sat"),
            },
            segments);
    }

    [Theory]
    [InlineData("The quick brown fox jumps.", "A quick red fox jumped!")]
    [InlineData("", "only right")]
    [InlineData("only left", "")]
    [InlineData("same text", "same text")]
    [InlineData("line one\nline two\n", "line one\nline 2\nline three\n")]
    public void Diff_ReconstructsBothSides(string left, string right)
    {
        var segments = TextDiff.Diff(left, right);

        Assert.Equal(left, string.Concat(segments.Where(s => s.Kind != DiffKind.Inserted).Select(s => s.Text)));
        Assert.Equal(right, string.Concat(segments.Where(s => s.Kind != DiffKind.Deleted).Select(s => s.Text)));
        for (var i = 1; i < segments.Count; i++)
        {
            Assert.NotEqual(segments[i - 1].Kind, segments[i].Kind); // adjacent segments are coalesced
        }
    }

    [Fact]
    public void Diff_NullsAndTrailingParts()
    {
        Assert.Empty(TextDiff.Diff(null, null));
        Assert.Equal(new[] { new DiffSegment(DiffKind.Inserted, "abc") }, TextDiff.Diff(null, "abc"));
        Assert.Equal(new[] { new DiffSegment(DiffKind.Deleted, "abc") }, TextDiff.Diff("abc", null));
        Assert.Equal(new[] { new DiffSegment(DiffKind.Equal, "same") }, TextDiff.Diff("same", "same"));
    }

    [Fact]
    public void Diff_VeryLargeInputs_FallBackToCoarseDiff()
    {
        var big = string.Concat(Enumerable.Repeat("word ", 2100));
        var other = big + "tail";

        Assert.Equal(new[] { new DiffSegment(DiffKind.Equal, big) }, TextDiff.Diff(big, big));
        Assert.Equal(new[] { new DiffSegment(DiffKind.Deleted, big), new DiffSegment(DiffKind.Inserted, other) }, TextDiff.Diff(big, other));
    }

    [Fact]
    public void Tokenize_SplitsWordsWhitespaceAndPunctuation() =>
        Assert.Equal(new[] { "Hello", ",", "  ", "world", "!" }, TextDiff.Tokenize("Hello,  world!"));

    [Theory]
    [InlineData("", "", false, 1.0)]
    [InlineData(null, null, false, 1.0)]
    [InlineData("abc", "abc", false, 1.0)]
    [InlineData("  abc ", "abc", false, 1.0)]
    [InlineData("ABC", "abc", true, 1.0)]
    [InlineData("ABC", "abc", false, 0.0)]
    [InlineData("kitten", "sitting", false, 1 - (3.0 / 7))]
    [InlineData("abc", "", false, 0.0)]
    public void Similarity(string? left, string? right, bool ignoreCase, double expected) =>
        Assert.Equal(expected, TextDiff.Similarity(left, right, ignoreCase), 10);

    [Fact]
    public void Similarity_CapsInputLength()
    {
        var prefix = new string('a', 5000);

        Assert.Equal(1.0, TextDiff.Similarity(prefix + "xyz", prefix + "123"));
    }

    [Theory]
    [InlineData("", "abc", 3)]
    [InlineData("abc", "", 3)]
    [InlineData("kitten", "sitting", 3)]
    [InlineData("flaw", "lawn", 2)]
    [InlineData("same", "same", 0)]
    public void Levenshtein(string a, string b, int expected) => Assert.Equal(expected, TextDiff.Levenshtein(a, b));
}
