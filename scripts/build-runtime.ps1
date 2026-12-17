# Compile a clean, local-only runtime. Keep version data and the editor out of the plugin.
[CmdletBinding()]
param([switch]$Package, [string]$Output)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (!$Output) { $Output = Join-Path $root 'artifacts\runtime' }
$Output = [IO.Path]::GetFullPath($Output)
if (Test-Path -LiteralPath $Output) {
    throw "Use a new output directory. Already exists: $Output"
}
function Invoke-CheckedBuild {
    param([string]$Program, [string[]]$Parameters)
    & $Program @Parameters
    if ($LASTEXITCODE) { throw "$Program failed with exit code $LASTEXITCODE" }
}
Push-Location -LiteralPath $root
try {
    if ([int]((dotnet --version).Split('.')[0]) -lt 10) { throw 'Use .NET SDK 10 or later.' }
    $runtime = [IO.Directory]::CreateDirectory($Output).FullName
    $canvas = Join-Path $runtime 'canvas'
    $settings = @('-c','Release','--nologo','-p:DebugType=None','-p:DebugSymbols=false')
    foreach ($entry in @('tools/Data/Data.csproj','dotnet/Sandbox.Session/NativeSession.csproj','mcp/Miliastra.Bridge.csproj')) {
        Invoke-CheckedBuild dotnet (@('publish',$entry,'-r','win-x64','--self-contained','true','-o',$runtime) + $settings)
    }
    foreach ($gameEditor in @('false','true')) {
        Invoke-CheckedBuild dotnet (@('build','dotnet/Sandbox.Canvas/WpfCanvas.csproj',"-p:GameEditor=$gameEditor",'-o',$canvas) + $settings)
    }
    Invoke-CheckedBuild dotnet (@('build','dotnet/Sandbox.Canvas/HookRouter/HookRouter.csproj','-o',$canvas) + $settings)
    Get-ChildItem -LiteralPath 'scripts/runtime' -Filter '*.ps1' -File | Copy-Item -Destination $runtime
    $legal = [IO.Directory]::CreateDirectory((Join-Path $runtime 'notices')).FullName
    Copy-Item -LiteralPath 'LICENSE','THIRD_PARTY_NOTICES.md','docs/Apache-2.0.txt' -Destination $legal
    Copy-Item -LiteralPath 'dotnet/Sandbox.Session/LuaCompiler/LICENSE.txt' -Destination (Join-Path $legal 'lua.txt')
    $sdk = Split-Path -Parent (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
    foreach ($file in @('LICENSE.txt','ThirdPartyNotices.txt')) {
        Copy-Item -LiteralPath (Join-Path $sdk $file) -Destination (Join-Path $legal "dotnet-$file")
    }
    foreach ($file in @('NativeSession.exe','Miliastra.Bridge.exe','Miliastra.Data.Cli.exe','hostfxr.dll',
                       'BeyondLuaSyntax.dll','canvas/OfflineCanvas.dll','canvas/MiliastraGameCanvas73.dll',
                       'canvas/MiliastraGameRouter73.dll','canvas/editor-profile.json','launch.ps1','online.ps1','setup.ps1')) {
        if (!(Test-Path -LiteralPath (Join-Path $runtime $file) -PathType Leaf)) { throw "Incomplete runtime: $file" }
    }
    Write-Output "Runtime: $runtime"
    if ($Package) {
        Invoke-CheckedBuild node @('scripts/plugin/build.mjs','--runtime',$runtime)
    }
} finally {
    Pop-Location
}
