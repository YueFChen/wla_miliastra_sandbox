[CmdletBinding(DefaultParameterSetName='Offline')]
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$Destination,
    [Parameter(Mandatory, ParameterSetName='Offline')][string]$ConfigRoot,
    [Parameter(Mandatory, ParameterSetName='Fetch')][switch]$FetchConfig,
    [string]$Runtime = (Join-Path $PSScriptRoot '..\artifacts\runtime')
)
$ErrorActionPreference = 'Stop'
$allowed = @(
    'BinOutput/Beyond/10239658231003490456.json',
    'BinOutput/Beyond/15629267163357694612.json',
    'ExcelBinOutput/BeyondCustomUIImageIconExcelConfigData.json',
    'ExcelBinOutput/BeyondCustomUIImageTagExcelConfigData.json',
    'ExcelBinOutput/BeyondCustomUIImageTypeExcelConfigData.json',
    'ExcelBinOutput/BeyondEffectExcelConfigData.json',
    'ExcelBinOutput/BeyondEffectTagExcelConfigData.json',
    'ExcelBinOutput/BeyondGadgetListExcelConfigData.json',
    'ExcelBinOutput/BeyondIconCategoryExcelConfigData.json',
    'ExcelBinOutput/BeyondIconExcelConfigData.json',
    'ExcelBinOutput/BeyondNpcPrefabAppearanceExcelConfigData.json',
    'ExcelBinOutput/BeyondOfficialEntityExcelConfigData.json',
    'ExcelBinOutput/BeyondUIEffectCategoryExcelConfigData.json',
    'ExcelBinOutput/BeyondUIEffectExcelConfigData.json',
    'ExcelBinOutput/BeyondUIEffectTagExcelConfigData.json',
    'TextMap/TextMap_MediumCHS.json',
    'TextMap/TextMapCHS.json'
)
function Assert-LocalPath([string]$Path, [bool]$AllowMissingLeaf = $false) {
    if (-not [IO.Path]::IsPathFullyQualified($Path) -or $Path.StartsWith('\\') -or $Path.StartsWith('//')) { throw 'A local absolute path is required.' }
    $full = [IO.Path]::GetFullPath($Path)
    $root = [IO.Path]::GetPathRoot($full)
    if (([IO.DriveInfo]::new($root)).DriveType -in @([IO.DriveType]::Network, [IO.DriveType]::NoRootDirectory)) { throw 'Network paths are not supported.' }
    $current = $root
    foreach ($part in $full.Substring($root.Length).Split([IO.Path]::DirectorySeparatorChar, [StringSplitOptions]::RemoveEmptyEntries)) {
        $current = Join-Path $current $part
        if (-not (Test-Path -LiteralPath $current)) {
            if ($AllowMissingLeaf -and $current -eq $full) { break }
            throw 'Path does not exist.'
        }
        if ((Get-Item -LiteralPath $current -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked paths are not supported.' }
    }
    return $full
}
$game = Assert-LocalPath $GameRoot
$destinationPath = Assert-LocalPath $Destination $true
if (Test-Path -LiteralPath $destinationPath) { throw 'Destination already exists.' }
if (-not (Test-Path -LiteralPath (Split-Path -Parent $destinationPath) -PathType Container)) { throw 'Destination parent must exist.' }
$cli = Assert-LocalPath ([IO.Path]::GetFullPath((Join-Path $Runtime 'Miliastra.Data.Cli.exe')))
$profile = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\profiles\cn.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$commit = [string]$profile.visualConfigCommit
if ($commit -notmatch '^[0-9a-fA-F]{40}$') { throw 'Invalid visual configuration commit.' }
$hashes = @{}
foreach ($entry in $profile.visualTableSha256.PSObject.Properties) {
    if ($entry.Name -cnotin $allowed -or [string]$entry.Value -cnotmatch '^[0-9a-f]{64}$') { throw 'Invalid or unapproved configuration entry.' }
    $hashes[$entry.Name] = [string]$entry.Value
}
if ($hashes.Count -ne $allowed.Count -or @($allowed | Where-Object { -not $hashes.ContainsKey($_) }).Count) { throw 'Configuration list does not match the whitelist.' }
$work = $null
$ownsWork = $false
$tempRoot = $null
$createdFiles = [Collections.Generic.List[string]]::new()
$createdDirs = [Collections.Generic.List[string]]::new()
try {
    if ($FetchConfig) {
        $tempRoot = Assert-LocalPath ([IO.Path]::GetFullPath([IO.Path]::GetTempPath()))
        $work = Join-Path $tempRoot ('wla-visual-' + [guid]::NewGuid().ToString('N'))
        if (Test-Path -LiteralPath $work) { throw 'Temporary directory already exists.' }
        New-Item -ItemType Directory -Path $work -ErrorAction Stop | Out-Null
        $ownsWork = $true
        foreach ($sub in @('ExcelBinOutput', 'TextMap', 'BinOutput', 'BinOutput/Beyond')) {
            New-Item -ItemType Directory -Path (Join-Path $work $sub) -ErrorAction Stop | Out-Null
            $createdDirs.Add($sub)
        }
        foreach ($name in $allowed) {
            $file = Join-Path $work $name
            $handle = [IO.File]::Open($file, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
            $handle.Dispose()
            $createdFiles.Add($name)
            Invoke-WebRequest -Uri "https://raw.githubusercontent.com/DimbreathBot/AnimeGameData/$commit/$name" -OutFile $file -MaximumRedirection 0 -TimeoutSec 60
        }
        $config = $work
    } else { $config = Assert-LocalPath $ConfigRoot }
    foreach ($name in $allowed) {
        $file = Assert-LocalPath (Join-Path $config $name)
        if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant() -cne $hashes[$name]) { throw "Configuration hash mismatch: $name" }
    }
    $built = & $cli index-visual $game $config $destinationPath
    if ($LASTEXITCODE -ne 0) { throw 'Visual index generation failed.' }
    $verified = & $cli query-visual $destinationPath
    if ($LASTEXITCODE -ne 0) { throw 'Visual index verification failed.' }
    $result = $verified | ConvertFrom-Json
    [pscustomobject]@{ indexSha256 = $result.indexSha256; total = $result.total; summary = $result.summary } | ConvertTo-Json -Depth 5
} finally {
    if ($ownsWork -and $work -and (Test-Path -LiteralPath $work)) {
        $actual = Assert-LocalPath $work
        if (-not $actual.StartsWith($tempRoot.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Unsafe temporary directory.' }
        foreach ($name in $createdFiles) {
            $file = Join-Path $actual $name
            if (Test-Path -LiteralPath $file) { $safe = Assert-LocalPath $file; [IO.File]::Delete($safe) }
        }
        for ($i = $createdDirs.Count - 1; $i -ge 0; $i--) {
            $sub = $createdDirs[$i]
            $dir = Join-Path $actual $sub
            if (Test-Path -LiteralPath $dir) { $safe = Assert-LocalPath $dir; [IO.Directory]::Delete($safe, $false) }
        }
        [IO.Directory]::Delete($actual, $false)
    }
}
