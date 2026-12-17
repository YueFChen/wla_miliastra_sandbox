param([Parameter(Mandatory)][string]$Cli,[Parameter(Mandatory)][string]$Preferred,[Parameter(Mandatory)][string]$Historical,[Parameter(Mandatory)][string]$TestRoot)
$ErrorActionPreference='Stop'
if(Test-Path -LiteralPath $TestRoot){throw 'TestRoot must be new.'}
New-Item -ItemType Directory -Path $TestRoot|Out-Null
foreach($pack in @($Preferred,$Historical)){& $Cli validate-supported $pack | Out-Null;if($LASTEXITCODE -ne 0){throw 'Reviewed pack was rejected.'}}
$unknown=Join-Path $TestRoot 'unknown'
& $Cli import $Historical $unknown 'unreviewed' | Out-Null
if($LASTEXITCODE -ne 0){throw 'Could not prepare unknown version fixture.'}
& $Cli validate-supported $unknown 2>$null | Out-Null
if($LASTEXITCODE -eq 0){throw 'Unknown version was accepted.'}
$modified=Join-Path $TestRoot 'modified-source'
Copy-Item -LiteralPath $Historical -Destination $modified -Recurse
Add-Content -LiteralPath (Join-Path $modified 'node_defs.json') -Value ' ' -Encoding UTF8
$third=Join-Path $TestRoot 'third'
$version=(Get-Content -LiteralPath (Join-Path $Historical 'manifest.json') -Raw | ConvertFrom-Json).version
& $Cli import $modified $third $version | Out-Null
if($LASTEXITCODE -ne 0){throw 'Could not prepare modified fingerprint fixture.'}
& $Cli validate-supported $third 2>$null | Out-Null
if($LASTEXITCODE -eq 0){throw 'Unreviewed fingerprint was accepted.'}
Write-Host 'Profile checks passed.'
