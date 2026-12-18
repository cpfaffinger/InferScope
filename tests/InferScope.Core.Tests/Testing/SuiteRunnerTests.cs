using InferScope.Core.Execution;
using InferScope.Core.Models;
using InferScope.Core.Providers;
using InferScope.Core.Testing;
using InferScope.Core.Tests.TestSupport;

namespace InferScope.Core.Tests.Testing;

public class SuiteRunnerTests
{
    private static readonly VendorProfile OpenAi = new() { Id = "openai-id", Name = "OpenAI", BaseUrl = "https://openai.test.local/v1" };
    private static readonly VendorProfile Claude = new() { Id = "claude-id", Name = "Claude", BaseUrl = "https://claude.test.local/v1", ApiStyle = ApiStyle.Anthropic };

    [Fact]
    public void ResolveTargets_ById_ThenByName_ElseWarning()
    {
        var suite = new TestSuite
        {
            Targets =
            [
                new ModelReference("openai-id", "Whatever", "gpt-4o"),
                new ModelReference("other-machine-id", "claude", "claude-opus-4-1"),
                new ModelReference("missing", "Gone", "x"),
            ],
        };
        var known = new List<ModelInfo>
        {
            new() { ProfileId = "openai-id", ProfileName = "OpenAI", Id = "gpt-4o", DisplayName = "GPT-4o", Capabilities = ModelCapability.Chat | ModelCapability.Vision },
            new() { ProfileId = "elsewhere", Id = "claude-opus-4-1", Capabilities = ModelCapability.Embedding },
        };
        var warnings = new List<string>();

        var targets = SuiteRunner.ResolveTargets(suite, [OpenAi, Claude], known, warnings);

        Assert.Equal(2, targets.Count);
        Assert.Same(OpenAi, targets[0].Profile);
        Assert.Same(known[0], targets[0].Model);
        Assert.Same(Claude, targets[1].Profile);
        var warning = Assert.Single(warnings);
        Assert.Contains("'Gone'", warning);
        Assert.Contains("'x'", warning);
    }

    [Fact]
    public void ResolveTargets_SynthesizesUnknownModels()
    {
        var suite = new TestSuite
        {
            Targets =
            [
                new ModelReference(OpenAi.Id, OpenAi.Name, "whisper-1"),
                new ModelReference(Claude.Id, Claude.Name, "my-custom-deployment"),
            ],
        };

        var targets = SuiteRunner.ResolveTargets(suite, [OpenAi, Claude], null);

        Assert.Equal(ExecutionKind.SpeechToText, targets[0].Model.DefaultKind);
        Assert.Equal(OpenAi.Id, targets[0].Model.ProfileId);
        Assert.Equal(OpenAi.Name, targets[0].Model.ProfileName);
        Assert.Equal("my-custom-deployment", targets[1].Model.Id);
        Assert.True(targets[1].Model.Has(ModelCapability.Chat));
    }

    [Fact]
    public void ResolveTargets_AnthropicSynthesizedModelIsAlwaysChat()
    {
        var suite = new TestSuite { Targets = [new ModelReference(Claude.Id, Claude.Name, "voice-embed-x")] };

        var model = SuiteRunner.ResolveTargets(suite, [Claude], []).Single().Model;

        Assert.True(model.Has(ModelCapability.Chat));
        Assert.Equal(ExecutionKind.Chat, model.DefaultKind);
    }

    [Fact]
    public async Task RunAsync_CasesTimesTargetsTimesRepetitions()
    {
        var handler = new FakeHttpHandler(r => r.Uri.Host == "claude.test.local"
            ? FakeHttpHandler.Json("""{"content":[{"type":"text","text":"hello from claude"}],"stop_reason":"end_turn","usage":{"input_tokens":1,"output_tokens":2}}""")
            : FakeHttpHandler.Json(TestData.ChatJson("hello from gpt")));
        var runner = new SuiteRunner(new RunEngine(ProviderRegistry.CreateDefault(TestData.Secrets(), handler)));
        var suite = new TestSuite
        {
            Id = "suite-1",
            Name = "Smoke",
            Repetitions = 2,
            MaxConcurrency = 2,
            TimeoutSeconds = 30,
            Cases =
            [
                new TestCase { Id = "c1", Name = "says hello", Prompt = new PromptDefinition { UserPrompt = "greet" }, Assertions = [new() { Type = AssertionType.Contains, Value = "hello" }] },
                new TestCase { Id = "c2", Name = "mentions claude", Prompt = new PromptDefinition { UserPrompt = "who" }, Assertions = [new() { Type = AssertionType.Contains, Value = "claude" }] },
                new TestCase { Id = "c3", Name = "disabled", Enabled = false },
            ],
            Targets =
            [
                new ModelReference(OpenAi.Id, OpenAi.Name, "gpt-4o"),
                new ModelReference(Claude.Id, Claude.Name, "claude-opus-4-1"),
                new ModelReference("nope", "Nope", "ghost"),
            ],
        };
        var reports = new SyncProgress<SuiteProgress>();

        var run = await runner.RunAsync(suite, [OpenAi, Claude], progress: reports);

        Assert.Equal("suite-1", run.SuiteId);
        Assert.Equal("Smoke", run.SuiteName);
        Assert.Equal(8, run.Total);
        Assert.Equal(8, handler.Requests.Count);
        Assert.Equal(6, run.PassedCount); // c1 passes everywhere, c2 only on claude
        Assert.Equal(2, run.FailedCount);
        Assert.Equal(0.75, run.PassRate);
        Assert.False(run.AllPassed);
        Assert.Single(run.Warnings);
        Assert.NotNull(run.DurationMs);
        Assert.Equal(new[] { 1, 2 }, run.Entries.Where(e => e.CaseId == "c1" && e.Result.ProfileId == OpenAi.Id).Select(e => e.Iteration));
        Assert.Equal(2, run.Models().Count);
        Assert.Equal("OpenAI / gpt-4o", run.Models()[0].Label);
        Assert.Equal(new[] { "c1", "c2" }, run.Cases().Select(c => c.Id));
        Assert.All(run.Entries.Where(e => e.CaseId == "c2" && e.Result.ProfileId == OpenAi.Id), e => Assert.False(e.Passed));

        var items = reports.Items;
        Assert.Equal(9, items.Count);
        Assert.Equal(new SuiteProgress(0, 8, null), items[0]);
        Assert.Equal(Enumerable.Range(1, 8), items.Skip(1).Select(p => p.Completed).Order());
        Assert.All(items.Skip(1), p => Assert.NotNull(p.Entry));
        Assert.True(handler.MaxInFlight <= 2);
    }

    [Fact]
    public async Task RunAsync_FailedRequest_IsNotPassed_EvenWithoutAssertions()
    {
        var handler = new FakeHttpHandler(_ => FakeHttpHandler.Json("""{"error":{"message":"boom"}}""", System.Net.HttpStatusCode.InternalServerError));
        var runner = new SuiteRunner(new RunEngine(ProviderRegistry.CreateDefault(TestData.Secrets(), handler)));
        var suite = new TestSuite
        {
            Repetitions = 0,
            MaxConcurrency = 0,
            Cases = [new TestCase { Assertions = [] }],
            Targets = [new ModelReference(OpenAi.Id, OpenAi.Name, "gpt-4o")],
        };

        var run = await runner.RunAsync(suite, [OpenAi]);

        var entry = Assert.Single(run.Entries);
        Assert.Equal(ResultStatus.Failed, entry.Result.Status);
        Assert.False(entry.Passed);
        Assert.Equal(0, run.PassRate);
        Assert.False(run.AllPassed);
    }

    [Fact]
    public async Task RunAsync_EmptySuite()
    {
        var runner = new SuiteRunner(new RunEngine(new ProviderRegistry([])));

        var run = await runner.RunAsync(new TestSuite(), []);

        Assert.Equal(0, run.Total);
        Assert.Equal(0, run.PassRate);
        Assert.False(run.AllPassed);
    }

    [Fact]
    public void Defaults_AndToString()
    {
        var testCase = new TestCase();
        var suite = new TestSuite();

        Assert.Equal(AssertionType.Succeeded, Assert.Single(testCase.Assertions).Type);
        Assert.Equal("New test case", testCase.ToString());
        Assert.Equal("New test suite", suite.ToString());
        Assert.Equal(1, suite.Repetitions);
        Assert.Equal(4, suite.MaxConcurrency);
    }
}
