using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using InferScope.Core.Persistence;
using InferScope.Core.Testing;

namespace InferScope.Core.Reporting;

/// <summary>Renders suite runs as HTML, Markdown, JSON or JUnit XML.</summary>
public static class SuiteReports
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Render(SuiteRunResult run, ReportFormat format) => format switch
    {
        ReportFormat.Html => Html(run),
        ReportFormat.Markdown => Markdown(run),
        ReportFormat.Json => JsonSerializer.Serialize(run, JsonDefaults.Options),
        ReportFormat.JUnit => JUnit(run),
        ReportFormat.Csv => Csv(run),
        _ => throw new NotSupportedException(format.ToString()),
    };

    /// <summary>Cell summary for case × model: passed iterations / total iterations.</summary>
    public static (int Passed, int Total) Cell(SuiteRunResult run, string caseId, string modelKey)
    {
        var entries = run.Entries.Where(e => e.CaseId == caseId && e.Result.ModelKey == modelKey).ToList();
        return (entries.Count(e => e.Passed), entries.Count);
    }

    public static string JUnit(SuiteRunResult run)
    {
        var suites = new XElement("testsuites",
            new XAttribute("name", run.SuiteName),
            new XAttribute("tests", run.Total),
            new XAttribute("failures", run.FailedCount),
            new XAttribute("time", ((run.DurationMs ?? 0) / 1000d).ToString("0.###", Inv)));

        foreach (var (key, label) in run.Models())
        {
            var entries = run.Entries.Where(e => e.Result.ModelKey == key).ToList();
            var suite = new XElement("testsuite",
                new XAttribute("name", label),
                new XAttribute("tests", entries.Count),
                new XAttribute("failures", entries.Count(e => !e.Passed)),
                new XAttribute("time", (entries.Sum(e => e.Result.LatencyMs ?? 0) / 1000d).ToString("0.###", Inv)));

            foreach (var e in entries)
            {
                var name = e.Iteration > 1 || entries.Count(x => x.CaseId == e.CaseId) > 1 ? $"{e.CaseName} #{e.Iteration}" : e.CaseName;
                var testcase = new XElement("testcase",
                    new XAttribute("classname", label),
                    new XAttribute("name", name),
                    new XAttribute("time", ((e.Result.LatencyMs ?? 0) / 1000d).ToString("0.###", Inv)));
                if (!e.Passed)
                {
                    var failed = e.Result.Assertions.Where(a => !a.Passed).ToList();
                    var message = e.Result.Error ?? string.Join("; ", failed.Select(a => a.Description));
                    var details = new StringBuilder();
                    foreach (var a in failed)
                    {
                        details.AppendLine(Inv, $"FAIL {a.Description}: {a.Message}");
                    }

                    if (!string.IsNullOrEmpty(e.Result.Text))
                    {
                        details.AppendLine().AppendLine("Output:").AppendLine(e.Result.Text);
                    }

                    testcase.Add(new XElement("failure", new XAttribute("message", message), new XAttribute("type", "AssertionFailure"), details.ToString()));
                }

                testcase.Add(new XElement("system-out", $"latency={e.Result.LatencyMs:0}ms status={e.Result.Status}"));
                suite.Add(testcase);
            }

            suites.Add(suite);
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", null), suites).Declaration + Environment.NewLine + suites;
    }

    public static string Csv(SuiteRunResult run)
    {
        var sb = new StringBuilder("case,iteration,vendor,model,status,passed,latency_ms,cost_usd,failed_checks,error\n");
        foreach (var e in run.Entries)
        {
            sb.AppendJoin(',',
                RunReports.CsvField(e.CaseName), e.Iteration.ToString(Inv), RunReports.CsvField(e.Result.ProfileName), RunReports.CsvField(e.Result.ModelId),
                e.Result.Status, e.Passed ? "true" : "false", RunReports.Fmt(e.Result.LatencyMs),
                e.Result.CostUsd?.ToString("0.########", Inv) ?? string.Empty,
                RunReports.CsvField(string.Join("; ", e.Result.Assertions.Where(a => !a.Passed).Select(a => a.Description))),
                RunReports.CsvField(e.Result.Error));
            sb.Append('\n');
        }

        return sb.ToString();
    }

    public static string Markdown(SuiteRunResult run)
    {
        var sb = new StringBuilder();
        sb.AppendLine(Inv, $"# Test suite: {run.SuiteName}").AppendLine();
        sb.AppendLine(Inv, $"**Result:** {(run.AllPassed ? "✅ PASSED" : "❌ FAILED")} — {run.PassedCount}/{run.Total} passed ({run.PassRate:P0}) in {RunReports.Fmt(run.DurationMs)} ms, started {run.StartedAt:yyyy-MM-dd HH:mm:ss}").AppendLine();
        foreach (var w in run.Warnings)
        {
            sb.AppendLine(Inv, $"> ⚠ {w}");
        }

        var models = run.Models();
        sb.Append("| Case |");
        foreach (var (_, label) in models)
        {
            sb.Append(Inv, $" {RunReports.Md(label)} |");
        }

        sb.AppendLine().Append("|---|");
        sb.AppendLine(string.Concat(Enumerable.Repeat(":---:|", models.Count)));
        foreach (var (caseId, caseName) in run.Cases())
        {
            sb.Append(Inv, $"| {RunReports.Md(caseName)} |");
            foreach (var (key, _) in models)
            {
                var (passed, total) = Cell(run, caseId, key);
                sb.Append(Inv, $" {(total == 0 ? "–" : passed == total ? $"✅ {passed}/{total}" : $"❌ {passed}/{total}")} |");
            }

            sb.AppendLine();
        }

        sb.AppendLine().AppendLine("## Failures").AppendLine();
        var failures = run.Entries.Where(e => !e.Passed).ToList();
        if (failures.Count == 0)
        {
            sb.AppendLine("None.");
        }

        foreach (var e in failures)
        {
            sb.AppendLine(Inv, $"### {RunReports.Md(e.CaseName)} — {RunReports.Md(e.Result.ProfileName)} / `{e.Result.ModelId}` (#{e.Iteration})");
            if (e.Result.Error is not null)
            {
                sb.AppendLine(Inv, $"- Error: {RunReports.Md(e.Result.Error)}");
            }

            foreach (var a in e.Result.Assertions.Where(a => !a.Passed))
            {
                sb.AppendLine(Inv, $"- ❌ {RunReports.Md(a.Description)} — {RunReports.Md(a.Message)}");
            }

            sb.AppendLine();
        }

        return sb.ToString();
    }

    public static string Html(SuiteRunResult run)
    {
        var sb = new StringBuilder();
        RunReports.HtmlHeader(sb, $"InferScope suite · {run.SuiteName}");
        var verdict = run.AllPassed ? "<span class=\"badge ok\">PASSED</span>" : "<span class=\"badge fail\">FAILED</span>";
        sb.AppendLine(Inv, $"<header><h1>{RunReports.H(run.SuiteName)} {verdict}</h1><p class=\"muted\">{run.PassedCount}/{run.Total} passed ({run.PassRate:P0}) · {RunReports.Fmt(run.DurationMs)} ms · started {run.StartedAt:yyyy-MM-dd HH:mm:ss}</p></header>");
        foreach (var w in run.Warnings)
        {
            sb.AppendLine(Inv, $"<div class=\"error\">{RunReports.H(w)}</div>");
        }

        var models = run.Models();
        sb.AppendLine("<section><h2>Matrix</h2><table class=\"matrix\"><thead><tr><th>Case</th>");
        foreach (var (_, label) in models)
        {
            sb.Append(Inv, $"<th>{RunReports.H(label)}</th>");
        }

        sb.AppendLine("</tr></thead><tbody>");
        foreach (var (caseId, caseName) in run.Cases())
        {
            sb.Append(Inv, $"<tr><td>{RunReports.H(caseName)}</td>");
            foreach (var (key, _) in models)
            {
                var (passed, total) = Cell(run, caseId, key);
                var cls = total == 0 ? string.Empty : passed == total ? "pass" : "fail";
                sb.Append(Inv, $"<td class=\"cell {cls}\">{(total == 0 ? "–" : $"{passed}/{total}")}</td>");
            }

            sb.AppendLine("</tr>");
        }

        sb.AppendLine("</tbody></table></section>");
        sb.AppendLine("<section><h2>Details</h2><div class=\"grid\">");
        foreach (var e in run.Entries)
        {
            RunReports.ResultCard(sb, e.Result, $"{e.CaseName}{(e.Iteration > 1 ? $" #{e.Iteration}" : string.Empty)} · {e.Result.ProfileName} / {e.Result.ModelName}");
        }

        sb.AppendLine("</div></section>");
        RunReports.HtmlFooter(sb);
        return sb.ToString();
    }
}
