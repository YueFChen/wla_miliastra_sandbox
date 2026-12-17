param([Parameter(Mandatory)][string]$GameRoot,[Parameter(Mandatory)][string]$DataPack,[Parameter(Mandatory)][string]$Runtime,[Parameter(Mandatory)][string]$TestRoot,[string]$NextDataPack)
$ErrorActionPreference='Stop'
if(Test-Path -LiteralPath $TestRoot){throw 'TestRoot must be new.'}
New-Item -ItemType Directory -Path $TestRoot|Out-Null
$runtimeCopy=Join-Path $TestRoot 'runtime'
Copy-Item -LiteralPath $Runtime -Destination $runtimeCopy -Recurse
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '../../scripts/runtime/setup.ps1') -Destination (Join-Path $runtimeCopy 'setup.ps1') -Force
$setup=Join-Path $runtimeCopy 'setup.ps1'
$testHome=Join-Path $TestRoot 'home'
& $setup -GameRoot $GameRoot -HomeRoot $testHome -DataPack $DataPack | Out-Null
$path=Join-Path $testHome 'game-path.txt';$nodes=Join-Path $testHome 'editor/Resource/Json/Beyond/node_defs.json'
$before=@{};foreach($file in @($path,$nodes,(Join-Path $testHome 'data/current/manifest.json'))){$before[$file]=(Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash}
# Reuse the editor and check that the second invocation preserves its identity.
$editor=Get-Item -LiteralPath (Join-Path $testHome 'editor');$created=$editor.CreationTimeUtc
Set-Content -LiteralPath (Join-Path $editor.FullName 'user-sentinel.txt') -Value 'keep' -Encoding UTF8
& $setup -GameRoot $GameRoot -HomeRoot $testHome -DataPack $DataPack | Out-Null
if (!(Test-Path -LiteralPath (Join-Path $editor.FullName 'user-sentinel.txt'))) { throw 'Editor user data was lost.' }
if((Get-Item -LiteralPath $editor.FullName).CreationTimeUtc -ne $created){throw 'Valid editor was needlessly replaced.'}
foreach($file in $before.Keys){if((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $before[$file]){throw 'Repeated setup changed a verified file.'}}
if ($NextDataPack) {
 & $setup -GameRoot $GameRoot -HomeRoot $testHome -DataPack $NextDataPack | Out-Null
 if (!(Test-Path -LiteralPath (Join-Path $editor.FullName 'user-sentinel.txt'))) { throw 'Editor user data was lost during data switch.' }
 if ((Get-FileHash -LiteralPath $nodes -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath (Join-Path $NextDataPack 'node_defs.json') -Algorithm SHA256).Hash) { throw 'Node definitions did not follow data switch.' }
 if ((Get-FileHash -LiteralPath (Join-Path $testHome 'data/current/manifest.json') -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath (Join-Path $NextDataPack 'manifest.json') -Algorithm SHA256).Hash) { throw 'Current data did not switch.' }
}
# A regular file where the data directory belongs forces a switch failure after editor installation.
$failedHome=Join-Path $TestRoot 'failure';New-Item -ItemType Directory -Path $failedHome|Out-Null
New-Item -ItemType Directory -Path (Join-Path $failedHome 'editor') | Out-Null
Set-Content -LiteralPath (Join-Path $failedHome 'editor/sentinel.txt') -Value 'old editor' -Encoding UTF8
Set-Content -LiteralPath (Join-Path $failedHome 'data') -Value 'conflict' -Encoding UTF8
Set-Content -LiteralPath (Join-Path $failedHome 'game-path.txt') -Value 'old path' -Encoding UTF8
$prior=(Get-FileHash -LiteralPath (Join-Path $failedHome 'game-path.txt')).Hash
$failed=$false;try{& $setup -GameRoot $GameRoot -HomeRoot $failedHome -DataPack $DataPack | Out-Null}catch{$failed=$true}
if(!$failed -or !(Test-Path -LiteralPath (Join-Path $failedHome 'editor/sentinel.txt')) -or (Get-FileHash -LiteralPath (Join-Path $failedHome 'game-path.txt')).Hash -ne $prior){throw 'Rollback failed.'}
if (!@(Get-ChildItem -LiteralPath $failedHome -Directory -Filter 'setup-stage-*' | Where-Object {Test-Path -LiteralPath (Join-Path $_.FullName 'editor-failed')}).Count) { throw 'Failure did not reach the editor switch.' }
Write-Host 'Setup transaction checks passed.'
