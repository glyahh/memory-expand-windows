[CmdletBinding()]
param(
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$cargoBin = Join-Path $env:USERPROFILE '.cargo\bin'
if (Test-Path (Join-Path $cargoBin 'cargo.exe')) {
    $env:Path = "$cargoBin;$env:Path"
}

$vswhere = 'C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path $vswhere)) {
    throw 'Visual Studio Build Tools with the C++ workload is required (link.exe was not found).'
}

$vsInstall = & $vswhere -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if ([string]::IsNullOrWhiteSpace($vsInstall)) {
    throw 'Visual Studio C++ build tools are not installed.'
}

$devCmd = Join-Path $vsInstall 'Common7\Tools\VsDevCmd.bat'
if (-not (Test-Path $devCmd)) {
    throw 'VsDevCmd.bat was not found in the Visual Studio Build Tools installation.'
}

$devEnvironment = cmd.exe /c "`"$devCmd`" -arch=x64 -host_arch=x64 >nul && set"
foreach ($line in $devEnvironment) {
    if ($line -match '^(?<name>[^=]+)=(?<value>.*)$') {
        [Environment]::SetEnvironmentVariable($matches.name, $matches.value, 'Process')
    }
}

$dotnet = 'C:\Program Files\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) {
    throw '.NET 8 SDK is required but dotnet.exe was not found.'
}

Set-Location $projectRoot
& pnpm install
if (-not $SkipTests) {
    & pnpm test
    & $dotnet test 'apps/elevated-helper/tests/MemoryExpand.ElevatedHelper.Tests.csproj'
}
& $dotnet publish 'apps/elevated-helper/MemoryExpand.ElevatedHelper.csproj' -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishTrimmed=false -o 'apps/desktop/src-tauri/resources'
& pnpm --dir apps/desktop build
& pnpm --dir apps/desktop tauri build

Write-Host 'Windows release artifacts are under apps\desktop\src-tauri\target\release\bundle.'
