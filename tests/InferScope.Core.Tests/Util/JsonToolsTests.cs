using System.Text.Json;
using System.Text.Json.Nodes;
using InferScope.Core.Util;

namespace InferScope.Core.Tests.Util;

public class JsonToolsTests
{
    [Fact]
    public void Pretty_IndentsValidJson_AndKeepsInvalidInput()
    {
        Assert.Equal("{\n  \"a\": [\n    1\n  ],\n  \"text\": \"ü <b>\"\n}", JsonTools.Pretty("""{"a":[1],"text":"ü <b>"}""").ReplaceLineEndings("\n"));
        Assert.Equal("not json", JsonTools.Pretty("not json"));
        Assert.Equal(string.Empty, JsonTools.Pretty(null));
        Assert.Equal("  ", JsonTools.Pretty("  "));
        Assert.Equal("null", JsonTools.Pretty("null"));
    }

    [Theory]
    [InlineData("""{"a":1}""", true)]
    [InlineData("""{"a":1,}""", true)]
    [InlineData("""{"a":1 /* comment */}""", true)]
    [InlineData("42", true)]
    [InlineData("{a:1}", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsValidJson(string? text, bool expected) => Assert.Equal(expected, JsonTools.IsValidJson(text));

    [Fact]
    public void TryParseNode_AndSerialize()
    {
        Assert.True(JsonTools.TryParseNode("[1]", out var node));
        Assert.IsType<JsonArray>(node);
        Assert.False(JsonTools.TryParseNode("[", out node));
        Assert.Null(node);
        Assert.False(JsonTools.TryParseNode(" ", out _));
        Assert.Equal("null", JsonTools.Serialize(null));
    }

    [Fact]
    public void Elide_ShortensDataUrisAndBase64_ButNotProse()
    {
        var dataUri = "data:image/png;base64," + new string('A', 600);
        var base64 = new string('Q', 700) + "==";
        var prose = string.Join(" ", Enumerable.Repeat("word", 200));
        var json = new JsonObject
        {
            ["image"] = dataUri,
            ["nested"] = new JsonObject { ["audio"] = base64, ["short"] = "abc" },
            ["list"] = new JsonArray(base64, "keep", new JsonObject { ["deep"] = dataUri }),
            ["prose"] = prose,
        }.ToJsonString();

        var elided = JsonTools.Elide(json);
        using var doc = JsonDocument.Parse(elided);
        var root = doc.RootElement;

        Assert.StartsWith(dataUri[..48] + "… [", root.GetProperty("image").GetString());
        Assert.EndsWith("chars elided]", root.GetProperty("image").GetString());
        Assert.Contains("chars elided", root.GetProperty("nested").GetProperty("audio").GetString());
        Assert.Equal("abc", root.GetProperty("nested").GetProperty("short").GetString());
        Assert.Contains("chars elided", root.GetProperty("list")[0].GetString());
        Assert.Equal("keep", root.GetProperty("list")[1].GetString());
        Assert.Contains("chars elided", root.GetProperty("list")[2].GetProperty("deep").GetString());
        Assert.Equal(prose, root.GetProperty("prose").GetString());
        Assert.True(elided.Length < 2000, $"elided length {elided.Length}");
    }

    [Fact]
    public void Elide_LongNumberArrays()
    {
        var longArray = new JsonArray(Enumerable.Range(0, 100).Select(i => (JsonNode)JsonValue.Create(i * 0.5)).ToArray());
        var shortArray = new JsonArray(Enumerable.Range(0, 64).Select(i => (JsonNode)JsonValue.Create(i)).ToArray());
        var mixed = new JsonArray(Enumerable.Range(0, 80).Select(i => (JsonNode)(i == 5 ? JsonValue.Create("x") : JsonValue.Create(i))).ToArray());
        var json = new JsonObject { ["embedding"] = longArray, ["short"] = shortArray, ["mixed"] = mixed }.ToJsonString();

        using var doc = JsonDocument.Parse(JsonTools.Elide(json));
        var embedding = doc.RootElement.GetProperty("embedding");

        Assert.Equal(9, embedding.GetArrayLength());
        Assert.Equal(3.5, embedding[7].GetDouble());
        Assert.Equal("… [92 more numbers elided]", embedding[8].GetString());
        Assert.Equal(64, doc.RootElement.GetProperty("short").GetArrayLength());
        Assert.Equal(80, doc.RootElement.GetProperty("mixed").GetArrayLength());
    }

    [Fact]
    public void Elide_NonJsonAndCustomLimit()
    {
        Assert.Equal("plain text", JsonTools.Elide("plain text"));
        Assert.Equal(string.Empty, JsonTools.Elide(null));
        Assert.Contains("chars elided", JsonTools.Elide("""{"k":"ABCDEFGHIJKLMNOPQRSTUVWXYZ"}""", maxStringLength: 10));
    }

    [Theory]
    [InlineData(10, "short", false)]
    [InlineData(10, "data:text/plain,hello world", true)]
    [InlineData(10, "QUJDREVGR0hJSktMTU5PUA==", true)]
    [InlineData(10, "abc-def_ghi/jkl+mno=", true)]
    [InlineData(10, "hello world, this has spaces", false)]
    [InlineData(10, "{\"json\":\"inside a string\"}", false)]
    public void ShouldElide(int max, string value, bool expected) => Assert.Equal(expected, JsonTools.ShouldElide(value, max));

    [Fact]
    public void DeepMerge_MergesObjectsAndReplacesEverythingElse()
    {
        var target = JsonNode.Parse("""{"a":1,"o":{"x":1,"y":{"z":1}},"arr":[1,2],"s":"keep","replaceObj":{"k":1}}""")!.AsObject();
        var patch = JsonNode.Parse("""{"a":2,"o":{"y":{"w":2},"n":null},"arr":[3],"new":{"q":true},"replaceObj":5}""")!.AsObject();

        JsonTools.DeepMerge(target, patch);

        Assert.Equal(
            """{"a":2,"o":{"x":1,"y":{"z":1,"w":2},"n":null},"arr":[3],"s":"keep","replaceObj":5,"new":{"q":true}}""",
            target.ToJsonString());
        // The patch is cloned, not moved.
        Assert.Equal("""{"a":2,"o":{"y":{"w":2},"n":null},"arr":[3],"new":{"q":true},"replaceObj":5}""", patch.ToJsonString());
    }

    [Fact]
    public void ParseObjectOrNull()
    {
        Assert.Null(JsonTools.ParseObjectOrNull(null));
        Assert.Null(JsonTools.ParseObjectOrNull("  "));
        Assert.Equal(1, (int)JsonTools.ParseObjectOrNull("""{"a":1,}""")!["a"]!);

        var invalid = Assert.Throws<FormatException>(() => JsonTools.ParseObjectOrNull("{oops"));
        Assert.Equal("Extra body JSON must be a valid JSON object.", invalid.Message);
        var array = Assert.Throws<FormatException>(() => JsonTools.ParseObjectOrNull("[1]", "Headers"));
        Assert.Equal("Headers must be a valid JSON object.", array.Message);
        Assert.Throws<FormatException>(() => JsonTools.ParseObjectOrNull("null"));
    }

    private static readonly JsonElement Root = JsonDocument.Parse(
        """{"s":"text","n":42,"d":3.75,"big":1e20,"ns":"17","bad":"x7","dec":"0.000001","t":true,"f":false,"o":{"inner":{"v":"deep"}},"arr":["a",1,"b",null],"nul":null}""").RootElement;

    [Fact]
    public void GetString_Paths()
    {
        Assert.Equal("text", Root.GetString("s"));
        Assert.Equal("42", Root.GetString("n"));
        Assert.Equal("deep", Root.GetString("o", "inner", "v"));
        Assert.Null(Root.GetString("t"));
        Assert.Null(Root.GetString("missing"));
        Assert.Null(Root.GetString("s", "below-a-string"));
        Assert.Null(Root.GetString("o"));
    }

    [Fact]
    public void GetProperty_Paths()
    {
        Assert.Equal(JsonValueKind.Object, JsonTools.GetProperty(Root, "o", "inner")!.Value.ValueKind);
        Assert.Null(JsonTools.GetProperty(Root, "o", "nope"));
        Assert.Equal(JsonValueKind.Object, JsonTools.GetProperty(Root)!.Value.ValueKind);
    }

    [Fact]
    public void GetInt_Variants()
    {
        Assert.Equal(42, Root.GetInt("n"));
        Assert.Equal(3, Root.GetInt("d"));
        Assert.Null(Root.GetInt("big"));
        Assert.Equal(17, Root.GetInt("ns"));
        Assert.Null(Root.GetInt("bad"));
        Assert.Null(Root.GetInt("t"));
        Assert.Null(Root.GetInt("missing"));
    }

    [Fact]
    public void GetDecimal_Variants()
    {
        Assert.Equal(3.75m, Root.GetDecimal("d"));
        Assert.Equal(0.000001m, Root.GetDecimal("dec"));
        Assert.Equal(17m, Root.GetDecimal("ns"));
        Assert.Null(Root.GetDecimal("bad"));
        Assert.Null(Root.GetDecimal("t"));
        Assert.Null(Root.GetDecimal("missing"));
    }

    [Fact]
    public void GetBool_AndGetStrings()
    {
        Assert.True(Root.GetBool("t"));
        Assert.False(Root.GetBool("f"));
        Assert.Null(Root.GetBool("s"));
        Assert.Null(Root.GetBool("missing"));
        Assert.Equal(new[] { "a", "b" }, Root.GetStrings("arr"));
        Assert.Empty(Root.GetStrings("s"));
        Assert.Empty(Root.GetStrings("missing"));
    }

    [Fact]
    public void Utf8_Decodes() => Assert.Equal("äö", JsonTools.Utf8("äö"u8.ToArray()));
}

public class JsonSyntaxTokenizerTests
{
    [Fact]
    public void Tokenize_ClassifiesTokens()
    {
        const string json = "{\"name\" : \"va\\\"l\", \"n\": -1.5e+3, \"ok\": true, \"x\": null, \"arr\": [false], bad, @#}";

        var tokens = JsonSyntaxTokenizer.Tokenize(json);

        Assert.Equal(json, string.Concat(tokens.Select(t => t.Text)));
        var significant = tokens.Where(t => t.Kind != JsonTokenKind.Whitespace).ToList();
        Assert.Equal(new JsonToken(JsonTokenKind.Punctuation, "{"), significant[0]);
        Assert.Equal(new JsonToken(JsonTokenKind.PropertyName, "\"name\""), significant[1]);
        Assert.Equal(new JsonToken(JsonTokenKind.Punctuation, ":"), significant[2]);
        Assert.Equal(new JsonToken(JsonTokenKind.String, "\"va\\\"l\""), significant[3]);
        Assert.Contains(new JsonToken(JsonTokenKind.Number, "-1.5e+3"), significant);
        Assert.Contains(new JsonToken(JsonTokenKind.Literal, "true"), significant);
        Assert.Contains(new JsonToken(JsonTokenKind.Literal, "null"), significant);
        Assert.Contains(new JsonToken(JsonTokenKind.Literal, "false"), significant);
        Assert.Contains(new JsonToken(JsonTokenKind.Other, "bad"), significant);
        Assert.Contains(new JsonToken(JsonTokenKind.Other, "@#"), significant);
        Assert.Equal(new JsonToken(JsonTokenKind.Punctuation, "}"), significant[^1]);
        Assert.Equal(new JsonToken(JsonTokenKind.Whitespace, " "), tokens[2]);
    }

    [Theory]
    [InlineData("\"unterminated", JsonTokenKind.String)]
    [InlineData("\"trailing escape\\", JsonTokenKind.String)]
    [InlineData("\"key\"   \n :", JsonTokenKind.PropertyName)]
    [InlineData("\"last\"   ", JsonTokenKind.String)]
    public void Tokenize_TolerantStrings(string text, JsonTokenKind firstKind)
    {
        var tokens = JsonSyntaxTokenizer.Tokenize(text);

        Assert.Equal(firstKind, tokens[0].Kind);
        Assert.Equal(text, string.Concat(tokens.Select(t => t.Text)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Tokenize_Empty(string? text) => Assert.Empty(JsonSyntaxTokenizer.Tokenize(text));
}
