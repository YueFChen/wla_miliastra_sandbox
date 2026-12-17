[CmdletBinding(DefaultParameterSetName='Offline')]
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$Destination,
    [Parameter(Mandatory, ParameterSetName='Offline')][string]$ConfigRoot,
    [Parameter(Mandatory, ParameterSetName='Fetch')][switch]$FetchConfig,
    [string]$Baseline,
    [string]$Python = 'python',
    [string]$Runtime = (Join-Path $PSScriptRoot '..\artifacts\runtime')
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))

function LocalPath([string]$Path, [bool]$MissingLeaf = $false) {
    if (-not [IO.Path]::IsPathFullyQualified($Path) -or $Path.StartsWith('\\') -or $Path.StartsWith('//')) { throw 'A local absolute path is required.' }
    $full = [IO.Path]::GetFullPath($Path)
    $drive = [IO.Path]::GetPathRoot($full)
    if (([IO.DriveInfo]::new($drive)).DriveType -in @([IO.DriveType]::Network, [IO.DriveType]::NoRootDirectory)) { throw 'Network paths are not supported.' }
    $current = $drive
    foreach ($part in $full.Substring($drive.Length).Split([IO.Path]::DirectorySeparatorChar, [StringSplitOptions]::RemoveEmptyEntries)) {
        $current = Join-Path $current $part
        if (-not (Test-Path -LiteralPath $current)) {
            if ($MissingLeaf -and $current -eq $full) { break }
            throw "Path does not exist: $current"
        }
        if ((Get-Item -LiteralPath $current -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked path is forbidden: $current" }
    }
    return $full
}
function Overlap([string]$A, [string]$B) {
    $a1 = $A.TrimEnd('\') + '\'; $b1 = $B.TrimEnd('\') + '\'
    return $a1.StartsWith($b1, [StringComparison]::OrdinalIgnoreCase) -or $b1.StartsWith($a1, [StringComparison]::OrdinalIgnoreCase)
}
function RunCli([string[]]$Arguments) {
    $output = & $cli @Arguments
    if ($LASTEXITCODE -ne 0) { throw "CLI failed: $($Arguments[0])" }
    return (($output -join "`n") | ConvertFrom-Json -Depth 100)
}
function Hash([string]$Path) { return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
function VerifyConfig([string]$Config) {
    foreach ($name in $allowed) {
        $file = LocalPath (Join-Path $Config $name)
        if ((Hash $file) -cne $hashes[$name]) { throw "Configuration hash mismatch: $name" }
    }
}

$game = LocalPath $GameRoot
$target = LocalPath $Destination $true
if (Test-Path -LiteralPath $target) { throw 'Destination already exists.' }
if (-not (Test-Path -LiteralPath (Split-Path -Parent $target) -PathType Container)) { throw 'Destination parent must exist.' }
$runtimePath = LocalPath ([IO.Path]::GetFullPath($Runtime))
$cli = LocalPath (Join-Path $runtimePath 'Miliastra.Data.Cli.exe')
$protected = @($game, $runtimePath, $root)
if ($ConfigRoot) { $config = LocalPath $ConfigRoot; $protected += $config }
if ($Baseline) { $baselinePath = LocalPath $Baseline; $protected += $baselinePath }
foreach ($path in $protected) { if (Overlap $target $path) { throw 'Destination must not overlap a source, runtime, baseline or repository.' } }
$profile = Get-Content -LiteralPath (Join-Path $root 'profiles\cn.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$commit = [string]$profile.visualConfigCommit
if ($commit -cnotmatch '^[0-9a-f]{40}$' -or $commit -cne $profile.audioConfigCommit) { throw 'Configuration commits do not match.' }
$allowed = @(
    'BinOutput/Beyond/10239658231003490456.json', 'BinOutput/Beyond/15629267163357694612.json',
    'ExcelBinOutput/BeyondCustomUIImageIconExcelConfigData.json', 'ExcelBinOutput/BeyondCustomUIImageTagExcelConfigData.json', 'ExcelBinOutput/BeyondCustomUIImageTypeExcelConfigData.json',
    'ExcelBinOutput/BeyondEffectExcelConfigData.json', 'ExcelBinOutput/BeyondEffectTagExcelConfigData.json', 'ExcelBinOutput/BeyondGadgetListExcelConfigData.json',
    'ExcelBinOutput/BeyondIconCategoryExcelConfigData.json', 'ExcelBinOutput/BeyondIconExcelConfigData.json', 'ExcelBinOutput/BeyondNpcPrefabAppearanceExcelConfigData.json',
    'ExcelBinOutput/BeyondOfficialEntityExcelConfigData.json', 'ExcelBinOutput/BeyondUIEffectCategoryExcelConfigData.json', 'ExcelBinOutput/BeyondUIEffectExcelConfigData.json',
    'ExcelBinOutput/BeyondUIEffectTagExcelConfigData.json', 'TextMap/TextMap_MediumCHS.json', 'TextMap/TextMapCHS.json',
    'ExcelBinOutput/BeyondAudioSFXExcelConfigData.json', 'ExcelBinOutput/BeyondAudioMusicLibExcelConfigData.json',
    'ExcelBinOutput/BeyondAudioSFXCategoryExcelConfigData.json', 'ExcelBinOutput/BeyondAudioMusicCategoryExcelConfigData.json',
    'ExcelBinOutput/BeyondInstructionManualExcelConfigData.json', 'ExcelBinOutput/BeyondRetTextMapExcelConfigData.json', 'ExcelBinOutput/ConstValueExcelConfigData.json'
)
$hashes = @{}
foreach ($entry in @($profile.visualTableSha256.PSObject.Properties) + @($profile.catalogTableSha256.PSObject.Properties)) {
    if ($entry.Name -cnotin $allowed -or $hashes.ContainsKey($entry.Name) -or [string]$entry.Value -cnotmatch '^[0-9a-f]{64}$') { throw 'Invalid configuration profile.' }
    $hashes[$entry.Name] = [string]$entry.Value
}
if ($hashes.ContainsKey('ExcelBinOutput/BeyondAudioSFXExcelConfigData.json') -or $hashes.ContainsKey('ExcelBinOutput/BeyondAudioMusicLibExcelConfigData.json')) { throw 'Duplicate audio configuration entry.' }
$hashes['ExcelBinOutput/BeyondAudioSFXExcelConfigData.json'] = [string]$profile.audioSfxTableSha256
$hashes['ExcelBinOutput/BeyondAudioMusicLibExcelConfigData.json'] = [string]$profile.audioMusicTableSha256
if ($hashes.Count -ne 24 -or @($allowed | Where-Object { -not $hashes.ContainsKey($_) -or $hashes[$_] -cnotmatch '^[0-9a-f]{64}$' }).Count) { throw 'Configuration whitelist is incomplete.' }
function CheckVersion {
    $v = RunCli @('check-version', $game)
    $expectedGame = $profile.dataVersion.Substring(0, $profile.dataVersion.LastIndexOf('.'))
    if ($v.status -cne 'verified' -or $v.gameVersion -cne $expectedGame -or $v.editorVersion -cne $profile.dataVersion -or $v.expectedEditorVersion -cne $profile.dataVersion -or $v.sourceSha256 -cne $profile.editorSourceSha256) {
        throw "Version verification failed: status=$($v.status); game=$($v.gameVersion) (expected $expectedGame); editor=$($v.editorVersion) (expected $($profile.dataVersion)); source=$($v.sourceSha256) (expected $($profile.editorSourceSha256)); reason=$($v.reason)"
    }
    return $v
}
$version = CheckVersion
$editorJson = LocalPath (Join-Path $game 'BeyondAssets\BeyondAssistEditor\Resource\Json')
$prefabs = LocalPath (Join-Path $editorJson 'Beyond\Official\OfficialPrefab')
foreach ($dir in @($prefabs, (LocalPath (Join-Path $editorJson 'Beyond\Node')), (LocalPath (Join-Path $editorJson 'TextMap\CHS')))) {
    foreach ($file in Get-ChildItem -LiteralPath $dir -Filter '*.mihoyobin' -File -Force) {
        if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked source file is forbidden: $($file.FullName)" }
    }
}
$parent = Split-Path -Parent $target
$work = Join-Path $parent ('.wla-version-' + [guid]::NewGuid().ToString('N'))
if (Test-Path -LiteralPath $work) { throw 'Temporary directory already exists.' }
New-Item -ItemType Directory -Path $work -ErrorAction Stop | Out-Null
try {
    if ($FetchConfig) {
        $config = Join-Path $work 'config'
        foreach ($dir in @('ExcelBinOutput', 'TextMap', 'BinOutput/Beyond')) { New-Item -ItemType Directory -Path (Join-Path $config $dir) -Force | Out-Null }
        foreach ($name in $allowed) {
            Invoke-WebRequest -Uri "https://raw.githubusercontent.com/DimbreathBot/AnimeGameData/$commit/$name" -OutFile (Join-Path $config $name) -MaximumRedirection 0 -TimeoutSec 60
        }
    }
    VerifyConfig $config
    $candidate = Join-Path $work 'result'
    New-Item -ItemType Directory -Path $candidate | Out-Null
    & (Join-Path $PSScriptRoot 'prepare-data.ps1') -Destination (Join-Path $candidate 'pack') -Version $profile.dataVersion -ExcelRoot $config -OfficialPrefabs $prefabs -EditorJson $editorJson -Python $Python -Runtime $runtimePath 6>$null | Out-Null
    $pack = RunCli @('validate-supported', (Join-Path $candidate 'pack'))
    $audioFile = Join-Path $candidate 'audio-bindings.json'; $visualFile = Join-Path $candidate 'visual-bindings.json'
    $null = RunCli @('index-audio', $game, (Join-Path $config 'ExcelBinOutput'), $audioFile)
    $audio = RunCli @('query-audio', $audioFile)
    $null = RunCli @('index-visual', $game, $config, $visualFile)
    $visual = RunCli @('query-visual', $visualFile)
    if ($pack.version -cne $profile.dataVersion -or $pack.packSha256 -cne $profile.dataPackSha256 -or $audio.version -cne $profile.dataVersion -or $visual.version -cne $profile.dataVersion -or $audio.configCommit -cne $commit -or $visual.configCommit -cne $commit -or $audio.sourceSha256 -cne $profile.audioSourceSha256 -or $visual.sourceSha256 -cne $profile.editorSourceSha256 -or $audio.indexSha256 -cne $profile.audioIndexSha256 -or $visual.indexSha256 -cne $profile.visualIndexSha256) { throw 'Generated result does not match the profile.' }
    $comparison = $null
    if ($baselinePath) {
        $baselineInfo = RunCli @('validate', $baselinePath)
        $diff = RunCli @('diff', $baselinePath, (Join-Path $candidate 'pack'))
        $diff | ConvertTo-Json -Depth 100 | Set-Content -LiteralPath (Join-Path $candidate 'diff.json') -Encoding utf8
        $comparison = [ordered]@{ from = $diff.from; to = $diff.to; packSha256 = $baselineInfo.packSha256; added = @($diff.added).Count; removed = @($diff.removed).Count; changed = @($diff.changed).Count; nodeChanges = $diff.nodeChanges }
        # Full node changes are retained only in diff.json.
        if ($comparison.nodeChanges) { $comparison.nodeChanges = [ordered]@{ added = $diff.nodeChanges.added; removed = $diff.nodeChanges.removed; changed = $diff.nodeChanges.changed; comparableChanges = $diff.nodeChanges.comparableChanges; metadataOnlyChanges = $diff.nodeChanges.metadataOnlyChanges; incompleteComparisons = $diff.nodeChanges.incompleteComparisons; coverageOnlyChanges = $diff.nodeChanges.coverageOnlyChanges; truncatedPins = $diff.nodeChanges.truncatedPins } }
    }
    VerifyConfig $config
    $null = CheckVersion
    $finalPack = RunCli @('validate-supported', (Join-Path $candidate 'pack'))
    $finalAudio = RunCli @('query-audio', $audioFile)
    $finalVisual = RunCli @('query-visual', $visualFile)
    if ($finalPack.packSha256 -cne $profile.dataPackSha256 -or $finalAudio.indexSha256 -cne $profile.audioIndexSha256 -or $finalVisual.indexSha256 -cne $profile.visualIndexSha256) { throw 'Final output fingerprint mismatch.' }
    if ($baselinePath -and (RunCli @('validate', $baselinePath)).packSha256 -cne $baselineInfo.packSha256) { throw 'Baseline changed during comparison.' }
    $files = [ordered]@{ audio = Hash $audioFile; visual = Hash $visualFile; pack = $pack.packSha256 }
    if ($comparison) { $files.diff = Hash (Join-Path $candidate 'diff.json') }
    $report = [ordered]@{ version = $version; configCommit = $commit; configSha256 = $hashes; filesSha256 = $files; pack = $pack; audio = @{ sourceSha256 = $audio.sourceSha256; indexSha256 = $audio.indexSha256; total = $audio.total; summary = $audio.summary }; visual = @{ sourceSha256 = $visual.sourceSha256; indexSha256 = $visual.indexSha256; total = $visual.total; summary = $visual.summary }; baseline = $comparison }
    $report | ConvertTo-Json -Depth 100 | Set-Content -LiteralPath (Join-Path $candidate 'report.json') -Encoding utf8
    if (Test-Path -LiteralPath $target) { throw 'Destination appeared during generation.' }
    $null = LocalPath $parent
    [IO.Directory]::Move($candidate, $target)
    Write-Output (Join-Path $target 'report.json')
} finally {
    if (Test-Path -LiteralPath $work) {
        $actual = LocalPath $work
        if ((Split-Path -Parent $actual) -ne $parent -or (Split-Path -Leaf $actual) -notmatch '^\.wla-version-[0-9a-f]{32}$') { throw 'Unsafe temporary directory.' }
        foreach ($item in Get-ChildItem -LiteralPath $actual -Force -Recurse) { if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Refusing to clean linked temporary content.' } }
        Remove-Item -LiteralPath $actual -Recurse -Force
    }
}
