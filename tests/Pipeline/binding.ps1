param([Parameter(Mandatory)][string]$GameRoot, [Parameter(Mandatory)][string]$PreferredPack, [Parameter(Mandatory)][string]$HistoryPack, [Parameter(Mandatory)][string]$Cli, [Parameter(Mandatory)][string]$TestRoot)
$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath $TestRoot) { throw 'TestRoot must be new' }
New-Item -ItemType Directory -Path $TestRoot | Out-Null
function Invoke-Cli([string[]]$Arguments, [bool]$Success = $true) {
    $output = & $Cli @Arguments 2>&1
    if (($LASTEXITCODE -eq 0) -ne $Success) { throw "Unexpected CLI result: $output" }
    if ($Success) { return ($output | Out-String | ConvertFrom-Json) }
}
$inspection = Invoke-Cli @('inspect-game', $GameRoot)
if ($inspection.nodes -ne 832 -or $inspection.prefabs -ne 3341 -or $inspection.models -ne 3338 -or $null -ne $inspection.baselineSha256) { throw 'Unexpected standalone inspection' }
$null = Invoke-Cli @('source-node', $GameRoot, '1')
foreach ($pack in @($PreferredPack, $HistoryPack)) {
    $info = Invoke-Cli @('inspect-game', $GameRoot, $pack)
    if (!$info.prefabBodiesMatch -or !$info.modelDataMatches) { throw 'Supplement mismatch' }
    $destination = Join-Path $TestRoot ([guid]::NewGuid().ToString('N'))
    $result = Invoke-Cli @('bind-game', $GameRoot, $pack, $destination)
    if ($result.packSha256 -ne '18228f2dd8c9722b8fe82dd16279685f4f4f261215530afede159c00bdb913a9') { throw 'Incorrect generated fingerprint' }
    $null = Invoke-Cli @('bind-game', $GameRoot, $pack, $destination) $false
    $evidence = Get-Content -LiteralPath (Join-Path $destination 'source-record.json') -Raw | ConvertFrom-Json
    if ($evidence.packSha256 -ne $result.packSha256 -or $evidence.sourceSha256 -ne $result.sourceSha256) { throw 'Invalid source evidence' }
}
$fake = Join-Path $TestRoot 'fake'
Copy-Item -LiteralPath $HistoryPack -Destination $fake -Recurse
Add-Content -LiteralPath (Join-Path $fake 'node_defs.json') -Value ' ' -Encoding utf8
$null = Invoke-Cli @('bind-game', $GameRoot, $fake, (Join-Path $TestRoot 'rejected')) $false
Write-Output 'Binding tests passed'
