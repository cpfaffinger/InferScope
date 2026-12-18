using System.Globalization;
using System.Reflection;
using InferScope.Core.Execution;
using InferScope.Core.Models;
using InferScope.Core.Persistence;
using InferScope.Core.Providers;
using InferScope.Core.Reporting;
using InferScope.Core.Testing;

namespace InferScope.Cli;

/// <summary>Entry point of the <c>inferscope</c> command line tool.</summary>
public static class Program
{
    public const int ExitOk = 0;
    public const int ExitTestFailures = 1;
    public const int ExitError = 2;

    public static async Task<int> Main(string[] args)
    {
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        return await RunAsync(args, Console.Out, Console.Error, null, cts.Token);
    }

    /// <summary>Executes a command line. <paramref name="handler"/> allows tests to replace the network.</summary>
    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error, HttpMessageHandler? handler = null, CancellationToken cancellationToken = default)
    {
        try
        {
            return await ExecuteAsync(args, output, error, handler, cancellationToken);
        }
        catch (CliException ex)
        {
            error.WriteLine($"error: {ex.Message}");
            return ExitError;
        }
        catch (OperationCanceledException)
        {
            error.WriteLine("cancelled");
            return ExitError;
        }
    }

    private static async Task<int> ExecuteAsync(string[] args, TextWriter output, TextWriter error, HttpMessageHandler? handler, CancellationToken cancellationToken)
    {
        var parsed = CliArguments.Parse(args);
        if (parsed.Command is null or "help" || parsed.Has("help") || parsed.Has("h"))
        {
            output.WriteLine(HelpText);
            return parsed.Command is null && args.Length > 0 && !parsed.Has("help") && !parsed.Has("h") ? ExitError : ExitOk;
        }

        var secrets = SecretResolver.CreateDefault();
        var registry = ProviderRegistry.CreateDefault(secrets, handler);
        switch (parsed.Command)
        {
            case "version":
                output.WriteLine($"inferscope {Version}");
                return ExitOk;
            case "presets":
                return Presets(output);
            case "models":
                return await ModelsAsync(parsed, output, error, secrets, registry, cancellationToken);
            case "run-suite":
                return await RunSuiteAsync(parsed, output, error, secrets, registry, cancellationToken);
            default:
                error.WriteLine($"error: unknown command '{parsed.Command}'. Run 'inferscope help'.");
                return ExitError;
        }
    }

    public static string Version =>
        typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    public const string HelpText = """
        inferscope - probe, compare and test AI inference vendors from the command line

        USAGE
          inferscope presets
              List built-in vendor presets (base URL, API style, key variable).

          inferscope models --profiles <profiles.json> [--profile <name>] [--capability <cap>] [--search <text>]
              Fetch the model catalog of every enabled vendor and print it with detected capabilities.
              Capabilities: chat, vision, reasoning, tools, search, image, tts, stt, audio, embedding, rerank, ...

          inferscope run-suite <suites.json> --profiles <profiles.json> [options]
              Run a test suite exported from the app. Exit code 0 = all passed, 1 = failures, 2 = error.
              --suite <name|id>      Suite to run when the file contains several (default: all)
              --concurrency <n>      Override parallel requests
              --repetitions <n>      Override repetitions per case
              --junit <file>         Write a JUnit XML report (CI test tab)
              --html <file>          Write a self-contained HTML report
              --md <file>            Write a Markdown report (e.g. $GITHUB_STEP_SUMMARY)
              --csv <file>           Write a CSV report
              --json <file>          Write the raw run as JSON
              --quiet                Only print the summary

          inferscope version

        API KEYS
          Profiles exported from the app strip keys unless you opt in. Use "apiKey": "env:MY_VAR" to read keys
          from environment variables (recommended for CI secrets).
        """;

    private static int Presets(TextWriter output)
    {
        var table = VendorPresets.All.Select(p => new[] { p.Id, p.Name, p.ApiStyle.ToString(), p.BaseUrl, p.ApiKeyEnvironmentVariable ?? "-" }).ToList();
        WriteTable(output, ["ID", "NAME", "STYLE", "BASE URL", "KEY VARIABLE"], table);
        return ExitOk;
    }

    private static async Task<int> ModelsAsync(CliArguments args, TextWriter output, TextWriter error, SecretResolver secrets, ProviderRegistry registry, CancellationToken ct)
    {
        var profiles = LoadProfiles(args, secrets);
        if (args.Value("profile") is { } only)
        {
            profiles = profiles.Where(p => p.Name.Equals(only, StringComparison.OrdinalIgnoreCase) || p.Id == only).ToList();
            if (profiles.Count == 0)
            {
                throw new CliException($"no profile named '{only}'.");
            }
        }

        var capability = ModelCapability.None;
        if (args.Value("capability") is { } capText && !CapabilityCatalog.TryParse(capText, out capability))
        {
            throw new CliException($"unknown capability '{capText}'.");
        }

        var search = args.Value("search")?.ToLowerInvariant();
        var catalog = new CatalogService(registry);
        var results = await catalog.RefreshAsync(profiles.Where(p => p.Enabled), cancellationToken: ct);
        var rows = new List<string[]>();
        var failed = false;
        foreach (var r in results)
        {
            if (!r.Result.IsSuccess)
            {
                failed = true;
                error.WriteLine($"{r.Profile.Name}: {r.Result.Error}");
                continue;
            }

            foreach (var m in r.Result.Models.OrderBy(m => m.Id, StringComparer.OrdinalIgnoreCase))
            {
                if (capability != ModelCapability.None && !m.Has(capability))
                {
                    continue;
                }

                if (search is not null && !$"{m.Id} {m.DisplayName} {m.OwnedBy}".Contains(search, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                rows.Add([r.Profile.Name, m.Id, CapabilityCatalog.ToShortText(m.Capabilities), m.ContextLength?.ToString(CultureInfo.InvariantCulture) ?? "-"]);
            }
        }

        WriteTable(output, ["VENDOR", "MODEL", "CAPABILITIES", "CONTEXT"], rows);
        output.WriteLine($"{rows.Count} model(s)");
        return failed ? ExitError : ExitOk;
    }

    private static async Task<int> RunSuiteAsync(CliArguments args, TextWriter output, TextWriter error, SecretResolver secrets, ProviderRegistry registry, CancellationToken ct)
    {
        var suitePath = args.Positional.FirstOrDefault() ?? args.Value("suites") ?? throw new CliException("missing suite file. Usage: inferscope run-suite <suites.json> --profiles <profiles.json>");
        var suites = ReadFile(suitePath, json => Transfer.ImportSuites(json));
        if (args.Value("suite") is { } name)
        {
            suites = suites.Where(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || s.Id == name).ToList();
        }

        if (suites.Count == 0)
        {
            throw new CliException("no matching test suite found.");
        }

        var profiles = LoadProfiles(args, secrets);
        var concurrency = args.Int("concurrency");
        var repetitions = args.Int("repetitions");
        var quiet = args.Has("quiet");
        var runner = new SuiteRunner(new RunEngine(registry));
        var allPassed = true;
        var reports = new List<SuiteRunResult>();

        foreach (var suite in suites)
        {
            if (concurrency is { } c)
            {
                suite.MaxConcurrency = Math.Clamp(c, 1, 64);
            }

            if (repetitions is { } r)
            {
                suite.Repetitions = Math.Clamp(r, 1, 100);
            }

            output.WriteLine($"▶ {suite.Name}: {suite.Cases.Count(c => c.Enabled)} case(s) × {suite.Targets.Count} model(s) × {suite.Repetitions}");
            var progress = quiet ? null : new SyncProgress<SuiteProgress>(p =>
            {
                if (p.Entry is { } e && e.Result.IsFinished)
                {
                    var mark = e.Passed ? "PASS" : "FAIL";
                    var reason = e.Passed ? string.Empty : " - " + (e.Result.Error ?? string.Join("; ", e.Result.Assertions.Where(a => !a.Passed).Select(a => $"{a.Description}: {a.Message}")));
                    output.WriteLine($"  [{p.Completed}/{p.Total}] {mark} {e.CaseName} @ {e.Result.ProfileName}/{e.Result.ModelId}{reason}");
                }
            });

            var result = await runner.RunAsync(suite, profiles, null, progress, ct);
            foreach (var warning in result.Warnings)
            {
                error.WriteLine($"  warning: {warning}");
            }

            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{(result.AllPassed ? "✔ PASSED" : "✘ FAILED")} {suite.Name}: {result.PassedCount}/{result.Total} passed in {(result.DurationMs ?? 0) / 1000:0.0} s"));
            allPassed &= result.AllPassed;
            reports.Add(result);
        }

        WriteReports(args, reports, output);
        return allPassed ? ExitOk : ExitTestFailures;
    }

    private static void WriteReports(CliArguments args, List<SuiteRunResult> runs, TextWriter output)
    {
        foreach (var (option, format) in new[] { ("junit", ReportFormat.JUnit), ("html", ReportFormat.Html), ("md", ReportFormat.Markdown), ("csv", ReportFormat.Csv), ("json", ReportFormat.Json) })
        {
            if (args.Value(option) is not { } path)
            {
                continue;
            }

            for (var i = 0; i < runs.Count; i++)
            {
                var target = runs.Count == 1 ? path : Path.Combine(Path.GetDirectoryName(path) ?? ".", $"{Path.GetFileNameWithoutExtension(path)}-{i + 1}{Path.GetExtension(path)}");
                var dir = Path.GetDirectoryName(Path.GetFullPath(target));
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                var content = SuiteReports.Render(runs[i], format);
                if (format == ReportFormat.Markdown && File.Exists(target))
                {
                    File.AppendAllText(target, Environment.NewLine + content);
                }
                else
                {
                    File.WriteAllText(target, content);
                }

                output.WriteLine($"  report: {target}");
            }
        }
    }

    private static List<VendorProfile> LoadProfiles(CliArguments args, SecretResolver secrets)
    {
        var path = args.Value("profiles") ?? throw new CliException("missing --profiles <profiles.json> (export it from the Vendors page).");
        var profiles = ReadFile(path, json => Transfer.ImportProfiles(json, secrets));
        if (profiles.Count == 0)
        {
            throw new CliException($"'{path}' contains no profiles.");
        }

        return profiles;
    }

    private static T ReadFile<T>(string path, Func<string, T> parse)
    {
        if (!File.Exists(path))
        {
            throw new CliException($"file not found: {path}");
        }

        try
        {
            return parse(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is FormatException or System.Text.Json.JsonException or InvalidOperationException)
        {
            throw new CliException($"cannot read '{path}': {ex.Message}");
        }
    }

    internal static void WriteTable(TextWriter output, string[] headers, IReadOnlyList<string[]> rows)
    {
        var widths = headers.Select((h, i) => Math.Min(60, Math.Max(h.Length, rows.Count == 0 ? 0 : rows.Max(r => r[i].Length)))).ToArray();
        output.WriteLine(string.Join("  ", headers.Select((h, i) => h.PadRight(widths[i]))).TrimEnd());
        foreach (var row in rows)
        {
            output.WriteLine(string.Join("  ", row.Select((c, i) => (c.Length > widths[i] ? c[..(widths[i] - 1)] + "…" : c).PadRight(widths[i]))).TrimEnd());
        }
    }

    /// <summary>Progress that reports synchronously (Progress&lt;T&gt; posts to the thread pool, which reorders console output).</summary>
    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        private readonly object gate = new();

        public void Report(T value)
        {
            lock (gate)
            {
                report(value);
            }
        }
    }
}

/// <summary>A user-facing CLI error (exit code 2).</summary>
public sealed class CliException(string message) : Exception(message);

/// <summary>Minimal argument parser: first token is the command, <c>--name value</c> options, <c>--flag</c> switches.</summary>
public sealed class CliArguments
{
    private static readonly HashSet<string> Flags = ["quiet", "help", "h"];

    public string? Command { get; private init; }

    public List<string> Positional { get; } = [];

    public Dictionary<string, string?> Options { get; } = new(StringComparer.OrdinalIgnoreCase);

    public static CliArguments Parse(string[] args)
    {
        var result = new CliArguments { Command = args.FirstOrDefault(a => !a.StartsWith('-'))?.ToLowerInvariant() };
        var commandSeen = false;
        for (var i = 0; i < args.Length; i++)
        {
            var a = args[i];
            if (a.StartsWith('-'))
            {
                var name = a.TrimStart('-');
                string? value = null;
                var eq = name.IndexOf('=');
                if (eq > 0)
                {
                    value = name[(eq + 1)..];
                    name = name[..eq];
                }
                else if (!Flags.Contains(name) && i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    value = args[++i];
                }

                result.Options[name] = value;
            }
            else if (!commandSeen)
            {
                commandSeen = true;
            }
            else
            {
                result.Positional.Add(a);
            }
        }

        return result;
    }

    public bool Has(string name) => Options.ContainsKey(name);

    public string? Value(string name) => Options.TryGetValue(name, out var v) && !string.IsNullOrWhiteSpace(v) ? v : null;

    public int? Int(string name)
    {
        if (Value(name) is not { } text)
        {
            return null;
        }

        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : throw new CliException($"--{name} expects a number.");
    }
}
