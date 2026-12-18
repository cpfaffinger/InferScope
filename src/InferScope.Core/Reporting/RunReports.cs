using System.Globalization;
using System.Net;
using System.Text;
using InferScope.Core.Execution;
using InferScope.Core.Models;
using InferScope.Core.Persistence;
using InferScope.Core.Testing;
using InferScope.Core.Util;

namespace InferScope.Core.Reporting;

public enum ReportFormat
{
    Html,
    Markdown,
    Json,
    Csv,
    JUnit,
}

/// <summary>Renders run sessions as HTML, Markdown, JSON or CSV.</summary>
public static class RunReports
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Videos up to this size are embedded into HTML reports as data URIs.</summary>
    public const int MaxEmbeddedVideoBytes = 40 * 1024 * 1024;

    public static string FileExtension(ReportFormat format) => format switch
    {
        ReportFormat.Html => ".html",
        ReportFormat.Markdown => ".md",
        ReportFormat.Json => ".json",
        ReportFormat.Csv => ".csv",
        ReportFormat.JUnit => ".xml",
        _ => ".txt",
    };

    public static string Render(RunSession session, ReportFormat format) => format switch
    {
        ReportFormat.Html => Html(session),
        ReportFormat.Markdown => Markdown(session),
        ReportFormat.Json => Transfer.SerializeRun(session),
        ReportFormat.Csv => Csv(session),
        _ => throw new NotSupportedException($"{format} is not available for runs."),
    };

    internal static string Fmt(double? v, string format = "0") => v is null ? "–" : v.Value.ToString(format, Inv);

    internal static string Cost(decimal? v) => v is null ? "–" : "$" + v.Value.ToString("0.######", Inv);

    internal static string H(string? s) => WebUtility.HtmlEncode(s ?? string.Empty);

    public static string Csv(RunSession session)
    {
        var sb = new StringBuilder();
        sb.AppendLine("vendor,model,kind,status,latency_ms,headers_ms,input_tokens,output_tokens,reasoning_tokens,tokens_per_s,cost_usd,output_chars,finish_reason,checks_passed,checks_total,error,output");
        foreach (var r in session.Results)
        {
            sb.AppendJoin(',',
                CsvField(r.ProfileName), CsvField(r.ModelId), r.Kind, r.Status,
                Fmt(r.LatencyMs), Fmt(r.HeadersLatencyMs),
                r.Usage.InputTokens?.ToString(Inv) ?? string.Empty,
                r.Usage.OutputTokens?.ToString(Inv) ?? string.Empty,
                r.Usage.ReasoningTokens?.ToString(Inv) ?? string.Empty,
                Fmt(r.TokensPerSecond, "0.0"),
                r.CostUsd?.ToString("0.########", Inv) ?? string.Empty,
                r.OutputLength.ToString(Inv),
                CsvField(r.FinishReason), r.AssertionsPassed.ToString(Inv), r.Assertions.Count.ToString(Inv),
                CsvField(r.Error), CsvField(r.Text));
            sb.AppendLine();
        }

        return sb.ToString();
    }

    internal static string CsvField(string? value)
    {
        var v = value ?? string.Empty;
        return v.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{v.Replace("\"", "\"\"")}\"" : v;
    }

    public static string Markdown(RunSession session)
    {
        var sb = new StringBuilder();
        sb.AppendLine(Inv, $"# InferScope run: {session.Name}");
        sb.AppendLine();
        sb.AppendLine(Inv, $"- **Started:** {session.StartedAt:yyyy-MM-dd HH:mm:ss zzz}");
        sb.AppendLine(Inv, $"- **Duration:** {Fmt(session.DurationMs)} ms");
        sb.AppendLine(Inv, $"- **Models:** {session.Results.Count}");
        sb.AppendLine();
        sb.AppendLine("## Prompt");
        sb.AppendLine();
        if (!string.IsNullOrWhiteSpace(session.Prompt.SystemPrompt))
        {
            sb.AppendLine("**System:**").AppendLine().AppendLine("```text").AppendLine(session.Prompt.SystemPrompt).AppendLine("```");
        }

        sb.AppendLine("**User:**").AppendLine().AppendLine("```text").AppendLine(session.Prompt.UserPrompt).AppendLine("```").AppendLine();
        sb.AppendLine("## Summary").AppendLine();
        sb.AppendLine("| Vendor | Model | Status | Latency (ms) | In tok | Out tok | Tok/s | Cost | Checks |");
        sb.AppendLine("|---|---|---|---:|---:|---:|---:|---:|---|");
        foreach (var r in session.Results)
        {
            sb.AppendLine(Inv, $"| {Md(r.ProfileName)} | `{Md(r.ModelId)}` | {r.Status} | {Fmt(r.LatencyMs)} | {r.Usage.InputTokens?.ToString(Inv) ?? "–"} | {r.Usage.OutputTokens?.ToString(Inv) ?? "–"} | {Fmt(r.TokensPerSecond, "0.0")} | {Cost(r.CostUsd)} | {(r.Assertions.Count == 0 ? "–" : $"{r.AssertionsPassed}/{r.Assertions.Count}")} |");
        }

        sb.AppendLine();
        sb.AppendLine("## Outputs").AppendLine();
        foreach (var r in session.Results)
        {
            sb.AppendLine(Inv, $"### {Md(r.ProfileName)} / {Md(r.ModelName)}").AppendLine();
            if (r.Error is not null)
            {
                sb.AppendLine(Inv, $"> **Error:** {Md(r.Error)}").AppendLine();
            }

            if (!string.IsNullOrEmpty(r.Text))
            {
                sb.AppendLine("```text").AppendLine(r.Text).AppendLine("```").AppendLine();
            }

            foreach (var image in r.Images)
            {
                sb.AppendLine(Inv, $"*Image: {image.MimeType}, {image.ByteLength:N0} bytes{(image.Url is null ? string.Empty : $", {image.Url}")}*").AppendLine();
            }

            if (r.Audio is not null)
            {
                sb.AppendLine(Inv, $"*Audio: {r.Audio.MimeType}, {r.Audio.ByteLength:N0} bytes*").AppendLine();
            }

            if (r.Video is not null)
            {
                sb.AppendLine(Inv, $"*Video: {r.Video.MimeType}, {r.Video.ByteLength:N0} bytes*").AppendLine();
            }

            foreach (var a in r.Assertions)
            {
                sb.AppendLine(Inv, $"- {(a.Passed ? "✅" : "❌")} {Md(a.Description)} — {Md(a.Message)}");
            }

            if (r.Assertions.Count > 0)
            {
                sb.AppendLine();
            }
        }

        return sb.ToString();
    }

    internal static string Md(string? s) => (s ?? string.Empty).Replace("|", "\\|").ReplaceLineEndings(" ");

    public static string Html(RunSession session)
    {
        var sb = new StringBuilder();
        HtmlHeader(sb, $"InferScope · {session.Name}");
        sb.AppendLine(Inv, $"<header><h1>{H(session.Name)}</h1><p class=\"muted\">Started {session.StartedAt:yyyy-MM-dd HH:mm:ss} · {session.Results.Count} models · {Fmt(session.DurationMs)} ms total</p></header>");

        sb.AppendLine("<section><h2>Prompt</h2>");
        if (!string.IsNullOrWhiteSpace(session.Prompt.SystemPrompt))
        {
            sb.AppendLine(Inv, $"<h3>System</h3><pre>{H(session.Prompt.SystemPrompt)}</pre>");
        }

        sb.AppendLine(Inv, $"<h3>User</h3><pre>{H(session.Prompt.UserPrompt)}</pre>");
        sb.AppendLine(Inv, $"<p class=\"muted\">temperature={Fmt(session.Prompt.Temperature, "0.##")} · top_p={Fmt(session.Prompt.TopP, "0.##")} · max_tokens={session.Prompt.MaxTokens?.ToString(Inv) ?? "–"} · effort={H(session.Prompt.ReasoningEffort ?? "–")} · kind={session.Prompt.KindOverride?.ToString() ?? "auto"}</p>");
        if (session.Expectations.Count > 0)
        {
            sb.AppendLine("<h3>Expectations</h3><ul>");
            foreach (var e in session.Expectations)
            {
                sb.AppendLine(Inv, $"<li>{H(e.DisplayText)}</li>");
            }

            sb.AppendLine("</ul>");
        }

        sb.AppendLine("</section>");

        sb.AppendLine("<section><h2>Summary</h2><table><thead><tr><th>Vendor</th><th>Model</th><th>Kind</th><th>Status</th><th>Latency</th><th>Headers</th><th>In</th><th>Out</th><th>Tok/s</th><th>Cost</th><th>Chars</th><th>Checks</th></tr></thead><tbody>");
        foreach (var r in session.Results)
        {
            sb.AppendLine(Inv,
                $"<tr><td>{H(r.ProfileName)}</td><td><code>{H(r.ModelId)}</code></td><td>{ExecutionKindResolver.Describe(r.Kind)}</td><td>{StatusBadge(r.Status)}</td>" +
                $"<td class=\"num\">{Fmt(r.LatencyMs)} ms</td><td class=\"num\">{Fmt(r.HeadersLatencyMs)} ms</td><td class=\"num\">{r.Usage.InputTokens?.ToString(Inv) ?? "–"}</td>" +
                $"<td class=\"num\">{r.Usage.OutputTokens?.ToString(Inv) ?? "–"}</td><td class=\"num\">{Fmt(r.TokensPerSecond, "0.0")}</td><td class=\"num\">{Cost(r.CostUsd)}</td>" +
                $"<td class=\"num\">{r.OutputLength}</td><td>{ChecksBadge(r)}</td></tr>");
        }

        sb.AppendLine("</tbody></table></section>");

        sb.AppendLine("<section><h2>Results</h2><div class=\"grid\">");
        foreach (var r in session.Results)
        {
            ResultCard(sb, r);
        }

        sb.AppendLine("</div></section>");
        HtmlFooter(sb);
        return sb.ToString();
    }

    internal static void ResultCard(StringBuilder sb, ExecutionResult r, string? title = null)
    {
        sb.AppendLine("<article class=\"card\">");
        sb.AppendLine(Inv, $"<h3>{H(title ?? $"{r.ProfileName} / {r.ModelName}")} {StatusBadge(r.Status)}</h3>");
        sb.AppendLine(Inv, $"<p class=\"muted\"><code>{H(r.ModelId)}</code> · {ExecutionKindResolver.Describe(r.Kind)} · {Fmt(r.LatencyMs)} ms · {Cost(r.CostUsd)}{(r.FinishReason is null ? string.Empty : $" · finish: {H(r.FinishReason)}")}</p>");
        if (r.Error is not null)
        {
            sb.AppendLine(Inv, $"<div class=\"error\">{H(r.Error)}</div>");
        }

        if (!string.IsNullOrEmpty(r.Text))
        {
            sb.AppendLine(Inv, $"<pre class=\"output\">{H(r.Text)}</pre>");
        }

        foreach (var image in r.Images)
        {
            var src = image.Base64Data is not null ? $"data:{image.MimeType};base64,{image.Base64Data}" : image.Url;
            sb.AppendLine(Inv, $"<img src=\"{H(src)}\" alt=\"generated image\"/>");
        }

        if (r.Audio?.Base64Data is not null)
        {
            sb.AppendLine(Inv, $"<audio controls src=\"data:{r.Audio.MimeType};base64,{r.Audio.Base64Data}\"></audio>");
        }

        if (r.Video?.Base64Data is not null)
        {
            if (r.Video.ByteLength <= MaxEmbeddedVideoBytes)
            {
                sb.AppendLine(Inv, $"<video controls preload=\"metadata\" src=\"data:{H(r.Video.MimeType)};base64,{r.Video.Base64Data}\"></video>");
            }
            else
            {
                sb.AppendLine(Inv, $"<p class=\"muted\">Video not embedded ({r.Video.ByteLength / 1024d / 1024d:0.0} MB is above the {MaxEmbeddedVideoBytes / 1024 / 1024} MB limit). Export the run as JSON or save it from the app.</p>");
            }
        }

        if (!string.IsNullOrEmpty(r.ReasoningText))
        {
            sb.AppendLine(Inv, $"<details><summary>Reasoning</summary><pre>{H(r.ReasoningText)}</pre></details>");
        }

        if (r.Assertions.Count > 0)
        {
            sb.AppendLine("<ul class=\"checks\">");
            foreach (var a in r.Assertions)
            {
                sb.AppendLine(Inv, $"<li class=\"{(a.Passed ? "pass" : "fail")}\">{(a.Passed ? "✔" : "✘")} {H(a.Description)} <span class=\"muted\">— {H(a.Message)}</span></li>");
            }

            sb.AppendLine("</ul>");
        }

        foreach (var x in r.Exchanges)
        {
            sb.AppendLine(Inv, $"<details><summary>{H(x.Method)} {H(x.Url)} → {x.StatusCode?.ToString(Inv) ?? H(x.Error)} ({Fmt(x.DurationMs)} ms)</summary>");
            sb.AppendLine(Inv, $"<h4>Request headers</h4><pre>{H(string.Join('\n', x.RequestHeaders.Select(h => $"{h.Key}: {h.Value}")))}</pre>");
            if (!string.IsNullOrEmpty(x.RequestBody))
            {
                sb.AppendLine(Inv, $"<h4>Request body</h4><pre>{H(JsonTools.Pretty(x.RequestBody))}</pre>");
            }

            sb.AppendLine(Inv, $"<h4>Response headers</h4><pre>{H(string.Join('\n', x.ResponseHeaders.Select(h => $"{h.Key}: {h.Value}")))}</pre>");
            if (!string.IsNullOrEmpty(x.ResponseBody))
            {
                sb.AppendLine(Inv, $"<h4>Response body</h4><pre>{H(JsonTools.Pretty(x.ResponseBody))}</pre>");
            }

            sb.AppendLine("</details>");
        }

        sb.AppendLine("</article>");
    }

    internal static string StatusBadge(ResultStatus status) => status switch
    {
        ResultStatus.Succeeded => "<span class=\"badge ok\">OK</span>",
        ResultStatus.Failed => "<span class=\"badge fail\">FAILED</span>",
        ResultStatus.Cancelled => "<span class=\"badge warn\">CANCELLED</span>",
        _ => $"<span class=\"badge\">{status.ToString().ToUpperInvariant()}</span>",
    };

    private static string ChecksBadge(ExecutionResult r) =>
        r.Assertions.Count == 0 ? "–" : $"<span class=\"badge {(r.AllAssertionsPassed ? "ok" : "fail")}\">{r.AssertionsPassed}/{r.Assertions.Count}</span>";

    internal static void HtmlHeader(StringBuilder sb, string title)
    {
        sb.AppendLine("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"/>");
        sb.AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"/>");
        sb.AppendLine(Inv, $"<title>{H(title)}</title>");
        sb.AppendLine("""
<style>
:root{--bg:#0f1115;--fg:#e6e8eb;--muted:#9aa3ad;--card:#171a21;--line:#2a2f3a;--ok:#2ea043;--fail:#da3633;--warn:#d29922;--accent:#4c8dff}
@media (prefers-color-scheme: light){:root{--bg:#f6f7f9;--fg:#1d2127;--muted:#5d6672;--card:#fff;--line:#dde1e6}}
*{box-sizing:border-box}body{margin:0;padding:32px;background:var(--bg);color:var(--fg);font:14px/1.5 "Segoe UI",system-ui,sans-serif}
h1{margin:0 0 4px;font-size:24px}h2{margin-top:32px;border-bottom:1px solid var(--line);padding-bottom:6px}h3{margin:0 0 6px;font-size:15px}h4{margin:12px 0 4px;font-size:12px;color:var(--muted);text-transform:uppercase}
.muted{color:var(--muted)}code{font-family:"Cascadia Code",Consolas,monospace;font-size:12px}
pre{white-space:pre-wrap;word-break:break-word;background:rgba(127,127,127,.08);border:1px solid var(--line);border-radius:6px;padding:10px;font:12px/1.45 "Cascadia Code",Consolas,monospace;max-height:480px;overflow:auto}
table{border-collapse:collapse;width:100%;background:var(--card)}th,td{border:1px solid var(--line);padding:6px 8px;text-align:left;vertical-align:top}th{background:rgba(127,127,127,.08)}td.num{text-align:right;font-variant-numeric:tabular-nums}
.grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(420px,1fr));gap:16px}
.card{background:var(--card);border:1px solid var(--line);border-radius:10px;padding:14px;overflow:hidden}
.card img{max-width:100%;border-radius:6px;margin:6px 0}.card audio{width:100%;margin:6px 0}.card video{width:100%;max-height:480px;border-radius:6px;margin:6px 0;background:#000}
.badge{display:inline-block;padding:1px 8px;border-radius:999px;font-size:11px;font-weight:600;background:var(--line);color:var(--fg);vertical-align:middle}
.badge.ok{background:var(--ok);color:#fff}.badge.fail{background:var(--fail);color:#fff}.badge.warn{background:var(--warn);color:#000}
.error{border-left:3px solid var(--fail);padding:6px 10px;margin:6px 0;background:rgba(218,54,51,.1)}
.checks{list-style:none;padding:0}.checks li.pass{color:var(--ok)}.checks li.fail{color:var(--fail)}
details{margin-top:8px}summary{cursor:pointer;color:var(--accent);font-size:12px}
.matrix td.cell{text-align:center;font-weight:600}.matrix td.pass{background:rgba(46,160,67,.18)}.matrix td.fail{background:rgba(218,54,51,.18)}
footer{margin-top:40px;color:var(--muted);font-size:12px}
</style></head><body>
""");
    }

    internal static void HtmlFooter(StringBuilder sb)
    {
        sb.AppendLine(Inv, $"<footer>Generated by InferScope on {DateTime.Now:yyyy-MM-dd HH:mm:ss} · https://github.com/cpfaffinger/InferScope</footer>");
        sb.AppendLine("</body></html>");
    }
}
