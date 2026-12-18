# InferScope — Concept & Design

> A desktop workbench for technical users to **explore inference vendors, discover and filter their models by capability, fan a prompt out across any selection of models, compare the results side by side, inspect the raw HTTP traffic, and codify expectations as repeatable test suites.**

---

## 1. Problem statement

The inference market has fragmented into dozens of vendors: first-party labs (OpenAI, Anthropic, Google, Mistral, xAI, DeepSeek), hosting platforms (Together, Fireworks, DeepInfra, Groq, Cerebras) and aggregators/marketplaces (OpenRouter, CheaperInference, MartLLM, Hugging Face Router). Each one

* exposes a different catalog (hundreds of models, often with overlapping names),
* describes model capabilities in its own metadata dialect (or not at all),
* differs in price, latency, output quality and API quirks.

Answering *"which model at which vendor gives me the best answer for **this** prompt, at what latency and cost?"* typically means hand-written scripts, curl sessions and spreadsheets. InferScope turns that into a fast, repeatable, inspectable workflow.

## 2. Goals and non-goals

### Goals

| # | Goal |
|---|------|
| G1 | Connect to **any** vendor via a generic endpoint + API key, with **presets** for well-known vendors. |
| G2 | **Fetch all models** of one or many vendors into a single catalog. |
| G3 | **Detect capabilities** (chat, vision, reasoning, tools, image generation, TTS, STT, embeddings, rerank, web search, …) from vendor metadata, with name heuristics as fallback. |
| G4 | **Search and filter** the catalog by text, vendor and capability; select any subset. |
| G5 | Define a **prompt** (system/user, parameters, attachments, raw extra JSON) and **run it against the selection** concurrently. |
| G6 | A **comparison screen** showing all results side by side, rendered per output type (text, image, audio player, embedding stats). |
| G7 | **Debug view** per result: full request and response (headers redacted), pretty-printed and syntax-highlighted JSON, timings. |
| G8 | **Profiles** (vendor connections, prompts, suites) persist locally, API keys encrypted; import/export as JSON. |
| G9 | **Reports**: export runs as HTML (self-contained), Markdown, JSON, CSV. |
| G10 | **Control instances / test suites**: define expectations (assertions) against AI services and run them repeatedly — in the UI and headless in CI (JUnit output). |
| G11 | Responsive UI: nothing blocks the UI thread; runs are cancellable. |

### Non-goals (v1)

* Token streaming visualisation (responses are captured as complete exchanges, which keeps the debug view exact).
* Realtime/WebSocket APIs (models are catalogued and filterable, but not executable).
* Multi-turn chat. InferScope is a comparison and test bench, not a chat client.
* LLM-as-a-judge grading (planned, see §12).

## 3. Users

Engineers, ML/platform teams, and technically literate evaluators who are comfortable with API keys, JSON and HTTP status codes and want **transparency** rather than abstraction. The UI therefore exposes raw data instead of hiding it (raw model metadata, raw request/response, extra-body JSON).

## 4. Architecture

```
┌──────────────────────────────────────────────────────────────┐
│ InferScope.App (WPF, net10.0-windows, MVVM)                  │
│  Views ─ ViewModels ─ Controls (JsonViewer, AudioPlayer, …)  │
└───────────────▲──────────────────────────────────────────────┘
                │ uses
┌───────────────┴──────────────────────────────────────────────┐
│ InferScope.Core (net10.0, UI-agnostic, fully unit-tested)    │
│  Models · Providers · Execution · Testing · Persistence ·    │
│  Reporting · Util                                            │
└───────────────▲──────────────────────────────────────────────┘
                │ uses
┌───────────────┴───────────────┐   ┌──────────────────────────┐
│ InferScope.Cli (net10.0)      │   │ InferScope.Core.Tests    │
│ headless suite runner for CI  │   │ xUnit + coverlet         │
└───────────────────────────────┘   └──────────────────────────┘
```

* **Core has no UI dependency.** Everything that can be tested is in Core; the WPF layer is thin.
* **Raw HTTP, not vendor SDKs.** Transparency of the wire format is a product feature (G7), and a single HTTP pipeline keeps the behaviour identical across vendors.
* **MVVM** with CommunityToolkit.Mvvm source generators; Fluent styling with WPF-UI.

## 5. Domain model

| Entity | Purpose |
|--------|---------|
| `VendorPreset` | Built-in template: name, base URL, API style, default headers, optional catalog URL, API-key env var, docs link. |
| `VendorProfile` | A configured connection: base URL, API style, API key (plain, `env:VAR`, or encrypted at rest), extra headers, catalog URL, timeout, enabled flag. |
| `ModelInfo` | One model of one profile: id, display name, owner, capabilities (flags), context length, max output, price per 1M tokens, created date, raw metadata JSON. Key = `profileId::modelId`. |
| `ModelCapability` | Flags enum: Chat, TextCompletion, Vision, Reasoning, ToolCalling, StructuredOutput, WebSearch, ImageGeneration, ImageEdit, VideoGeneration, TextToSpeech, SpeechToText, AudioInput, AudioOutput, Embedding, Rerank, Moderation, Realtime, FileInput, VideoInput, Code. |
| `ExecutionKind` | How a model is invoked: Chat, TextCompletion, ImageGeneration, TextToSpeech, SpeechToText, Embedding, Rerank, Moderation, Unsupported. Derived from capabilities, overridable per prompt. |
| `PromptDefinition` | System + user prompt, temperature, top-p, max tokens, reasoning effort, kind override, image/audio attachment, voice, audio format, image size, rerank documents, **extra body JSON** (deep-merged into the request). |
| `RunSession` | One fan-out: prompt snapshot + one `ExecutionResult` per target model. |
| `ExecutionResult` | Status, latency, time-to-headers, text, reasoning, images, audio, embedding stats, token usage, estimated cost, finish reason, error, captured `HttpExchange`s, assertion results. |
| `HttpExchange` | Method, URL (secrets redacted), request headers (redacted) and body, status, response headers and body, timings, error. Large base64 payloads are elided in the captured body only. |
| `TestSuite` / `TestCase` / `AssertionDefinition` | The "control instances": cases with prompts and expectations, a list of target models, repetitions. |

## 6. Vendor integration

### 6.1 API styles

| Style | Model listing | Invocation |
|-------|---------------|-----------|
| **OpenAI-compatible** | `GET {base}/models` | `/chat/completions`, `/completions`, `/images/generations`, `/audio/speech`, `/audio/transcriptions` (multipart), `/embeddings`, `/rerank`, `/moderations` |
| **Anthropic** | `GET {base}/models` (paginated via `after_id`) | `POST {base}/messages` (text, images, thinking blocks, `output_config.effort`) |

Almost every vendor speaks the OpenAI dialect, so two adapters cover the whole market. Adapters are selected via `ProviderRegistry` and implement `IProviderAdapter`, so new styles (e.g. native Gemini) can be added without touching the UI.

### 6.2 Presets

OpenAI, Anthropic, Google Gemini (OpenAI-compatible endpoint), Mistral, Groq, Together AI, Fireworks, DeepInfra, OpenRouter, xAI, DeepSeek, Perplexity, Cerebras, **CheaperInference**, **MartLLM**, Hugging Face Router, Ollama (local), LM Studio (local), and two custom templates. A preset only pre-fills a profile; everything stays editable.

### 6.3 Catalog enrichment

Some vendors list only chat models under `/models` by default. A profile therefore has a **model list path**: the MartLLM preset uses `models?type=all` and the OpenRouter preset `models?output_modalities=all`, which adds image, video, speech, transcription, embedding and rerank models (MartLLM: 774 instead of 278 entries, OpenRouter: 784 instead of 475, December 2026). Profiles saved before this setting existed get their preset's paths on load.

Some vendors return thin `/models` payloads but publish a richer public catalog (CheaperInference: `/public/models` with `model_type`, `features`, endpoint and per-million pricing). A profile can therefore carry an optional **catalog URL**; its entries are merged by model id into the authenticated list. The authenticated list remains authoritative for *which* models are available.

### 6.4 Capability detection

`CapabilityDetector` reads every metadata dialect observed in the wild:

| Source field (examples) | Vendor(s) | Mapping |
|-------------------------|-----------|---------|
| `type`, `model_type`, `task` (`chat`, `image`, `speech`, `transcription`, `embedding`, `rerank`, `video`, `realtime`) | MartLLM, CheaperInference, Together | primary kind |
| `endpoint`, `endpoints`, `supported_endpoints`, `supportedGenerationMethods` | MartLLM, CheaperInference, OpenRouter, Gemini | primary kind from path |
| `input_modalities`, `output_modalities`, `architecture.*`, `architecture.modality` (`text+image->text`) | OpenRouter, MartLLM | Vision, AudioInput, FileInput, VideoInput, image/audio output |
| `supports_vision`, `supports_reasoning`, `supports_tools`, `supports_image_edit`, … | MartLLM, CheaperInference, others | traits |
| `features` (`image-input`, `reasoning`, `tool-use`, `structured-output`, `web-search`, …) | CheaperInference | traits |
| `supported_parameters` (`tools`, `reasoning`, `response_format`, `web_search_options`) | OpenRouter, MartLLM | traits |
| `capabilities` object (`{ "image_input": { "supported": true } }`, booleans, or string arrays) | Anthropic, Mistral, others | traits |

When metadata provides no primary kind, **name heuristics** apply (`whisper`/`transcribe` → STT, `tts` → TTS, `dall-e`/`gpt-image`/`flux` → image, `embed` → embedding, `rerank`, `o1/o3`/`-r1`/`thinking` → reasoning, …). Unknown models default to Chat unless metadata explicitly points to an unsupported endpoint.

## 7. Execution engine

* `RunEngine.CreateSession` creates one *pending* result per target so the UI can render cards immediately.
* `RunEngine.ExecuteSessionAsync` runs targets with a configurable **max concurrency** (`SemaphoreSlim`), a **per-request timeout** (linked `CancellationTokenSource`) and global **cancellation**.
* Every status change is reported through `IProgress<ExecutionResult>`, which marshals onto the UI thread.
* Timeouts, user cancellation, HTTP errors and transport errors are distinguished in the result.
* **Cost** is computed from vendor-reported cost (if present, e.g. `usage.cost`) or from catalog prices × token usage.
* **Video generation** is asynchronous at every vendor: submit a job, poll it, download the file (see 7.1).
* **Metrics per result:** total latency, time to response headers, input/output/reasoning tokens, tokens per second, output length, cost, finish reason.

### 7.1 Video generation

There is no common video API, so `VideoJob` normalises the dialects in use (checked against the vendor docs in December 2026):

| | OpenRouter | MartLLM | Sora-style gateways |
|---|---|---|---|
| Submit | `POST /videos` | `POST /video/generations` (profile setting *video generation path*) | `POST /videos` |
| Job | `id`, `polling_url`, `status` | `id`, `poll_url`, `cancel_url`, `status`, `progress` 0..1 | `id`, `status`, `progress` 0..100 |
| States | pending, in_progress, completed, failed, cancelled, expired | queued, running, succeeded, failed, canceled, expired | queued, in_progress, completed, failed |
| Result | `unsigned_urls[]` (key, same origin), `urls[]` (pre-signed) | `results[].url` + `content_type`, `width`, `height`, `duration_seconds` | `GET /videos/{id}/content` |
| Cost | `usage.cost` | `usage.cost_usd` | – |

The request body carries `model`, `prompt` and, when set, `duration`, `resolution`, `aspect_ratio`, `generate_audio` and `max_cost` (MartLLM refuses jobs above that price); anything else goes into the extra body JSON. Polling backs off from 2 s to 8 s; every poll is captured in the HTTP debug view, and `ExecutionResult.JobStatus`/`JobProgress` drive a live progress bar. A whole job is bounded by its own timeout (default 900 s) instead of the per-request timeout. On cancellation or timeout InferScope calls the job's `cancel_url`, if the vendor provides one, so an abandoned job stops being billed. The API key is only attached to URLs on the vendor's own origin; pre-signed CDN links never receive it. Videos are stored in the run (base64), played inline through Media Foundation, and embedded into HTML reports up to 40 MB. OpenAI's Sora API and Google's Veo preview were shut down in autumn 2026; Gemini's successor uses a different endpoint (`interactions`) and is on the roadmap.

## 8. Control instances: assertions and test suites

An `AssertionDefinition` targets the output text, the reasoning text or the raw response body.

| Type | Semantics |
|------|-----------|
| `Succeeded` | Request completed without error |
| `Contains` / `NotContains` | substring (optionally case-insensitive) |
| `ContainsAll` / `ContainsAny` | one expected value per line |
| `Equals` / `OneOf` | trimmed equality / equality with one of several lines |
| `StartsWith` / `EndsWith` | trimmed prefix/suffix |
| `Regex` / `NotRegex` | .NET regex with timeout |
| `IsJson` | output is (or contains, e.g. in a ```` ```json ```` fence) valid JSON |
| `JsonPathExists` / `JsonPathEquals` | `$.a.b[0]` style path into the extracted JSON |
| `MinLength` / `MaxLength` | characters |
| `MaxLatencyMs`, `MaxCostUsd`, `MaxOutputTokens` | non-functional budgets |
| `HttpStatus` | final HTTP status code |
| `Similarity` | normalised Levenshtein similarity to a reference ≥ threshold |

A **test suite** has cases (prompt + assertions), targets (profile + model references; resolved by id, then by profile name), and repetitions (to detect flakiness). `SuiteRunner` produces a pass/fail matrix (case × model). The same suite runs:

* in the app (matrix view, drill-down into any cell's request/response), and
* headless via `inferscope run-suite suite.json --profiles profiles.json --junit results.xml`, returning exit code `1` on failures — so AI services can be monitored in any CI pipeline.

Ad-hoc expectations can also be attached to a playground run; each result card then shows a pass/fail badge. A playground prompt with its expectations can be saved as a test case.

## 9. Persistence and security

* Storage root: `%APPDATA%\InferScope\` — `profiles.json`, `prompts.json`, `suites.json`, `settings.json`, `models.cache.json`, `runs\*.json`.
* JSON with camelCase, string enums, indented, written atomically (temp file + move).
* **API keys** are encrypted with Windows DPAPI (current user scope) and stored as `dpapi:<base64>`. Keys of the form `env:OPENAI_API_KEY` are stored verbatim and resolved at call time — recommended for shared profiles and CI.
* **Export** of profiles strips secrets by default; including them requires an explicit opt-in. Environment references survive export.
* Captured traffic never contains secrets: `Authorization`, `x-api-key`, `api-key`, `x-goog-api-key`, cookies and `key=` query parameters are masked.

## 10. User interface

Navigation rail with six areas; a status bar shows selection count and run progress.

1. **Vendors** — profile list; editor with preset picker, base URL, API style, key (masked, `env:` support), headers, catalog URL, timeout; *Test connection* (lists models and shows the exchange); import/export.
2. **Models** — unified catalog of all enabled profiles; full-text search (id, name, owner), capability chips (multi-select, *all-of* semantics), vendor filter, *selected only*; virtualised grid with capability badges, context, prices; details pane with raw metadata JSON; bulk select.
3. **Playground** — prompt editor and library, parameters, attachments, extra body JSON, expectations; list of selected targets with resolved execution kind; *Run* / *Cancel*, concurrency and timeout.
4. **Compare** — run history; results as **cards** (adjustable width) or **table**; type-aware rendering (text, images with zoom/save, audio player, embedding stats); detail pane with Output / Reasoning / Request / Response / Checks tabs; **diff** of two outputs; export HTML/Markdown/JSON/CSV; open a saved run.
5. **Test suites** — suite list, case editor, assertion grid, targets (take over current selection), run with pass/fail matrix, drill-down, export HTML/JUnit/Markdown/JSON, import/export suites.
6. **Settings** — theme, defaults, run history, data folder, about.

Responsiveness rules: all I/O is async; search is debounced; grids are virtualised; result updates arrive via `IProgress<T>`; long runs are cancellable.

## 11. Quality, CI/CD

* **Unit tests** (xUnit) for Core: detection on real-world metadata shapes, adapters against a fake `HttpMessageHandler`, assertions, JSON utilities, run engine concurrency/timeout/cancellation, suite runner, persistence and secrets, reports.
* **Coverage** with coverlet; ReportGenerator produces a summary in the job output, an HTML report artifact and a coverage badge.
* **CI** (GitHub Actions, `windows-latest`): restore → build (Release) → test with coverage → publish artifacts.
* **Release**: pushing a tag `v*` builds self-contained single-file `win-x64` binaries for the app and the CLI and attaches them to a GitHub release.
* Dependabot for NuGet and GitHub Actions.

## 12. Roadmap

* Streaming mode with time-to-first-token measurement.
* LLM-as-judge assertion (grade output with a chosen model and rubric).
* Native Gemini adapter (including Gemini Omni video via `interactions`), Azure OpenAI deployments.
* Image-to-video (first/last frame) without hand-written extra body JSON.
* Responses API and multi-turn conversations.
* Scheduled suite runs with trend charts (latency/cost/pass rate over time).
