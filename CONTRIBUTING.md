# Contributing to InferScope

Thanks for helping! This short guide keeps changes easy to review.

## Development setup

- Windows 10/11 with the .NET 10 SDK (the CLI and Core also build on Linux and macOS).
- `dotnet build InferScope.sln` builds everything. `dotnet test InferScope.sln` runs the unit tests, which make no network calls.
- The desktop app keeps its data in `%APPDATA%\InferScope`. To keep test data separate, set `INFERSCOPE_HOME` to a scratch folder.

## Guidelines

- Keep vendor logic in `InferScope.Core`, behind `IProviderAdapter`. The UI should only call Core services.
- New vendor quirks need a test with a trimmed real payload in `tests/InferScope.Core.Tests/Fixtures`.
- Never log or persist secrets. Route captured traffic through `Redactor`.
- Prefer vendor metadata to name heuristics when detecting capabilities.
- Build with zero warnings, and follow `.editorconfig`.

## Adding a vendor preset

Add an entry to `VendorPresets.All` (`src/InferScope.Core/Models/VendorPreset.cs`) with the base URL, API style, the environment variable for its key and a link to its docs. If the vendor publishes a richer public model catalog, set `CatalogUrl` so that pricing and context length are merged in.

## Pull requests

1. Fork the repository and create a feature branch.
2. Add or update tests, and make sure `dotnet test` passes.
3. Describe what changed and why. Screenshots help for UI changes.
