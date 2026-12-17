[CmdletBinding(DefaultParameterSetName='Offline')]
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$Destination,
    [Parameter(Mandatory, ParameterSetName='Offline')][string]$ExcelDirectory,
    [Parameter(Mandatory, ParameterSetName='Fetch')][switch]$FetchConfig,
    [string]$Runtime = (Join-Path $PSScriptRoot '..\artifacts\runtime')
)
$ErrorActionPreference = 'Stop'
foreach ($path in @($GameRoot, $Destination) + @($(if ($ExcelDirectory) { $ExcelDirectory }))) {
    if (-not [IO.Path]::IsPathFullyQualified($path)) { throw 'GameRoot, Destination and ExcelDirectory must be absolute paths.' }
}
$game = (Get-Item -LiteralPath $GameRoot).FullName
$destinationPath = [IO.Path]::GetFullPath($Destination)
if (Test-Path -LiteralPath $destinationPath) { throw 'Destination already exists.' }
if (-not (Test-Path -LiteralPath (Split-Path -Parent $destinationPath) -PathType Container)) { throw 'Destination parent must exist.' }
$cli = (Get-Item -LiteralPath (Join-Path $Runtime 'Miliastra.Data.Cli.exe')).FullName
$profile = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\profiles\cn.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$commit = [string]$profile.audioConfigCommit
$hashes = [ordered]@{
    'BeyondAudioSFXExcelConfigData.json' = $profile.audioSfxTableSha256
    'BeyondAudioMusicLibExcelConfigData.json' = $profile.audioMusicTableSha256
}
if ($commit -notmatch '^[0-9a-fA-F]{40}$') { throw 'Invalid profile audio configuration commit.' }
foreach ($hash in $hashes.Values) {
    if ([string]$hash -notmatch '^[0-9a-fA-F]{64}$') { throw 'Invalid profile audio table hash.' }
}
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([IO.Path]::DirectorySeparatorChar)
if ((Get-Item -LiteralPath $tempRoot -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Temporary root is a link.' }
$work = $null
try {
    if ($FetchConfig) {
        $work = Join-Path $tempRoot ('wla-audio-' + [guid]::NewGuid().ToString('N'))
        [IO.Directory]::CreateDirectory($work) | Out-Null
        foreach ($name in $hashes.Keys) {
            $url = "https://raw.githubusercontent.com/DimbreathBot/AnimeGameData/$commit/ExcelBinOutput/$name"
            $file = Join-Path $work $name
            Invoke-WebRequest -Uri $url -OutFile $file -MaximumRedirection 0 -TimeoutSec 60
            if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant() -ne $hashes[$name]) { throw "Configuration hash mismatch: $name" }
        }
        $excel = $work
    } else { $excel = (Get-Item -LiteralPath $ExcelDirectory).FullName }
    $built = & $cli index-audio $game $excel $destinationPath
    if ($LASTEXITCODE -ne 0) { throw 'Audio index generation failed.' }
    $verified = & $cli query-audio $destinationPath
    if ($LASTEXITCODE -ne 0) { throw 'Audio index verification failed.' }
    $result = $verified | ConvertFrom-Json
    [pscustomobject]@{ indexSha256 = $result.indexSha256; total = $result.total; summary = $result.summary } | ConvertTo-Json -Depth 5
} finally {
    if ($work -and (Test-Path -LiteralPath $work)) {
        $actual = [IO.Path]::GetFullPath($work)
        $prefix = $tempRoot + [IO.Path]::DirectorySeparatorChar
        if (-not $actual.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase) -or
            ((Get-Item -LiteralPath $actual -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unsafe temporary directory.' }
        foreach ($name in $hashes.Keys) {
            $file = Join-Path $actual $name
            if (Test-Path -LiteralPath $file) {
                if ((Get-Item -LiteralPath $file -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unsafe temporary file.' }
                [IO.File]::Delete($file)
            }
        }
        [IO.Directory]::Delete($actual, $false)
    }
}
