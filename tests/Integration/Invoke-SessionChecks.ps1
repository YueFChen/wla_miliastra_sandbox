#Requires -Version 7.2
# All writes go to a fresh workspace copied by the bridge. Never attach an existing editor.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Runtime,
    [Parameter(Mandatory)][string]$HomeRoot,
    [Parameter(Mandatory)][string]$Source,
    [switch]$Canvas
)
$ErrorActionPreference = 'Stop'
$OutputEncoding = [Text.UTF8Encoding]::new($false)
$bridge = (Get-Item -LiteralPath (Join-Path $Runtime 'Miliastra.Bridge.exe')).FullName
$env:WLA_SANDBOX_HOME = (Get-Item -LiteralPath $HomeRoot).FullName
function Invoke-Operation([string]$Method, [hashtable]$Parameters, [string]$ExpectedError) {
    $inputJson = @{method=$Method;params=$Parameters} | ConvertTo-Json -Depth 24 -Compress
    $out = $inputJson | & $bridge --call
    if ($LASTEXITCODE) { throw "Failed to execute $Method" }
    $r = $out | ConvertFrom-Json -Depth 128
    if ($ExpectedError -and $r.error.code -eq $ExpectedError) { return }
    if ($r.status -ne 'ok' -or $ExpectedError) { throw "$Method $($Parameters.operation): $out" }
    $r
}
function Invoke-Edit([string]$Op,[hashtable]$Payload,[string]$Revision) {
    if (!$Revision) { $Revision = (Invoke-Operation session.attach @{session=$sid}).revision }
    Invoke-Operation editor.invoke @{session=$sid;operation=$Op;arguments=$Payload;
        expectedRevision=$Revision;requestId=[guid]::NewGuid().ToString('N')}
}
function Open-Copy([bool]$Window) {
    $r=Invoke-Operation session.open @{levelPath=$copy;openWpf=$Window}
    if (!$r.session -or $r.data.levelPath -ne $copy) { throw 'Unexpected session identity' }
    $r
}
function Close-Copy {
    Invoke-Operation session.close @{session=$sid} | Out-Null
    for ($attempt=0;$attempt -lt 60;$attempt++) {
        Start-Sleep -Milliseconds 400
        if ($sid -notin (Invoke-Operation session.list @{}).data.sessions.session) { return }
    }
    throw 'The editor did not close normally. Keep the copy and review its state.'
}
function Get-Digest([string]$File) { (Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash.ToLowerInvariant() }

if ($Canvas -and (Get-Process -Name BeyondEditor,YuanShen -ErrorAction SilentlyContinue)) {
    throw 'An editor or game session is already open.'
}
if ($Canvas) {
    $profile = Join-Path $Runtime 'canvas/editor-profile.json'
    $editor = Join-Path $HomeRoot 'editor/BeyondEditor.dll'
    $check = & (Join-Path $Runtime 'NativeSession.exe') --check-editor $editor $profile
    if ($LASTEXITCODE -ne 0 -or !($check | ConvertFrom-Json).compatible) {
        throw 'The native session cannot use the installed editor profile.'
    }
}
$level = (Get-Item -LiteralPath $Source).FullName
$original = Get-Digest $level
$copy = (Invoke-Operation workspace.create @{levelPath=$level}).data.levelPath
$parent = Split-Path -Parent $copy
if ($copy -eq $level -or !(Test-Path -LiteralPath (Join-Path $parent 'stage.json')) -or (Get-Digest $copy) -ne $original) {
    throw 'Workspace copy verification failed'
}
$initial = @{}
Get-ChildItem -LiteralPath $parent -Recurse -File | ForEach-Object { $initial[$_.FullName] = Get-Digest $_.FullName }
$open = Open-Copy $false
$sid = $open.session
try {
    if ((Open-Copy $false).session -ne $sid) { throw 'Session reuse failed' }
    $graphs = (Invoke-Operation graph.list @{session=$sid}).data.graphs
    $report = (Invoke-Operation validation.run @{session=$sid}).data
    if ($report.revision -ne $original) { throw 'Validation read a different revision' }
    $report.results | Group-Object status | Format-Table -Property Name,Count
    $snapshot = (Invoke-Operation backup.create @{session=$sid;label='7.3 integration check'}).data.id
    if (!$snapshot) { throw 'Missing backup ID' }
    $defs = Get-Content -LiteralPath (Join-Path $HomeRoot 'data/current/node_defs.json') -Raw -Encoding utf8 | ConvertFrom-Json -AsHashtable
    $ids = @(863,864,4547,4548,4549,4550,4551,4553,4554,4555,4556,4557,4558,4559,4560,4561)
    $steps = @(@{operation='graph.create';arguments=@{family='20000';folderId='1';name='7.3 integration check'};bindResultAs='g'})
    for ($i=0;$i -lt $ids.Length;$i++) {
        $def = $defs[[string]$ids[$i]]
        $idx = [array]::IndexOf([long[]]$def.families,[long]20000)
        if ($idx -lt 0) { throw "Missing server definition $($ids[$i])" }
        $key = [Convert]::ToBase64String([Convert]::FromHexString($def.nativeKeys[$idx]))
        $target = @{family='20000';id=@{'$ref'='g.id'};nodeId=[string]($i+1)}
        $steps += @{operation='node.instantiate';arguments=($target+@{definitionKeyBase64=$key})}
        $steps += @{operation='node.move';arguments=($target+@{position=@{x=420*($i%4);y=520*[Math]::Floor($i/4)}})}
    }
    $pre = Invoke-Edit transaction @{changes=$steps;preview=$true} $original
    if ($pre.data.committed -or (Get-Digest $copy) -ne $original) { throw 'Preview wrote a change' }
    $tx = Invoke-Edit transaction @{changes=$steps;preview=$false} $original
    if ($tx.revision -ne $pre.data.candidateRevision -or $tx.revision -ne (Get-Digest $copy)) { throw 'Revision mismatch' }
    Invoke-Operation editor.invoke @{session=$sid;operation='transaction';arguments=@{changes=$steps;preview=$true};
        expectedRevision=$original;requestId=[guid]::NewGuid().ToString('N')} 'REVISION_CONFLICT'
    $graph = @{family='20000';id=$tx.data.results[0].id}
    Write-Output "Started with $($graphs.Count) graphs. Created $($graph.id) with $($ids.Length) nodes."
} finally { Close-Copy }

if ($Canvas) {
    $sid = (Open-Copy $true).session
    try {
        $opened = Invoke-Edit ui.open $graph
        if ($opened.data.nodeCount -ne $ids.Length) { throw 'Missing canvas nodes' }
        foreach ($number in @('1','3','16')) {
            $here = Invoke-Edit ui.locate ($graph+@{nodeId=$number})
            if ($here.data.nodeId -ne $number) { throw 'Locate failed' }
        }
        $report = Invoke-Edit validation.open @{category='risk';limit=5000}
        if (!$report.data.results) { throw 'Native validation missing' }
        Invoke-Edit validation.close @{} | Out-Null
        $save = Invoke-Edit graph.save $graph
        if (!$save.data.saved) { throw 'Native save failed' }
        $png = Join-Path $parent 'canvas.png'
        $export = Invoke-Edit graph.export ($graph+@{destination=$png})
        if ($export.data.sha256 -ne (Get-Digest $png)) { throw 'PNG digest mismatch' }
        Write-Output "Located nodes, validated, saved and verified PNG ($((Get-Item $png).Length) bytes)."
    } finally { Close-Copy }
}
$sid = (Open-Copy $false).session
try {
    $reopen = (Invoke-Operation graph.list @{session=$sid}).data.graphs
    if ($graph.id -notin $reopen.id) { throw 'Missing graph after reopen' }
    $dry = Invoke-Edit backup.restore @{id=$snapshot;preview=$true}
    if ($dry.data.committed -or $dry.data.candidateRevision -ne $original) { throw 'Restore preview invalid' }
    $restored = Invoke-Edit backup.restore @{id=$snapshot;preview=$false}
    if (!$restored.data.committed -or $restored.revision -ne $original) { throw 'Restore failed' }
} finally { Close-Copy }
foreach ($f in $initial.Keys) {
    if ($initial[$f] -ne (Get-Digest $f)) { throw "Digest mismatch: $f" }
}
if ((Get-Digest $level) -ne $original) { throw 'Source changed during test' }
Write-Output "Verified restore: $($initial.Count) files. Source unchanged."
