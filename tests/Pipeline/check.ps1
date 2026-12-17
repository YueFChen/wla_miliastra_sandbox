param([Parameter(Mandatory)][string]$Tables,[Parameter(Mandatory)][string]$TestRoot,[string]$Runtime)
$ErrorActionPreference='Stop'
if (Test-Path -LiteralPath $TestRoot) { throw 'TestRoot must be new' }
New-Item -ItemType Directory -Path $TestRoot | Out-Null
$script=Join-Path $PSScriptRoot '../../scripts/prepare-data.ps1'
$args=@{Version='7.3.0.49816948'; Tables=$Tables}
if ($Runtime) {$args.Runtime=$Runtime}
& $script @args -Destination (Join-Path $TestRoot 'good')
if (!(Test-Path (Join-Path $TestRoot 'good/source-record.json'))) { throw 'Missing candidate record' }
$copy=Join-Path $TestRoot 'mixed'; Copy-Item -LiteralPath $Tables -Destination $copy -Recurse
Add-Content -LiteralPath (Join-Path $copy 'EntityCatalog.tsv') -Value 'invalid'
$failed=$false
 $badArgs=@{Version='7.3.0.49816948'; Tables=$copy}
if ($Runtime) {$badArgs.Runtime=$Runtime}
try { & $script @badArgs -Destination (Join-Path $TestRoot 'bad') } catch { $failed=$true }
if (!$failed -or (Test-Path (Join-Path $TestRoot 'bad'))) { throw 'Mixed input was not rejected atomically' }
Write-Host 'Pipeline checks passed.'
