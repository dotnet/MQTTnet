# Contributing to MQTTnet

Thank you for your interest in contributing to **MQTTnet**! All code, comments, XML documentation, commit messages, issues, and pull requests must be written in **English**.

> **Using an AI coding agent?** Full technical and architectural guidelines are maintained in [AGENTS.md](AGENTS.md).

## Ways to Contribute

- **Questions & Usage Help:** Please use [GitHub Discussions](https://github.com/dotnet/MQTTnet/discussions) rather than opening an issue.
- **Bug Reports:** Open a [GitHub Issue](https://github.com/dotnet/MQTTnet/issues) with the affected MQTTnet version, target framework, and a minimal reproduction.
- **Feature Requests:** Start a discussion or open an issue describing the use case before implementing large changes.
- **Security Issues:** Please see [SECURITY.md](SECURITY.md) for responsible disclosure instructions.
- **Pull Requests:** Bug fixes, performance improvements, documentation updates, samples, and tests are welcome.

## Getting Started

On `master` (v5+), MQTTnet uses `Source/MQTTnet.slnx` targeting `net8.0` and `net10.0`, with **Microsoft.Testing.Platform** (`Source/global.json`) and **MSTest v4**. Run commands from the `Source/` directory:

```bash
cd Source

# Build the solution (Release enforces TreatWarningsAsErrors)
dotnet build MQTTnet.slnx --configuration Release

# Run the main unit & integration test suite
dotnet test --framework net10.0 --configuration Release --project MQTTnet.Tests/MQTTnet.Tests.csproj

# Run the SOCKS5 extension tests
dotnet test --framework net10.0 --configuration Release --project MQTTnet.Tests.Extensions.Socks5/MQTTnet.Tests.Extensions.Socks5.csproj
```

## Pull Requests & Commit Conventions

1. Branch off `master` (do not commit directly to `master` or `release/4.x.x`).
2. Use **[Conventional Commits](https://www.conventionalcommits.org/)** (`feat`, `fix`, `test`, `refactor`, `perf`, `docs`, `chore`, `ci`, `build`), with an optional scope such as `client`, `server`, `aspnetcore`, `rpc`, `socks5`, `topictemplate`, or `protocol`.
3. **Keep commits strictly separated by concern** within every PR:
   - Production fix, feature, or performance change (`fix`, `feat`, `perf`)
   - Unit and integration tests (`test`)
   - Refactoring (`refactor`) — always separate from functional changes
   - Samples and documentation (`docs`)
4. Keep PRs focused on a single issue or feature. Avoid unrelated reformatting or drive-by refactoring.

## Backward Compatibility

Backward compatibility is a top priority:

- Prefer **additive extensions** (new overloads, properties, options, or types) and mark superseded public APIs with `[Obsolete("Use <Replacement> instead.")]`.
- Do not remove existing `[Obsolete]` members in regular PRs (removals happen only in major releases).
- Only introduce a breaking change when an additive solution is disproportionately complex or impossible. When unavoidable, mark it prominently with **`BREAKING`** in the PR description (with migration steps) and use `!` / `BREAKING CHANGE:` in the Conventional Commit.

## Engineering & Code Guidelines

- **Tests:** Back every new feature and bugfix with tests in `Source/MQTTnet.Tests` (which includes both unit tests and in-process client/server integration tests via `BaseTestClass` / `CreateTestEnvironment`). Cover affected MQTT protocol versions (v3.1.0, v3.1.1, v5.0.0).
- **Public API XML Documentation:** Document all new or modified public APIs with XML comments, and mark MQTT 5.0.0-only APIs with `<remarks>MQTT 5.0.0+ feature.</remarks>`.
- **Modularity:** Prefer many small, focused files and classes over large monolithic classes.
- **Performance & Native AOT:** Avoid unnecessary allocations on hot paths, keep shipping libraries dependency-free, and preserve `<IsAotCompatible>true</IsAotCompatible>`.
- **Code Style:** Follow `Source/.editorconfig` and `Source/Directory.Build.props`, and include the `.NET Foundation` MIT license header on every new `.cs` file.
- **Samples & Release Notes:** Add or update examples in `Samples/` for new public features (in a separate `docs(samples)` commit). Do **not** edit `Source/ReleaseNotes.md` in PRs; maintainers update it at release time.

## Backports to `release/4.x.x` (MQTTnet v4)

The `release/4.x.x` branch is reserved strictly for **security issues and critical/severe bugs**. Fix the issue on `master` first, then open a separate minimal backport PR against `release/4.x.x` respecting its C# 7.3 (`LangVersion` 7.3) and older target-framework constraints (`MQTTnet.sln`).

## Code of Conduct

This project follows the [.NET Foundation Code of Conduct](https://dotnetfoundation.org/code-of-conduct). See [CODE-OF-CONDUCT.md](CODE-OF-CONDUCT.md) for details.
