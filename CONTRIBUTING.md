# Contributing to MQTTnet

Thank you for your interest in contributing to **MQTTnet**!

## Ways to Contribute

- **Questions & Usage Help:** Please use [GitHub Discussions](https://github.com/dotnet/MQTTnet/discussions) rather than opening an issue.
- **Bug Reports:** Open a [GitHub Issue](https://github.com/dotnet/MQTTnet/issues) with the affected MQTTnet version, target framework, and a minimal reproduction.
- **Feature Requests:** Start a discussion or open an issue describing the use case before implementing large changes.
- **Pull Requests:** Bug fixes, performance improvements, documentation updates, samples, and tests are welcome.

## Development Setup

1. Install the latest **.NET 10 SDK** (projects target `net8.0` and `net10.0`).
2. Clone the repository and build the solution:

   ```bash
   dotnet build MQTTnet.slnx
   ```

3. Run the unit test suite:

   ```bash
   dotnet test --solution MQTTnet.slnx
   ```

## Coding Guidelines

- **Code Style & Analyzers:** Follow the repository's `.editorconfig` and `Directory.Build.props` settings. `TreatWarningsAsErrors` is enabled, so all builds must succeed without warnings.
- **Performance & Allocations:** MQTTnet is a high-performance library. Avoid unnecessary heap allocations, boxing, or LINQ on hot paths (`Span<T>`, `Memory<T>`, and pooled buffers are preferred).
- **Async & Thread Safety:** Use `async`/`await` cleanly, propagate `CancellationToken`, avoid sync-over-async, and preserve thread safety.
- **API Compatibility:** Avoid breaking changes to public APIs unless discussed and agreed upon first.
- **Tests:** Add or update unit tests in `Source/MQTTnet.Tests` (or the relevant test project) for every bug fix and new feature.

## Submitting a Pull Request

1. Create a feature branch from `master`.
2. Keep changes focused and ensure `dotnet build MQTTnet.slnx` and `dotnet test --solution MQTTnet.slnx` pass.
3. Reference any related issue in the pull request description and explain what changed and why.

## Code of Conduct

This project follows the [.NET Foundation Code of Conduct](https://dotnetfoundation.org/code-of-conduct). See [CODE-OF-CONDUCT.md](CODE-OF-CONDUCT.md) for details.
