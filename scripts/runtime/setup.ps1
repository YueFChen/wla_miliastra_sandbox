[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$GameRoot,[Parameter(Mandatory=$true)][string]$HomeRoot,[string]$DataPack)
$ErrorActionPreference='Stop'
if(!$env:PATHEXT){$env:PATHEXT='.COM;.EXE;.BAT;.CMD'}
$env:PSModulePath=Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\Modules'
function Test-Data([string]$exe,[string]$directory){
 $start=[Diagnostics.ProcessStartInfo]::new();$start.FileName=$exe;$start.Arguments='validate-supported "'+$directory+'"';$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
 $process=[Diagnostics.Process]::Start($start);try{$output=$process.StandardOutput.ReadToEndAsync();$errors=$process.StandardError.ReadToEndAsync();$process.WaitForExit();return $process.ExitCode -eq 0}finally{$process.Dispose()}
}
function Get-Md5([string]$file){$hash=[Security.Cryptography.MD5]::Create();try{$stream=[IO.File]::OpenRead($file);try{return [BitConverter]::ToString($hash.ComputeHash($stream)).Replace('-','').ToLowerInvariant()}finally{$stream.Dispose()}}finally{$hash.Dispose()}}
$game=(Get-Item -LiteralPath $GameRoot).FullName
$sandboxHome=[IO.Path]::GetFullPath($HomeRoot)
$gameFull=[IO.Path]::GetFullPath($game).TrimEnd('\')
$homeFull=[IO.Path]::GetFullPath($sandboxHome).TrimEnd('\')
if($homeFull.Equals($gameFull,[StringComparison]::OrdinalIgnoreCase) -or $homeFull.StartsWith($gameFull+'\',[StringComparison]::OrdinalIgnoreCase) -or $gameFull.StartsWith($homeFull+'\',[StringComparison]::OrdinalIgnoreCase)){throw '沙箱目录不能是游戏安装目录、其子目录或父目录。'}
$part=[IO.Path]::GetPathRoot($homeFull)
foreach($segment in $homeFull.Substring($part.Length).Split('\')){if(!$segment){continue};$part=Join-Path $part $segment;if(Test-Path -LiteralPath $part){if((Get-Item -LiteralPath $part -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw '沙箱目录不能经过链接或重解析点。'}}}
if($DataPack){$dataSource=(Get-Item -LiteralPath $DataPack).FullName;$validator=Join-Path $PSScriptRoot 'Miliastra.Data.Cli.exe';if(!(Test-Path -LiteralPath $validator -PathType Leaf)){throw '缺少数据包校验程序。'};if(!(Test-Data $validator $dataSource)){throw '数据包校验失败，未更改现有数据。'}}
$source=Join-Path $game 'BeyondAssets\BeyondAssistEditor'
$manifest=Join-Path $game 'beyond_pkg_version'
$profilePath=Join-Path $PSScriptRoot 'canvas\editor-profile.json'
foreach($item in @($source,$manifest,$profilePath)){if(!(Test-Path -LiteralPath $item)){throw "缺少必需文件：$item"}}
$profile=Get-Content -LiteralPath $profilePath -Raw -Encoding UTF8|ConvertFrom-Json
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
foreach($guard in @($target,(Join-Path $sandboxHome 'data'),(Join-Path $sandboxHome 'data\current'))){if(Test-Path -LiteralPath $guard){if((Get-Item -LiteralPath $guard -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw "数据目录不能是链接：$guard"}}}
if(!(Test-Tree $target)){
 $stage=Join-Path $sandboxHome ('editor-stage-'+[guid]::NewGuid().ToString('N'))
 [IO.Directory]::CreateDirectory($stage)|Out-Null
 foreach($key in $files.Keys){$destination=Join-Path $stage $key;[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination))|Out-Null;Copy-Item -LiteralPath (Join-Path $source $key) -Destination $destination}
 if(!(Test-Tree $stage)){throw "编辑器副本校验失败，保留临时副本：$stage"}
 $previous=$null
 if(Test-Path -LiteralPath $target){$previous=Join-Path $sandboxHome ('editor-previous-'+[guid]::NewGuid().ToString('N'));Move-Item -LiteralPath $target -Destination $previous}
 try{Move-Item -LiteralPath $stage -Destination $target}catch{if($previous -and !(Test-Path -LiteralPath $target)){Move-Item -LiteralPath $previous -Destination $target};throw}
}
if($DataPack){
 $dataSource=(Get-Item -LiteralPath $DataPack).FullName
 $validator=Join-Path $PSScriptRoot 'Miliastra.Data.Cli.exe'
 if(!(Test-Path -LiteralPath $validator -PathType Leaf)){throw '缺少数据包校验程序。'}
 if(!(Test-Data $validator $dataSource)){throw '数据包校验失败，未更改现有数据。'}
 $dataRoot=Join-Path $sandboxHome 'data';[IO.Directory]::CreateDirectory($dataRoot)|Out-Null
 $stage=Join-Path $dataRoot ('stage-'+[guid]::NewGuid().ToString('N'))
 [IO.Directory]::CreateDirectory($stage)|Out-Null
 foreach($name in @('manifest.json','BaseCatalog.pb','EntityCatalog.tsv','OfficialObjects.pb','node_defs.json')) {Copy-Item -LiteralPath (Join-Path $dataSource $name) -Destination (Join-Path $stage $name)}
 if(!(Test-Data $validator $stage)){throw "数据包副本校验失败，保留临时目录：$stage"}
 $current=Join-Path $dataRoot 'current';$previous=$null
 if(Test-Path -LiteralPath $current){$previous=Join-Path $dataRoot ('previous-'+[guid]::NewGuid().ToString('N'));Move-Item -LiteralPath $current -Destination $previous}
 try{Move-Item -LiteralPath $stage -Destination $current}catch{if($previous -and !(Test-Path -LiteralPath $current)){Move-Item -LiteralPath $previous -Destination $current};throw}
}
$current=Join-Path $sandboxHome 'data\current'
if(Test-Path -LiteralPath $current){
 $validator=Join-Path $PSScriptRoot 'Miliastra.Data.Cli.exe'
 if(!(Test-Data $validator $current)){throw '现有版本数据不受支持或已被修改，未写入节点资料。'}
 $sourceNodes=Join-Path $current 'node_defs.json'
 $nodeDirectory=Join-Path $target 'Resource\Json\Beyond'
 foreach($part in @((Join-Path $target 'Resource'),(Join-Path $target 'Resource\Json'),$nodeDirectory)){if((Test-Path -LiteralPath $part) -and ((Get-Item -LiteralPath $part -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw '编辑器资料路径不能经过链接。'}}
 [IO.Directory]::CreateDirectory($nodeDirectory)|Out-Null
 $nodeTarget=Join-Path $nodeDirectory 'node_defs.json'
 if((Test-Path -LiteralPath $nodeTarget) -and ((Get-Item -LiteralPath $nodeTarget -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw '节点资料不能是链接。'}
 $nodeTemp=Join-Path $nodeDirectory ('node_defs-'+[guid]::NewGuid().ToString('N')+'.tmp')
 Copy-Item -LiteralPath $sourceNodes -Destination $nodeTemp
 if((Get-Md5 $sourceNodes) -ne (Get-Md5 $nodeTemp)){throw '节点资料副本校验失败。'}
 if(Test-Path -LiteralPath $nodeTarget){[IO.File]::Replace($nodeTemp,$nodeTarget,$null)}else{[IO.File]::Move($nodeTemp,$nodeTarget)}
}
$pathFile=Join-Path $sandboxHome 'game-path.txt'
[IO.File]::WriteAllText($pathFile,$game,[Text.UTF8Encoding]::new($false))
[pscustomobject]@{editor=$target;gamePath=$game;version=$profile.testedVersion}
