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
dotnet format BeamScribe.slnx --verify-no-changes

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

> **Note (Linux / non-Windows environments):** Because `Directory.Build.props` targets `net10.0-windows10.0.19041`, prefix full `dotnet format` or `dotnet build` commands with `EnableWindowsTargeting=true` when running on Linux (for example, `EnableWindowsTargeting=true dotnet format BeamScribe.slnx --verify-no-changes`).

## 3. Build & Test

Run the same build and test checks enforced by CI (`.github/workflows/ci.yml`):

```sh
# Restore packages
dotnet restore BeamScribe.slnx

# Build Release (x64) with TreatWarningsAsErrors and EnforceCodeStyleInBuild
dotnet build BeamScribe.slnx -c Release --no-restore

# Run unit tests (add --logger trx --results-directory TestResults to emit TRX logs like CI)
dotnet test BeamScribe.slnx -c Release --no-build --logger trx --results-directory TestResults
```

Or as a shorter local two-step workflow (restore + build, then test):

```sh
# Restore and build Release (x64)
dotnet build BeamScribe.slnx -c Release

# Run unit tests
dotnet test BeamScribe.slnx -c Release --no-build
```

> **Note (CI build parity):** CI (`.github/workflows/ci.yml`) runs with `ContinuousIntegrationBuild=true`, which enforces `NU1900` (unreachable NuGet audit feeds) as an error and emits deterministic `/_/` source paths. Default local commands omit this flag so offline local builds stay unblocked; pass `-p:ContinuousIntegrationBuild=true` (for example, `dotnet restore BeamScribe.slnx -p:ContinuousIntegrationBuild=true` or `dotnet build BeamScribe.slnx -c Release -p:ContinuousIntegrationBuild=true`) to reproduce strict CI enforcement locally.

## 4. Style & Line-Ending Conventions

- Follow `.editorconfig` (4-space indentation for C# and XAML, 2-space indentation for `.csproj`, `.slnx`, `.json`, and `.yml`).
- Respect `.gitattributes`: `*.xaml`, `*.csproj`, `*.props`, and `*.slnx` use `CRLF` line endings; `.githooks/*` scripts use `LF` line endings.
- Do not add `continue-on-error` or suppress formatting/analyzer warnings to bypass CI checks.
