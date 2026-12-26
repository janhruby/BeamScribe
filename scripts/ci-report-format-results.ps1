[CmdletBinding()]
param(
    [string]$LogPath = "TestResults/format.log",
    [string]$FormatOutcome = "",
    [string]$RepoRoot = "",
    [string]$SummaryPath = $env:GITHUB_STEP_SUMMARY
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($RepoRoot)) {
    if (-not [string]::IsNullOrWhiteSpace($env:GITHUB_WORKSPACE)) {
        $RepoRoot = $env:GITHUB_WORKSPACE
    }
    else {
        $RepoRoot = (Get-Location).Path
    }
}

$normalizedRepoRoot = $RepoRoot.Replace('\', '/').TrimEnd('/')

function ConvertTo-GitHubAnnotationProperty {
    param([AllowEmptyString()][string]$Value)
    if ([string]::IsNullOrEmpty($Value)) {
        return ""
    }
    return $Value.Replace('%', '%25').Replace("`r", '%0D').Replace("`n", '%0A').Replace(':', '%3A').Replace(',', '%2C')
}

function ConvertTo-GitHubAnnotationMessage {
    param([AllowEmptyString()][string]$Value)
    if ([string]::IsNullOrEmpty($Value)) {
        return ""
    }
    return $Value.Replace('%', '%25').Replace("`r", '%0D').Replace("`n", '%0A')
}

function Resolve-RepoRelativePath {
    param([AllowEmptyString()][string]$RawPath)
    if ([string]::IsNullOrWhiteSpace($RawPath)) {
        return ""
    }

    $path = $RawPath.Trim().Trim('"').Replace('\', '/')

    if ($path -match '^/_/+(.+)$') {
        $path = $Matches[1]
    }
    elseif (-not [string]::IsNullOrEmpty($normalizedRepoRoot)) {
        $prefix = "$normalizedRepoRoot/"
        if ($path.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) {
            $path = $path.Substring($prefix.Length)
        }
    }

    while ($path.StartsWith('./')) {
        $path = $path.Substring(2)
    }

    return $path.TrimStart('/')
}

function Format-GitHubErrorAnnotation {
    param(
        [string]$File = "",
        [string]$Line = "",
        [string]$Col = "",
        [string]$Title = "",
        [string]$Message = ""
    )

    $props = [System.Collections.Generic.List[string]]::new()
    if (-not [string]::IsNullOrWhiteSpace($File)) {
        $props.Add(("file={0}" -f (ConvertTo-GitHubAnnotationProperty $File)))
    }
    if (-not [string]::IsNullOrWhiteSpace($Line)) {
        $props.Add(("line={0}" -f (ConvertTo-GitHubAnnotationProperty $Line)))
    }
    if (-not [string]::IsNullOrWhiteSpace($Col)) {
        $props.Add(("col={0}" -f (ConvertTo-GitHubAnnotationProperty $Col)))
    }
    if (-not [string]::IsNullOrWhiteSpace($Title)) {
        $props.Add(("title={0}" -f (ConvertTo-GitHubAnnotationProperty $Title)))
    }

    $escapedMsg = ConvertTo-GitHubAnnotationMessage $Message
    if ($props.Count -gt 0) {
        return ("::error {0}::{1}" -f ($props -join ','), $escapedMsg)
    }
    return ("::error::{0}" -f $escapedMsg)
}

$violations = [System.Collections.Generic.List[pscustomobject]]::new()
$allLines = @()
if (Test-Path -LiteralPath $LogPath -PathType Leaf) {
    $allLines = @(Get-Content -LiteralPath $LogPath)
    $seen = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)

    foreach ($line in $allLines) {
        if ($line -match '^\s*(?<file>.+?)\((?<line>\d+)(?:,(?<col>\d+))?(?:,\d+,\d+)?\)\s*:\s*(?<severity>error|warning)\s+(?<code>[A-Za-z0-9_]+)\s*:\s*(?<msg>.+?)\s*$') {
            $file = Resolve-RepoRelativePath $Matches['file']
            $lineNum = $Matches['line']
            $colNum = if ($Matches.ContainsKey('col') -and -not [string]::IsNullOrWhiteSpace($Matches['col'])) { $Matches['col'] } else { "" }
            $code = $Matches['code']
            $msg = $Matches['msg'].Trim()

            $key = "{0}|{1}|{2}|{3}|{4}" -f $file, $lineNum, $colNum, $code, $msg
            if ($seen.Add($key)) {
                $violations.Add([pscustomobject]@{
                    File    = $file
                    Line    = $lineNum
                    Col     = $colNum
                    Code    = $code
                    Message = $msg
                })
            }
        }
    }
}

$annotations = [System.Collections.Generic.List[string]]::new()
$summaryLines = [System.Collections.Generic.List[string]]::new()

if ($FormatOutcome -eq "success" -and $violations.Count -eq 0) {
    $summaryLines.Add("## Code Format Verification")
    $summaryLines.Add("")
    $summaryLines.Add('All files passed `dotnet format BeamScribe.slnx --no-restore --verify-no-changes`.')
    $summaryLines.Add("")
}
elseif ($violations.Count -gt 0 -or $FormatOutcome -eq "failure") {
    $summaryLines.Add("## Code Format Verification Failed")
    $summaryLines.Add("")
    $summaryLines.Add('Run `dotnet format BeamScribe.slnx` locally to fix formatting violations.')
    $summaryLines.Add("")

    if ($violations.Count -gt 0) {
        $summaryLines.Add(("Found **{0}** formatting violation(s):" -f $violations.Count))
        $summaryLines.Add("")
        foreach ($v in $violations) {
            $title = "dotnet format ({0})" -f $v.Code
            $msg = "{0}: {1}" -f $v.Code, $v.Message
            $annotations.Add((Format-GitHubErrorAnnotation -File $v.File -Line $v.Line -Col $v.Col -Title $title -Message $msg))

            $loc = if (-not [string]::IsNullOrWhiteSpace($v.Col)) {
                "{0}:{1}:{2}" -f $v.File, $v.Line, $v.Col
            }
            else {
                "{0}:{1}" -f $v.File, $v.Line
            }
            $summaryLines.Add(('- `{0}` — **{1}**: {2}' -f $loc, $v.Code, $v.Message))
        }
        $summaryLines.Add("")
    }
    else {
        $tail = @($allLines | Select-Object -Last 40)
        $fallbackMsg = if ($tail.Count -gt 0) {
            ($tail | Select-Object -Last 10) -join "`n"
        }
        else {
            "dotnet format --verify-no-changes failed. Run 'dotnet format BeamScribe.slnx' locally to fix."
        }
        $annotations.Add((Format-GitHubErrorAnnotation -Title "dotnet format failed" -Message $fallbackMsg))

        if ($tail.Count -gt 0) {
            $summaryLines.Add('````text')
            foreach ($tLine in $tail) {
                $summaryLines.Add($tLine)
            }
            $summaryLines.Add('````')
            $summaryLines.Add("")
        }
    }
}

foreach ($annotation in $annotations) {
    Write-Output $annotation
}

if (-not [string]::IsNullOrWhiteSpace($SummaryPath) -and $summaryLines.Count -gt 0) {
    $summaryParent = Split-Path -Path $SummaryPath -Parent
    if (-not [string]::IsNullOrWhiteSpace($summaryParent) -and -not (Test-Path -LiteralPath $summaryParent)) {
        New-Item -Path $summaryParent -ItemType Directory -Force | Out-Null
    }
    Add-Content -LiteralPath $SummaryPath -Value ($summaryLines -join "`n") -Encoding utf8NoBOM
}
