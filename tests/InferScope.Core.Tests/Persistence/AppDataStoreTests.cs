using InferScope.Core.Models;
using InferScope.Core.Persistence;
using InferScope.Core.Testing;
using InferScope.Core.Tests.TestSupport;

namespace InferScope.Core.Tests.Persistence;

public class AppDataStoreTests : IDisposable
{
    private readonly TempDir temp = new();

    public void Dispose() => temp.Dispose();

    private AppDataStore Store(SecretResolver? secrets = null) => new(temp.Path, secrets ?? TestData.Secrets());

    private string FilePath(string name) => Path.Combine(temp.Path, name);

    [Fact]
    public void Constructor_CreatesRoot_AndDefaultRootIsUnderAppData()
    {
        var nested = Path.Combine(temp.Path, "a", "b");

        var store = new AppDataStore(nested, TestData.Secrets());

        Assert.True(Directory.Exists(nested));
        Assert.Equal(nested, store.RootDirectory);
        Assert.EndsWith("InferScope", AppDataStore.DefaultRoot);
    }

    [Fact]
    public void Profiles_AreStoredWithProtectedKeys()
    {
        const string plainKey = "sk-live-super-secret-key-123456";
        var secrets = SecretResolver.CreateDefault(); // DPAPI on Windows
        var store = Store(secrets);
        var literal = new VendorProfile { Name = "OpenAI", BaseUrl = "https://api.openai.com/v1", ApiKey = plainKey };
        literal.Headers["X-Org"] = "org-1";
        var envRef = new VendorProfile { Name = "CI", BaseUrl = "https://x.test/v1", ApiKey = "env:CI_KEY" };
        var noKey = new VendorProfile { Name = "Local", BaseUrl = "http://localhost:11434/v1" };

        store.SaveProfiles([literal, envRef, noKey]);

        var onDisk = File.ReadAllText(FilePath("profiles.json"));
        Assert.DoesNotContain(plainKey, onDisk);
        Assert.Contains($"\"{secrets.Protector.Scheme}:", onDisk);
        Assert.Contains("env:CI_KEY", onDisk);
        Assert.Contains("\"apiStyle\": \"OpenAICompatible\"", onDisk); // camelCase + string enums
        Assert.Equal(plainKey, literal.ApiKey); // the in-memory profile is untouched

        var loaded = Store(secrets).LoadProfiles();
        Assert.Equal(3, loaded.Count);
        Assert.Equal(plainKey, loaded[0].ApiKey);
        Assert.Equal("org-1", loaded[0].Headers["x-org"]); // case-insensitive after load
        Assert.Equal("env:CI_KEY", loaded[1].ApiKey);
        Assert.Null(loaded[2].ApiKey);
        Assert.False(File.Exists(FilePath("profiles.json.tmp")));
    }

    [Fact]
    public void Profiles_UndecryptableKey_ProducesWarning()
    {
        File.WriteAllText(FilePath("profiles.json"), """[{"id":"1","name":"Broken","baseUrl":"https://x.test","apiKey":"b64:%%%"}]""");
        var store = Store();

        var profile = Assert.Single(store.LoadProfiles());

        Assert.Null(profile.ApiKey);
        Assert.Contains("'Broken'", Assert.Single(store.Warnings));
    }

    [Fact]
    public void Profiles_NullHeadersInFile_BecomeEmptyDictionary()
    {
        File.WriteAllText(FilePath("profiles.json"), """[{"id":"1","name":"P","baseUrl":"https://x.test","headers":null}]""");

        var profile = Assert.Single(Store().LoadProfiles());

        Assert.Empty(profile.Headers);
        profile.Headers["A"] = "1";
        Assert.True(profile.Headers.ContainsKey("a"));
    }

    [Fact]
    public void MissingFiles_YieldDefaults()
    {
        var store = Store();

        Assert.Empty(store.LoadProfiles());
        Assert.Empty(store.LoadPrompts());
        Assert.Empty(store.LoadSuites());
        Assert.Empty(store.LoadModelCache());
        Assert.Empty(store.LoadRuns());
        Assert.Empty(store.LoadSuiteRuns());
        Assert.Equal("Dark", store.LoadSettings().Theme);
        Assert.Empty(store.Warnings);
        store.DeleteRun("nothing"); // no runs folder: no-op
    }

    [Fact]
    public void Prompts_RoundTrip()
    {
        var store = Store();
        var prompt = new PromptDefinition
        {
            Name = "Vision check",
            SystemPrompt = "sys",
            UserPrompt = "What is in the image?",
            Temperature = 0.3,
            MaxTokens = 50,
            KindOverride = ExecutionKind.Chat,
            ImagePath = @"C:\img.png",
            ExtraBodyJson = """{"seed":1}""",
        };

        store.SavePrompts([prompt]);
        var loaded = Assert.Single(store.LoadPrompts());

        Assert.Equal(prompt.Id, loaded.Id);
        Assert.Equal("Vision check", loaded.Name);
        Assert.Equal(0.3, loaded.Temperature);
        Assert.Equal(ExecutionKind.Chat, loaded.KindOverride);
        Assert.Equal(@"C:\img.png", loaded.ImagePath);
        Assert.Equal("""{"seed":1}""", loaded.ExtraBodyJson);
        Assert.Contains("\"kindOverride\": \"Chat\"", File.ReadAllText(FilePath("prompts.json")));
    }

    [Fact]
    public void Suites_RoundTrip()
    {
        var store = Store();
        var suite = new TestSuite
        {
            Name = "Regression",
            Repetitions = 3,
            TimeoutSeconds = 30,
            Cases = [new TestCase { Name = "json", Assertions = [new() { Type = AssertionType.JsonPathEquals, Value = "$.a", Value2 = "1", Target = AssertionTarget.RawResponse, IgnoreCase = false }] }],
            Targets = [new ModelReference("p", "Profile", "m")],
        };

        store.SaveSuites([suite]);
        var loaded = Assert.Single(store.LoadSuites());

        Assert.Equal("Regression", loaded.Name);
        Assert.Equal(3, loaded.Repetitions);
        Assert.Equal(30, loaded.TimeoutSeconds);
        var assertion = loaded.Cases[0].Assertions[0];
        Assert.Equal(AssertionType.JsonPathEquals, assertion.Type);
        Assert.Equal(AssertionTarget.RawResponse, assertion.Target);
        Assert.False(assertion.IgnoreCase);
        Assert.Equal("p::m", loaded.Targets[0].Key);
    }

    [Fact]
    public void Settings_RoundTrip()
    {
        var store = Store();
        var settings = new AppSettings
        {
            Theme = "Light",
            DefaultConcurrency = 8,
            MaxRunHistory = 5,
            SelectedModelKeys = ["p::a", "p::b"],
            DraftPrompt = new PromptDefinition { UserPrompt = "draft" },
            DraftExpectations = [new AssertionDefinition { Type = AssertionType.IsJson }],
            CardWidth = 512,
        };

        store.SaveSettings(settings);
        var loaded = store.LoadSettings();

        Assert.Equal("Light", loaded.Theme);
        Assert.Equal(8, loaded.DefaultConcurrency);
        Assert.Equal(5, loaded.MaxRunHistory);
        Assert.Equal(new[] { "p::a", "p::b" }, loaded.SelectedModelKeys);
        Assert.Equal("draft", loaded.DraftPrompt!.UserPrompt);
        Assert.Equal(AssertionType.IsJson, loaded.DraftExpectations.Single().Type);
        Assert.Equal(512, loaded.CardWidth);
        Assert.True(loaded.PersistRunHistory);
        Assert.Equal(120, loaded.DefaultTimeoutSeconds);
    }

    [Fact]
    public void ModelCache_RoundTrip_IgnoresComputedProperties()
    {
        var store = Store();
        var model = new ModelInfo
        {
            ProfileId = "p",
            ProfileName = "P",
            Id = "gpt-4o",
            Capabilities = ModelCapability.Chat | ModelCapability.Vision,
            CapabilitiesFromMetadata = true,
            InputPricePerMTok = 2.5m,
            Created = DateTimeOffset.FromUnixTimeSeconds(1700000000),
        };

        store.SaveModelCache([model]);
        var loaded = Assert.Single(store.LoadModelCache());

        Assert.Equal(ModelCapability.Chat | ModelCapability.Vision, loaded.Capabilities);
        Assert.Equal(2.5m, loaded.InputPricePerMTok);
        Assert.Equal(model.Created, loaded.Created);
        Assert.Equal("p::gpt-4o", loaded.Key);
        var json = File.ReadAllText(FilePath("models.cache.json"));
        Assert.Contains("\"capabilities\": \"Chat, Vision\"", json);
        Assert.DoesNotContain("defaultKind", json);
        Assert.DoesNotContain("\"key\"", json);
    }

    [Fact]
    public void Runs_ArePrunedToMaxHistory_NewestFirst()
    {
        var store = Store();
        var start = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);
        var sessions = Enumerable.Range(0, 4).Select(i => new RunSession { Id = $"run{i}", Name = $"Run {i}", StartedAt = start.AddMinutes(i) }).ToList();
        sessions[3].Results.Add(new ExecutionResult { ModelId = "m", Status = ResultStatus.Succeeded, Text = "ok" });

        foreach (var s in sessions)
        {
            store.SaveRun(s, maxHistory: 3);
        }

        var loaded = store.LoadRuns();
        Assert.Equal(new[] { "run3", "run2", "run1" }, loaded.Select(r => r.Id));
        Assert.Equal("ok", loaded[0].Results.Single().Text);

        store.DeleteRun("run2");
        Assert.Equal(new[] { "run3", "run1" }, store.LoadRuns().Select(r => r.Id));

        store.SaveRun(new RunSession { Id = "unlimited", StartedAt = start.AddHours(1) }, maxHistory: 0);
        Assert.Equal(3, store.LoadRuns().Count);
    }

    [Fact]
    public void SuiteRuns_ArePruned()
    {
        var store = Store();
        var start = new DateTimeOffset(2026, 2, 1, 8, 0, 0, TimeSpan.Zero);

        for (var i = 0; i < 3; i++)
        {
            store.SaveSuiteRun(new SuiteRunResult { Id = $"sr{i}", SuiteName = "S", StartedAt = start.AddSeconds(i) }, maxHistory: 2);
        }

        Assert.Equal(new[] { "sr2", "sr1" }, store.LoadSuiteRuns().Select(r => r.Id));
    }

    [Fact]
    public void CorruptFile_ProducesWarningAndBackup()
    {
        File.WriteAllText(FilePath("prompts.json"), "{ this is not json");
        File.WriteAllText(FilePath("settings.json"), "[1,2,3]");
        var store = Store();

        Assert.Empty(store.LoadPrompts());
        var settings = store.LoadSettings();

        Assert.Equal("Dark", settings.Theme);
        Assert.Equal(2, store.Warnings.Count);
        Assert.StartsWith("Could not read prompts.json", store.Warnings[0]);
        Assert.Equal("{ this is not json", File.ReadAllText(FilePath("prompts.json.corrupt")));
        Assert.True(File.Exists(FilePath("settings.json.corrupt")));
    }

    [Fact]
    public void CorruptRunFile_IsSkipped()
    {
        var store = Store();
        store.SaveRun(new RunSession { Id = "good", StartedAt = DateTimeOffset.UnixEpoch }, 10);
        File.WriteAllText(Path.Combine(temp.Path, "runs", "29991231-000000-bad.json"), "{{{");

        var runs = store.LoadRuns();

        Assert.Equal("good", Assert.Single(runs).Id);
        Assert.Single(store.Warnings);
    }
}
