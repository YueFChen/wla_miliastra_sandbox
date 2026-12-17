[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$HomeRoot,[ValidateSet('Auto','Game','Connect','Check')][string]$Mode='Auto')
$ErrorActionPreference='Stop'
# Core deliberately clears most environment variables. WPF resolves fonts and
# user data via Windows shell folders, so provide only these known system paths.
$systemWindows=[Environment]::GetFolderPath([Environment+SpecialFolder]::Windows)
$localData=[Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)
$roamingData=[Environment]::GetFolderPath([Environment+SpecialFolder]::ApplicationData)
$userProfile=[Environment]::GetFolderPath([Environment+SpecialFolder]::UserProfile)
foreach($value in @($systemWindows,$localData,$roamingData,$userProfile)){
    if([string]::IsNullOrWhiteSpace($value) -or ![IO.Path]::IsPathRooted($value) -or !(Test-Path -LiteralPath $value -PathType Container)){throw '无法确定当前 Windows 用户的系统目录。'}
}
$env:SystemRoot=$systemWindows
$env:windir=$systemWindows
$env:LOCALAPPDATA=$localData
$env:APPDATA=$roamingData
$env:USERPROFILE=$userProfile
$userTemp=Join-Path $localData 'Temp'
if(!(Test-Path -LiteralPath $userTemp -PathType Container)){[IO.Directory]::CreateDirectory($userTemp)|Out-Null}
$env:TEMP=$userTemp
$env:TMP=$userTemp
if(!$env:PATHEXT){$env:PATHEXT='.COM;.EXE;.BAT;.CMD'}
$env:PSModulePath=Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\Modules'
function Get-Md5([string]$file){$hash=[Security.Cryptography.MD5]::Create();try{$stream=[IO.File]::OpenRead($file);try{return [BitConverter]::ToString($hash.ComputeHash($stream)).Replace('-','')}finally{$stream.Dispose()}}finally{$hash.Dispose()}}
$HomeRoot=[IO.Path]::GetFullPath($HomeRoot)
$gamePathFile=Join-Path $HomeRoot 'game-path.txt'
if(!(Test-Path -LiteralPath $gamePathFile -PathType Leaf)){throw '请先准备编辑器环境。'}
$game=(Get-Content -LiteralPath $gamePathFile -Raw -Encoding UTF8).Trim()
$gameExe=(Get-Item -LiteralPath (Join-Path $game 'YuanShen.exe')).FullName
$editor=(Get-Item -LiteralPath (Join-Path $HomeRoot 'editor\BeyondEditor.exe')).FullName
$profile=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'canvas\editor-profile.json') -Encoding UTF8 -Raw|ConvertFrom-Json
$version=Get-Content -LiteralPath (Join-Path $game 'config.ini') -Encoding UTF8|Where-Object {$_ -match '^\s*wpf_version\s*='}|Select-Object -First 1
if (!$version -or ('CN '+($version -split '=',2)[1].Trim()) -ne $profile.testedVersion){throw '编辑器版本不匹配，请重新准备环境。'}
foreach($dll in @([IO.Path]::ChangeExtension($editor,'.dll'),(Join-Path $game 'BeyondAssets\BeyondAssistEditor\BeyondEditor.dll'))){
 if(!(Test-Path -LiteralPath $dll -PathType Leaf) -or (Get-Md5 $dll) -ne $profile.editorDllMd5){throw "编辑器指纹不匹配：$dll"}
}
$games=@(Get-Process -Name YuanShen -ErrorAction SilentlyContinue|Where-Object {$_.Path -eq $gameExe})
if($Mode -eq 'Check'){[pscustomobject]@{version=$profile.testedVersion;editor=$editor;game=$gameExe;gameRunning=($games.Count -gt 0);compatible=$true};return}
if($Mode -eq 'Game'){throw '请自行启动游戏并进入关卡，然后选择连接已有游戏。'}
if($games.Count -ne 1){throw '请先启动一个游戏并进入关卡，然后连接。'}
if(Get-Process -Name BeyondEditor -ErrorAction SilentlyContinue){throw '已有千星沙箱窗口，请保存并关闭后再连接。'}
$port=Get-ItemPropertyValue -LiteralPath 'HKCU:\Software\miHoYo\BeyondAssistEditor' -Name port_h2088097884 -ErrorAction SilentlyContinue
if(!$port -or !(Get-NetTCPConnection -LocalPort $port -State Listen -OwningProcess $games[0].Id -ErrorAction SilentlyContinue)){throw '游戏未发布节点图服务，请先在关卡中打开节点图。'}
$levels=Join-Path $env:USERPROFILE 'AppData\LocalLow\miHoYo\原神\BeyondLocal'
$accounts=@(Get-ChildItem -LiteralPath $levels -Directory -ErrorAction SilentlyContinue|Where-Object {$_.Name -match '^[1-9][0-9]{0,9}$' -and (Test-Path -LiteralPath (Join-Path $_.FullName 'Beyond_Local_Save_Level'))})
if($accounts.Count -ne 1){throw '无法唯一确定游戏账号，请保留唯一可用账号后再连接。'}
$start=[Diagnostics.ProcessStartInfo]::new();$start.FileName=$editor;$start.WorkingDirectory=Split-Path -Parent $editor;$start.UseShellExecute=$false
$start.Arguments="-autoConnect -sourceapp genshin -sourcepid $($games[0].Id) -language 2 -uid $($accounts[0].Name) -serverName cn_gf01"
$start.EnvironmentVariables['WLA_SANDBOX_HOME']=$HomeRoot
$start.EnvironmentVariables['WLA_SANDBOX_RUNTIME']=$PSScriptRoot
$start.EnvironmentVariables['BEYOND_PLUS_EDITOR']=$editor
$start.EnvironmentVariables['BEYOND_PLUS_SOURCE']=$gameExe
$start.EnvironmentVariables['BEYOND_PLUS_MD5']=[string]$profile.editorDllMd5
$start.EnvironmentVariables['BEYOND_OFFLINE_ROOT']=$HomeRoot
$start.EnvironmentVariables['BEYOND_OFFLINE_LOGS']=[IO.Directory]::CreateDirectory((Join-Path $HomeRoot 'logs\online')).FullName
$start.EnvironmentVariables['DOTNET_STARTUP_HOOKS']=(Join-Path $PSScriptRoot 'canvas\MiliastraGameRouter73.dll')
foreach($key in @('WLA_SANDBOX_HOME','WLA_SANDBOX_RUNTIME','BEYOND_PLUS_EDITOR','BEYOND_PLUS_SOURCE','BEYOND_PLUS_MD5','BEYOND_OFFLINE_ROOT','BEYOND_OFFLINE_LOGS','DOTNET_STARTUP_HOOKS')){[Environment]::SetEnvironmentVariable($key,$start.EnvironmentVariables[$key],'Process')}
$logs=$start.EnvironmentVariables['BEYOND_OFFLINE_LOGS'];$stamp=[guid]::NewGuid().ToString('N')
$child=Start-Process -FilePath $editor -WorkingDirectory (Split-Path -Parent $editor) -ArgumentList $start.Arguments -PassThru -RedirectStandardOutput (Join-Path $logs "editor-$stamp.out.log") -RedirectStandardError (Join-Path $logs "editor-$stamp.err.log")
[pscustomobject]@{pid=$child.Id;gamePid=$games[0].Id;port=$port}
$child.Dispose()
