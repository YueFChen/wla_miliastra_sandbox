[CmdletBinding(DefaultParameterSetName='Tables')]
param(
    [Parameter(Mandatory)][string]$Destination,
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory, ParameterSetName='Tables')][string]$Tables,
    [Parameter(Mandatory, ParameterSetName='History')][switch]$FromHistory,
    [Parameter(Mandatory, ParameterSetName='Raw')][string]$ExcelRoot,
    [Parameter(Mandatory, ParameterSetName='Raw')][string]$OfficialPrefabs,
    [string]$NodeDefs,
    [string]$EditorJson,
    [string]$Runtime = (Join-Path $PSScriptRoot '..\artifacts\runtime'),
    [string]$Python = 'python'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$destinationPath = [IO.Path]::GetFullPath($Destination)
if (Test-Path -LiteralPath $destinationPath) { throw 'Destination already exists; select a new candidate directory.' }
$cli = (Get-Item -LiteralPath (Join-Path $Runtime 'Miliastra.Data.Cli.exe')).FullName
$profile = Get-Content -LiteralPath (Join-Path $root 'profiles\cn.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$parent = Split-Path -Parent $destinationPath
if (-not (Test-Path -LiteralPath $parent -PathType Container)) { throw 'Destination parent must exist.' }
function Get-RawHashes {
    $result = [ordered]@{}
    foreach ($name in @('BeyondEffect','BeyondAudioSFX','BeyondAudioSFXCategory','BeyondAudioMusicLib','BeyondAudioMusicCategory','BeyondInstructionManual','BeyondRetTextMap','ConstValue','BeyondIcon','BeyondOfficialEntity','BeyondNpcPrefabAppearance','BeyondGadgetList')) {
        $relative = 'ExcelBinOutput/' + $name + 'ExcelConfigData.json'
        $result[$relative] = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $ExcelRoot $relative)).Hash.ToLowerInvariant()
    }
    foreach ($name in @('TextMapCHS.json','TextMap_MediumCHS.json')) {
        $relative = 'TextMap/' + $name; $path = Join-Path $ExcelRoot $relative
        if (Test-Path -LiteralPath $path -PathType Leaf) { $result[$relative] = (Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash.ToLowerInvariant() }
        elseif ($name -eq 'TextMapCHS.json') { throw 'Required TextMapCHS.json missing.' }
    }
    $prefabs = @(Get-ChildItem -LiteralPath $OfficialPrefabs -Filter '*.mihoyobin' -File | Sort-Object Name)
    if (!$prefabs.Count) { throw 'Official prefab snapshot is empty.' }
    foreach ($item in $prefabs) { $result['OfficialPrefabs/' + $item.Name] = (Get-FileHash -Algorithm SHA256 -LiteralPath $item.FullName).Hash.ToLowerInvariant() }
    if ($NodeDefs) { $result['node_defs.json'] = (Get-FileHash -Algorithm SHA256 -LiteralPath $NodeDefs).Hash.ToLowerInvariant() }
    return $result
}
function Get-NodeInputHashes {
    $result = [ordered]@{}
    foreach ($relative in @('Beyond/Node','TextMap/CHS')) {
        $directory=Join-Path $EditorJson $relative
        $entries=@(Get-ChildItem -LiteralPath $directory -Filter '*.mihoyobin' -File | Sort-Object Name)
        if (!$entries.Count) { throw "Node input directory is empty: $relative" }
        foreach ($item in $entries) { $result[$relative+'/'+$item.Name]=(Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }
    }
    return $result
}
if ($PSCmdlet.ParameterSetName -eq 'Tables' -and $NodeDefs) { throw 'Tables already includes node_defs.json; use EditorJson to generate it.' }
if ($EditorJson -and $NodeDefs) { throw 'Select either EditorJson or NodeDefs.' }
if ($PSCmdlet.ParameterSetName -eq 'Raw' -and !$EditorJson -and !$NodeDefs) { throw 'Raw generation requires NodeDefs or EditorJson.' }
if ($PSCmdlet.ParameterSetName -eq 'History' -and ($EditorJson -or $NodeDefs)) { throw 'History includes its own node snapshot.' }
$work = Join-Path $parent ('.wla-candidate-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    if ($PSCmdlet.ParameterSetName -eq 'History') {
        if ($Version -ne $profile.dataVersion) { throw 'Historical bootstrap is only available for the reviewed version.' }
        $commit = '0e37e41f1cd4c402d98f07e014010a71bf26e7f7'
        $inputPath = 'TCP平台/原生路径还原-CSharp'
        $nodesPath = '数据/编辑器补充/node_defs.json'
        $archive = Join-Path $work 'history.zip'
        git -C $root archive --format=zip "--output=$archive" $commit -- "$inputPath/BaseCatalog.pb" "$inputPath/OfficialObjects.pb" "$inputPath/EntityCatalog.tsv" $nodesPath
        if ($LASTEXITCODE -ne 0) { throw 'Historical bootstrap commit is unavailable.' }
        $extract = Join-Path $work 'history'
        Expand-Archive -LiteralPath $archive -DestinationPath $extract
        $source = Join-Path $extract $inputPath
        Copy-Item -LiteralPath (Join-Path $extract $nodesPath) -Destination $source
    } elseif ($PSCmdlet.ParameterSetName -eq 'Raw') {
        if ($Version -ne $profile.dataVersion) { throw 'Raw generator only supports the reviewed 7.3 mapping; update and review it for other versions.' }
        $rawHashes = Get-RawHashes
        $source = Join-Path $work 'tables'
        & $Python -B (Join-Path $root 'tools\Data\inputs\BuildCatalog.py') $ExcelRoot $OfficialPrefabs --output $source
        if ($LASTEXITCODE -ne 0) { throw 'Raw catalog generation failed.' }
        if ($NodeDefs) { Copy-Item -LiteralPath $NodeDefs -Destination (Join-Path $source 'node_defs.json') }
        if (($rawHashes | ConvertTo-Json -Compress) -ne ((Get-RawHashes) | ConvertTo-Json -Compress)) { throw 'Raw inputs changed during generation.' }
    } else { $source = (Get-Item -LiteralPath $Tables).FullName }
    if ($EditorJson) {
        if ($PSCmdlet.ParameterSetName -eq 'Tables') {
            $tablesSource = $source; $source = Join-Path $work 'tables'; New-Item -ItemType Directory -Path $source | Out-Null
            foreach ($name in @('BaseCatalog.pb','EntityCatalog.tsv','OfficialObjects.pb')) { Copy-Item -LiteralPath (Join-Path $tablesSource $name) -Destination $source }
        }
        $nodeInputs = Get-NodeInputHashes
        & $Python -B (Join-Path $root 'tools\Data\inputs\BuildNodes.py') --editor-json $EditorJson --output (Join-Path $source 'node_defs.json')
        if ($LASTEXITCODE -ne 0) { throw 'Node generation failed.' }
        if (($nodeInputs | ConvertTo-Json -Compress) -ne ((Get-NodeInputHashes) | ConvertTo-Json -Compress)) { throw 'Node inputs changed during generation.' }
    }
    $candidate = Join-Path $work 'pack'
    & $cli import $source $candidate $Version
    if ($LASTEXITCODE -ne 0) { throw 'Data import failed.' }
    & $cli validate $candidate
    if ($LASTEXITCODE -ne 0) { throw 'Data validation failed.' }
    $manifest = Get-Content -LiteralPath (Join-Path $candidate 'manifest.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($FromHistory -and $manifest.packSha256 -ne $profile.historyPackSha256) { throw 'Historical bootstrap does not match its reviewed fingerprint.' }
    if ($Version -eq $profile.dataVersion -and $manifest.packSha256 -ne $profile.dataPackSha256 -and $manifest.packSha256 -ne $profile.historyPackSha256) { throw 'Input does not match either reviewed version fingerprint; possible mixed or modified sources.' }
    $supported = $false
    if ($Version -eq $profile.dataVersion) {
        & $cli validate-supported $candidate
        if ($LASTEXITCODE -ne 0) { throw 'Built runtime does not support this candidate.' }
        $supported = $true
    }
    $provenance = @{ inputKind = $PSCmdlet.ParameterSetName; version = $Version; files = $manifest.files; packSha256 = $manifest.packSha256; supported = $supported; toolSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $PSCommandPath).Hash.ToLowerInvariant(); generatorSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $root 'tools\Data\inputs\BuildCatalog.py')).Hash.ToLowerInvariant(); cliSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $cli).Hash.ToLowerInvariant(); historyCommit = $(if ($FromHistory) { $commit } else { $null }) }
    if ($rawHashes) { $provenance.rawFiles = $rawHashes }
    if ($nodeInputs) { $provenance.nodeInputFiles = $nodeInputs; $provenance.nodeSource = 'EditorJson'; $provenance.nodeGeneratorSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $root 'tools\Data\inputs\BuildNodes.py')).Hash.ToLowerInvariant() } else { $provenance.nodeSource = 'Snapshot' }
    $provenance | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $candidate 'source-record.json') -Encoding UTF8
    Move-Item -LiteralPath $candidate -Destination $destinationPath
    Write-Host "Candidate created; supported: $($provenance.supported)"
} finally {
    if (Test-Path -LiteralPath $work) {
        $resolvedParent = (Resolve-Path -LiteralPath $parent).Path.TrimEnd('\')
        $item = Get-Item -LiteralPath $work -Force
        $resolvedWork = (Resolve-Path -LiteralPath $work).Path.TrimEnd('\')
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or (Split-Path -Parent $resolvedWork) -ne $resolvedParent -or (Split-Path -Leaf $resolvedWork) -notmatch '^\.wla-candidate-[0-9a-f]{32}$') { throw 'Refusing to clean an unexpected or linked work directory.' }
        Remove-Item -LiteralPath $resolvedWork -Recurse -Force
    }
}
