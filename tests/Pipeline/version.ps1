#Requires -Version 7.2
# Exercise a complete offline rebuild and failure isolation in a fresh test directory.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$ConfigRoot,
    [Parameter(Mandatory)][string]$Baseline,
    [Parameter(Mandatory)][string]$TestRoot,
    [string]$Runtime = (Join-Path $PSScriptRoot '../../artifacts/runtime'),
    [string]$Python = 'python'
)
$ErrorActionPreference = 'Stop'
if (-not [IO.Path]::IsPathFullyQualified($TestRoot) -or (Test-Path -LiteralPath $TestRoot)) {
    throw 'TestRoot must be a new absolute directory.'
}
$scriptPath = Join-Path $PSScriptRoot '../../scripts/prepare-version.ps1'
$profile = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot '../../profiles/cn.json') | ConvertFrom-Json
$test = (New-Item -ItemType Directory -Path $TestRoot).FullName
$destination = Join-Path $test 'result'
$options = @{ GameRoot = $GameRoot; ConfigRoot = $ConfigRoot; Runtime = $Runtime; Python = $Python; Baseline = $Baseline }
$baselineHash = (Get-FileHash -LiteralPath (Join-Path $Baseline 'manifest.json')).Hash
$reportPath = & $scriptPath @options -Destination $destination
if ($reportPath -ne (Join-Path $destination 'report.json')) { throw 'Unexpected report path' }
$report = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json -Depth 32
if ($report.version.status -ne 'verified' -or $report.pack.packSha256 -ne $profile.dataPackSha256 -or
    $report.audio.indexSha256 -ne $profile.audioIndexSha256 -or $report.visual.indexSha256 -ne $profile.visualIndexSha256 -or
    @($report.configSha256.PSObject.Properties).Count -ne 24) { throw 'Unexpected version or coverage' }
$diff = Get-Content -LiteralPath (Join-Path $destination 'diff.json') -Raw | ConvertFrom-Json -Depth 100
if ($diff.from -ne $report.baseline.from -or $diff.to -ne $profile.dataVersion -or
    $diff.added.Count -ne $report.baseline.added -or $diff.removed.Count -ne $report.baseline.removed -or
    $diff.changed.Count -ne $report.baseline.changed) { throw 'Diff summary mismatch' }

function Assert-Rejected([hashtable]$Values, [string]$Target, [string]$Pattern) {
    try { & $scriptPath @Values -Destination $Target | Out-Null }
    catch {
        if ($_.Exception.Message -notmatch $Pattern) { throw }
        return
    }
    throw "Unexpected success for $Target"
}
$hash = (Get-FileHash -LiteralPath $reportPath).Hash
Assert-Rejected $options $destination 'already exists'
$bad = Join-Path $test 'rejected'
$future = (New-Item -ItemType Directory -Path (Join-Path $test 'future')).FullName
Set-Content -LiteralPath (Join-Path $future 'config.ini') -Value @('game_version=99.0.0','wpf_version=99.0.0.1')
$invalid = $options.Clone()
$invalid.GameRoot = $future
Assert-Rejected $invalid $bad 'versionChanged'
$invalid = $options.Clone()
$invalid.ConfigRoot = Join-Path $test 'mixed'
$inputDir = New-Item -ItemType Directory -Path (Join-Path $invalid.ConfigRoot 'BinOutput/Beyond') -Force
Set-Content -LiteralPath (Join-Path $inputDir.FullName '10239658231003490456.json') -Value '[]'
Assert-Rejected $invalid $bad 'Configuration hash mismatch'
if ((Test-Path -LiteralPath $bad) -or (Get-FileHash -LiteralPath $reportPath).Hash -ne $hash -or
    (Get-FileHash -LiteralPath (Join-Path $Baseline 'manifest.json')).Hash -ne $baselineHash -or
    (Get-ChildItem -LiteralPath $test -Force -Filter '.wla-version-*')) { throw 'Unexpected writes or staging files' }
Write-Output 'Version package, diff, changed version, corrupt input and overwrite checks passed.'
