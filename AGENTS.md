# AGENTS.md

Guidelines for AI coding agents and contributors working in the **MQTTnet** repository (`dotnet/MQTTnet`).

All code, comments, XML documentation, commit messages, and pull request descriptions in this repository must be written in **English**.

## Non-Negotiable Rules (TL;DR)

1. **Conventional Commits & Strict Commit Separation:** Use Conventional Commits and split every PR into separate thematic commits (`feat`/`fix`/`perf`, `test`, `refactor`, `docs`).
2. **Backward Compatibility First:** Prefer additive extensions and mark superseded APIs with `[Obsolete("Use <Replacement> instead.")]`. Only introduce breaking changes when additive evolution is disproportionately costly, and mark them prominently with **`BREAKING`** in the PR description plus `!` / `BREAKING CHANGE:` in the commit.
3. **Tests Required:** Every new feature and bugfix must include tests in `Source/MQTTnet.Tests` (which covers both unit tests and client/server integration tests) passing under `--configuration Release`.
4. **Public API XML Docs & Small Files:** Document all new/modified public APIs with XML comments (include `<remarks>MQTT 5.0.0+ feature.</remarks>` for MQTT 5.0.0-only APIs) and prefer many small, focused files over god classes.
5. **Zero External Dependencies & Clean Release Build:** Do not add third-party NuGet packages to shipping libraries, preserve `<IsAotCompatible>true</IsAotCompatible>`, and ensure `dotnet build Source/MQTTnet.slnx --configuration Release` succeeds with zero warnings.
6. **Scope & Release Notes:** Keep PRs tightly scoped, update `Samples/` for new public features in a separate `docs` commit, and do **not** edit `Source/ReleaseNotes.md`.

---

## 1. Repository Overview & Active Projects

MQTTnet is a high-performance, zero-dependency .NET library providing an MQTT client and server (broker) supporting MQTT **3.1.0**, **3.1.1**, and **5.0.0**.

On `master` (v5+), the active solution is **`Source/MQTTnet.slnx`**, targeting **`net8.0;net10.0`** (see `Source/Directory.Build.props`):

| Category | Projects in `Source/MQTTnet.slnx` |
| --- | --- |
| Core & Server | `Source/MQTTnet`, `Source/MQTTnet.Server`, `Source/MQTTnet.AspnetCore` (`MQTTnet.AspNetCore.csproj` — note folder/project casing on Linux) |
| Extensions | `Source/MQTTnet.Extensions.Rpc`, `Source/MQTTnet.Extensions.Socks5`, `Source/MQTTnet.Extensions.TopicTemplate` |
| Tests | `Source/MQTTnet.Tests`, `Source/MQTTnet.Tests.Extensions.Socks5` |
| Samples & Tooling | `Samples/MQTTnet.Samples.csproj`, `Source/MQTTnet.Benchmarks`, `Source/MQTTnet.TestApp`, `Source/MQTTnet.AspTestApp` |

- **Ignore unreferenced legacy directories:** Directories under `Source/` that are not referenced in `Source/MQTTnet.slnx` (e.g., `MQTTnet.Extensions.ManagedClient`, `MQTTnet.Extensions.WebSocket4Net`, `MQTTnet.PowerShell`, `MQTTnet.AspNetCore.Tests`) are legacy and must not be modified unless explicitly requested.

### Key Entry Points

| Area | Path |
| --- | --- |
| MQTT client core | `Source/MQTTnet/MqttClient.cs` |
| Packet formatter dispatch | `Source/MQTTnet/Formatter/MqttPacketFormatterAdapter.cs` |
| MQTT v3.1.x wire codec | `Source/MQTTnet/Formatter/V3/MqttV3PacketFormatter.cs` |
| MQTT v5.0.0 wire codec | `Source/MQTTnet/Formatter/V5/MqttV5PacketEncoder.cs`, `MqttV5PacketDecoder.cs` |
| MQTT server (broker) core | `Source/MQTTnet.Server/MqttServer.cs` |
| Server session lifecycle & queues | `Source/MQTTnet.Server/Internal/MqttClientSessionsManager.cs`, `MqttSession.cs` |
| Integration test harness | `Source/MQTTnet.Tests/Mockups/TestEnvironment.cs` |

---

## 2. Build & Test Commands

The repository uses **Microsoft.Testing.Platform** (`Source/global.json`) with **MSTest v4** (`EnableMSTestRunner=true`), not the legacy VSTest runner. Always run `dotnet build` and `dotnet test` from the **`Source/` directory** so `Source/global.json` activates Microsoft.Testing.Platform.

```bash
cd Source

# Build the entire solution (Release matches CI and enforces TreatWarningsAsErrors)
dotnet build MQTTnet.slnx --configuration Release

# Run the main test suite (unit + integration tests)
dotnet test --framework net10.0 --configuration Release --project MQTTnet.Tests/MQTTnet.Tests.csproj

# Run the SOCKS5 extension test suite
dotnet test --framework net10.0 --configuration Release --project MQTTnet.Tests.Extensions.Socks5/MQTTnet.Tests.Extensions.Socks5.csproj

# Run a targeted subset of tests (MSTest v4 / Microsoft.Testing.Platform --filter syntax)
dotnet test --framework net10.0 --project MQTTnet.Tests/MQTTnet.Tests.csproj --filter "FullyQualifiedName~General_Tests"
dotnet test --framework net10.0 --project MQTTnet.Tests/MQTTnet.Tests.csproj --filter "FullyQualifiedName~MyTestMethod"
```

- When changing target-framework-sensitive or conditional code, also verify with `--framework net8.0`.
- Note that `Source/MQTTnet.Tests` runs sequentially (`[assembly: DoNotParallelize]`).

---

## 3. Backward Compatibility & Breaking Changes

Backward compatibility is a **top priority** for MQTTnet across public APIs (source, binary, and runtime/default behavior).

1. **Additive-First:** Always prefer implementing changes as additive extensions (new overloads, properties, options, methods, or types) while keeping existing public APIs intact and delegating to the new implementation where feasible.
2. **Deprecate with `[Obsolete]`:** Mark superseded public APIs with `[Obsolete]` (`error: false`, warning only) and provide a clear pointer to the replacement, matching existing repository style:
   ```csharp
   [Obsolete("Use RemoteEndPoint instead.")]
   ```
   - Do **not** remove existing `[Obsolete]` members in normal pull requests; removals are reserved for major releases.
   - When internal compatibility code or tests intentionally invoke an `[Obsolete]` API, wrap only those calls with narrowly scoped `#pragma warning disable CS0618` / `#pragma warning restore CS0618`.
3. **Unavoidable Breaking Changes:** Only introduce a breaking change (signature, binary, or behavioral/default change) when an additive approach is disproportionately complex or impossible. When a breaking change is unavoidable:
   - Mark it prominently with **`BREAKING`** directly in the PR description, clearly stating what breaks and how users should migrate.
   - Also mark the corresponding Conventional Commit with `!` and/or a `BREAKING CHANGE:` footer (for example, `feat(client)!: ...` or `fix(server)!: ...`).

---

## 4. Git Workflow, Conventional Commits & Strict Commit Separation

- Never commit directly to `master` or `release/4.x.x`. Work on a dedicated branch and submit a pull request.
- **Conventional Commits:** Format all commit messages according to [Conventional Commits](https://www.conventionalcommits.org/):
  - Common types: `feat`, `fix`, `test`, `refactor`, `perf`, `docs`, `chore`, `ci`, `build`
  - Optional scopes: `client`, `server`, `aspnetcore`, `rpc`, `socks5`, `topictemplate`, `protocol`, `tests`, `samples`
  - Examples:
    - `fix(server): remove evicted queued publishes from session recovery tracking`
    - `test(server): add regression test for evicted publish session recovery`
    - `refactor(client): extract packet validation helper`
    - `docs(samples): add example for SOCKS5 client connection`
- **Strict Thematic Commit Separation:** Every pull request must separate changes into distinct, single-purpose commits rather than combining everything into one commit:
  - Production fix, feature, or performance change (`fix`, `feat`, `perf`)
  - Unit and integration tests (`test`)
  - Preparatory or follow-up refactoring (`refactor`) — always separate from behavioral changes so reviewers can audit functional diffs cleanly
  - Samples and documentation (`docs`)

  Example commit sequence for a PR:
  ```text
  refactor(client): extract keep-alive timer helper
  fix(client): prevent premature keep-alive timeout while publishing
  test(client): add integration test for keep-alive during large publishes
  docs(samples): demonstrate keep-alive configuration
  ```
- Intermediate commits do not strictly need to compile in isolation, provided the thematic separation is clean and the final PR branch builds cleanly with zero warnings and passes all tests.
- AI attribution trailers (such as `Co-authored-by:`) are allowed.

---

## 5. Testing Requirements

- Every new feature and bugfix **must** be backed by automated tests in `Source/MQTTnet.Tests` (or `Source/MQTTnet.Tests.Extensions.Socks5` for SOCKS5 changes).
- In MQTTnet, `Source/MQTTnet.Tests` contains both isolated **unit tests** and in-process **client/server integration tests**. New features and bugfixes should include end-to-end integration coverage where applicable, not just mocks.
- Inherit integration test classes from `BaseTestClass` and use `using var testEnvironment = CreateTestEnvironment(protocolVersion, trackUnobservedTaskException: true)` to spin up and cleanly dispose isolated test clients and servers.
  - Keep `trackUnobservedTaskException: true` enabled so leaked background exceptions fail the test immediately.
- Follow existing test naming and structure conventions:
  - Declare test classes as `[TestClass] public sealed class <Feature>_Tests` (inheriting `BaseTestClass` when using `TestEnvironment`, or standalone for pure unit tests).
  - Use descriptive `Pascal_Snake_Case` test method names (e.g., `Eviction_Removes_Only_The_Queued_Packet_From_Recovery`; `CA1707` is intentionally suppressed in test projects).
  - Use `[DataRow(...)]` to parameterize protocol versions, QoS levels, and flag combinations cleanly.
- For protocol or behavioral changes, test all affected MQTT protocol versions (especially `MqttProtocolVersion.V311` and `MqttProtocolVersion.V500`, and `V310` where relevant).
- Prefer deterministic synchronization (`TaskCompletionSource`, wait helpers, cancellation tokens) over arbitrary `Task.Delay` calls to avoid flaky tests.

---

## 6. Engineering Standards

### Public API Design Patterns & Namespaces
- **Flat Root Namespaces for Primary Feature Folders:** Keep primary user-facing types in the package root namespace even when organized into feature folders, so callers only need `using MQTTnet;` or `using MQTTnet.Server;`:
  - `MQTTnet`: `Connecting/`, `Disconnecting/`, `Options/`, `Publishing/`, `Receiving/`, `Subscribing/`, `Unsubscribing/` -> `namespace MQTTnet;`
  - `MQTTnet.Server`: `Disconnecting/`, `Events/`, `Options/`, `Status/`, `Stopping/` -> `namespace MQTTnet.Server;`
  - Use sub-namespaces for low-level, protocol, diagnostics, exception, and internal areas (`MQTTnet.Adapter`, `MQTTnet.Channel`, `MQTTnet.Certificates`, `MQTTnet.Diagnostics.*`, `MQTTnet.Exceptions`, `MQTTnet.Formatter`, `MQTTnet.Packets`, `MQTTnet.Protocol`, `MQTTnet.Internal`, `MQTTnet.Server.Exceptions`, `MQTTnet.Server.Internal.*`).
- **Lean Core Interfaces + `*Extensions`:** Keep core contracts (`IMqttClient`, `MqttServer`) minimal. Place convenience overloads in static `*Extensions` classes (`MqttClientExtensions`, `MqttServerExtensions`) to keep core interfaces clean and avoid breaking custom implementations or mocks.
- **Options, Builders & Validators:** Model configuration using plain `*Options` classes paired with fluent `sealed` `*OptionsBuilder` classes (`With...()` returning `this`, `Build()` validating via `*OptionsValidator`).
- **Async Events:** Expose public events as `event Func<TEventArgs, Task>` with an `*Async` suffix, backed internally by `AsyncEvent<TEventArgs>` (`InvokeAsync` / `TryInvokeAsync`). Do not introduce `async void` handlers or new synchronous `EventHandler` events.
- **Factories:** Expose new client/server builders and instances consistently through `MqttClientFactory` or `MqttServerFactory` (or via extension methods in extension packages).

### Performance, Memory & Native AOT
- MQTTnet is a high-performance library. Avoid unnecessary allocations on hot paths (packet parsing, serialization, topic matching, and message dispatch).
- Prefer `Span<T>`, `Memory<T>`, `ReadOnlySequence<byte>`, `ArrayPool<byte>`, and buffer reuse; avoid LINQ, unnecessary closures, and boxing in hot paths.
- All shipping libraries set `<IsAotCompatible>true</IsAotCompatible>`. Keep code trimming- and Native AOT-safe (avoid unbounded reflection, dynamic code generation, or trimming-unsafe patterns).
- For performance-oriented changes, verify impact using `Source/MQTTnet.Benchmarks` where appropriate.

### Async, Concurrency & Resource Safety
- Use clean `async`/`await`, consistently apply `.ConfigureAwait(false)` in library code to prevent `SynchronizationContext` deadlocks, and propagate `CancellationToken` across async call chains.
- Avoid sync-over-async (`.Result`, `.Wait()`, `.GetAwaiter().GetResult()`), deadlocks, and data races.
- Reuse existing internal primitives in `MQTTnet.Internal` (`AsyncLock`, `AsyncSignal`, `AsyncQueue<T>`, `AsyncTaskCompletionSource<T>`, `AsyncEvent<T>`, `Disposable` with `ThrowIfDisposed()`, `EmptyBuffer`, `MqttMemoryHelper`, and `TaskExtensions.RunInBackground(logger)`) rather than reinventing them.
- Ensure proper disposal of sockets, streams, timers, and semaphores, and never leave unobserved task exceptions behind.

### Logging, Exceptions & Guard Clauses
- Use MQTTnet's built-in `IMqttNetLogger` / `MqttNetSourceLogger` via `logger.WithSource(nameof(ClassName))` (from `MqttNetSourceLoggerExtensions`). Prefer the generic parameter overloads (e.g., `logger.Verbose("Message {0}.", value)`) over string interpolation (`$"..."`) in hot paths so disabled logging avoids boxing and string allocations. Never introduce `Microsoft.Extensions.Logging` dependencies in core packages.
- Throw specific domain exceptions from `MQTTnet.Exceptions` / `MQTTnet.Server.Exceptions` (especially `MqttProtocolViolationException` for MQTT spec violations, `MqttCommunicationException`, `MqttCommunicationTimedOutException`, `MqttConfigurationException`, etc.) rather than generic `Exception`.
- On `master`, prefer modern guard clauses (`ArgumentNullException.ThrowIfNull(...)`, `ObjectDisposedException.ThrowIf(...)`).

### Zero External Dependencies
- Do **not** add new external/third-party NuGet dependencies to the shipping libraries (`MQTTnet`, `MQTTnet.Server`, `MQTTnet.AspnetCore`, `MQTTnet.Extensions.Rpc`, `MQTTnet.Extensions.Socks5`, `MQTTnet.Extensions.TopicTemplate`, etc.).

### Architecture & File Granularity
- Prefer **many small, focused classes and files** over a few large files or god classes.
- Keep one primary type per file with a clear, single responsibility, organized into matching feature/domain folders (e.g., `Connecting/`, `Disconnecting/`, `Publishing/`, `Subscribing/`, `Packets/`).
- When extending an existing area, extract dedicated helpers, options, validators, or packet/handler types into their own files rather than growing large monolithic classes.
- Declare concrete internal types, builders (`*OptionsBuilder`), helpers, and test classes as `sealed` by default unless explicitly designed for inheritance.

### MQTT Protocol Compliance & Formatter Separation
- Strictly follow the OASIS MQTT **3.1.0**, **3.1.1**, and **5.0.0** specifications (packet encoding/decoding, reason codes, properties, session state, QoS flows, and error handling).
- Keep wire encoding/decoding cleanly separated between `Formatter/V3` (`MqttV3PacketFormatter`) and `Formatter/V5` (`MqttV5PacketEncoder`, `MqttV5PacketDecoder`, `MqttV5PropertiesReader`, `MqttV5PropertiesWriter`) behind `IMqttPacketFormatter`, using `MqttBufferReader` / `MqttBufferWriter` and dedicated `*PacketFactory` classes. Never leak MQTT 5.0 properties into V3 wire encoding.
- Verify cross-version parity: changes for MQTT 5.0 must not regress MQTT 3.1.0/3.1.1 behavior, and vice versa.

---

## 7. Code Style, Analyzers & File Conventions

- **Authoritative Formatting & Style Config:** Follow [`Source/.editorconfig`](Source/.editorconfig) (the primary cross-tool style configuration read by Visual Studio, VS Code, Rider/ReSharper, `dotnet format`, and Roslyn analyzers) and `Source/Directory.Build.props` strictly:
  - `TreatWarningsAsErrors=true`
  - `EnableNETAnalyzers=true` (`AnalysisLevel=latest`, `AnalysisMode=recommended`)
  - `ImplicitUsings=enable`, `Nullable=disable`, `AllowUnsafeBlocks=true`
  - UTF-8 encoding, LF line endings, 4-space indentation for C#/XML/project files (2 spaces for JSON/YAML), no trailing whitespace; respect `Source/.editorconfig` and `.gitattributes` (`* text=auto eol=lf`).
  - Always use braces (`{ ... }`) for `if`/`else`/`for`/`foreach`/`while`, avoid single-line embedded statements/blocks, place object initializer members on separate lines, keep lines within `max_line_length = 180`, and omit spaces inside parentheses.
  - Use file-scoped namespaces (`namespace X;`) on `master` (`Source/.editorconfig` suppresses `IDE0130` in flat-namespace feature folders).
  - Naming: `_camelCase` for fields, `PascalCase` for `const` and `static readonly` fields, prefer `var` when clear, implicit `private`, omit redundant `this.`.
- **Class Member Ordering** (matching `Source/MQTTnet.slnx.DotSettings` file layout):
  - Order class members consistently: public delegates -> public enums -> constants and static fields -> instance fields (`readonly` first, then alphabetical) -> constructors -> events -> properties/indexers (by access `public`, `internal`, `protected`, `private`, then alphabetical) -> methods (by access, then alphabetical) -> nested types.
- **Public API XML Documentation:** All new or modified public types, methods, properties, events, and enum members **must** include meaningful XML documentation comments (`<summary>`, plus `<param>` / `<returns>` where appropriate). Note that `CS1591` is suppressed globally in `Source/Directory.Build.props` for legacy coverage, so the compiler will not warn on missing XML docs — you must still add them.
  - If a public API or property applies only to **MQTT 5.0.0**, explicitly note this in the XML documentation using `<remarks>MQTT 5.0.0+ feature.</remarks>` (matching existing repository conventions):
    ```csharp
    /// <summary>
    ///     Gets or sets the session expiry interval in seconds.
    /// </summary>
    /// <remarks>MQTT 5.0.0+ feature.</remarks>
    public uint SessionExpiryInterval { get; set; }

    /// <summary>
    ///     Gets or sets the legacy endpoint string.
    /// </summary>
    [Obsolete("Use RemoteEndPoint instead.")]
    public string Endpoint { get; set; }
    ```
- **License Header:** Add the `.NET Foundation` MIT license header at the top of every new `.cs` file (also configured via `file_header_template` in `Source/.editorconfig`):
  ```csharp
  // Licensed to the .NET Foundation under one or more agreements.
  // The .NET Foundation licenses this file to you under the MIT license.
  // See the LICENSE file in the project root for more information.
  ```
- Do not disable warnings or analyzers globally, and do not add `#pragma warning disable` without a clear, narrowly scoped justification (such as `CS0618` for `[Obsolete]` compatibility coverage).

---

## 8. Samples & Release Notes

- **Samples (`Samples/`):** When introducing new public features or APIs, add or update corresponding usage examples in `Samples/` in a dedicated `docs(samples): ...` commit and verify that `Samples/MQTTnet.Samples.csproj` builds cleanly.
  - Because `Samples/Program.cs` discovers and invokes samples via reflection (`GetExportedTypes()` and `public static` methods), declare sample classes as `public static`, expose each runnable sample as a parameterless `public static async Task` method, and keep any helper methods `private` or `internal`.
- **Release Notes (`Source/ReleaseNotes.md`):** Do **not** edit `Source/ReleaseNotes.md` in pull requests. This file is embedded into NuGet packages during builds and updated by maintainers at release time to prevent merge conflicts.

---

## 9. Backports to `release/4.x.x` (MQTTnet v4)

- The `release/4.x.x` branch is in maintenance mode and accepts **security issues and critical/severe bugs only** (no new features, no general refactoring).
- **Master-First:** Fix the issue on `master` first, then open a separate, minimal backport PR against `release/4.x.x` (unless the issue exists exclusively in v4).
- Respect v4 technical constraints:
  - Solution file is `MQTTnet.sln`.
  - Language version is **C# 7.3** (`LangVersion` 7.3) — do not use newer C# language features (e.g., file-scoped namespaces, target-typed `new()`, nullable syntax, modern pattern matching).
  - Multi-targeting includes older frameworks (`netstandard1.3`, `netstandard2.0`, `netstandard2.1`, .NET Framework) — guard newer APIs with appropriate `#if` directives or use compatible equivalents.

---

## 10. Scope Discipline & Guardrails

- Keep pull requests strictly focused on the assigned issue or feature. Do not reformat unrelated files or perform unsolicited drive-by refactoring.
- Do not modify CI workflows, package signing, or versioning files (`.github/workflows/ci.yml`, `Source/Directory.Build.targets`, package versions) unless explicitly requested.

---

## 11. Pull Request Checklist

Before opening or finalizing a pull request, verify:

- [ ] Commits follow Conventional Commits and are strictly separated by concern (`fix`/`feat`, `test`, `refactor`, `docs`).
- [ ] Backward compatibility is preserved (additive API + `[Obsolete]` where applicable), or unavoidable breaking changes are explicitly marked with **`BREAKING`** in the PR description and `!` / `BREAKING CHANGE:` in the commit.
- [ ] Public APIs include XML documentation comments (with `<remarks>MQTT 5.0.0+ feature.</remarks>` for MQTT 5.0.0-only APIs), and code is organized into small, focused files rather than god classes.
- [ ] Unit and integration tests cover the change (including affected MQTT protocol versions) and pass under `Release`.
- [ ] `dotnet build Source/MQTTnet.slnx --configuration Release` succeeds with zero warnings.
- [ ] New public features include updated examples in `Samples/` (separate `docs` commit), and `Source/ReleaseNotes.md` is untouched.
- [ ] No external NuGet dependencies were added to shipping libraries, and Native AOT compatibility is preserved.
