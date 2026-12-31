## Summary

<!-- Describe what this pull request changes and why. -->

Fixes #<!-- issue number (if applicable) -->

## Breaking Changes

<!-- If this PR contains an unavoidable breaking change (API, binary, or behavior/default), keep the BREAKING prefix below, explain what breaks, and provide migration steps. Otherwise, write "None." -->

None.
<!-- Example:
**BREAKING:** `SomeOldMethod` was replaced because additive compatibility was not feasible. Migrate callers to `SomeNewMethod`.
-->

## Checklist

- [ ] Commits follow [Conventional Commits](https://www.conventionalcommits.org/) and are strictly separated by concern (`fix`/`feat`/`perf`, `test`, `refactor`, `docs`).
- [ ] Backward compatibility is preserved (additive API + `[Obsolete]` where applicable), or unavoidable breaking changes are clearly marked with **`BREAKING`** above and `!` / `BREAKING CHANGE:` in the commit.
- [ ] New/modified public APIs include XML documentation comments (with `<remarks>MQTT 5.0.0+ feature.</remarks>` for MQTT 5.0.0-only APIs).
- [ ] Changes follow repository architecture (small, focused files rather than god classes; no external NuGet dependencies in shipping libraries; Native AOT compatible).
- [ ] Unit and/or integration tests were added or updated in `Source/MQTTnet.Tests` (or `Source/MQTTnet.Tests.Extensions.Socks5`) and pass in `Release` configuration.
- [ ] `dotnet build Source/MQTTnet.slnx --configuration Release` succeeds with zero warnings.
- [ ] `Samples/` was updated for new public features (if applicable) and `Source/ReleaseNotes.md` was left untouched.
