# Builds dist\VRMonitorSwap.exe with the C# compiler that ships with Windows (.NET Framework 4.x).
# No SDK, no NuGet, nothing to install.
#   powershell -ExecutionPolicy Bypass -File .\build.ps1

$ErrorActionPreference = 'Stop'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { throw '.NET Framework 4 compiler not found. It ships with Windows 10 and 11.' }

$root = $PSScriptRoot
$out  = Join-Path $root 'dist'
New-Item -ItemType Directory -Force -Path $out | Out-Null

& $csc /nologo /target:winexe /optimize+ /platform:anycpu `
    /out:"$out\VRMonitorSwap.exe" `
    /win32manifest:"$root\src\app.manifest" `
    /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll `
    "$root\src\*.cs"
if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)" }
Write-Host "Built $out\VRMonitorSwap.exe"
