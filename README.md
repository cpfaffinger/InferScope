# InferScope

[![CI](https://github.com/cpfaffinger/InferScope/actions/workflows/ci.yml/badge.svg?branch=master)](https://github.com/cpfaffinger/InferScope/actions/workflows/ci.yml)
[![Coverage](https://raw.githubusercontent.com/cpfaffinger/InferScope/badges/coverage.svg)](https://github.com/cpfaffinger/InferScope/actions/workflows/ci.yml)
[![.NET 10](https://img.shields.io/badge/.NET-10%20LTS-512BD4)](https://dotnet.microsoft.com/)
[![License: MIT](https://img.shields.io/badge/license-MIT-green.svg)](LICENSE)

**InferScope is a Windows workbench for AI inference vendors.** You can connect any OpenAI- or Anthropic-compatible API and browse every model it offers, filtered by capability. Run one prompt against any set of models and compare the answers side by side. Every request and response is shown down to the raw HTTP, and test suites check vendors for regressions, in the app or headless in CI.

It suits engineers who evaluate vendors such as CheaperInference, MartLLM, OpenRouter or Together, or who check that a gateway behaves like the original API. Use it to pick the cheapest model that still passes your checks, or to make sure a model update didn't break your prompts.

![Compare view](docs/images/compare.png)

## Features

- **Vendor profiles with presets:** OpenAI, Anthropic, Google Gemini, Mistral, Groq, Together, Fireworks, DeepInfra, OpenRouter, CheaperInference, MartLLM, xAI, DeepSeek, Perplexity, Cerebras, Hugging Face, Ollama, LM Studio, plus custom OpenAI- or Anthropic-compatible endpoints. Profiles can be imported and exported.
- **A unified model catalog:** all vendors' `/models` lists are merged into one searchable table (MartLLM and OpenRouter are queried for every modality, not just chat). Capabilities (chat, vision, reasoning, tools, web search, image generation, TTS, STT, embeddings, rerank, and more) are detected from vendor metadata, with name-based heuristics as a fallback. Public catalogs (for example CheaperInference's) fill in pricing and context length.
- **Fan-out prompting:** one prompt is sent to N models in parallel, with limits on concurrency and timeouts. The request type is chosen per model (chat, completion, image, **video**, text-to-speech, speech-to-text, embedding, rerank or moderation) and can be overridden. Video generation runs as an asynchronous job (OpenRouter, MartLLM and Sora-style APIs): submit, poll with a live progress bar, download, and cancel the job at the vendor when you stop the run. You can attach images (for vision) and audio (for STT), and merge extra JSON into the request body.
- **Comparison screen:** cards or a table, sortable by latency, cost or length. Metrics include TTFB, tokens/s, token usage and estimated cost. A word-level diff compares two answers.
- **Output by type:** text and reasoning traces as text, images inline (open or save), audio in a built-in player, and videos in an inline video player (save or open externally).
- **HTTP debugging:** every request and response with headers, timings, pretty-printed and colored JSON, and *copy as cURL*. Secrets are always redacted.
- **Test suites ("control instances"):** cases (a prompt plus expected outcome) × target models × repetitions, shown as a pass/fail matrix. Checks include `Contains`, `Equals`, `Regex`, `IsJson`, `JsonPathEquals`, `MaxLatencyMs`, `MaxCostUsd`, `Similarity`, `HttpStatus`, `HasVideo` and [more](docs/CONCEPT.md#8-control-instances-assertions-and-test-suites).
- **Reports:** a self-contained HTML report (with images and audio embedded), plus Markdown, CSV, JSON (re-openable) and JUnit XML.
- **Headless CLI:** runs exported suites in CI with proper exit codes and JUnit output.

| Models | HTTP debugging | Test suites |
|---|---|---|
| ![Models](docs/images/models.png) | ![HTTP](docs/images/http-debug.png) | ![Suites](docs/images/test-suites.png) |

A video test suite against MartLLM: the job is polled until the clip is ready, then checked and played inline.

![Video generation](docs/images/video.png)

## Getting started

### Download

Get the latest `InferScope-<version>-win-x64.zip` from [Releases](https://github.com/cpfaffinger/InferScope/releases). It is a self-contained single file with no .NET install required. Unzip it and run `InferScope.exe`.

The command-line runner is published for Windows (`inferscope-cli-<version>-win-x64.zip`), Linux (`-linux-x64.tar.gz`) and macOS on Apple silicon (`-osx-arm64.tar.gz`). Each release also lists SHA-256 checksums in `SHA256SUMS.txt`. The binaries are not code-signed, so Windows SmartScreen and macOS Gatekeeper may ask for confirmation on first start.

### Build from source

Requirements: Windows 10/11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
git clone https://github.com/cpfaffinger/InferScope.git
cd InferScope
dotnet build InferScope.sln -c Release
dotnet test InferScope.sln
dotnet run --project src/InferScope.App
```

### First steps

1. **Vendors**: pick a preset and press **+**. Enter the API key, or `env:OPENAI_API_KEY` to read it from an environment variable. Then press **Test connection & load models**.
2. **Models**: filter by capability (for example *Reasoning* + *Tool calling*), search, and tick the models you want.
3. **Playground**: write the prompt, optionally add checks, then **Run**.
4. **Compare**: read the answers side by side, open the **HTTP** tab of any result, and export a report.
5. **Test suites**: in the Playground, use **Save as test case**, or build suites directly. Export them for the CLI.

## Command line (CI)

```text
inferscope presets
inferscope models    --profiles profiles.json [--profile <name>] [--capability reasoning] [--search llama]
inferscope run-suite suites.json --profiles profiles.json [--junit out.xml] [--html report.html] [--md summary.md]
```

Exit codes: `0` means all checks passed, `1` means at least one check failed, `2` means a usage or configuration error.

A typical GitHub Actions job, using profiles that reference secrets with `"apiKey": "env:MARTLLM_API_KEY"`:

```yaml
- name: Vendor regression tests
  env:
    MARTLLM_API_KEY: ${{ secrets.MARTLLM_API_KEY }}
  run: >
    inferscope run-suite tests/vendor-suites.json --profiles tests/profiles.json
    --junit TestResults/vendors.xml --md "$GITHUB_STEP_SUMMARY"
```

## Security

- API keys are encrypted at rest with **Windows DPAPI** (current user). `env:VAR` references are resolved at request time and never stored.
- Captured traffic always has `Authorization`, `x-api-key` and similar headers, and key query parameters, masked. The masking also applies to the cURL export and reports.
- Exports strip keys unless you explicitly opt in. Then they are written in plain text, so keep those files private.
- Data lives in `%APPDATA%\InferScope`. Set `INFERSCOPE_HOME` to use another folder (portable mode).

## Architecture

```text
src/
  InferScope.Core   net10.0          providers (OpenAI-compatible, Anthropic), capability detection, run engine,
                                     assertions, suites, persistence, reports. UI-independent and fully tested.
  InferScope.App    net10.0-windows  WPF + WPF-UI (Fluent), MVVM with CommunityToolkit.Mvvm
  InferScope.Cli    net10.0          headless runner (Windows, Linux, macOS)
tests/
  InferScope.Core.Tests              xUnit, fake HTTP handler and real vendor payload fixtures, no network
docs/CONCEPT.md                      full design and roadmap
```

InferScope talks to vendors over raw HTTP instead of vendor SDKs. That way it shows exactly what goes over the wire, and new OpenAI-compatible gateways work without code changes.

## Changelog

See [CHANGELOG.md](CHANGELOG.md).

## Contributing

Issues and pull requests are welcome; see [CONTRIBUTING.md](CONTRIBUTING.md). CI runs the build, the tests and coverage on every pull request.

## License

[MIT](LICENSE) © cpfaffinger
