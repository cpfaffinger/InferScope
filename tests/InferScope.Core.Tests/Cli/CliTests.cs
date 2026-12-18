using System.Text;
using InferScope.Cli;
using InferScope.Core.Models;
using InferScope.Core.Persistence;
using InferScope.Core.Testing;
using InferScope.Core.Tests.TestSupport;

namespace InferScope.Core.Tests.Cli;

public class CliTests
{
    private static async Task<(int Code, string Out, string Err)> Run(HttpMessageHandler? handler, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var code = await Program.RunAsync(args, output, error, handler);
        return (code, output.ToString(), error.ToString());
    }

    private static string WriteProfiles(TempDir dir, string apiKey = "sk-cli-test")
    {
        var profile = TestData.Profile();
        profile.ApiKey = apiKey;
        return dir.File("profiles.json", Encoding.UTF8.GetBytes(Transfer.ExportProfiles([profile], includeSecrets: true)));
    }

    private static string WriteSuite(TempDir dir, string expected)
    {
        var suite = new TestSuite
        {
            Name = "Smoke",
            Targets = [new ModelReference("p1", "TestVendor", "gpt-test")],
            Cases =
            [
                new TestCase
                {
                    Name = "capital",
                    Prompt = new PromptDefinition { UserPrompt = "Capital of France?" },
                    Assertions = [new AssertionDefinition { Type = AssertionType.Contains, Value = expected }],
                },
            ],
        };
        return dir.File("suites.json", Encoding.UTF8.GetBytes(Transfer.ExportSuites([suite])));
    }

    private static FakeHttpHandler ChatHandler(string answer) => new(r => r.Path.EndsWith("/chat/completions", StringComparison.Ordinal)
        ? FakeHttpHandler.Json(TestData.ChatJson(answer))
        : r.Path.EndsWith("/models", StringComparison.Ordinal)
            ? FakeHttpHandler.Json("""{"data":[{"id":"gpt-test"},{"id":"whisper-1"},{"id":"text-embedding-3-small"}]}""")
            : FakeHttpHandler.NoRoute(r));

    [Fact]
    public async Task Help_And_Version()
    {
        var help = await Run(null, "help");
        Assert.Equal(Program.ExitOk, help.Code);
        Assert.Contains("run-suite", help.Out);

        var version = await Run(null, "version");
        Assert.Equal(Program.ExitOk, version.Code);
        Assert.StartsWith("inferscope ", version.Out);
    }

    [Fact]
    public async Task NoArguments_PrintsHelp()
    {
        var result = await Run(null);
        Assert.Equal(Program.ExitOk, result.Code);
        Assert.Contains("USAGE", result.Out);
    }

    [Fact]
    public async Task UnknownCommand_IsError()
    {
        var result = await Run(null, "frobnicate");
        Assert.Equal(Program.ExitError, result.Code);
        Assert.Contains("unknown command", result.Err);
    }

    [Fact]
    public async Task Presets_ListsKnownVendors()
    {
        var result = await Run(null, "presets");
        Assert.Equal(Program.ExitOk, result.Code);
        Assert.Contains("cheaperinference", result.Out);
        Assert.Contains("martllm", result.Out);
        Assert.Contains("ANTHROPIC_API_KEY", result.Out);
    }

    [Fact]
    public async Task Models_FiltersByCapability()
    {
        using var dir = new TempDir();
        var profiles = WriteProfiles(dir);
        var result = await Run(ChatHandler("x"), "models", "--profiles", profiles, "--capability", "stt");
        Assert.Equal(Program.ExitOk, result.Code);
        Assert.Contains("whisper-1", result.Out);
        Assert.DoesNotContain("gpt-test", result.Out);
        Assert.Contains("1 model(s)", result.Out);
    }

    [Fact]
    public async Task Models_UnknownCapability_IsError()
    {
        using var dir = new TempDir();
        var result = await Run(ChatHandler("x"), "models", "--profiles", WriteProfiles(dir), "--capability", "teleportation");
        Assert.Equal(Program.ExitError, result.Code);
        Assert.Contains("unknown capability", result.Err);
    }

    [Fact]
    public async Task Models_MissingProfilesFile_IsError()
    {
        var result = await Run(null, "models", "--profiles", "does-not-exist.json");
        Assert.Equal(Program.ExitError, result.Code);
        Assert.Contains("file not found", result.Err);
    }

    [Fact]
    public async Task RunSuite_AllPassing_ReturnsZero_AndWritesReports()
    {
        using var dir = new TempDir();
        var junit = Path.Combine(dir.Path, "out", "junit.xml");
        var md = Path.Combine(dir.Path, "summary.md");
        var result = await Run(ChatHandler("Paris"), "run-suite", WriteSuite(dir, "Paris"), "--profiles", WriteProfiles(dir), "--junit", junit, "--md", md);

        Assert.Equal(Program.ExitOk, result.Code);
        Assert.Contains("PASS capital", result.Out);
        Assert.Contains("PASSED Smoke", result.Out);
        Assert.Contains("failures=\"0\"", File.ReadAllText(junit));
        Assert.True(File.Exists(md));
    }

    [Fact]
    public async Task RunSuite_Failure_ReturnsOne()
    {
        using var dir = new TempDir();
        var result = await Run(ChatHandler("Lyon"), "run-suite", WriteSuite(dir, "Paris"), "--profiles", WriteProfiles(dir), "--quiet");
        Assert.Equal(Program.ExitTestFailures, result.Code);
        Assert.Contains("FAILED Smoke", result.Out);
        Assert.DoesNotContain("FAIL capital", result.Out);
    }

    [Fact]
    public async Task RunSuite_UnknownSuiteName_IsError()
    {
        using var dir = new TempDir();
        var result = await Run(ChatHandler("Paris"), "run-suite", WriteSuite(dir, "Paris"), "--profiles", WriteProfiles(dir), "--suite", "nope");
        Assert.Equal(Program.ExitError, result.Code);
    }

    [Fact]
    public async Task RunSuite_InvalidNumberOption_IsError()
    {
        using var dir = new TempDir();
        var result = await Run(ChatHandler("Paris"), "run-suite", WriteSuite(dir, "Paris"), "--profiles", WriteProfiles(dir), "--concurrency", "many");
        Assert.Equal(Program.ExitError, result.Code);
        Assert.Contains("expects a number", result.Err);
    }

    [Fact]
    public void Arguments_ParseOptionsFlagsAndPositionals()
    {
        var args = CliArguments.Parse(["run-suite", "a.json", "--profiles=p.json", "--quiet", "--junit", "out.xml", "extra"]);
        Assert.Equal("run-suite", args.Command);
        Assert.Equal(["a.json", "extra"], args.Positional);
        Assert.Equal("p.json", args.Value("profiles"));
        Assert.True(args.Has("quiet"));
        Assert.Null(args.Value("quiet"));
        Assert.Equal("out.xml", args.Value("junit"));
    }
}
