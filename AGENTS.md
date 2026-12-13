# CenterStage repository guide

CenterStage is a Windows .NET 10 desktop utility (MIT license, credit: SJ). Settings, statistics, and optional diagnostic logs live under `%APPDATA%/CenterStage/`.

## Workflow and privacy

- Keep Git commits authored with the repository's no-reply identity (`samonjoat <52766763+samonjoat@users.noreply.github.com>`). Never commit personal emails, credentials, machine-specific paths, or local `.env`/settings files.
- Keep local scratch notes and private working memory in gitignored files (`AGENTS.local.md`, `CLAUDE.local.md`, `GEMINI.local.md`, `docs/`, `implementation-plans/`, `.temp/`). If present locally, read `AGENTS.local.md` (or `CLAUDE.local.md`) and `docs/knowledge_base.md` before starting work.
- Implementing, editing, building, and testing directly on `develop` is allowed (work branches from `develop` are optional for distinct changes). Never implement or run development builds directly on `main`.
- Merging a work branch into `develop`, promoting `develop` to `main`, pushes, releases, visibility changes, and deployments require explicit confirmation.
- Do not create extra `git worktree` folders unless explicitly requested; remove any requested worktree once finished.
- No paid license, code-signing certificate, store access, or paid distribution infrastructure; unsigned manual installation is accepted.

## Build and test

Use Windows and `global.json`'s .NET 10 SDK:

```powershell
dotnet restore CenterStage.sln
dotnet build CenterStage.sln --no-restore
dotnet test CenterStage.sln --no-build --no-restore --verbosity minimal
```

- `TreatWarningsAsErrors` is enabled across the solution with no compatibility exceptions. `CenterStage.Core` targets `net10.0-windows` and depends on Windows desktop APIs.
- `Directory.Build.props` applies Release-only `<PathMap>` and strips symbols so Release builds do not embed local filesystem paths.
- After completing app changes (or whenever a running Debug `CenterStage.exe` from this checkout locks build outputs), stop that process, run `dotnet clean` + `dotnet build -c Debug` in the normal output folder (no separate build-copy folders), run the full test suite, and launch the rebuilt Debug executable once all checks pass. Never launch a failed or stale build.
- Never start the production `App` inside tests: use temporary `SettingsService` paths, `AddCenterStageServicesForTesting`, and owned/fake fixtures. `WpfTestThread` owns one plain `Application` with compiled resources; serialize resource-mutating tests.
- Native test fixtures must target only owned windows/processes and isolated `Local\CenterStage.Tests.*` mutex names. Do not mask flakiness with sleeps, retries, or skips.

## Architecture invariants

- **Ownership and shutdown:** `App` owns the DI provider; `CenterStageApplication` coordinates borrowed services without disposing them, and its standalone owned-provider path drains active work before disposal. `Stop()` invalidates generations and drains accepted operations without self-wait.
- **Settings and persistence:** `SettingsService` owns current state and serializes field updates against latest state; observers receive independent clones outside locks. `AtomicJsonFile` preserves `.bak` recovery. Legacy `AppSettings` JSON fields remain for persisted settings compatibility.
- **Manual and automatic centering:** Keyboard hooks capture bounded metadata only (no raw key or window-title logging). Manual recognition captures HWND/PID/TID/bounds before queueing and rejects stale identity/bounds/epoch/age. Automatic and manual centering share `WindowDetectionService` and per-app/exclusion rules.
- **Confirmed placement:** Success requires observed outer-origin placement within tolerance and unchanged size, not mere `SetWindowPos` acceptance. Skips and cancellations never count as failed attempts.
- **WPF and themes:** Normal Light/Dark palettes are strictly monochrome (except standard red close-button hover/pressed states `#E81123`/`#C50F1F` with white glyph); Windows High Contrast uses dynamic `SystemColors` overrides. Keep WPF state on its dispatcher, release static listeners on unload, and keep activity bars native WPF without external chart libraries.
