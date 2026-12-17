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
$file=(Get-Item -LiteralPath $Source).FullName; $inputHash=(Get-FileHash $file).Hash; $which=(Invoke-PluginCall workspace.create @{levelPath=$file}).data.levelPath; if ($file -eq $which -or (Get-FileHash $which).Hash -ne $inputHash) {throw 'copy failure'}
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
 }finally{Invoke-PluginCall session.close @{session=$wpf.session}|Out-Null}
 }

if ((Get-FileHash $file).Hash -ne $inputHash) { throw 'Source digest changed' }
Write-Output 'Source digest verified.'
