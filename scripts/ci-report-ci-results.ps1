[CmdletBinding()]
param(
    [string]$ResultsDir = "TestResults",
    [string]$BuildLogPath = "TestResults/build.log",
    [string]$TestLogPath = "TestResults/test-output.log",
    [string]$BuildOutcome = "",
    [string]$TestOutcome = "",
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

    # Strip deterministic CI build prefix produced by ContinuousIntegrationBuild=true (e.g. /_/tests/...)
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

function ConvertTo-MarkdownTableCell {
    param([AllowEmptyString()][string]$Value)
    if ([string]::IsNullOrEmpty($Value)) {
        return ""
    }
    return $Value.Replace('|', '\|').Replace("`r", '').Replace("`n", ' ')
}

function Get-TailLines {
    param(
        [string]$Path,
        [int]$Count = 40
    )
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        return @()
    }
    return @(Get-Content -LiteralPath $Path -Tail $Count)
}

function Get-BuildErrors {
    param([string]$LogPath)

    $errors = [System.Collections.Generic.List[pscustomobject]]::new()
    if (-not (Test-Path -LiteralPath $LogPath -PathType Leaf)) {
        return @()
    }

    $seen = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $lines = Get-Content -LiteralPath $LogPath

    foreach ($line in $lines) {
        $file = ""
        $lineNum = ""
        $colNum = ""
        $code = ""
        $msg = ""

        if ($line -match '^\s*(?<file>.+?)\((?<line>\d+)(?:,(?<col>\d+))?(?:,\d+,\d+)?\)\s*:\s*error\s+(?<code>[A-Za-z0-9_]+)\s*:\s*(?<msg>.+?)(?:\s*\[[^\]]+\])?\s*$') {
            $file = Resolve-RepoRelativePath $Matches['file']
            $lineNum = $Matches['line']
            if ($Matches.ContainsKey('col') -and -not [string]::IsNullOrWhiteSpace($Matches['col'])) {
                $colNum = $Matches['col']
            }
            $code = $Matches['code']
            $msg = $Matches['msg'].Trim()
        }
        elseif ($line -match '^\s*(?<file>.+?)\s*:\s*error\s+(?<code>[A-Za-z0-9_]+)\s*:\s*(?<msg>.+?)(?:\s*\[[^\]]+\])?\s*$') {
            $rawFile = $Matches['file'].Trim()
            if ($rawFile -notmatch '^(?i)(MSBUILD|CSC|VBC|NETSDK|EXEC)$') {
                $file = Resolve-RepoRelativePath $rawFile
            }
            $code = $Matches['code']
            $msg = $Matches['msg'].Trim()
        }
        elseif ($line -match '^\s*error\s+(?<code>[A-Za-z0-9_]+)\s*:\s*(?<msg>.+?)(?:\s*\[[^\]]+\])?\s*$') {
            $code = $Matches['code']
            $msg = $Matches['msg'].Trim()
        }
        else {
            continue
        }

        $key = "{0}|{1}|{2}|{3}|{4}" -f $file, $lineNum, $colNum, $code, $msg
        if ($seen.Add($key)) {
            $errors.Add([pscustomobject]@{
                File    = $file
                Line    = $lineNum
                Col     = $colNum
                Code    = $code
                Message = $msg
                RawLine = $line.Trim()
            })
        }
    }

    return $errors.ToArray()
}

function Get-PrimaryStackLocation {
    param([AllowEmptyString()][string]$StackTrace)

    $result = [pscustomobject]@{
        File       = ""
        Line       = ""
        StackFrame = ""
    }

    if ([string]::IsNullOrWhiteSpace($StackTrace)) {
        return $result
    }

    $candidates = [System.Collections.Generic.List[pscustomobject]]::new()
    $frameLines = $StackTrace -split "`r?`n"
    foreach ($frameLine in $frameLines) {
        if ($frameLine -match 'in\s+(?<path>.+?):line\s+(?<line>\d+)') {
            $rawPath = $Matches['path'].Trim()
            $lineNumber = $Matches['line']
            $relPath = Resolve-RepoRelativePath $rawPath
            $existsInRepo = $false
            if (-not [string]::IsNullOrWhiteSpace($RepoRoot) -and -not [string]::IsNullOrWhiteSpace($relPath)) {
                $candidateFullPath = [System.IO.Path]::Combine($RepoRoot, $relPath)
                $existsInRepo = [System.IO.File]::Exists($candidateFullPath)
            }
            $looksLikeRepoPath = (
                $relPath -notmatch '^src/xunit\.' -and
                (
                    $relPath -match '^(tests|src)/' -or
                    (-not [string]::IsNullOrEmpty($normalizedRepoRoot) -and $rawPath.Replace('\', '/').StartsWith("$normalizedRepoRoot/", [System.StringComparison]::OrdinalIgnoreCase))
                )
            )
            $candidates.Add([pscustomobject]@{
                File              = $relPath
                Line              = $lineNumber
                StackFrame        = $frameLine.Trim()
                ExistsInRepo      = $existsInRepo
                LooksLikeRepoPath = $looksLikeRepoPath
            })
        }
    }

    if ($candidates.Count -eq 0) {
        $firstNonEmpty = ($frameLines | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -First 1)
        if ($null -ne $firstNonEmpty) {
            $result.StackFrame = $firstNonEmpty.Trim()
        }
        return $result
    }

    $preferred = $candidates | Where-Object { $_.ExistsInRepo } | Select-Object -First 1
    if ($null -eq $preferred) {
        $preferred = $candidates | Where-Object { $_.LooksLikeRepoPath } | Select-Object -First 1
    }
    if ($null -eq $preferred) {
        $preferred = $candidates[0]
    }

    $result.File = $preferred.File
    $result.Line = $preferred.Line
    $result.StackFrame = $preferred.StackFrame
    return $result
}

function Parse-IntAttribute {
    param(
        [System.Xml.XmlElement]$Element,
        [string]$AttributeName
    )
    if ($null -eq $Element) {
        return 0
    }
    $raw = $Element.GetAttribute($AttributeName)
    $parsed = 0
    if ([int]::TryParse($raw, [ref]$parsed)) {
        return $parsed
    }
    return 0
}

$summaryLines = [System.Collections.Generic.List[string]]::new()
$annotations = [System.Collections.Generic.List[string]]::new()

# 1. Build Diagnostics
$buildErrors = @(Get-BuildErrors -LogPath $BuildLogPath)
if ($buildErrors.Count -gt 0) {
    $summaryLines.Add("## Build Errors")
    $summaryLines.Add("")
    foreach ($err in $buildErrors) {
        $title = "Build error {0}" -f $err.Code
        $msg = "{0}: {1}" -f $err.Code, $err.Message
        $annotations.Add((Format-GitHubErrorAnnotation -File $err.File -Line $err.Line -Col $err.Col -Title $title -Message $msg))

        $location = if (-not [string]::IsNullOrWhiteSpace($err.File)) {
            if (-not [string]::IsNullOrWhiteSpace($err.Line)) {
                "{0}:{1}" -f $err.File, $err.Line
            }
            else {
                $err.File
            }
        }
        else {
            "MSBuild"
        }
        $summaryLines.Add(('- **{0}** (`{1}`): {2}' -f $err.Code, $location, $err.Message))
    }
    $summaryLines.Add("")
}
elseif ($BuildOutcome -eq "failure") {
    $tail = @(Get-TailLines -Path $BuildLogPath -Count 30)
    $fallbackMsg = if ($tail.Count -gt 0) {
        ($tail | Select-Object -Last 10) -join "`n"
    }
    else {
        "dotnet build failed without structured error output. Check TestResults/build.log artifact."
    }
    $annotations.Add((Format-GitHubErrorAnnotation -Title "Build failed" -Message $fallbackMsg))

    $summaryLines.Add("## Build Failed")
    $summaryLines.Add("")
    $summaryLines.Add('````text')
    foreach ($tLine in $tail) {
        $summaryLines.Add($tLine)
    }
    $summaryLines.Add('````')
    $summaryLines.Add("")
}

# 2. Test Results (TRX)
$trxFiles = @()
if (Test-Path -LiteralPath $ResultsDir -PathType Container) {
    $trxFiles = @(Get-ChildItem -Path $ResultsDir -Filter "*.trx" -File -Recurse | Sort-Object FullName)
}

$suiteSummaries = [System.Collections.Generic.List[pscustomobject]]::new()
$failedTests = [System.Collections.Generic.List[pscustomobject]]::new()

foreach ($trxFile in $trxFiles) {
    [xml]$trxXml = Get-Content -LiteralPath $trxFile.FullName -Raw

    $codeBaseNode = $trxXml.SelectSingleNode("//*[local-name()='TestDefinitions']/*[local-name()='UnitTest']/*[local-name()='TestMethod']")
    $suiteName = $trxFile.BaseName
    if ($null -ne $codeBaseNode) {
        $codeBase = $codeBaseNode.GetAttribute("codeBase")
        if (-not [string]::IsNullOrWhiteSpace($codeBase)) {
            $suiteName = [System.IO.Path]::GetFileNameWithoutExtension($codeBase.Replace('\', '/'))
        }
    }

    $countersNode = $trxXml.SelectSingleNode("//*[local-name()='ResultSummary']/*[local-name()='Counters']")
    $total = Parse-IntAttribute -Element $countersNode -AttributeName "total"
    $executed = Parse-IntAttribute -Element $countersNode -AttributeName "executed"
    $passed = Parse-IntAttribute -Element $countersNode -AttributeName "passed"
    $failedCount = (
        (Parse-IntAttribute -Element $countersNode -AttributeName "failed") +
        (Parse-IntAttribute -Element $countersNode -AttributeName "error") +
        (Parse-IntAttribute -Element $countersNode -AttributeName "timeout") +
        (Parse-IntAttribute -Element $countersNode -AttributeName "aborted")
    )
    $notExecuted = Parse-IntAttribute -Element $countersNode -AttributeName "notExecuted"
    $skipped = if ($notExecuted -gt 0) { $notExecuted } else { [Math]::Max(0, $total - $executed) }

    $suiteSummaries.Add([pscustomobject]@{
        Suite   = $suiteName
        Passed  = $passed
        Failed  = $failedCount
        Skipped = $skipped
        Total   = $total
    })

    $resultNodes = $trxXml.SelectNodes("//*[local-name()='Results']/*[local-name()='UnitTestResult']")
    foreach ($resultNode in $resultNodes) {
        $outcome = $resultNode.GetAttribute("outcome")
        if ($outcome -notin @("Failed", "Error", "Timeout", "Aborted")) {
            continue
        }

        $testName = $resultNode.GetAttribute("testName")
        $msgNode = $resultNode.SelectSingleNode("*[local-name()='Output']/*[local-name()='ErrorInfo']/*[local-name()='Message']")
        $stackNode = $resultNode.SelectSingleNode("*[local-name()='Output']/*[local-name()='ErrorInfo']/*[local-name()='StackTrace']")

        $errorMessage = if ($null -ne $msgNode) { $msgNode.InnerText.Trim() } else { "Test failed with outcome '$outcome' (no error message recorded)." }
        $stackTrace = if ($null -ne $stackNode) { $stackNode.InnerText.Trim() } else { "" }

        $location = Get-PrimaryStackLocation -StackTrace $stackTrace

        $annotationBody = $errorMessage
        if (-not [string]::IsNullOrWhiteSpace($location.StackFrame)) {
            $annotationBody = "{0}`n{1}" -f $errorMessage, $location.StackFrame
        }

        $annotations.Add((Format-GitHubErrorAnnotation -File $location.File -Line $location.Line -Title $testName -Message $annotationBody))

        $failedTests.Add([pscustomobject]@{
            Suite      = $suiteName
            TestName   = $testName
            Outcome    = $outcome
            File       = $location.File
            Line       = $location.Line
            Message    = $errorMessage
            StackTrace = $stackTrace
        })
    }
}

if ($suiteSummaries.Count -gt 0) {
    $summaryLines.Add("## Test Results")
    $summaryLines.Add("")
    $summaryLines.Add("| Test Suite | Passed | Failed | Skipped | Total |")
    $summaryLines.Add("| --- | ---: | ---: | ---: | ---: |")

    $totalPassed = 0
    $totalFailed = 0
    $totalSkipped = 0
    $totalTests = 0

    foreach ($suite in $suiteSummaries) {
        $totalPassed += $suite.Passed
        $totalFailed += $suite.Failed
        $totalSkipped += $suite.Skipped
        $totalTests += $suite.Total
        $summaryLines.Add(("| {0} | {1} | {2} | {3} | {4} |" -f (ConvertTo-MarkdownTableCell $suite.Suite), $suite.Passed, $suite.Failed, $suite.Skipped, $suite.Total))
    }

    if ($suiteSummaries.Count -gt 1) {
        $summaryLines.Add(("| **Total** | **{0}** | **{1}** | **{2}** | **{3}** |" -f $totalPassed, $totalFailed, $totalSkipped, $totalTests))
    }
    $summaryLines.Add("")
}

if ($failedTests.Count -gt 0) {
    $summaryLines.Add("### Failed Tests")
    $summaryLines.Add("")
    foreach ($ft in $failedTests) {
        $summaryLines.Add(('#### `{0}` ({1})' -f $ft.TestName, $ft.Suite))
        if (-not [string]::IsNullOrWhiteSpace($ft.File)) {
            $locDisplay = if (-not [string]::IsNullOrWhiteSpace($ft.Line)) { "{0}:{1}" -f $ft.File, $ft.Line } else { $ft.File }
            $summaryLines.Add(('- Location: `{0}`' -f $locDisplay))
        }
        $summaryLines.Add("")
        $summaryLines.Add("**Error Message**")
        $summaryLines.Add('````text')
        $summaryLines.Add($ft.Message)
        $summaryLines.Add('````')
        if (-not [string]::IsNullOrWhiteSpace($ft.StackTrace)) {
            $summaryLines.Add("")
            $summaryLines.Add("**Stack Trace**")
            $summaryLines.Add('````text')
            $summaryLines.Add($ft.StackTrace)
            $summaryLines.Add('````')
        }
        $summaryLines.Add("")
    }
}
elseif ($TestOutcome -eq "failure") {
    $tail = @(Get-TailLines -Path $TestLogPath -Count 40)
    $fallbackMsg = if ($tail.Count -gt 0) {
        ($tail | Select-Object -Last 10) -join "`n"
    }
    else {
        "dotnet test failed without producing failed test entries in TRX files. Check TestResults/test-output.log artifact."
    }
    $annotations.Add((Format-GitHubErrorAnnotation -Title "Test run failed" -Message $fallbackMsg))

    $summaryLines.Add("## Test Run Failed")
    $summaryLines.Add("")
    $summaryLines.Add('No failed test entries were found in TRX files. Tail of `TestResults/test-output.log`:')
    $summaryLines.Add("")
    $summaryLines.Add('````text')
    foreach ($tLine in $tail) {
        $summaryLines.Add($tLine)
    }
    $summaryLines.Add('````')
    $summaryLines.Add("")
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
