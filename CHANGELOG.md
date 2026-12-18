# Changelog

All notable changes to this project are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project uses [Semantic Versioning](https://semver.org/).

## [1.0.0] - 2026-12-18

First stable release.

### Vendors and models

- Generic vendor profiles for OpenAI-compatible APIs and the Anthropic API, with 20 presets for well-known vendors, gateways and local servers (OpenAI, Anthropic, Google Gemini, Mistral, Groq, OpenRouter, MartLLM, CheaperInference, Ollama, LM Studio and more).
- API keys encrypted with Windows DPAPI, or referenced from environment variables with `env:VAR`.
- Model catalog across all vendors, with search and capability filters (chat, vision, reasoning, tool calling, structured output, embeddings, image generation, speech, transcription, rerank, video generation and more). Each vendor's list path is configurable, so gateways list all modalities.
- Import and export of profiles; keys are stripped unless you opt in.

### Running prompts

- Playground: run one prompt against any selection of models in parallel, with per-request timeouts and cancellation.
- Compare view with the answers side by side, latency, time to first token, tokens per second and cost.
- Type-appropriate output: text and Markdown, JSON, images, an audio player, embeddings and a video player.
- Video generation as asynchronous jobs: submit, poll with progress, cancel at the vendor when stopped, download and play inline. Supports the OpenRouter, MartLLM and Sora-style job dialects, with duration, resolution, aspect ratio, audio and a per-video cost cap.
- HTTP debugging: every request and response with formatted JSON, timing and cURL export; secrets are always masked.

### Test suites

- Control instances: prompts with checks (contains, equals, regex, valid JSON, JSON path, length, max latency, max cost, max output tokens, HTTP status, similarity, has video and more) run against a fixed set of models, with repetitions and a pass/fail matrix.
- Reports as HTML, Markdown, CSV, JSON and JUnit XML.
- `inferscope` command-line runner for CI on Windows, Linux and macOS, with exit codes for pass, fail and usage errors.

[1.0.0]: https://github.com/cpfaffinger/InferScope/releases/tag/v1.0.0
