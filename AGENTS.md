# BeamScribe Contributor & Agent Guide

This repository targets **Windows (`net10.0-windows10.0.19041`, `win-x64`)** using the **.NET 10 SDK** and **C# 14**.
Code style is defined in the root [`.editorconfig`](.editorconfig) and enforced alongside `TreatWarningsAsErrors` and `EnforceCodeStyleInBuild` in [`Directory.Build.props`](Directory.Build.props).

## Prerequisites

- **Git** (no Python, Node.js, or third-party hook managers required)
- **.NET 10 SDK** (`10.0.x`)

## 1. Activate Native Git Hooks

Run once per clone to enable the repository-managed pre-commit hook:

```sh
git config core.hooksPath .githooks
```

On every commit, `.githooks/pre-commit` checks staged `.cs` files with `dotnet format whitespace BeamScribe.slnx --verify-no-changes --include ...` and blocks the commit if formatting violations are found.

## 2. Format Verification & Auto-Formatting

Run the same strict format check used by CI (`.github/workflows/format.yml`):

```sh
# Full format verification (matches CI)
dotnet restore BeamScribe.slnx
dotnet format BeamScribe.slnx --no-restore --verify-no-changes

# Whitespace-only verification (fast check used by pre-commit hook)
dotnet format whitespace BeamScribe.slnx --verify-no-changes
```

To automatically fix formatting violations:

```sh
# Auto-format the entire solution
dotnet format BeamScribe.slnx

# Auto-format whitespace only
dotnet format whitespace BeamScribe.slnx
```

> **Note (Linux / non-Windows environments):** `Directory.Build.props` already sets `<EnableWindowsTargeting>true</EnableWindowsTargeting>`, so `dotnet restore` and `dotnet format` run directly on Linux without extra environment flags (as used by `.github/workflows/format.yml` on `ubuntu-latest`).

## 3. Build & Test

Run the same build and test checks enforced by CI (`.github/workflows/ci.yml`):

```sh
# Restore packages
dotnet restore BeamScribe.slnx

# Build Release (x64) with TreatWarningsAsErrors and EnforceCodeStyleInBuild
dotnet build BeamScribe.slnx -c Release --no-restore

# Run unit tests (add --logger trx --results-directory TestResults to emit TRX logs like CI)
dotnet test -m:1 -p:BuildInParallel=false BeamScribe.slnx -c Release --no-build --logger trx --results-directory TestResults
```

Or as a shorter local two-step workflow (restore + build, then test):

```sh
# Restore and build Release (x64)
dotnet build BeamScribe.slnx -c Release

# Run unit tests
dotnet test -m:1 -p:BuildInParallel=false BeamScribe.slnx -c Release --no-build
```

> **Note (CI build parity):** CI (`.github/workflows/ci.yml`) runs with `ContinuousIntegrationBuild=true`, which enforces `NU1900` (unreachable NuGet audit feeds) as an error and emits deterministic `/_/` source paths. Default local commands omit this flag so offline local builds stay unblocked; pass `-p:ContinuousIntegrationBuild=true` (for example, `dotnet restore BeamScribe.slnx -p:ContinuousIntegrationBuild=true` or `dotnet build BeamScribe.slnx -c Release -p:ContinuousIntegrationBuild=true`) to reproduce strict CI enforcement locally.

## 4. Style & Line-Ending Conventions

- Follow `.editorconfig` (4-space indentation for C# and XAML, 2-space indentation for `.csproj`, `.slnx`, `.json`, and `.yml`).
- Respect `.gitattributes`: `*.xaml`, `*.csproj`, `*.props`, and `*.slnx` use `CRLF` line endings; `.githooks/*` and `*.sh` scripts use `LF` line endings.
- Do not add `continue-on-error` or suppress formatting/analyzer warnings to bypass CI checks.

## 5. Architecture, SOLID, MVVM & Modern C# Standards

### File & Class Size Discipline

- **One file = one top-level type:** Place each public/internal class, record, struct, interface, or enum in its own `.cs` file matching the type name (trivial private nested helpers or tiny file-scoped helpers only when tightly owned by that single type).
- **Size limits:** Target **under 300 lines** per `.cs` file/class; **500 lines is a hard maximum** reserved only for genuinely cohesive coordinators or low-level render/protocol state machines. Before growing a class past 300 lines, decompose by responsibility into collaborators, workflows, or services.
- **Modular XAML:** Keep windows thin by composing focused `UserControl`s under [`src/BeamScribe.App/Views/Shell/`](src/BeamScribe.App/Views/Shell) (or feature folders) and thematic resource dictionaries under `src/BeamScribe.App/Theme/` aggregated by [`Theme/DarkTheme.xaml`](src/BeamScribe.App/Theme/DarkTheme.xaml) (maintaining `StaticResource` declaration order and declaring `BoolToVis` only once in [`App.xaml`](src/BeamScribe.App/App.xaml)).

### SOLID Principles & Project Boundaries

- **Single Responsibility (SRP):** Separate domain models (`Models/`), validation rules (`*ValidationRules`), geometry/toolpath/protocol algorithms ([`Geometry/`](src/BeamScribe.Core/Geometry), [`Editing/`](src/BeamScribe.Core/Editing), [`Import/`](src/BeamScribe.Core/Import), [`Toolpath/`](src/BeamScribe.Core/Toolpath), [`Grbl/`](src/BeamScribe.Core/Grbl)), UI workflows ([`Workflows/`](src/BeamScribe.App/Workflows)), platform/OS adapters ([`Services/`](src/BeamScribe.App/Services)), canvas/preview render caches ([`Controls/Canvas/`](src/BeamScribe.App/Controls/Canvas), [`Controls/Preview/`](src/BeamScribe.App/Controls/Preview)), and ViewModels ([`ViewModels/`](src/BeamScribe.App/ViewModels)).
- **Open/Closed & Liskov (OCP/LSP):** Extend polymorphic types (such as `ShapeItem` subclasses under [`Models/Shapes/`](src/BeamScribe.Core/Models/Shapes)) without breaking base invariants or JSON polymorphic serialization.
- **Interface Segregation (ISP):** Prefer narrow, role-specific interfaces over god-interfaces (e.g., `IUserPromptService`, `IFileDialogService`, `IFeatureDialogService`, `IDocumentEditor`, `IUndoRedoManager`, `IDocumentHitTester`, `IGrblController`, `ICanvasController`, `IWorkspaceSession`).
- **Dependency Inversion (DIP) & DI Composition Root:** Register services, workflows, and ViewModels in [`src/BeamScribe.App/DependencyInjection/ServiceCollectionExtensions.cs`](src/BeamScribe.App/DependencyInjection/ServiceCollectionExtensions.cs) and compose the app in [`src/BeamScribe.App/App.xaml.cs`](src/BeamScribe.App/App.xaml.cs) (do not reintroduce `StartupUri`, service locators, or multi-delegate constructor bags). Inject platform abstractions (`IUiDispatcher`, `IFileSystem`, `IProjectSerializer`, `IVectorImporterService`, `IClipboardService`, `IExternalProcessLauncher`) instead of calling static WPF/OS APIs directly.
- **Pure `BeamScribe.Core` Boundary:** Keep `src/BeamScribe.Core` strictly UI-framework-free and free of `CommunityToolkit.Mvvm` and `Microsoft.Extensions.DependencyInjection` package references.

### MVVM & WPF Standards

- **No WPF types in ViewModels or Workflows:** Types in `ViewModels/` and `Workflows/` must not reference `System.Windows.*` UI controls, `Brush`, `Application.Current`, or `LaserCanvasControl`. Expose semantic state (enums such as `GrblState`, primitives, commands) and translate to UI visuals in XAML via converters ([`Converters/GrblStateToBrushConverter.cs`](src/BeamScribe.App/Converters/GrblStateToBrushConverter.cs)) or attached properties ([`Controls/ButtonAssist.cs`](src/BeamScribe.App/Controls/ButtonAssist.cs)).
- **CommunityToolkit.Mvvm (`8.4.2`) Partial Property Pattern:** Use `[ObservableProperty]` on C# 13/14 `public partial T Property { get; set; }` declarations — do not introduce legacy private backing-field `_field` `[ObservableProperty]` syntax. Use `[RelayCommand]`, `[NotifyPropertyChangedFor(...)]`, and `[NotifyCanExecuteChangedFor(...)]`.
- **Validation (`ObservableValidator`):** Inherit validated editors from `ValidatedViewModelBase`. Any type referenced by `[CustomValidation(typeof(...), ...)]` **must be `public`** (with `public static` validation methods), as enforced at runtime by `System.ComponentModel.DataAnnotations`.
- **Thin Code-Behind:** Limit `.xaml.cs` files to `InitializeComponent()`, DI constructor wiring, and pure view-layer event/focus/SkiaSharp hooks; keep business logic, state, and persistence out of code-behind.

### Modern C# 14 & Performance Hygiene

- Prefer C# 14 / modern idioms where they improve clarity: `field` contextual keyword for custom property accessors (preserving `PropertyChanging` before mutation when required), file-scoped namespaces, primary constructors where concise, collection expressions (`[]`), `init`/`required` properties, pattern matching (`is not`, switch expressions), and `ReadOnlySpan<char>` / zero-allocation patterns on hot paths (GRBL status parsing, selection queries, canvas rendering).
- Keep `<Nullable>enable</Nullable>` strictly clean with no analyzer suppressions or warning bypasses.

### Testing Standards

- Unit-test ViewModels and workflows through interfaces using the shared fakes in [`tests/BeamScribe.App.Tests/TestFakes/`](tests/BeamScribe.App.Tests/TestFakes) (`MainViewModelTestHarness`, `ImmediateUiDispatcher`, `FakeDialogService`, `FakeFileSystem`, etc.) rather than live WPF windows or hardware.
- Annotate any test class in `tests/BeamScribe.App.Tests` that runs on an STA thread or instantiates WPF controls (`LaserCanvasControl`, `ListBox`, `ContextMenu`, etc.) with `[Collection(WpfStaTestCollection.Name)]` (defined in [`tests/BeamScribe.App.Tests/WpfStaTestCollection.cs`](tests/BeamScribe.App.Tests/WpfStaTestCollection.cs)) to serialize `Application.LoadComponent` and prevent `System.IO.Packaging.PackagePart` concurrency races.
- Load split `Theme/` and `Views/Shell/` XAML via [`XamlTestHelper`](tests/BeamScribe.App.Tests/XamlTestHelper.cs) in static XAML regression tests.

## 6. Branch Governance & Required Status Checks

Merges into `main` are governed by GitHub repository ruleset **`Main`** (`id 30589878`, targeting `~DEFAULT_BRANCH`, `enforcement: "active"`). Before opening or updating a pull request, run the matching local format, build, and test commands in Sections 2 and 3.

### Required Status Checks

Both checks are bound to GitHub Actions (`integration_id: 15368`) with non-strict mode (`strict_required_status_checks_policy: false`), `required_approving_review_count: 0`, and `require_extra_approval_for_unattributed_changes: true`:

| Required check (`context`) | Integration ID | Workflow | Local equivalent |
| --- | --- | --- | --- |
| `Build and Test` | `15368` (GitHub Actions) | `.github/workflows/ci.yml` | `dotnet restore BeamScribe.slnx && dotnet build BeamScribe.slnx -c Release --no-restore && dotnet test -m:1 -p:BuildInParallel=false BeamScribe.slnx -c Release --no-build` |
| `Verify dotnet format` | `15368` (GitHub Actions) | `.github/workflows/format.yml` | `dotnet format BeamScribe.slnx --verify-no-changes` |

### Workflow & Governance Guardrails

- Do **not** add `paths` or `paths-ignore` filters to `.github/workflows/ci.yml` or `.github/workflows/format.yml`; skipped workflows leave required checks stuck in a pending state.
- Do **not** rename the `Build and Test` or `Verify dotnet format` job display names without updating ruleset `Main` (`id 30589878`) and [`.github/rulesets/main.json`](.github/rulesets/main.json) in the same change.
- Keep both required checks bound to `integration_id: 15368` (GitHub Actions) so untrusted third-party apps cannot spoof a passing status check.
- Do **not** enable legacy branch protection on `main` alongside ruleset `Main` (`id 30589878`).
- Do **not** add `.github/workflows/ruleset-drift.yml` (`Check Ruleset Drift`) as a required status check in `.github/rulesets/main.json`, because an intentional PR that updates `.github/rulesets/main.json` will report drift until a repository administrator applies the change.

### Ruleset Drift Detection (`.github/workflows/ruleset-drift.yml`)

A read-only GitHub Actions workflow ([`.github/workflows/ruleset-drift.yml`](.github/workflows/ruleset-drift.yml)) runs on `pull_request` to `main`, a daily `schedule`, and `workflow_dispatch` using only `GITHUB_TOKEN` with `permissions: contents: read` (no admin secrets or PATs). It invokes [`scripts/check-ruleset-drift.sh`](scripts/check-ruleset-drift.sh) to:

1. Query `GET /repos/janhruby/BeamScribe/rules/branches/main`, filter effective rules to `ruleset_id == 30589878`, normalize rule objects, and compare them against `.rules` in [`.github/rulesets/main.json`](.github/rulesets/main.json).
2. Verify that [`.github/workflows/ci.yml`](.github/workflows/ci.yml) and [`.github/workflows/format.yml`](.github/workflows/format.yml) define the exact job display names listed in `.github/rulesets/main.json` (`Build and Test` and `Verify dotnet format`) on `pull_request` with no `paths` or `paths-ignore` filters.
3. Fail on any mismatch, write a unified diff and any workflow guardrail violations to the GitHub Actions job summary, and print the admin `gh api --method PUT` apply command below.

To run the same drift comparison check locally (requires `bash`, `curl`, `jq`, `ruby`, and `diff`; optionally set `GITHUB_TOKEN` or `GH_TOKEN` to avoid unauthenticated API rate limits):

```sh
./scripts/check-ruleset-drift.sh
```

To test the comparison logic offline against a saved branch rules JSON response:

```sh
./scripts/check-ruleset-drift.sh --live-rules-file path/to/branch-rules.json
```

### Ruleset Payload (`.github/rulesets/main.json`)

The canonical payload for ruleset `Main` (`id 30589878`) is stored in [`.github/rulesets/main.json`](.github/rulesets/main.json) (`bypass_actors` is intentionally omitted so existing admin-configured bypass actors are preserved on update):

```json
{
  "name": "Main",
  "target": "branch",
  "enforcement": "active",
  "conditions": {
    "ref_name": {
      "include": [
        "~DEFAULT_BRANCH"
      ],
      "exclude": []
    }
  },
  "rules": [
    {
      "type": "deletion"
    },
    {
      "type": "non_fast_forward"
    },
    {
      "type": "pull_request",
      "parameters": {
        "required_approving_review_count": 0,
        "dismiss_stale_reviews_on_push": false,
        "required_reviewers": [],
        "require_code_owner_review": false,
        "require_last_push_approval": false,
        "required_review_thread_resolution": false,
        "require_extra_approval_for_unattributed_changes": true,
        "allowed_merge_methods": [
          "merge",
          "squash",
          "rebase"
        ]
      }
    },
    {
      "type": "required_status_checks",
      "parameters": {
        "strict_required_status_checks_policy": false,
        "do_not_enforce_on_create": false,
        "required_status_checks": [
          {
            "context": "Build and Test",
            "integration_id": 15368
          },
          {
            "context": "Verify dotnet format",
            "integration_id": 15368
          }
        ]
      }
    }
  ]
}
```

### Applying & Verifying via `gh api`

A repository administrator can apply or reapply ruleset `Main` (`id 30589878`) directly from the checked-in payload:

```sh
gh api --method PUT \
  -H "Accept: application/vnd.github+json" \
  -H "X-GitHub-Api-Version: 2022-11-28" \
  repos/janhruby/BeamScribe/rulesets/30589878 \
  --input .github/rulesets/main.json
```

Verify that ruleset `Main` (`id 30589878`) and the effective rules on `main` enforce both required status checks:

```sh
# Inspect ruleset Main (id 30589878)
gh api \
  -H "Accept: application/vnd.github+json" \
  -H "X-GitHub-Api-Version: 2022-11-28" \
  repos/janhruby/BeamScribe/rulesets/30589878 \
  --jq '.rules[] | select(.type == "required_status_checks")'

# Confirm effective rules active on main
gh api \
  -H "Accept: application/vnd.github+json" \
  -H "X-GitHub-Api-Version: 2022-11-28" \
  repos/janhruby/BeamScribe/rules/branches/main \
  --jq '.[] | select(.type == "required_status_checks")'
```
