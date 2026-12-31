[CmdletBinding()]
param(
    [string]$Version = "0.1.0",
    [string]$OutputDir = "Releases",
    [string]$PublishDir = "publish\win-x64",
    [string]$DeltaFromRepoUrl = "",
    [string]$GitHubToken = "",
    [string]$ReleaseNotesPath = "",
    [switch]$SkipTests
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path

function Resolve-RepoPath {
    param([string]$PathValue)
    if ([System.IO.Path]::IsPathRooted($PathValue)) {
        return $PathValue
    }
    return Join-Path $repoRoot $PathValue
}

function Get-RedactedArguments {
    param([string[]]$Arguments = @())
    if ($null -eq $Arguments) {
        return ,@()
    }

    $redacted = [System.Collections.Generic.List[string]]::new()
    $redactNext = $false
    foreach ($arg in $Arguments) {
        if ($redactNext) {
            $redacted.Add("***")
            $redactNext = $false
            continue
        }

        if ($arg -ieq "--token") {
            $redacted.Add($arg)
            $redactNext = $true
        }
        elseif ($arg -imatch '^(--token[=:])') {
            $redacted.Add("$($Matches[1])***")
        }
        else {
            $redacted.Add($arg)
        }
    }
    return ,$redacted.ToArray()
}

function Invoke-DotNet {
    param([string[]]$Arguments)
    $displayArgs = Get-RedactedArguments $Arguments
    Write-Host ">> dotnet $($displayArgs -join ' ')" -ForegroundColor Cyan
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet command failed with exit code $LASTEXITCODE."
    }
}

$cleanVersion = $Version.Trim().TrimStart('v', 'V')
if ($cleanVersion -notmatch '^\d+\.\d+\.\d+([\-+][0-9A-Za-z\.\-]+)?$') {
    throw "Invalid SemVer 2.0 version '$Version'. Expected format like '1.0.0' or '1.0.0-beta.1'."
}

$resolvedPublishDir = Resolve-RepoPath $PublishDir
$resolvedOutputDir = Resolve-RepoPath $OutputDir
$csprojPath = Join-Path $repoRoot "src\BeamScribe.App\BeamScribe.App.csproj"
$solutionPath = Join-Path $repoRoot "BeamScribe.slnx"
$iconPath = Join-Path $repoRoot "src\BeamScribe.App\Assets\BeamScribe.ico"

Push-Location $repoRoot
try {
    if (-not $SkipTests) {
        Invoke-DotNet @("test", "-m:1", "-p:BuildInParallel=false", $solutionPath, "-c", "Release")
    }

    if (Test-Path $resolvedPublishDir) {
        Remove-Item -Path $resolvedPublishDir -Recurse -Force
    }
    New-Item -Path $resolvedPublishDir -ItemType Directory -Force | Out-Null
    New-Item -Path $resolvedOutputDir -ItemType Directory -Force | Out-Null

    Invoke-DotNet @(
        "publish", $csprojPath,
        "-c", "Release",
        "-f", "net10.0-windows10.0.19041",
        "-r", "win-x64",
        "--self-contained", "false",
        "-p:Version=$cleanVersion",
        "-p:IncludeSourceRevisionInInformationalVersion=false",
        "-o", $resolvedPublishDir
    )

    Invoke-DotNet @("tool", "restore")

    if (-not [string]::IsNullOrWhiteSpace($DeltaFromRepoUrl)) {
        $downloadArgs = @(
            "vpk", "download", "github",
            "--repoUrl", $DeltaFromRepoUrl,
            "--outputDir", $resolvedOutputDir
        )
        if (-not [string]::IsNullOrWhiteSpace($GitHubToken)) {
            $downloadArgs += @("--token", $GitHubToken)
        }

        $displayArgs = Get-RedactedArguments $downloadArgs
        Write-Host ">> dotnet $($displayArgs -join ' ')" -ForegroundColor Cyan
        & dotnet @downloadArgs
        if ($LASTEXITCODE -ne 0) {
            Write-Warning "Could not download previous release from '$DeltaFromRepoUrl' (expected on initial release). Continuing without delta baseline."
        }
    }

    $packArgs = @(
        "vpk", "pack",
        "--packId", "BeamScribe",
        "--packTitle", "BeamScribe",
        "--packAuthors", "Jan Hruby",
        "--packVersion", $cleanVersion,
        "--packDir", $resolvedPublishDir,
        "--runtime", "win-x64",
        "--framework", "net10.0-x64-desktop",
        "--noPortable",
        "--mainExe", "BeamScribe.App.exe",
        "--icon", $iconPath,
        "--outputDir", $resolvedOutputDir
    )
    if (-not [string]::IsNullOrWhiteSpace($ReleaseNotesPath)) {
        $resolvedReleaseNotesPath = Resolve-RepoPath $ReleaseNotesPath
        if (-not (Test-Path -LiteralPath $resolvedReleaseNotesPath -PathType Leaf)) {
            throw "Release notes file '$resolvedReleaseNotesPath' was not found."
        }
        $packArgs += @("--releaseNotes", $resolvedReleaseNotesPath)
    }

    Invoke-DotNet $packArgs

    Write-Host "`nGenerated Velopack release artifacts in '$resolvedOutputDir':" -ForegroundColor Green
    Get-ChildItem -Path $resolvedOutputDir -File | Sort-Object Name | ForEach-Object {
        $sizeMb = [Math]::Round($_.Length / 1MB, 2)
        Write-Host ("  - {0} ({1} MB)" -f $_.Name, $sizeMb)
    }
}
finally {
    Pop-Location
}
