[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$LevelPath,[Parameter(Mandatory=$true)][string]$HomeRoot,[ValidateRange(0,65535)][int]$Port=0)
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
$LevelFile=(Get-Item -LiteralPath $LevelPath).FullName
$HomeRoot=[IO.Path]::GetFullPath($HomeRoot)
$Editor=(Get-Item -LiteralPath (Join-Path $HomeRoot 'editor\BeyondEditor.exe')).FullName
$profile=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'canvas\editor-profile.json') -Encoding UTF8 -Raw|ConvertFrom-Json
$dll=[IO.Path]::ChangeExtension($Editor,'.dll')
$hash=[Security.Cryptography.MD5]::Create()
try{$stream=[IO.File]::OpenRead($dll);try{$actual=[BitConverter]::ToString($hash.ComputeHash($stream)).Replace('-','')}finally{$stream.Dispose()}}finally{$hash.Dispose()}
if($actual -ne $profile.editorDllMd5){throw '编辑器指纹不匹配，请重新部署环境。'}
$serviceExe=(Get-Item -LiteralPath (Join-Path $PSScriptRoot 'NativeSession.exe')).FullName
$LogDirectory=[IO.Directory]::CreateDirectory((Join-Path $HomeRoot 'logs')).FullName
$Uid='1'
$match=[regex]::Match($LevelFile,'\\([0-9]+)\\Beyond_Local_Save_Level\\',[Text.RegularExpressions.RegexOptions]::IgnoreCase)
if($match.Success){$Uid=$match.Groups[1].Value}
if($Port -eq 0){$probe=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0);$probe.Start();try{$Port=([Net.IPEndPoint]$probe.LocalEndpoint).Port}finally{$probe.Stop()}}
$validation=[Diagnostics.ProcessStartInfo]::new();$validation.FileName=$serviceExe;$validation.Arguments='--validate-content "'+$LevelFile+'"';$validation.UseShellExecute=$false;$validation.CreateNoWindow=$true;$validation.RedirectStandardOutput=$true;$validation.RedirectStandardError=$true
$validator=[Diagnostics.Process]::Start($validation);try{$out=$validator.StandardOutput.ReadToEndAsync();$err=$validator.StandardError.ReadToEndAsync();$validator.WaitForExit();if($validator.ExitCode -ne 0){throw '关卡内容校验失败'}}finally{$validator.Dispose()}
$listener = Get-NetTCPConnection -LocalAddress 127.0.0.1 -LocalPort $Port -State Listen -ErrorAction SilentlyContinue
$service = $null
if ($listener) {
    $existing = Get-CimInstance Win32_Process -Filter "ProcessId=$($listener.OwningProcess)"
    if ($existing.ExecutablePath -ne $serviceExe -or $existing.CommandLine.IndexOf(('"' + $LevelFile + '"'),[StringComparison]::OrdinalIgnoreCase) -lt 0) {
        throw "端口 $Port 已被其他服务或关卡占用。"
    }
    $service = Get-Process -Id $existing.ProcessId
}
function Get-EditorConnection {
    param([int]$ServiceId)
    $peers = @(Get-NetTCPConnection -RemoteAddress 127.0.0.1 -RemotePort $Port -State Established -ErrorAction SilentlyContinue)
    foreach ($peer in $peers) {
        $p = Get-CimInstance Win32_Process -Filter "ProcessId=$($peer.OwningProcess)"
        if ($p.ExecutablePath -eq $Editor -and $p.CommandLine -match "(?i)-sourcepid\s+$ServiceId(?:\s|$)") { return $p.ProcessId }
    }
}
function Connect-EditorLifetime {
    param([int]$ServiceId, [int]$EditorId)
    $worker = Get-Process -Id $EditorId
    $ticks = $worker.StartTime.ToUniversalTime().Ticks
    $pipe = [IO.Pipes.NamedPipeClientStream]::new('.', "NativeSession.Editor.$ServiceId", [IO.Pipes.PipeDirection]::InOut)
    try {
        $pipe.Connect(5000)
        $bytes = [Text.Encoding]::ASCII.GetBytes(("{0} {1}" -f $EditorId,$ticks) + [char]10)
        $pipe.Write($bytes, 0, $bytes.Length)
        $pipe.Flush()
        $reader = [IO.StreamReader]::new($pipe, [Text.Encoding]::ASCII)
        try {
            $ack = $reader.ReadLineAsync()
            if (!$ack.Wait(5000) -or $ack.Result -ne 'OK') { throw 'TCP 平台未确认编辑器退出联动。' }
        } finally { $reader.Dispose() }
    } finally { $pipe.Dispose(); $worker.Dispose() }
    Write-Output "已连接 127.0.0.1:$Port  TCP PID $ServiceId  WPF PID $EditorId  $LevelFile（退出编辑器将自动关闭此服务）"
}
$runningEditor = Get-CimInstance Win32_Process -Filter "Name='BeyondEditor.exe'" | Where-Object ExecutablePath -eq $Editor
if ($runningEditor) {
    if ($service) {
        $connected = Get-EditorConnection $service.Id
        if ($connected) { Connect-EditorLifetime $service.Id $connected; return }
    }
    throw '请先在已打开的 WPF 编辑器保存并关闭窗口，再运行本命令。'
}
# WPF has a per-user singleton. Do not publish an offline port over a live game session.
if (Get-Process -Name BeyondEditor -ErrorAction SilentlyContinue) {
    throw '已有其他千星沙箱窗口。请保存并正常关闭后再启动离线编辑器。'
}
$gamePort=Get-ItemPropertyValue -LiteralPath 'HKCU:\Software\miHoYo\BeyondAssistEditor' -Name port_h2088097884 -ErrorAction SilentlyContinue
if ($gamePort -and (Get-Process -Name YuanShen -ErrorAction SilentlyContinue)) {
    $gameIds=@(Get-Process -Name YuanShen -ErrorAction SilentlyContinue|Select-Object -ExpandProperty Id)
    if (Get-NetTCPConnection -State Listen -LocalPort $gamePort -ErrorAction SilentlyContinue|Where-Object {$_.OwningProcess -in $gameIds}) {
        throw '当前游戏关卡仍拥有节点图连接。请先退出关卡编辑模式，或使用“启动在线编辑器.cmd”。'
    }
}
$startedHere = !$service
$key='HKCU:\Software\miHoYo\BeyondAssistEditor'
$registryPath=[Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Software\miHoYo\BeyondAssistEditor',$false)
$hadPort=$false;$previousPort=$null;$previousKind=$null
if($registryPath){try{$hadPort=@($registryPath.GetValueNames()) -contains 'port_h2088097884';if($hadPort){$previousPort=$registryPath.GetValue('port_h2088097884');$previousKind=$registryPath.GetValueKind('port_h2088097884')}}finally{$registryPath.Dispose()}}
$published=$false
try {
    if ($startedHere) {
        $env:BEYOND_SESSION_LOGS=$LogDirectory
        $env:BEYOND_EDITOR_TRACE='1'
        $env:WLA_SANDBOX_HOME=$HomeRoot
        $stamp=[guid]::NewGuid().ToString('N')
        $published=$true
        $service=Start-Process -FilePath $serviceExe -ArgumentList @('"'+$LevelFile+'"',"$Port",'--publish-port') -PassThru -WindowStyle Hidden -RedirectStandardOutput (Join-Path $LogDirectory "host-$stamp.out.log") -RedirectStandardError (Join-Path $LogDirectory "host-$stamp.err.log")
        $deadline = (Get-Date).AddSeconds(30)
        do {
            if ($service.HasExited) { throw "TCP 服务启动失败，退出码 $($service.ExitCode)。" }
            $ready = Get-NetTCPConnection -OwningProcess $service.Id -LocalPort $Port -State Listen -ErrorAction SilentlyContinue
            if (!$ready) { Start-Sleep -Milliseconds 200 }
        } until ($ready -or (Get-Date) -gt $deadline)
        if (!$ready) { throw '未检测到 TCP 服务监听。' }
    }
    # A previous test server may have published a different port.
    New-ItemProperty -LiteralPath $key -Name 'port_h2088097884' -Value $Port -PropertyType DWord -Force | Out-Null
    $published=$true
    $canvas = (Get-Item -LiteralPath (Join-Path $PSScriptRoot 'canvas\OfflineCanvas.dll')).FullName
    $env:DOTNET_STARTUP_HOOKS=$canvas
    $env:BEYOND_OFFLINE_LEVEL=$LevelFile
    $env:BEYOND_OFFLINE_HOST_PID=$service.Id.ToString()
    $env:BEYOND_OFFLINE_HOST_PORT=$Port.ToString()
    $env:BEYOND_OFFLINE_VALIDATOR_DLL=[IO.Path]::ChangeExtension($serviceExe,'.dll')
    $env:WLA_SANDBOX_HOME=$HomeRoot
    $env:WLA_SANDBOX_RUNTIME=$PSScriptRoot
    $env:BEYOND_OFFLINE_LOGS=$LogDirectory
    $stamp=[guid]::NewGuid().ToString('N')
    $editorArgs="-autoConnect -sourceapp genshin -sourcepid $($service.Id) -language 2 -uid $Uid -serverName cn_gf01"
    $startedEditor=Start-Process -FilePath $Editor -WorkingDirectory (Split-Path -Parent $Editor) -ArgumentList $editorArgs -PassThru -RedirectStandardOutput (Join-Path $LogDirectory "editor-$stamp.out.log") -RedirectStandardError (Join-Path $LogDirectory "editor-$stamp.err.log")
    $startedEditor.Dispose()
    $deadline = (Get-Date).AddSeconds(45)
    do {
        $connected = Get-EditorConnection $service.Id
        if (!$connected) { Start-Sleep -Milliseconds 300 }
    } until ($connected -or (Get-Date) -gt $deadline)
    if (!$connected) { throw '未检测到编辑器回连，请查看编辑器窗口和 Log\log.txt。' }
    Connect-EditorLifetime $service.Id $connected
} catch {
    if ($startedHere -and $service) {
        try { if (!$service.HasExited) { $service.Kill() } }
        catch { Write-Warning ('无法停止本次启动的后台服务：' + $_.Exception.Message) }
    }
    throw
} finally {
    if($published){
        $reg=[Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Software\miHoYo\BeyondAssistEditor',$true)
        if($reg){try{if($reg.GetValue('port_h2088097884') -eq $Port){if($hadPort){$reg.SetValue('port_h2088097884',$previousPort,$previousKind)}else{$reg.DeleteValue('port_h2088097884',$false)}}}finally{$reg.Dispose()}}
    }
}
