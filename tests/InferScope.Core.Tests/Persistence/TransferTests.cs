using System.Text.Json;
using InferScope.Core.Models;
using InferScope.Core.Persistence;
using InferScope.Core.Testing;
using InferScope.Core.Tests.TestSupport;

namespace InferScope.Core.Tests.Persistence;

public class TransferTests
{
    private static List<VendorProfile> Profiles() =>
    [
        new() { Id = "a", Name = "Literal", BaseUrl = "https://a.test/v1", ApiKey = "sk-literal-secret-000000" },
        new() { Id = "b", Name = "EnvRef", BaseUrl = "https://b.test/v1", ApiKey = "env:B_KEY", Headers = new(StringComparer.OrdinalIgnoreCase) { ["X-A"] = "1" } },
    ];

    [Fact]
    public void ExportProfiles_StripsLiteralSecrets_ButKeepsEnvReferences()
    {
        var profiles = Profiles();

        var json = Transfer.ExportProfiles(profiles, includeSecrets: false);

        Assert.DoesNotContain("sk-literal-secret", json);
        Assert.Contains("env:B_KEY", json);
        Assert.Equal("sk-literal-secret-000000", profiles[0].ApiKey); // originals untouched
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(Transfer.ProfilesFormat, doc.RootElement.GetProperty("format").GetString());
        Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32());
        Assert.Equal("InferScope", doc.RootElement.GetProperty("generator").GetString());
        Assert.Equal(2, doc.RootElement.GetProperty("items").GetArrayLength());
    }

    [Fact]
    public void ExportProfiles_WithSecrets_RoundTrips()
    {
        var json = Transfer.ExportProfiles(Profiles(), includeSecrets: true);

        var imported = Transfer.ImportProfiles(json);

        Assert.Equal("sk-literal-secret-000000", imported[0].ApiKey);
        Assert.Equal("env:B_KEY", imported[1].ApiKey);
        Assert.Equal("1", imported[1].Headers["x-a"]);
    }

    [Fact]
    public void ImportProfiles_DecodesProtectedKeys_AndAssignsMissingIds()
    {
        var secrets = TestData.Secrets();
        var json = $$"""
            [
              // comments and trailing commas are tolerated
              {"id":"","name":"NoId","baseUrl":"https://x.test","apiKey":"{{secrets.EncodeForStorage("sk-protected")}}"},
              {"name":"NullHeaders","baseUrl":"https://y.test","headers":null},
            ]
            """;

        var imported = Transfer.ImportProfiles(json, secrets);

        Assert.Equal(2, imported.Count);
        Assert.Equal("sk-protected", imported[0].ApiKey);
        Assert.Equal(32, imported[0].Id.Length);
        Assert.NotEmpty(imported[1].Id);
        Assert.Empty(imported[1].Headers);
    }

    [Fact]
    public void ImportProfiles_SingleObject()
    {
        var imported = Transfer.ImportProfiles("""{"id":"solo","name":"Solo","baseUrl":"https://s.test","apiStyle":"Anthropic"}""");

        var profile = Assert.Single(imported);
        Assert.Equal("solo", profile.Id);
        Assert.Equal(ApiStyle.Anthropic, profile.ApiStyle);
    }

    [Fact]
    public void Import_WrongFormat_Throws()
    {
        var prompts = Transfer.ExportPrompts([new PromptDefinition { Name = "p" }]);

        var ex = Assert.Throws<FormatException>(() => Transfer.ImportProfiles(prompts));

        Assert.Contains("inferscope.profiles", ex.Message);
        Assert.Contains("inferscope.prompts", ex.Message);
    }

    [Theory]
    [InlineData("null", "empty")]
    [InlineData("42", "Unsupported")]
    [InlineData("\"text\"", "Unsupported")]
    public void Import_InvalidContent_Throws(string json, string expected)
    {
        var ex = Assert.Throws<FormatException>(() => Transfer.ImportPrompts(json));

        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void Import_BundleWithoutItemsOrFormat()
    {
        Assert.Empty(Transfer.ImportPrompts("""{"format":"inferscope.prompts"}"""));
        Assert.Single(Transfer.ImportPrompts("""{"items":[{"name":"x"}]}"""));
        Assert.Single(Transfer.ImportPrompts("""{"format":"INFERSCOPE.PROMPTS","items":[{"name":"x"}]}"""));
    }

    [Fact]
    public void Prompts_RoundTrip()
    {
        var prompt = new PromptDefinition { Name = "Tts", UserPrompt = "Say hi", Voice = "nova", KindOverride = ExecutionKind.TextToSpeech };

        var imported = Assert.Single(Transfer.ImportPrompts(Transfer.ExportPrompts([prompt])));

        Assert.Equal(prompt.Id, imported.Id);
        Assert.Equal("nova", imported.Voice);
        Assert.Equal(ExecutionKind.TextToSpeech, imported.KindOverride);
    }

    [Fact]
    public void Suites_RoundTrip_AndBareArray()
    {
        var suite = new TestSuite { Name = "S", Cases = [new TestCase { Name = "c" }], Targets = [new ModelReference("p", "P", "m")] };

        var imported = Assert.Single(Transfer.ImportSuites(Transfer.ExportSuites([suite])));
        var fromArray = Transfer.ImportSuites("""[{"name":"A"},{"name":"B"}]""");

        Assert.Equal("S", imported.Name);
        Assert.Equal("c", imported.Cases.Single().Name);
        Assert.Equal("m", imported.Targets.Single().ModelId);
        Assert.Equal(new[] { "A", "B" }, fromArray.Select(s => s.Name));
    }

    [Fact]
    public void Runs_SerializeAndDeserialize()
    {
        var session = new RunSession { Name = "R", Prompt = new PromptDefinition { UserPrompt = "u" } };
        session.Results.Add(new ExecutionResult { ModelId = "m", Status = ResultStatus.Failed, Error = "boom", Kind = ExecutionKind.Embedding });

        var restored = Transfer.DeserializeRun(Transfer.SerializeRun(session));

        Assert.Equal(session.Id, restored.Id);
        Assert.Equal("boom", restored.Results.Single().Error);
        Assert.Equal(ExecutionKind.Embedding, restored.Results.Single().Kind);
        Assert.Throws<FormatException>(() => Transfer.DeserializeRun("null"));
    }

    [Fact]
    public void Merge_ReplacesById_AndAppendsNew()
    {
        var target = new List<PromptDefinition>
        {
            new() { Id = "1", Name = "old one" },
            new() { Id = "2", Name = "two" },
        };
        var imported = new[]
        {
            new PromptDefinition { Id = "1", Name = "new one" },
            new PromptDefinition { Id = "3", Name = "three" },
        };

        var (added, replaced) = Transfer.Merge(target, imported, p => p.Id);

        Assert.Equal(1, added);
        Assert.Equal(1, replaced);
        Assert.Equal(new[] { "new one", "two", "three" }, target.Select(p => p.Name));
    }

    [Fact]
    public void Bundle_Defaults()
    {
        var bundle = new Bundle<int>();

        Assert.Equal(string.Empty, bundle.Format);
        Assert.Equal(1, bundle.Version);
        Assert.Equal("InferScope", bundle.Generator);
        Assert.Empty(bundle.Items);
    }

    [Fact]
    public void ImportProfiles_NonStringFormat_IsFormatException()
    {
        Assert.Throws<FormatException>(() => Transfer.ImportProfiles("{\"format\": 42, \"items\": []}"));
    }
}
