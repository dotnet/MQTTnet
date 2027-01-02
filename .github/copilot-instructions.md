# GitHub Copilot Instructions

Read and follow `AGENTS.md` in the repository root as the authoritative source of truth for all work in this repository.

## Quick Summary (See `AGENTS.md` for Full Rules)

- Write all code, comments, XML docs, commit messages, and PR text in **English**.
- Use **Conventional Commits** and strictly separate PR commits by concern (`fix`/`feat`/`perf`, `test`, `refactor`, `docs`).
- Prioritize **backward compatibility**: prefer additive APIs and mark superseded public APIs with `[Obsolete("Use <Replacement> instead.")]`. Mark unavoidable breaking changes with **`BREAKING`** in the PR description and `!` / `BREAKING CHANGE:` in the commit.
- Back every feature and bugfix with tests in `Source/MQTTnet.Tests` (unit and integration tests via `BaseTestClass` / `CreateTestEnvironment`), passing under `--configuration Release`.
- Document all new/modified public APIs with XML comments (including `<remarks>MQTT 5.0.0+ feature.</remarks>` for MQTT 5.0.0-only APIs) and prefer many small, focused files over god classes.
- Do not add external NuGet dependencies to shipping libraries, preserve `<IsAotCompatible>true</IsAotCompatible>`, and do not edit `Source/ReleaseNotes.md`.
