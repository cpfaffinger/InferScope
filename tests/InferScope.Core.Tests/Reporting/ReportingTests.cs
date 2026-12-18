using System.Text.Json;
using System.Xml.Linq;
using InferScope.Core.Models;
using InferScope.Core.Persistence;
using InferScope.Core.Reporting;
using InferScope.Core.Testing;

namespace InferScope.Core.Tests.Reporting;

public class RunReportsTests
{
    private const string PngBase64 = "iVBORw0KGgo=";
    private const string Mp3Base64 = "SUQzBA==";

    internal static RunSession Session()
    {
        var ok = new ExecutionResult
        {
            ProfileId = "p1",
            ProfileName = "OpenAI",
            ModelId = "gpt-4o",
            ModelDisplayName = "GPT-4o",
            Kind = ExecutionKind.Chat,
            Status = ResultStatus.Succeeded,
            LatencyMs = 1234.4,
            HeadersLatencyMs = 200,
            Text = "<b>Paris</b> & \"friends\", eh?\nsecond line",
            ReasoningText = "think <carefully>",
            FinishReason = "stop",
            CostUsd = 0.0012m,
            Images = [new MediaArtifact { MimeType = "image/png", Base64Data = PngBase64 }, new MediaArtifact { MimeType = "image/png", Url = "https://cdn.test/x.png?a=1&b=2" }],
            Audio = new MediaArtifact { MimeType = "audio/mpeg", Base64Data = Mp3Base64 },
            Assertions =
            [
                new AssertionResult { Description = "output contains \"Paris\"", Passed = true, Message = "Found" },
                new AssertionResult { Description = "latency ≤ 1000 ms", Passed = false, Message = "1234 ms > 1000 ms" },
            ],
            Exchanges =
            [
                new HttpExchange
                {
                    Method = "POST",
                    Url = "https://api.test/v1/chat/completions",
                    StatusCode = 200,
                    DurationMs = 1200,
                    RequestHeaders = new(StringComparer.OrdinalIgnoreCase) { ["Authorization"] = "Bearer sk-1…cdef" },
                    RequestBody = """{"model":"gpt-4o"}""",
                    ResponseHeaders = new(StringComparer.OrdinalIgnoreCase) { ["x-request-id"] = "req_<1>" },
                    ResponseBody = """{"id":"chatcmpl"}""",
                },
                new HttpExchange { Method = "GET", Url = "https://cdn.test/x.png", Error = "Request was cancelled or timed out." },
            ],
        };
        ok.Usage.InputTokens = 10;
        ok.Usage.OutputTokens = 20;
        ok.Usage.ReasoningTokens = 5;

        var failed = new ExecutionResult
        {
            ProfileId = "p2",
            ProfileName = "Vendor|Pipe",
            ModelId = "claude-opus-4-1",
            Kind = ExecutionKind.Chat,
            Status = ResultStatus.Failed,
            Error = "HTTP 529: Overloaded",
        };

        var pending = new ExecutionResult { ProfileName = "Local", ModelId = "llama", Status = ResultStatus.Cancelled, Kind = ExecutionKind.Unsupported };

        return new RunSession
        {
            Name = "Capital <test>",
            StartedAt = new DateTimeOffset(2026, 12, 18, 9, 30, 0, TimeSpan.Zero),
            DurationMs = 1500,
            Prompt = new PromptDefinition { SystemPrompt = "Be <brief>", UserPrompt = "Capital of France?", Temperature = 0.5, MaxTokens = 100, ReasoningEffort = "low" },
            Expectations = [new AssertionDefinition { Type = AssertionType.Contains, Value = "Paris" }],
            Results = [ok, failed, pending],
        };
    }

    [Theory]
    [InlineData(ReportFormat.Html, ".html")]
    [InlineData(ReportFormat.Markdown, ".md")]
    [InlineData(ReportFormat.Json, ".json")]
    [InlineData(ReportFormat.Csv, ".csv")]
    [InlineData(ReportFormat.JUnit, ".xml")]
    [InlineData((ReportFormat)99, ".txt")]
    public void FileExtension(ReportFormat format, string expected) => Assert.Equal(expected, RunReports.FileExtension(format));

    [Fact]
    public void Html_ContainsModelsEscapesTextAndEmbedsMedia()
    {
        var html = RunReports.Render(Session(), ReportFormat.Html);

        Assert.StartsWith("<!DOCTYPE html>", html);
        Assert.EndsWith("</html>", html.TrimEnd());
        Assert.Contains("<title>InferScope &#183; Capital &lt;test&gt;</title>", html);
        Assert.Contains("<code>gpt-4o</code>", html);
        Assert.Contains("<code>claude-opus-4-1</code>", html);
        Assert.Contains("OpenAI / GPT-4o", html);
        Assert.Contains("&lt;b&gt;Paris&lt;/b&gt; &amp; &quot;friends&quot;", html);
        Assert.DoesNotContain("<b>Paris</b>", html);
        Assert.Contains("Be &lt;brief&gt;", html);
        Assert.Contains($"<img src=\"data:image/png;base64,{PngBase64}\"", html);
        Assert.Contains("<img src=\"https://cdn.test/x.png?a=1&amp;b=2\"", html);
        Assert.Contains($"<audio controls src=\"data:audio/mpeg;base64,{Mp3Base64}\"></audio>", html);
        Assert.Contains("<summary>Reasoning</summary><pre>think &lt;carefully&gt;</pre>", html);
        Assert.Contains("badge ok\">OK", html);
        Assert.Contains("badge fail\">FAILED", html);
        Assert.Contains("badge warn\">CANCELLED", html);
        Assert.Contains("HTTP 529: Overloaded", html);
        Assert.Contains("✔ output contains &quot;Paris&quot;", html);
        Assert.Contains("✘ latency ≤ 1000 ms", html);
        Assert.Contains("<li>output contains &quot;Paris&quot;</li>", html); // expectations
        Assert.Contains("1/2</span>", html);
        Assert.Contains("$0.0012", html);
        Assert.Contains("req_&lt;1&gt;", html);
        Assert.Contains("Request was cancelled or timed out.", html);
        Assert.Contains("effort=low", html);
        Assert.Contains("kind=auto", html);
        Assert.Contains("<td>Unsupported</td>", html);
    }

    [Fact]
    public void Markdown_HasSummaryTableAndOutputs()
    {
        var md = RunReports.Render(Session(), ReportFormat.Markdown);

        Assert.StartsWith("# InferScope run: Capital <test>", md);
        Assert.Contains("**System:**", md);
        Assert.Contains("| Vendor | Model | Status |", md);
        Assert.Contains("| OpenAI | `gpt-4o` | Succeeded | 1234 | 10 | 20 | 16.2 | $0.0012 | 1/2 |", md);
        Assert.Contains("| Vendor\\|Pipe | `claude-opus-4-1` | Failed |", md);
        Assert.Contains("| 1/2 |", md);
        Assert.Contains("### OpenAI / GPT-4o", md);
        Assert.Contains("> **Error:** HTTP 529: Overloaded", md);
        Assert.Contains("```text\n<b>Paris</b>", md.ReplaceLineEndings("\n"));
        Assert.Contains("*Image: image/png, 8 bytes*", md);
        Assert.Contains("https://cdn.test/x.png?a=1&b=2*", md);
        Assert.Contains("*Audio: audio/mpeg, 4 bytes*", md);
        Assert.Contains("- ✅ output contains \"Paris\" — Found", md);
        Assert.Contains("- ❌ latency ≤ 1000 ms — 1234 ms > 1000 ms", md);
    }

    [Fact]
    public void Markdown_WithoutSystemPrompt()
    {
        var session = Session();
        session.Prompt.SystemPrompt = null;

        Assert.DoesNotContain("**System:**", RunReports.Markdown(session));
    }

    [Fact]
    public void Csv_QuotesFieldsCorrectly()
    {
        var csv = RunReports.Render(Session(), ReportFormat.Csv);
        var lines = csv.ReplaceLineEndings("\n").Split('\n');

        Assert.StartsWith("vendor,model,kind,status,latency_ms", lines[0]);
        Assert.Equal(17, lines[0].Split(',').Length);
        Assert.StartsWith("OpenAI,gpt-4o,Chat,Succeeded,1234,200,10,20,5,16.2,0.0012,", lines[1]);
        Assert.Contains(",stop,1,2,,\"<b>Paris</b> & \"\"friends\"\", eh?", csv);
        Assert.Contains("Vendor|Pipe,claude-opus-4-1,Chat,Failed,–,–,,,,–,,0,,0,0,HTTP 529: Overloaded,", csv);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("plain", "plain")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("line\nbreak", "\"line\nbreak\"")]
    [InlineData("cr\rhere", "\"cr\rhere\"")]
    public void CsvField(string? value, string expected) => Assert.Equal(expected, RunReports.CsvField(value));

    [Fact]
    public void Json_RoundTripsThroughTransfer()
    {
        var session = Session();

        var json = RunReports.Render(session, ReportFormat.Json);
        var restored = Transfer.DeserializeRun(json);

        Assert.Equal(session.Id, restored.Id);
        Assert.Equal(3, restored.Results.Count);
        Assert.Equal(PngBase64, restored.Results[0].Images[0].Base64Data);
        Assert.Equal(2, restored.Results[0].Assertions.Count);
        Assert.DoesNotContain("modelKey", json);
    }

    [Fact]
    public void JUnit_IsNotAvailableForRuns() =>
        Assert.Throws<NotSupportedException>(() => RunReports.Render(Session(), ReportFormat.JUnit));

    [Fact]
    public void Helpers()
    {
        Assert.Equal("–", RunReports.Fmt(null));
        Assert.Equal("1.5", RunReports.Fmt(1.5, "0.0"));
        Assert.Equal("–", RunReports.Cost(null));
        Assert.Equal("$0.000001", RunReports.Cost(0.0000012m));
        Assert.Equal("&lt;&amp;&gt;", RunReports.H("<&>"));
        Assert.Equal(string.Empty, RunReports.H(null));
        Assert.Equal("a\\|b c", RunReports.Md("a|b\nc"));
        Assert.Equal("<span class=\"badge\">RUNNING</span>", RunReports.StatusBadge(ResultStatus.Running));
    }
}

public class SuiteReportsTests
{
    private static SuiteEntry Entry(string caseId, string caseName, string profileId, string modelId, int iteration, bool passed, string? error = null, string? text = "out")
    {
        var result = new ExecutionResult
        {
            ProfileId = profileId,
            ProfileName = profileId.ToUpperInvariant(),
            ModelId = modelId,
            Status = error is null ? ResultStatus.Succeeded : ResultStatus.Failed,
            Error = error,
            Text = text,
            LatencyMs = 250,
            CostUsd = 0.5m,
            Assertions = [new AssertionResult { Description = $"check {caseName}", Passed = passed, Message = passed ? "ok" : "nope" }],
        };
        return new SuiteEntry { CaseId = caseId, CaseName = caseName, Iteration = iteration, Result = result };
    }

    private static SuiteRunResult Run() => new()
    {
        SuiteName = "Nightly <smoke>",
        DurationMs = 2500,
        StartedAt = new DateTimeOffset(2026, 12, 18, 2, 0, 0, TimeSpan.Zero),
        Warnings = ["Profile 'Gone' was not found"],
        Entries =
        [
            Entry("c1", "greets", "a", "m1", 1, true),
            Entry("c1", "greets", "a", "m1", 2, true),
            Entry("c1", "greets", "b", "m2", 1, false),
            Entry("c1", "greets", "b", "m2", 2, true),
            Entry("c2", "json, \"strict\"", "a", "m1", 1, true),
            Entry("c2", "json, \"strict\"", "a", "m1", 2, true),
            Entry("c2", "json, \"strict\"", "b", "m2", 1, false, error: "HTTP 500 & <boom>", text: null),
            Entry("c2", "json, \"strict\"", "b", "m2", 2, false),
        ],
    };

    [Fact]
    public void Counts()
    {
        var run = Run();

        Assert.Equal(8, run.Total);
        Assert.Equal(5, run.PassedCount);
        Assert.Equal(3, run.FailedCount);
        Assert.Equal(0.625, run.PassRate);
        Assert.Equal((2, 2), SuiteReports.Cell(run, "c1", "a::m1"));
        Assert.Equal((1, 2), SuiteReports.Cell(run, "c1", "b::m2"));
        Assert.Equal((0, 0), SuiteReports.Cell(run, "c3", "b::m2"));
    }

    [Fact]
    public void JUnit_ParsesAndHasCorrectCounts()
    {
        var xml = SuiteReports.Render(Run(), ReportFormat.JUnit);

        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", xml);
        var doc = XDocument.Parse(xml);
        var root = doc.Root!;
        Assert.Equal("testsuites", root.Name.LocalName);
        Assert.Equal("Nightly <smoke>", (string?)root.Attribute("name"));
        Assert.Equal(8, (int)root.Attribute("tests")!);
        Assert.Equal(3, (int)root.Attribute("failures")!);
        Assert.Equal("2.5", (string?)root.Attribute("time"));

        var suites = root.Elements("testsuite").ToList();
        Assert.Equal(2, suites.Count);
        Assert.Equal("A / m1", (string?)suites[0].Attribute("name"));
        Assert.Equal(4, (int)suites[0].Attribute("tests")!);
        Assert.Equal(0, (int)suites[0].Attribute("failures")!);
        Assert.Equal("1", (string?)suites[0].Attribute("time"));
        Assert.Equal(4, (int)suites[1].Attribute("tests")!);
        Assert.Equal(3, (int)suites[1].Attribute("failures")!);

        var cases = suites[1].Elements("testcase").ToList();
        Assert.Equal(new[] { "greets #1", "greets #2", "json, \"strict\" #1", "json, \"strict\" #2" }, cases.Select(c => (string?)c.Attribute("name")));
        Assert.All(cases, c => Assert.Equal("B / m2", (string?)c.Attribute("classname")));
        Assert.Equal("0.25", (string?)cases[0].Attribute("time"));

        var failures = suites[1].Descendants("failure").ToList();
        Assert.Equal(3, failures.Count);
        Assert.Equal("check greets", (string?)failures[0].Attribute("message"));
        Assert.Equal("AssertionFailure", (string?)failures[0].Attribute("type"));
        Assert.Contains("FAIL check greets: nope", failures[0].Value);
        Assert.Contains("Output:", failures[0].Value);
        Assert.Equal("HTTP 500 & <boom>", (string?)failures[1].Attribute("message"));
        Assert.DoesNotContain("Output:", failures[1].Value);
        Assert.Contains("status=Succeeded", (string?)cases[0].Element("system-out"));
    }

    [Fact]
    public void JUnit_SingleIterationNamesHaveNoSuffix()
    {
        var run = new SuiteRunResult { SuiteName = "s", Entries = [Entry("c", "only", "a", "m", 1, true)] };

        var doc = XDocument.Parse(SuiteReports.JUnit(run));

        Assert.Equal("only", (string?)doc.Descendants("testcase").Single().Attribute("name"));
        Assert.Equal("0", (string?)doc.Root!.Attribute("time"));
    }

    [Fact]
    public void Markdown_Matrix()
    {
        var md = SuiteReports.Render(Run(), ReportFormat.Markdown);

        Assert.StartsWith("# Test suite: Nightly <smoke>", md);
        Assert.Contains("❌ FAILED", md);
        Assert.Contains("5/8 passed", md);
        Assert.Contains("> ⚠ Profile 'Gone' was not found", md);
        Assert.Contains("| Case | A / m1 | B / m2 |", md);
        Assert.Contains("|---|:---:|:---:|", md);
        Assert.Contains("| greets | ✅ 2/2 | ❌ 1/2 |", md);
        Assert.Contains("| json, \"strict\" | ✅ 2/2 | ❌ 0/2 |", md);
        Assert.Contains("## Failures", md);
        Assert.Contains("- Error: HTTP 500 & <boom>", md);
        Assert.Contains("- ❌ check greets — nope", md);
        Assert.Contains("(#2)", md);
    }

    [Fact]
    public void Markdown_AllPassed()
    {
        var run = new SuiteRunResult { SuiteName = "green", Entries = [Entry("c", "x", "a", "m", 1, true)] };

        var md = SuiteReports.Markdown(run);

        Assert.Contains("✅ PASSED", md);
        Assert.Contains("None.", md);
    }

    [Fact]
    public void Html_MatrixAndDetails()
    {
        var html = SuiteReports.Render(Run(), ReportFormat.Html);

        Assert.Contains("<title>InferScope suite &#183; Nightly &lt;smoke&gt;</title>", html);
        Assert.Contains("badge fail\">FAILED</span>", html);
        Assert.Contains("<div class=\"error\">Profile &#39;Gone&#39; was not found</div>", html);
        Assert.Contains("<th>A / m1</th><th>B / m2</th>", html);
        Assert.Contains("<td class=\"cell pass\">2/2</td>", html);
        Assert.Contains("<td class=\"cell fail\">1/2</td>", html);
        Assert.Contains("<td class=\"cell fail\">0/2</td>", html);
        Assert.Contains("greets #2 &#183; B / m2", html);
        Assert.Contains("HTTP 500 &amp; &lt;boom&gt;", html);
    }

    [Fact]
    public void Html_EmptyCellAndPassedVerdict()
    {
        var run = new SuiteRunResult
        {
            SuiteName = "sparse",
            Entries = [Entry("c1", "one", "a", "m1", 1, true), Entry("c2", "two", "b", "m2", 1, true)],
        };

        var html = SuiteReports.Html(run);

        Assert.Contains("badge ok\">PASSED</span>", html);
        Assert.Contains("<td class=\"cell \">–</td>", html);
        Assert.Contains("| – |", SuiteReports.Markdown(run));
    }

    [Fact]
    public void Csv_OneLinePerEntryWithQuoting()
    {
        var csv = SuiteReports.Render(Run(), ReportFormat.Csv);
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(9, lines.Length);
        Assert.Equal("case,iteration,vendor,model,status,passed,latency_ms,cost_usd,failed_checks,error", lines[0]);
        Assert.Equal("greets,1,A,m1,Succeeded,true,250,0.5,,", lines[1]);
        Assert.Equal("\"json, \"\"strict\"\"\",1,B,m2,Failed,false,250,0.5,\"check json, \"\"strict\"\"\",HTTP 500 & <boom>", lines[7]);
    }

    [Fact]
    public void Json_Serializes()
    {
        var json = SuiteReports.Render(Run(), ReportFormat.Json);

        using var doc = JsonDocument.Parse(json);
        Assert.Equal("Nightly <smoke>", doc.RootElement.GetProperty("suiteName").GetString());
        Assert.Equal(8, doc.RootElement.GetProperty("entries").GetArrayLength());
        Assert.False(doc.RootElement.TryGetProperty("passRate", out _));
    }

    [Fact]
    public void UnknownFormat_Throws() =>
        Assert.Throws<NotSupportedException>(() => SuiteReports.Render(Run(), (ReportFormat)42));
}
