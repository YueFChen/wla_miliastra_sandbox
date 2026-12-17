#Requires -Version 7.2
# Exercise the installed plugin through WLA with a new work copy, including the actual UI contract.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Cli,
    [Parameter(Mandatory)][string]$DataRoot,
    [Parameter(Mandatory)][string]$Source,
    [string]$Family,
    [string]$GraphId,
    [string]$NodeId,
    [string]$LuaPath,
    [switch]$Workbench,
    [switch]$Canvas
)
$ErrorActionPreference='Stop'
$OutputEncoding=[Text.UTF8Encoding]::new($false)
[Console]::OutputEncoding=$OutputEncoding
$id='wla_miliastra_sandbox'
$testRoot=(Get-Item -LiteralPath $DataRoot).FullName
$cliScope=@('--data-dir',$testRoot);
function Invoke-CoreJson([string[]]$Commands){
 $raw=& $cli @cliScope @Commands 2>&1
 if ($LASTEXITCODE -ne 0){throw "CLI $($Commands[0]) $($Commands[1]) [$LASTEXITCODE] $($raw -join ' ')"}
 $parsed=$raw|ConvertFrom-Json -Depth 125
 if (!$parsed.ok) {throw ($parsed.error|ConvertTo-Json -Depth 6)}
 return $parsed.data
}
function Invoke-PluginCall([string]$Method,[hashtable]$InputData=@{},[int]$Timeout=150000){
 $json=$InputData|ConvertTo-Json -Compress -Depth 20
 $response=Invoke-CoreJson @('plugins','call',$id,$Method,'--input-json',$json,'--yes','--timeout-ms',"$Timeout")
 if ($response.result.status -ne 'ok'){throw "$Method $($response.result.error|ConvertTo-Json -Compress)"}
 $response.result
}

if ($Canvas -and (!$Family -or !$GraphId -or !$NodeId)) { throw 'Supply Family, GraphId and NodeId with -Canvas' }
if ($Canvas -and (Get-Process BeyondEditor,YuanShen -ErrorAction SilentlyContinue)) { throw 'Close the game and editor first' }
$state=(Invoke-PluginCall environment.get).data
if (!$state.dataReady -or !$state.editorReady) {throw 'Prepare the editor and data pack in the isolated WLA installation first'}
$sourceData=(Invoke-PluginCall data.sources).data
if (!$sourceData.sourceSha256 -or !$sourceData.nodeDataMatches -or !$sourceData.modelDataMatches -or !$sourceData.prefabBodiesMatch) {
    throw 'Active data does not match local editor sources'
}
$native=(Invoke-PluginCall sources.search @{type='object';query='10003001';limit=1}).data
if ($native.items[0].modelId -ne 20001224 -or $native.sourceSha256 -ne $sourceData.sourceSha256) {
    throw 'Game-source prefab search mismatch'
}
$sourceNode=(Invoke-PluginCall node.definition @{id='337';source='editor'}).data
$packedNode=(Invoke-PluginCall node.definition @{id='337'}).data
if (!$sourceNode.node.name -or $sourceNode.node.name -ne $packedNode.node.name) {
    throw 'Pack and editor disagree on node 337'
}
"Verified $($sourceData.inputFiles) editor inputs, node and prefab lookups."
$useCanvas=$Canvas
$file=(Get-Item -LiteralPath $Source).FullName
$inputHash=(Get-FileHash -LiteralPath $file).Hash
$create=@{levelPath=$file}
if ($LuaPath) { $create.luaPath=(Get-Item -LiteralPath $LuaPath).FullName }
$which=(Invoke-PluginCall workspace.create $create).data.levelPath
if ($file -eq $which -or (Get-FileHash -LiteralPath $which).Hash -ne $inputHash) {throw 'copy failure'}
$entry=(Invoke-PluginCall workspace.list).data.items | Where-Object levelPath -eq $which
if (!$entry -or $entry.sourcePath -ne $file -or ($LuaPath -and !$entry.hasLua)){throw 'unregistered workspace or missing Lua'}
 "CLI copy OK"
 $opened=Invoke-PluginCall session.open @{levelPath=$which;openWpf=$false};$s=$opened.session
 try{
 $target=(Invoke-PluginCall session.list).data.sessions |Where-Object session -eq $s
 if ([IO.Path]::GetFullPath($target.levelPath) -ne [IO.Path]::GetFullPath($which) -or $target.revision -ne $opened.revision){throw 'session mismatch'}
 "WLA selected $($target.mode) session"
 $a=@{session=$s}
 $graphs=(Invoke-PluginCall graph.list $a).data.graphs
 if($useCanvas -and !($graphs|Where-Object {$_.family -eq $Family -and $_.id -eq $GraphId})){throw 'graph not matched'}
 "Listed $($graphs.Length) graphs"
 $report=(Invoke-PluginCall validation.run $a).data.results
 $report|Group-Object status|ForEach-Object {"$($_.name) $($_.count)"}
 $b=(Invoke-PluginCall backup.create $a).data.id
 if($b -notin (Invoke-PluginCall backup.list $a).data.backups.id){throw 'backup not listed'}
 $pre=Invoke-PluginCall backup.restore @{session=$s;id=$b;preview=$true;expectedRevision=$target.revision;requestId=[guid]::NewGuid().ToString('N')}
 if($pre.data.committed -or $pre.data.candidateRevision -ne $target.revision){throw 'backup preview invalid'}
 "Backup selection and preview OK"
 if ($Workbench) {
    $rev=$target.revision
    $read=@{session=$s;expectedRevision=$rev}
    $all=(Invoke-PluginCall graph.list ($read+@{includeCompound=$true})).data.graphs
    if ($all.Count -lt $graphs.Count) { throw 'compound graph list omitted ordinary graphs' }
    $signals=(Invoke-PluginCall signal.list $read).data
    if ($signals.total) {
        $signal=(Invoke-PluginCall signal.references ($read+@{name=$signals.items[0].name})).data
        if ($signal.total -ne $signal.references.Count) {throw 'signal reference count mismatch'}
    }
    $resources=(Invoke-PluginCall resource.list $read).data
    if ($resources.total) {
        $key=$resources.items[0].key
        $references=(Invoke-PluginCall resource.references ($read+@{key=$key;direction='both'})).data
        if ($references.total -ne $references.items.Count) {throw 'resource reference count mismatch'}
    }
    "Workbench read $($signals.total) signals and $($resources.total) resources."
    $dest=Join-Path $testRoot ('exports-'+[guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $dest -ErrorAction Stop | Out-Null
    $g=@{family='20000';folderId='1';name='Workbench test'}
    foreach ($operation in 'graph.create','graph.rename') {
        $tx=@{session=$s;expectedRevision=$rev;changes=@(@{operation=$operation;arguments=$g})}
        $plan=Invoke-PluginCall editor.transaction ($tx+@{requestId=[guid]::NewGuid().ToString();preview=$true})
        if ($plan.data.committed -or (Get-FileHash -LiteralPath $which).Hash -ne $rev) {throw 'preview changed the copy'}
        $snap=Invoke-PluginCall backup.create @{session=$s;expectedRevision=$rev;requestId=[guid]::NewGuid().ToString();label=$operation}
        if (!$snap.data.id) {throw 'failed to back up before commit'}
        $write=Invoke-PluginCall editor.transaction ($tx+@{requestId=[guid]::NewGuid().ToString();preview=$false})
        $rev=$write.revision
        if (!$write.data.committed -or $rev -ne $plan.data.candidateRevision -or (Get-FileHash -LiteralPath $which).Hash -ne $rev) {throw 'unexpected revision'}
        if ($operation -eq 'graph.create') { $graphKey=@{family=$g.family;id=$write.data.results[0].id} }
        $detail=Invoke-PluginCall graph.get ($a+$graphKey+@{expectedRevision=$rev})
        if ($detail.data.name -ne $g.name) {throw 'graph name mismatch'}
        $g=$graphKey+@{name='Renamed graph'}
    }
    foreach ($ext in 'json','gia') {
        $outPath=Join-Path $dest "graph.$ext"
        $saved=Invoke-PluginCall editor.invoke @{session=$s;expectedRevision=$rev;requestId=[guid]::NewGuid().ToString();operation='graph.export';arguments=($graphKey+@{destination=$outPath})}
        if ((Get-FileHash -LiteralPath $outPath).Hash -ne $saved.data.sha256) {throw 'graph export mismatch'}
    }
    $output=(Invoke-PluginCall workspace.export @{levelPath=$which;destination=$dest;expectedRevision=$rev}).data
    $copyRoot=Split-Path -Parent $which
    $outputRoot=Split-Path -Parent $output.levelPath
    if (!$outputRoot.StartsWith($dest+[IO.Path]::DirectorySeparatorChar) -or $output.revision -ne $rev -or
        (Get-FileHash -LiteralPath $output.levelPath).Hash -ne $rev) {throw 'unexpected export path or revision'}
    $expected=@((Get-Item -LiteralPath $which))
    foreach ($suffix in '.comments.json','.logsettings.pb') {
        if (Test-Path -LiteralPath ($which+$suffix)) { $expected+=Get-Item -LiteralPath ($which+$suffix) }
    }
    $lua=Join-Path $copyRoot 'external_lua_file'
    if (Test-Path -LiteralPath $lua) { $expected+=@(Get-ChildItem -LiteralPath $lua -Recurse -File -Force) }
    if ($expected.Count -ne $output.files -or $expected.Count -ne @(Get-ChildItem -LiteralPath $outputRoot -File -Force -Recurse).Count) {throw 'unexpected exported files'}
    foreach ($item in $expected) {
        $exported=Join-Path $outputRoot ([IO.Path]::GetRelativePath($copyRoot,$item.FullName))
        if ((Get-FileHash -LiteralPath $item.FullName).Hash -ne (Get-FileHash -LiteralPath $exported).Hash) {throw 'export hash mismatch'}
    }
    foreach ($preview in $true,$false) {
        $rollback=Invoke-PluginCall backup.restore @{session=$s;id=$b;expectedRevision=$rev;requestId=[guid]::NewGuid().ToString();preview=$preview}
        if ($rollback.data.committed -eq $preview -or ($preview -and $rollback.data.candidateRevision -ne $inputHash)) {throw 'restore receipt mismatch'}
    }
    if ((Get-FileHash -LiteralPath $which).Hash -ne $inputHash) {throw 'restore hash mismatch'}
    "Create, rename, JSON/GIA, export ($($output.files) files) and restore verified."
 }
 }finally{Invoke-PluginCall session.close @{session=$s}|Out-Null}
 if((Get-FileHash $file).Hash -ne $inputHash){throw 'source changed'}
 if($useCanvas){
 if(Get-Process BeyondEditor,YuanShen -ErrorAction SilentlyContinue){throw "Game/editor in use"}
 Start-Sleep -Seconds 2
 $wpf=Invoke-PluginCall session.open @{levelPath=$which;openWpf=$true}
 try{
 $g=@{family=$Family;id=$GraphId}
 $r=Invoke-PluginCall editor.invoke @{session=$wpf.session;requestId=[guid]::NewGuid().ToString('N');expectedRevision=$wpf.revision;operation="ui.open";arguments=$g}
 if($r.data.nodeCount -lt 1){throw "Unexpected node count $($r.data.nodeCount)"}
 $loc=Invoke-PluginCall editor.invoke @{session=$wpf.session;requestId=[guid]::NewGuid().ToString('N');expectedRevision=$wpf.revision;operation='ui.locate';arguments=($g+@{nodeId=$NodeId})}
 if ($loc.data.nodeId -ne $NodeId) {throw 'Node location mismatch'}; "CLI WPF $($r.data.nodeCount) nodes, located node $($loc.data.nodeId)"
 if ($Workbench) {
    $save=Invoke-PluginCall editor.invoke @{session=$wpf.session;requestId=[guid]::NewGuid().ToString();expectedRevision=$wpf.revision;operation='graph.save';arguments=$g}
    if (!$save.data.saved) { throw 'save not acknowledged' }
    $png=Join-Path $dest 'canvas.png'
    $image=Invoke-PluginCall editor.invoke @{session=$wpf.session;requestId=[guid]::NewGuid().ToString();expectedRevision=$save.revision;operation='graph.export';arguments=($g+@{destination=$png})}
    if ((Get-FileHash -LiteralPath $png).Hash -ne $image.data.sha256) {throw 'canvas digest mismatch'}
    'WLA canvas save and PNG verified.'
 }
 }finally{Invoke-PluginCall session.close @{session=$wpf.session}|Out-Null}
 }

if ((Get-FileHash $file).Hash -ne $inputHash) { throw 'Source digest changed' }
Write-Output 'Source digest verified.'
