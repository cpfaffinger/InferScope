using InferScope.Core.Models;
using InferScope.Core.Testing;
using InferScope.Core.Tests.TestSupport;

namespace InferScope.Core.Tests.Testing;

public class AssertionEvaluatorTests
{
    private static AssertionResult Eval(AssertionType type, string? value, ExecutionResult result, bool ignoreCase = true, string? value2 = null, double? threshold = null, AssertionTarget target = AssertionTarget.Output) =>
        AssertionEvaluator.Evaluate(new AssertionDefinition { Type = type, Value = value, Value2 = value2, IgnoreCase = ignoreCase, Threshold = threshold, Target = target }, result);

    private static ExecutionResult Ok(string text) => TestData.Result(text);

    [Fact]
    public void Succeeded()
    {
        Assert.True(Eval(AssertionType.Succeeded, null, Ok("x")).Passed);

        var failed = TestData.Result(null, ResultStatus.Failed);
        failed.Error = "HTTP 500";
        var outcome = Eval(AssertionType.Succeeded, null, failed);
        Assert.False(outcome.Passed);
        Assert.Equal("HTTP 500", outcome.Message);

        Assert.Equal("Cancelled", Eval(AssertionType.Succeeded, null, TestData.Result(null, ResultStatus.Cancelled)).Message);
    }

    [Theory]
    [InlineData("Hello World", "world", true, true)]
    [InlineData("Hello World", "world", false, false)]
    [InlineData("Hello World", "World", false, true)]
    public void Contains(string text, string value, bool ignoreCase, bool expected) =>
        Assert.Equal(expected, Eval(AssertionType.Contains, value, Ok(text), ignoreCase).Passed);

    [Fact]
    public void Contains_FailureMessageShowsSnippet()
    {
        var outcome = Eval(AssertionType.Contains, "zzz", Ok("line one\nline two"));

        Assert.Equal("Not found in: line one line two", outcome.Message);
        Assert.Equal("output contains \"zzz\"", outcome.Description);
        Assert.Equal(AssertionType.Contains, outcome.Type);
        Assert.StartsWith("FAIL output contains", outcome.ToString());
    }

    [Fact]
    public void NotContains_WithoutValue_FailsWithClearMessage()
    {
        var outcome = Eval(AssertionType.NotContains, "", Ok("anything"));
        Assert.False(outcome.Passed);
        Assert.Equal("No value configured", outcome.Message);
    }

    [Fact]
    public void NotContains()
    {
        Assert.True(Eval(AssertionType.NotContains, "error", Ok("all good")).Passed);

        var longText = new string('a', 100) + "ERROR" + new string('b', 100);
        var outcome = Eval(AssertionType.NotContains, "error", Ok(longText));
        Assert.False(outcome.Passed);
        Assert.StartsWith("Found at position 100: …", outcome.Message);
        Assert.EndsWith("…", outcome.Message);
        Assert.True(Eval(AssertionType.NotContains, "error", Ok(longText), ignoreCase: false).Passed);
    }

    [Fact]
    public void ContainsAll_AndContainsAny()
    {
        var result = Ok("red green blue");

        Assert.True(Eval(AssertionType.ContainsAll, "red\n GREEN \n\nblue", result).Passed);
        var all = Eval(AssertionType.ContainsAll, "red\nyellow\npink", result);
        Assert.False(all.Passed);
        Assert.Equal("Missing: yellow, pink", all.Message);

        var any = Eval(AssertionType.ContainsAny, "yellow\nBlue", result);
        Assert.True(any.Passed);
        Assert.Equal("Found \"Blue\"", any.Message);
        Assert.False(Eval(AssertionType.ContainsAny, "yellow\npink", result).Passed);
    }

    [Fact]
    public void Equals_IsTrimmed()
    {
        Assert.True(Eval(AssertionType.Equals, " paris ", Ok("  Paris\n")).Passed);
        Assert.False(Eval(AssertionType.Equals, "paris", Ok("Paris"), ignoreCase: false).Passed);
        Assert.False(Eval(AssertionType.Equals, "paris", Ok("Paris, France")).Passed);
    }

    [Fact]
    public void OneOf()
    {
        Assert.True(Eval(AssertionType.OneOf, "positive\nnegative\nneutral", Ok(" Negative ")).Passed);
        var outcome = Eval(AssertionType.OneOf, "positive\nnegative", Ok("mixed"));
        Assert.False(outcome.Passed);
        Assert.Equal("Actual: mixed", outcome.Message);
    }

    [Fact]
    public void StartsWith_AndEndsWith()
    {
        var result = Ok("  {\"a\":1}  \n");

        Assert.True(Eval(AssertionType.StartsWith, "{", result).Passed);
        Assert.True(Eval(AssertionType.EndsWith, "}", result).Passed);
        Assert.False(Eval(AssertionType.StartsWith, "[", result).Passed);
        var end = Eval(AssertionType.EndsWith, "]", Ok(new string('x', 100)));
        Assert.False(end.Passed);
        Assert.Equal("Actual end: …" + new string('x', 60), end.Message);
    }

    [Fact]
    public void Regex_AndNotRegex()
    {
        var result = Ok("Order #12345 confirmed\nTotal: 9.99");

        var match = Eval(AssertionType.Regex, @"#\d{5}", result);
        Assert.True(match.Passed);
        Assert.Equal("Matched \"#12345\"", match.Message);
        Assert.True(Eval(AssertionType.Regex, "^total", result).Passed); // multiline + ignore case
        Assert.False(Eval(AssertionType.Regex, "^total", result, ignoreCase: false).Passed);
        Assert.True(Eval(AssertionType.NotRegex, "refund", result).Passed);
        var notRegex = Eval(AssertionType.NotRegex, @"\d+\.\d+", result);
        Assert.False(notRegex.Passed);
        Assert.Equal("Matched \"9.99\"", notRegex.Message);
    }

    [Theory]
    [InlineData(AssertionType.Regex)]
    [InlineData(AssertionType.NotRegex)]
    public void InvalidRegex_IsAssertionError(AssertionType type)
    {
        var outcome = Eval(type, "([unclosed", Ok("text"));

        Assert.False(outcome.Passed);
        Assert.StartsWith("Assertion error:", outcome.Message);
    }

    [Fact]
    public void IsJson()
    {
        Assert.True(Eval(AssertionType.IsJson, null, Ok("Sure:\n```json\n{\"a\":1}\n```")).Passed);
        var outcome = Eval(AssertionType.IsJson, null, Ok("not json at all"));
        Assert.False(outcome.Passed);
        Assert.StartsWith("Not valid JSON", outcome.Message);
    }

    [Fact]
    public void JsonPathExists_AndEquals()
    {
        var result = Ok("""Result: {"user":{"name":"Ada","tags":["x","y"],"age":36,"admin":true,"score":1.50}} done""");

        Assert.True(Eval(AssertionType.JsonPathExists, "$.user.tags[1]", result).Passed);
        Assert.False(Eval(AssertionType.JsonPathExists, "$.user.email", result).Passed);
        Assert.Equal("Path $.user.email not found", Eval(AssertionType.JsonPathExists, "$.user.email", result).Message);

        var name = Eval(AssertionType.JsonPathEquals, "$.user.name", result, value2: "ada");
        Assert.True(name.Passed);
        Assert.Equal("$.user.name = Ada", name.Message);
        Assert.False(Eval(AssertionType.JsonPathEquals, "$.user.name", result, ignoreCase: false, value2: "ada").Passed);
        Assert.True(Eval(AssertionType.JsonPathEquals, "user.age", result, value2: "36.0").Passed);
        Assert.True(Eval(AssertionType.JsonPathEquals, "$.user.score", result, value2: "1.5").Passed);
        Assert.True(Eval(AssertionType.JsonPathEquals, "$.user.admin", result, value2: "true").Passed);
        Assert.True(Eval(AssertionType.JsonPathEquals, "$.user.tags", result, value2: "[\"x\",\"y\"]").Passed);
        var mismatch = Eval(AssertionType.JsonPathEquals, "$.user.age", result, value2: "37");
        Assert.False(mismatch.Passed);
        Assert.Equal("$.user.age = 36, expected 37", mismatch.Message);
        Assert.Equal("Path $.missing not found", Eval(AssertionType.JsonPathEquals, "$.missing", result, value2: "1").Message);
        Assert.False(Eval(AssertionType.JsonPathEquals, "$.user.name", result).Passed); // Value2 null => ""
    }

    [Theory]
    [InlineData(AssertionType.JsonPathExists)]
    [InlineData(AssertionType.JsonPathEquals)]
    public void JsonPath_OnNonJsonOutput(AssertionType type)
    {
        var outcome = Eval(type, "$.a", Ok("plain text"), value2: "1");

        Assert.False(outcome.Passed);
        Assert.Equal("Output is not valid JSON", outcome.Message);
    }

    [Fact]
    public void MinLength_MaxLength()
    {
        var result = Ok("12345");

        Assert.True(Eval(AssertionType.MinLength, "5", result).Passed);
        Assert.Equal("Length 5 < 6", Eval(AssertionType.MinLength, "6", result).Message);
        Assert.True(Eval(AssertionType.MaxLength, " 5 ", result).Passed);
        Assert.Equal("Length 5 > 4", Eval(AssertionType.MaxLength, "4", result).Message);
    }

    [Theory]
    [InlineData(AssertionType.MinLength, "five")]
    [InlineData(AssertionType.MaxLength, "1.5")]
    [InlineData(AssertionType.MaxLatencyMs, "fast")]
    [InlineData(AssertionType.MaxCostUsd, "$1")]
    [InlineData(AssertionType.MaxOutputTokens, "")]
    [InlineData(AssertionType.HttpStatus, "OK")]
    public void InvalidNumbers_AreAssertionErrors(AssertionType type, string value)
    {
        var result = Ok("text");
        result.LatencyMs = 1;

        var outcome = Eval(type, value, result);

        Assert.False(outcome.Passed);
        Assert.StartsWith("Assertion error:", outcome.Message);
    }

    [Fact]
    public void MaxLatencyMs()
    {
        var result = Ok("x");
        result.LatencyMs = 1234.4;

        Assert.True(Eval(AssertionType.MaxLatencyMs, "1500", result).Passed);
        Assert.Equal("1234 ms > 1000 ms", Eval(AssertionType.MaxLatencyMs, "1000", result).Message);

        var failed = TestData.Result(null, ResultStatus.Failed);
        failed.LatencyMs = 10;
        Assert.True(Eval(AssertionType.MaxLatencyMs, "100", failed).Passed); // budget checks still apply to failures
        Assert.False(Eval(AssertionType.MaxLatencyMs, "100", Ok("x")).Passed); // unknown latency
    }

    [Fact]
    public void MaxCostUsd()
    {
        var result = Ok("x");
        Assert.Equal("Cost unknown (no pricing or usage data)", Eval(AssertionType.MaxCostUsd, "0.01", result).Message);

        result.CostUsd = 0.0042m;
        Assert.True(Eval(AssertionType.MaxCostUsd, "0.01", result).Passed);
        Assert.False(Eval(AssertionType.MaxCostUsd, "0.001", result).Passed);
    }

    [Fact]
    public void MaxOutputTokens()
    {
        var result = Ok("x");
        Assert.Equal("Output tokens unknown", Eval(AssertionType.MaxOutputTokens, "10", result).Message);

        result.Usage.OutputTokens = 10;
        Assert.True(Eval(AssertionType.MaxOutputTokens, "10", result).Passed);
        Assert.Equal("10 > 9 tokens", Eval(AssertionType.MaxOutputTokens, "9", result).Message);
    }

    [Fact]
    public void HttpStatus()
    {
        var result = Ok("x");
        Assert.Equal("HTTP none", Eval(AssertionType.HttpStatus, "200", result).Message);

        result.Exchanges.Add(new HttpExchange { StatusCode = 401 });
        result.Exchanges.Add(new HttpExchange { StatusCode = 200 });
        Assert.True(Eval(AssertionType.HttpStatus, "200", result).Passed);
        Assert.Equal("HTTP 200", Eval(AssertionType.HttpStatus, "201", result).Message);
    }

    [Fact]
    public void Similarity()
    {
        var result = Ok("The quick brown fox");

        Assert.True(Eval(AssertionType.Similarity, "the quick brown fox", result).Passed);
        Assert.False(Eval(AssertionType.Similarity, "the quick brown fox", result, ignoreCase: false, threshold: 0.99).Passed);
        Assert.True(Eval(AssertionType.Similarity, "The quick brown cat", result).Passed); // default threshold 0.8
        var low = Eval(AssertionType.Similarity, "completely different", result, threshold: 0.9);
        Assert.False(low.Passed);
        Assert.StartsWith("Similarity", low.Message);
    }

    [Fact]
    public void Targets_ReasoningAndRawResponse()
    {
        var result = Ok("final answer");
        result.ReasoningText = "first I considered X";
        result.Exchanges.Add(new HttpExchange { StatusCode = 200, ResponseBody = """{"model":"gpt-4o-2024"}""" });

        Assert.True(Eval(AssertionType.Contains, "considered", result, target: AssertionTarget.Reasoning).Passed);
        Assert.False(Eval(AssertionType.Contains, "considered", result).Passed);
        Assert.True(Eval(AssertionType.JsonPathEquals, "$.model", result, value2: "gpt-4o-2024", target: AssertionTarget.RawResponse).Passed);
        Assert.Equal("reasoning contains \"considered\"", Eval(AssertionType.Contains, "considered", result, target: AssertionTarget.Reasoning).Description);

        var empty = Ok("x");
        Assert.Equal(string.Empty, AssertionEvaluator.SelectText(AssertionTarget.Reasoning, empty));
        Assert.Equal(string.Empty, AssertionEvaluator.SelectText(AssertionTarget.RawResponse, empty));
    }

    [Fact]
    public void ContentAssertionsOnFailedRequests_ExplainTheError()
    {
        var failed = TestData.Result(null, ResultStatus.Failed);
        failed.Error = "HTTP 429 Too Many Requests: slow down";

        var outcome = Eval(AssertionType.NotContains, "anything", failed);

        Assert.False(outcome.Passed);
        Assert.Equal("No output: HTTP 429 Too Many Requests: slow down", outcome.Message);
        Assert.Equal("No output: Cancelled", Eval(AssertionType.Contains, "x", TestData.Result(null, ResultStatus.Cancelled)).Message);

        // A failed request that still produced text is evaluated normally.
        var partial = TestData.Result("partial text", ResultStatus.Failed);
        Assert.True(Eval(AssertionType.Contains, "partial", partial).Passed);
    }

    [Fact]
    public void EmptyOutputSnippet()
    {
        var outcome = Eval(AssertionType.Contains, "x", Ok(string.Empty));

        Assert.Equal("Not found in: (empty)", outcome.Message);
    }

    [Fact]
    public void UnknownType_Fails()
    {
        var outcome = AssertionEvaluator.Evaluate(new AssertionDefinition { Type = (AssertionType)999 }, Ok("x"));

        Assert.False(outcome.Passed);
        Assert.Equal("Unknown assertion type 999", outcome.Message);
    }

    [Fact]
    public void CustomDescription_IsUsed()
    {
        var outcome = AssertionEvaluator.Evaluate(new AssertionDefinition { Type = AssertionType.Succeeded, Description = "API is up" }, Ok("x"));

        Assert.Equal("API is up", outcome.Description);
        Assert.Equal("PASS API is up: Succeeded", outcome.ToString());
    }
}
