[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$GameRoot,[Parameter(Mandatory=$true)][string]$HomeRoot,[string]$DataPack)
$ErrorActionPreference='Stop'
if(!$env:PATHEXT){$env:PATHEXT='.COM;.EXE;.BAT;.CMD'}
$env:PSModulePath=Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\Modules'
function Test-Data([string]$exe,[string]$directory){
 $start=[Diagnostics.ProcessStartInfo]::new();$start.FileName=$exe;$start.Arguments='validate-supported "'+$directory+'"';$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
 $process=[Diagnostics.Process]::Start($start);try{$output=$process.StandardOutput.ReadToEndAsync();$errors=$process.StandardError.ReadToEndAsync();$process.WaitForExit();return $process.ExitCode -eq 0}finally{$process.Dispose()}
}
# CLI commands validate against their embedded supported profile, including index hashes.
function Get-VerifiedJson([string]$exe,[string]$command,[string]$path){
 $start=[Diagnostics.ProcessStartInfo]::new();$start.FileName=$exe;$start.Arguments=$command+' "'+$path+'"';$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
 $process=[Diagnostics.Process]::Start($start)
 try{$output=$process.StandardOutput.ReadToEndAsync();$errors=$process.StandardError.ReadToEndAsync();$process.WaitForExit();if($process.ExitCode -ne 0){throw "版本资料校验失败：$command"};return ($output.Result|ConvertFrom-Json)}finally{$process.Dispose()}
}
function Assert-NoLinks([string]$path){
 $full=[IO.Path]::GetFullPath($path);$root=[IO.Path]::GetPathRoot($full);$part=$root
 foreach($segment in $full.Substring($root.Length).Split('\')){if(!$segment){continue};$part=Join-Path $part $segment;if(!(Test-Path -LiteralPath $part)){throw "资料路径不存在：$part"};if((Get-Item -LiteralPath $part -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw "资料路径不能经过链接：$part"}}
}
function Test-BundleIndexes([string]$audio,[string]$visual,[string]$version){
 Assert-NoLinks $audio;Assert-NoLinks $visual
 if(!(Test-Path -LiteralPath $audio -PathType Leaf) -or !(Test-Path -LiteralPath $visual -PathType Leaf)){throw '整套版本资料缺少音频或视觉索引。'}
 $a=Get-VerifiedJson $validator 'query-audio' $audio;$v=Get-VerifiedJson $validator 'query-visual' $visual
 if($a.version -cne $version -or $v.version -cne $version){throw '版本资料的索引和数据包版本不一致。'}
}
function Get-Md5([string]$file){$hash=[Security.Cryptography.MD5]::Create();try{$stream=[IO.File]::OpenRead($file);try{return [BitConverter]::ToString($hash.ComputeHash($stream)).Replace('-','').ToLowerInvariant()}finally{$stream.Dispose()}}finally{$hash.Dispose()}}
$game=(Get-Item -LiteralPath $GameRoot).FullName
$sandboxHome=[IO.Path]::GetFullPath($HomeRoot)
$gameFull=[IO.Path]::GetFullPath($game).TrimEnd('\')
$homeFull=[IO.Path]::GetFullPath($sandboxHome).TrimEnd('\')
if($homeFull.Equals($gameFull,[StringComparison]::OrdinalIgnoreCase) -or $homeFull.StartsWith($gameFull+'\',[StringComparison]::OrdinalIgnoreCase) -or $gameFull.StartsWith($homeFull+'\',[StringComparison]::OrdinalIgnoreCase)){throw '沙箱目录不能是游戏安装目录、其子目录或父目录。'}
$part=[IO.Path]::GetPathRoot($homeFull)
foreach($segment in $homeFull.Substring($part.Length).Split('\')){if(!$segment){continue};$part=Join-Path $part $segment;if(Test-Path -LiteralPath $part){if((Get-Item -LiteralPath $part -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw '沙箱目录不能经过链接或重解析点。'}}}
$bundleRoot=$null
if($DataPack){
 $dataSource=(Get-Item -LiteralPath $DataPack -Force).FullName
 Assert-NoLinks $dataSource
 if(!(Test-Path -LiteralPath $dataSource -PathType Container)){throw '数据包路径必须是目录。'}
 $validator=Join-Path $PSScriptRoot 'Miliastra.Data.Cli.exe'
 if(!(Test-Path -LiteralPath $validator -PathType Leaf)){throw '缺少数据包校验程序。'}
 # A bundle is all-or-nothing, even when only one expected member exists.
 if(@('pack','audio-bindings.json','visual-bindings.json','report.json') | Where-Object {Test-Path -LiteralPath (Join-Path $dataSource $_)}){
  $bundleRoot=$dataSource;$dataSource=Join-Path $bundleRoot 'pack'
  Assert-NoLinks $dataSource
  if(!(Test-Path -LiteralPath $dataSource -PathType Container)){throw '整套版本资料缺少 pack 目录。'}
 }
 if(!(Test-Data $validator $dataSource)){throw '数据包校验失败，未更改现有数据。'}
}
$source=Join-Path $game 'BeyondAssets\BeyondAssistEditor'
$manifest=Join-Path $game 'beyond_pkg_version'
$profilePath=Join-Path $PSScriptRoot 'canvas\editor-profile.json'
foreach($item in @($source,$manifest,$profilePath)){if(!(Test-Path -LiteralPath $item)){throw "缺少必需文件：$item"}}
$profile=Get-Content -LiteralPath $profilePath -Raw -Encoding UTF8|ConvertFrom-Json
if($bundleRoot){
 $bundlePack=Get-VerifiedJson $validator 'validate-supported' $dataSource
 if($bundlePack.version -cne $profile.dataVersion -or $bundlePack.packSha256 -cne $profile.dataPackSha256){throw '整套版本资料的数据包与当前版本不匹配。'}
 Test-BundleIndexes (Join-Path $bundleRoot 'audio-bindings.json') (Join-Path $bundleRoot 'visual-bindings.json') $bundlePack.version
}
$version=Get-Content -LiteralPath (Join-Path $game 'config.ini') -Encoding UTF8|Where-Object {$_ -match '^\s*wpf_version\s*='}|Select-Object -First 1
if (!$version -or ('CN '+($version -split '=',2)[1].Trim()) -ne $profile.testedVersion) {throw "千星沙箱版本与扩展不匹配：$version；需要 $($profile.testedVersion)"}
$prefix='BeyondAssets/BeyondAssistEditor/'
$files=New-Object 'System.Collections.Generic.Dictionary[string,string]' ([StringComparer]::OrdinalIgnoreCase)
foreach($line in Get-Content -LiteralPath $manifest -Encoding UTF8){
 if(!$line){continue}; try{$row=$line|ConvertFrom-Json}catch{throw '游戏清单格式无效'}
 if(!$row.remoteName -or !$row.remoteName.StartsWith($prefix,[StringComparison]::Ordinal)){continue}
 $relative=$row.remoteName.Substring($prefix.Length).Replace('/','\')
 if(!$relative -or [IO.Path]::IsPathRooted($relative) -or $relative.Contains(':') -or @($relative.Split('\')|Where-Object {$_ -eq '..' -or $_ -eq '.' -or !$_}).Count){throw '游戏清单包含无效路径'}
 if([string]$row.md5 -notmatch '^[a-fA-F0-9]{32}$' -or $files.ContainsKey($relative)){throw "游戏清单哈希缺失或路径重复：$relative"}
 $files.Add($relative,([string]$row.md5).ToLowerInvariant())
}
if(!$files.Count -or !$files.ContainsKey('BeyondEditor.dll') -or !$files.ContainsKey('BeyondEditor.exe')){throw '游戏清单缺少编辑器文件'}
if($files['BeyondEditor.dll'] -ne ([string]$profile.editorDllMd5).ToLowerInvariant()){throw '编辑器清单与扩展指纹不匹配'}
function Test-Tree([string]$dir){foreach($key in $files.Keys){$file=Join-Path $dir $key;if(!(Test-Path -LiteralPath $file -PathType Leaf)){return $false};if((Get-Md5 $file) -ne $files[$key]){return $false}};return $true}
if(!(Test-Tree $source)){throw '游戏编辑器文件与游戏清单不一致，请先修复游戏安装。'}
[IO.Directory]::CreateDirectory($sandboxHome)|Out-Null
$target=Join-Path $sandboxHome 'editor'
$dataRoot=Join-Path $sandboxHome 'data'
$current=Join-Path $dataRoot 'current'
$pathFile=Join-Path $sandboxHome 'game-path.txt'
$audioTarget=Join-Path $sandboxHome 'audio-bindings.json'
$visualTarget=Join-Path $sandboxHome 'visual-bindings.json'
$guards=@($target,$dataRoot,$current,$pathFile)
if($bundleRoot){$guards+=@($audioTarget,$visualTarget)}
foreach($guard in $guards){if(Test-Path -LiteralPath $guard){if((Get-Item -LiteralPath $guard -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw "目标不能是链接：$guard"}}}
$validator=Join-Path $PSScriptRoot 'Miliastra.Data.Cli.exe'
$effectiveData=$null
if($DataPack){$effectiveData=$dataSource}elseif(Test-Path -LiteralPath $current){$effectiveData=$current}
if($effectiveData -and (!(Test-Path -LiteralPath $validator -PathType Leaf) -or !(Test-Data $validator $effectiveData))){throw '数据包校验失败，未更改现有数据。'}
$nodeDirectory=Join-Path $target 'Resource\Json\Beyond'
$nodeTarget=Join-Path $nodeDirectory 'node_defs.json'
foreach($part in @((Join-Path $target 'Resource'),(Join-Path $target 'Resource\Json'),$nodeDirectory,$nodeTarget)){if((Test-Path -LiteralPath $part) -and ((Get-Item -LiteralPath $part -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw '编辑器资料路径不能经过链接。'}}
$token=[guid]::NewGuid().ToString('N')
$stageRoot=Join-Path $sandboxHome ('setup-stage-'+$token)
[IO.Directory]::CreateDirectory($stageRoot)|Out-Null
$editorStage=Join-Path $stageRoot 'editor'
$dataStage=Join-Path $stageRoot 'data'
$nodeStage=Join-Path $stageRoot 'node_defs.json'
$pathStage=Join-Path $stageRoot 'game-path.txt'
$audioStage=Join-Path $stageRoot 'audio-bindings.json'
$visualStage=Join-Path $stageRoot 'visual-bindings.json'
if($bundleRoot){
 Copy-Item -LiteralPath (Join-Path $bundleRoot 'audio-bindings.json') -Destination $audioStage
 Copy-Item -LiteralPath (Join-Path $bundleRoot 'visual-bindings.json') -Destination $visualStage
 # Validate the actual bytes to be installed, not only the input files.
 Test-BundleIndexes $audioStage $visualStage $bundlePack.version
}
$replaceEditor=!(Test-Tree $target)
if($replaceEditor){
 [IO.Directory]::CreateDirectory($editorStage)|Out-Null
 foreach($key in $files.Keys){$destination=Join-Path $editorStage $key;[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination))|Out-Null;Copy-Item -LiteralPath (Join-Path $source $key) -Destination $destination}
 if(!(Test-Tree $editorStage)){throw "编辑器副本校验失败：$stageRoot"}
}
$replaceData=$false
if($effectiveData){
 # A verified current pack with the same inspected source needs no new stage.
 $reuseCurrent=$false
 if(!$DataPack -and (Test-Path -LiteralPath (Join-Path $current 'source-record.json') -PathType Leaf)){
  $inspect=[Diagnostics.ProcessStartInfo]::new()
  $inspect.FileName=$validator
  $inspect.Arguments='inspect-game "'+$game+'" "'+$current+'"'
  $inspect.UseShellExecute=$false
  $inspect.CreateNoWindow=$true
  $inspect.RedirectStandardOutput=$true
  $inspect.RedirectStandardError=$true
  $process=[Diagnostics.Process]::Start($inspect)
  try{
   $output=$process.StandardOutput.ReadToEndAsync()
   $errors=$process.StandardError.ReadToEndAsync()
   $process.WaitForExit()
   if($process.ExitCode -ne 0){throw '游戏数据来源检查失败，未更改现有数据。'}
   $inspection=$output.Result|ConvertFrom-Json
   try{
    $oldRecord=Get-Content -LiteralPath (Join-Path $current 'source-record.json') -Raw -Encoding UTF8|ConvertFrom-Json
    $reuseCurrent=!!$oldRecord.sourceSha256 -and $oldRecord.sourceSha256 -eq $inspection.sourceSha256 -and
     $inspection.nodeDataMatches -eq $true -and $inspection.prefabBodiesMatch -eq $true -and $inspection.modelDataMatches -eq $true
   }catch{$reuseCurrent=$false}
  }finally{$process.Dispose()}
 }
 if(!$reuseCurrent){
  # bind-game creates a new destination; never overlay a previous pack.
  $start=[Diagnostics.ProcessStartInfo]::new()
  $start.FileName=$validator
  $start.Arguments='bind-game "'+$game+'" "'+$effectiveData+'" "'+$dataStage+'"'
  $start.UseShellExecute=$false
  $start.CreateNoWindow=$true
  $start.RedirectStandardOutput=$true
  $start.RedirectStandardError=$true
  $process=[Diagnostics.Process]::Start($start)
  try{
   $output=$process.StandardOutput.ReadToEndAsync()
   $errors=$process.StandardError.ReadToEndAsync()
   $process.WaitForExit()
   if($process.ExitCode -ne 0){throw '游戏数据绑定失败，未更改现有数据。'}
  }finally{$process.Dispose()}
  if(!(Test-Data $validator $dataStage) -or !(Test-Path -LiteralPath (Join-Path $dataStage 'source-record.json') -PathType Leaf)){
   throw '绑定后的数据包校验失败，未更改现有数据。'
  }
  if($bundleRoot){
   $stagedPack=Get-VerifiedJson $validator 'validate-supported' $dataStage
   if($stagedPack.version -cne $bundlePack.version -or $stagedPack.packSha256 -cne $bundlePack.packSha256){throw '绑定后的数据包与整套版本资料不一致，未更改现有数据。'}
  }
  $replaceData=$true
  $effectiveData=$dataStage
 }
}
$replaceNode=$false
if($effectiveData){
 $sourceNodes=Join-Path $effectiveData 'node_defs.json'
 if($replaceEditor -or !(Test-Path -LiteralPath $nodeTarget -PathType Leaf) -or (Get-Md5 $nodeTarget) -ne (Get-Md5 $sourceNodes)){
  Copy-Item -LiteralPath $sourceNodes -Destination $nodeStage
  if((Get-Md5 $sourceNodes) -ne (Get-Md5 $nodeStage)){throw '节点资料副本校验失败。'}
  $replaceNode=$true
 }
}
$replacePath=$true
if(Test-Path -LiteralPath $pathFile -PathType Leaf){
 $existingPath=[IO.File]::ReadAllText($pathFile).Trim()
 if($existingPath.Equals($game,[StringComparison]::OrdinalIgnoreCase)){$replacePath=$false}
}
if($replacePath){[IO.File]::WriteAllText($pathStage,$game,[Text.UTF8Encoding]::new($false))}
# Preserve old values until every switch has succeeded. Reverse the exact moves on failure.
$undo=New-Object System.Collections.ArrayList
function Switch-Item([string]$staged,[string]$destination,[string]$label){
 $backup=Join-Path $stageRoot ($label+'-previous')
 if(Test-Path -LiteralPath $destination){Move-Item -LiteralPath $destination -Destination $backup;[void]$undo.Add(@{kind='restore';from=$backup;to=$destination})}
 Move-Item -LiteralPath $staged -Destination $destination
 [void]$undo.Add(@{kind='remove-new';from=$destination;to=(Join-Path $stageRoot ($label+'-failed'))})
}
try{
 if($replaceEditor){Switch-Item $editorStage $target 'editor'}
 if($replaceData){[IO.Directory]::CreateDirectory($dataRoot)|Out-Null;Switch-Item $dataStage $current 'data'}
 if($replaceNode){[IO.Directory]::CreateDirectory($nodeDirectory)|Out-Null;Switch-Item $nodeStage $nodeTarget 'node'}
 if($replacePath){Switch-Item $pathStage $pathFile 'path'}
 if($bundleRoot){Switch-Item $audioStage $audioTarget 'audio';Switch-Item $visualStage $visualTarget 'visual'}
}catch{
 $failure=$_
 $rollbackErrors=New-Object System.Collections.ArrayList
 for($index=$undo.Count-1;$index -ge 0;$index--){$step=$undo[$index];try{Move-Item -LiteralPath $step.from -Destination $step.to -ErrorAction Stop}catch{[void]$rollbackErrors.Add($_.Exception.Message)}}
 if($rollbackErrors.Count){throw "部署失败：$failure；恢复失败，保留备份 $stageRoot：$($rollbackErrors -join '; ')"}
 throw "部署失败，已恢复原值，保留工作目录 $stageRoot：$failure"
}
# Preserve any previous values and unexpected files; only an empty stage may be removed.
if(!((Get-Item -LiteralPath $stageRoot -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -and
   !(Get-ChildItem -LiteralPath $stageRoot -Force | Select-Object -First 1)){
 Remove-Item -LiteralPath $stageRoot
}
[pscustomobject]@{editor=$target;gamePath=$game;version=$profile.testedVersion}
