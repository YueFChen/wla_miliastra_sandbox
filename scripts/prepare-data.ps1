# Recover only the four previously shipped 7.3 tables from this local Git history.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Destination,
    [string]$Runtime = (Join-Path $PSScriptRoot '..\artifacts\runtime')
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$Destination = [IO.Path]::GetFullPath($Destination)
$cli = (Get-Item -LiteralPath (Join-Path $Runtime 'Miliastra.Data.Cli.exe')).FullName
if (Test-Path -LiteralPath $Destination) { throw "Select a new directory: $Destination" }
$base = '0e37e41f1cd4c402d98f07e014010a71bf26e7f7'
$inputDirectory = 'TCP平台/原生路径还原-CSharp'
$nodes = '数据/编辑器补充/node_defs.json'
$work = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ('wla-pack-' + [guid]::NewGuid().ToString('N')))).FullName
$archive = Join-Path $work 'source.zip'
$tables = Join-Path $work 'tables'
git -C $root archive --format=zip "--output=$archive" $base -- "$inputDirectory/BaseCatalog.pb" "$inputDirectory/OfficialObjects.pb" "$inputDirectory/EntityCatalog.tsv" $nodes
if ($LASTEXITCODE) { throw 'The pinned 7.3 input commit is missing. Use a full checkout or import verified tables using the data CLI.' }
Expand-Archive -LiteralPath $archive -DestinationPath $tables
$source = Join-Path $tables $inputDirectory
Copy-Item -LiteralPath (Join-Path $tables $nodes) -Destination $source
& $cli import $source $Destination '7.3.0.49816948'
if ($LASTEXITCODE) { throw '7.3 data import failed' }
& $cli validate $Destination
if ($LASTEXITCODE) { throw 'Invalid data pack' }
$manifest = Get-Content -LiteralPath (Join-Path $Destination 'manifest.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if ($manifest.packSha256 -ne 'daea84c1d4f772c54cb8bd964840fbe1994f7bc522782776049ea3416db5dfed') {
    throw 'Data does not match the reviewed 7.3 pack. Do not activate it.'
}
if ((Resolve-Path -LiteralPath $work).Path -eq $work -and
    (Split-Path -Parent $work).TrimEnd('\') -eq ([IO.Path]::GetTempPath()).TrimEnd('\') -and
    (Split-Path -Leaf $work) -match '^wla-pack-[0-9a-f]{32}$') {
    Remove-Item -LiteralPath $work -Recurse -Force
}
