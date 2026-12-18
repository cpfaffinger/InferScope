using System.Text.Json;
using InferScope.Core.Testing;

namespace InferScope.Core.Tests.Testing;

public class JsonHelpersTests
{
    [Theory]
    [InlineData("""{"a":1}""", """{"a":1}""")]
    [InlineData("  [1,2,3]  ", "[1,2,3]")]
    [InlineData("\"just a string\"", "\"just a string\"")]
    [InlineData("Here you go:\n```json\n{\"ok\": true}\n```\nAnything else?", "{\"ok\": true}")]
    [InlineData("```\n[1, 2]\n```", "[1, 2]")]
    [InlineData("The answer is {\"x\": {\"y\": 2}} as requested.", "{\"x\": {\"y\": 2}}")]
    [InlineData("List: [\"a\", \"b\"] end", "[\"a\", \"b\"]")]
    public void JsonExtractor_Finds(string text, string expected)
    {
        Assert.True(JsonExtractor.TryExtract(text, out var json));
        Assert.Equal(expected, json);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("no json here")]
    [InlineData("{ not: valid }")]
    [InlineData("``` unterminated fence {")]
    [InlineData("} reversed {")]
    [InlineData("```json\n{broken\n``` and {\"fixed\":1}")] // first-to-last brace span is not valid JSON
    public void JsonExtractor_Rejects(string? text)
    {
        Assert.False(JsonExtractor.TryExtract(text, out var json));
        Assert.Null(json);
    }

    private static readonly JsonDocument Doc = JsonDocument.Parse(
        """{"a":{"b":[10,20,{"c":"deep"}],"key with space":"v","x.y":1},"list":[1,2,3],"n":null}""");

    [Theory]
    [InlineData("$", "{")]
    [InlineData("", "{")]
    [InlineData("$.a.b[0]", "10")]
    [InlineData("a.b[1]", "20")]
    [InlineData("$.a.b[2].c", "deep")]
    [InlineData("$.a.b[-1].c", "deep")]
    [InlineData("$.list[-3]", "1")]
    [InlineData("$['a']['key with space']", "v")]
    [InlineData("$[\"a\"][\"x.y\"]", "1")]
    [InlineData("$.a['b'][ 1 ]", "20")]
    [InlineData("$.n", "null")]
    public void JsonPathLite_Selects(string path, string expectedStart)
    {
        Assert.True(JsonPathLite.TrySelect(Doc.RootElement, path, out var element));
        Assert.StartsWith(expectedStart, JsonPathLite.ToComparableString(element));
    }

    [Theory]
    [InlineData("$.missing")]
    [InlineData("$.a.b[3]")]
    [InlineData("$.a.b[-4]")]
    [InlineData("$.a[0]")]
    [InlineData("$.list.length")]
    [InlineData("$.a.b[2].c.d")]
    [InlineData("$..a")]
    [InlineData("$.a[")]
    [InlineData("$.a[abc]")]
    [InlineData("$.a['unterminated]")]
    [InlineData("$.a b")]
    [InlineData("$.a['b']c")]
    public void JsonPathLite_Rejects(string path) =>
        Assert.False(JsonPathLite.TrySelect(Doc.RootElement, path, out _));

    [Fact]
    public void JsonPathLite_NullPathMeansRoot()
    {
        Assert.True(JsonPathLite.TrySelect(Doc.RootElement, null!, out var element));
        Assert.Equal(JsonValueKind.Object, element.ValueKind);
    }

    [Fact]
    public void ToComparableString_AllKinds()
    {
        using var doc = JsonDocument.Parse("""["s",true,false,null,1.25,1e3,{"k":1},[1]]""");
        var items = doc.RootElement.EnumerateArray().Select(JsonPathLite.ToComparableString).ToList();

        Assert.Equal("s", items[0]);
        Assert.Equal("true", items[1]);
        Assert.Equal("false", items[2]);
        Assert.Equal("null", items[3]);
        Assert.Equal("1.25", items[4]);
        Assert.Equal("1000", items[5]);
        Assert.Equal("""{"k":1}""", items[6]);
        Assert.Equal("[1]", items[7]);
    }
}

public class AssertionDefinitionTests
{
    [Theory]
    [InlineData(AssertionType.Succeeded, "Request succeeds")]
    [InlineData(AssertionType.Contains, "output contains \"v\"")]
    [InlineData(AssertionType.NotContains, "output does not contain \"v\"")]
    [InlineData(AssertionType.ContainsAll, "output contains all of [v]")]
    [InlineData(AssertionType.ContainsAny, "output contains any of [v]")]
    [InlineData(AssertionType.Equals, "output equals \"v\"")]
    [InlineData(AssertionType.OneOf, "output is one of [v]")]
    [InlineData(AssertionType.StartsWith, "output starts with \"v\"")]
    [InlineData(AssertionType.EndsWith, "output ends with \"v\"")]
    [InlineData(AssertionType.Regex, "output matches /v/")]
    [InlineData(AssertionType.NotRegex, "output does not match /v/")]
    [InlineData(AssertionType.IsJson, "output is valid JSON")]
    [InlineData(AssertionType.JsonPathExists, "JSON path v exists")]
    [InlineData(AssertionType.JsonPathEquals, "JSON path v = \"w\"")]
    [InlineData(AssertionType.MinLength, "output length ≥ v")]
    [InlineData(AssertionType.MaxLength, "output length ≤ v")]
    [InlineData(AssertionType.MaxLatencyMs, "latency ≤ v ms")]
    [InlineData(AssertionType.MaxCostUsd, "cost ≤ $v")]
    [InlineData(AssertionType.MaxOutputTokens, "output tokens ≤ v")]
    [InlineData(AssertionType.HttpStatus, "HTTP status = v")]
    [InlineData(AssertionType.Similarity, "output similarity to reference ≥ 0.8")]
    public void Describe_AllTypes(AssertionType type, string expected)
    {
        var definition = new AssertionDefinition { Type = type, Value = "v", Value2 = "w" };

        Assert.Equal(expected, definition.Describe());
        Assert.Equal(expected, definition.DisplayText);
    }

    [Fact]
    public void Describe_AllEnumValuesAreHandled()
    {
        foreach (var type in Enum.GetValues<AssertionType>())
        {
            Assert.NotEqual(type.ToString(), new AssertionDefinition { Type = type, Value = "v" }.Describe());
        }
    }

    [Fact]
    public void Describe_CaseSensitivityTargetsAndMultiValues()
    {
        Assert.Equal("reasoning contains \"x\" (case-sensitive)",
            new AssertionDefinition { Type = AssertionType.Contains, Value = "x", IgnoreCase = false, Target = AssertionTarget.Reasoning }.Describe());
        Assert.Equal("raw response contains all of [a, b, c]",
            new AssertionDefinition { Type = AssertionType.ContainsAll, Value = "a\n b \n\nc", Target = AssertionTarget.RawResponse }.Describe());
        Assert.Equal("output similarity to reference ≥ 0.95",
            new AssertionDefinition { Type = AssertionType.Similarity, Threshold = 0.95 }.Describe());
        Assert.Equal("output contains \"\"", new AssertionDefinition { Type = AssertionType.Contains }.Describe());
        Assert.Equal("999", new AssertionDefinition { Type = (AssertionType)999 }.Describe());
    }

    [Fact]
    public void DisplayText_PrefersDescription_AndCloneIsIndependent()
    {
        var original = new AssertionDefinition { Type = AssertionType.Regex, Value = "a+", Description = "  " };
        Assert.Equal("output matches /a+/", original.DisplayText);

        original.Description = "custom";
        var clone = original.Clone();
        clone.Value = "b+";

        Assert.Equal("custom", clone.DisplayText);
        Assert.Equal("a+", original.Value);
        Assert.Equal(AssertionType.Regex, clone.Type);
    }

    [Fact]
    public void Lines_SplitsAndTrims()
    {
        Assert.Equal(new[] { "a", "b" }, AssertionDefinition.Lines(" a \r\n\n b "));
        Assert.Empty(AssertionDefinition.Lines(null));
    }
}
