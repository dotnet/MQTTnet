# Project rules for agents

## Rules that always apply

1. **No AI attribution.** Never add `Co-authored-by: Claude`, "Generated with Claude Code" or anything
   similar to commits, pull requests, issues, review comments, code or release notes. This also applies
   if older commits contain such lines.
2. **Every change goes through a pull request.** Never push to `master`. Request a review from
   `SeppPenner` or `chkr1011` (Christian), see "Pull requests".
3. **Every fix and every feature needs tests.** See "Tests".
4. **Every fix and every feature needs a release notes entry** in the same pull request, in the existing
   style. See "Release notes".
5. **Keep the existing code style.** See "Code style".

## What this is

MQTTnet is a .NET library for MQTT communication. It provides a client and a server (broker) and supports
MQTT 3.1.0, 3.1.1 and 5.0.0. The solution is `MQTTnet.slnx`.

NuGet packages, all below `Source`:

- `MQTTnet`: client, packets, formatters and shared code
- `MQTTnet.Server`: the server
- `MQTTnet.AspnetCore`: ASP.NET Core integration (the project file is `MQTTnet.AspNetCore.csproj`)
- `MQTTnet.Extensions.Rpc`, `MQTTnet.Extensions.Socks5`, `MQTTnet.Extensions.TopicTemplate`: extensions

Other projects:

- `Source/MQTTnet.Tests` and `Source/MQTTnet.Tests.Extensions.Socks5`: tests (MSTest)
- `Source/MQTTnet.Benchmarks`, `Source/MQTTnet.TestApp`, `Source/MQTTnet.AspTestApp`: benchmarks and
  manual test apps
- `Samples`: samples for users, update them if a change affects how the API is used

`Directory.Build.props` contains the target frameworks and the compiler and analyzer settings for all
projects.

## Build and test

```powershell
dotnet build MQTTnet.slnx --configuration Release
dotnet test --framework net10.0 --configuration Release --project Source/MQTTnet.Tests/MQTTnet.Tests.csproj
dotnet test --framework net10.0 --configuration Release --project Source/MQTTnet.Tests.Extensions.Socks5/MQTTnet.Tests.Extensions.Socks5.csproj
```

- To run a single test class, append `--filter "FullyQualifiedName~MqttClientOptionsBuilder_Tests"` to
  the test command.
- The tests in `MQTTnet.Tests` do not run in parallel, a full run takes several minutes.
- `TreatWarningsAsErrors` and the NuGet audit are enabled. Fix warnings, do not extend `NoWarn`.
  The only known warnings are `ASPDEPR008` in the benchmarks.
- The CI (`.github/workflows/ci.yml`) does not run the Socks5 tests, so run them locally if a change can
  affect them.
- Only claim that a build or test run passed if you ran it. Name failed or skipped tests.

## Tests

- A fix needs a test that fails without the fix. Check that it really does.
- A feature needs tests for the expected behavior, invalid input and edge cases. Test all affected
  protocol versions if they behave differently.
- Add tests to the matching existing class in `Source/MQTTnet.Tests`. Only create a new class if none fits.
- Test classes are named `Something_Tests`, test methods use underscores, e.g.
  `WithTcpServer_Action_Uses_RemoteEndpoint`.
- Tests with a client and a server derive from `BaseTestClass` and use
  `using var testEnvironment = CreateTestEnvironment(...)`.
- There is no `InternalsVisibleTo`, so tests use the public API.
- Never delete, disable or weaken a test to get a green run.
- Changes that only affect documentation or samples need no tests.

## Code style

`.editorconfig` and the surrounding code decide. The most important points:

- New C# files start with the license header:

  ```csharp
  // Licensed to the .NET Foundation under one or more agreements.
  // The .NET Foundation licenses this file to you under the MIT license.
  // See the LICENSE file in the project root for more information.
  ```

- File-scoped namespaces, `using` directives above the namespace, four spaces, braces on their own line.
- Omit the `private` modifier and do not use `this.`.
- Private fields are `_camelCase`, constants and `static readonly` fields are `PascalCase`.
- Prefer `var`.
- Nullable reference types are disabled. Check arguments with `ArgumentNullException.ThrowIfNull`.
- Use `ConfigureAwait(false)` when awaiting in library code. Tests do not need it.
- Asynchronous methods end with `Async`. Test methods do not.
- Comments are in English and explain why, not what. For protocol rules, name the MQTT specification
  section or statement, e.g. `[MQTT-3.8.3-4]`.
- Do not reformat or refactor code that is not part of the change.

Avoid breaking changes to the public API. If one is necessary, say so in the pull request and mark it in
the release notes. MQTTnet is used in performance-critical code, so avoid unnecessary allocations in the
code for sending, receiving and dispatching packets.

## Release notes

`Source/ReleaseNotes.md` contains the changes since the last release and is packed into the `MQTTnet`
NuGet package. Add one line per change:

```markdown
* Client: Add support for SOCKS5 proxies (#2251, thanks to @koepalex)
* Server: Fixed exposing Topic Alias to clients (#2250, thanks to @suhashollakc)
```

- Start with the affected area (`Client`, `Server`, `Core`, ...) and put the entry next to the others of
  that area.
- Describe the effect for users in one sentence, not the implementation.
- End with the pull request number. Add it in a follow-up commit once the pull request exists.
- Thank external contributors with `thanks to @name`, but not the maintainers.
- Mark breaking changes with `(BREAKING CHANGE!)`.
- Do not remove or rewrite entries of other changes. The maintainers reset the file after a release.

## Pull requests

- Create a branch from the current `master`, e.g. `fix/2034-tcp-server-endpoint` or
  `feature/2316-shared-subscriptions`. One topic per pull request.
- Request a review from `SeppPenner` or `chkr1011`. GitHub does not allow a review request to the author,
  so if one of them is the author, request the other one:
  `gh pr edit <number> -R dotnet/MQTTnet --add-reviewer chkr1011`.
  If you lack the permission to do that, tell the user.
- The title is a short English sentence that describes the change.
- The description links the issue (`Fixes #1234`) and explains the cause, the change and the tests that
  were run. Mention breaking changes and open points.
- Never merge a pull request yourself.

## Commits and releases

- Commit messages are in English: a short subject line and, if needed, a body that explains why.
- Do not create tags or releases and do not change the version in `ci.yml` unless a maintainer asks for
  it. A pushed tag that starts with `v` publishes the packages to nuget.org.
