# Builds DesktopApp.exe with the C# compiler that ships with Windows (.NET Framework 4.x) - no SDK needed.
param([switch]$Stage)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fw 'csc.exe'
if (-not (Test-Path $csc)) { throw "Compilateur introuvable : $csc" }

$exe = Join-Path $root 'DesktopApp.exe'
if ($Stage) {
    $out = Join-Path $root 'dist\lightsync'
    New-Item -ItemType Directory -Force -Path $out | Out-Null
    $exe = Join-Path $out 'DesktopApp.exe'
}
$ico = Join-Path $root 'assets\app.ico'

# Stop a running copy cleanly (it restores the Windows desktop icons on exit).
if (!$Stage -and (Get-Process DesktopApp -ErrorAction SilentlyContinue)) {
    if (Test-Path $exe) { & $exe --quit }
    $deadline = (Get-Date).AddSeconds(8)
    while ((Get-Process DesktopApp -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 200 }
    if (Get-Process DesktopApp -ErrorAction SilentlyContinue) { throw 'Desktop App est encore en cours : quittez-le depuis la zone de notification.' }
}

if (-not (Test-Path $ico)) {
    # Windows PowerShell 5.1 (.NET Framework) has the full System.Drawing the icon script needs.
    & (Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe') -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'tools\make-icon.ps1') -Out $ico | Out-Null
    if (-not (Test-Path $ico)) { throw "L'icône n'a pas pu être générée." }
}

$refs = @(
    "$fw\WPF\PresentationFramework.dll", "$fw\WPF\PresentationCore.dll", "$fw\WPF\WindowsBase.dll",
    "$fw\System.Xaml.dll", "$fw\System.Windows.Forms.dll", "$fw\System.Drawing.dll", "$fw\System.Data.dll",
    "$fw\System.Runtime.Serialization.dll", "$fw\System.Xml.dll", "$fw\System.Core.dll", "$fw\System.dll",
    "$fw\System.Management.dll", "$fw\Microsoft.CSharp.dll", "$fw\System.Web.Extensions.dll", "$fw\System.Security.dll",
    "$fw\System.IO.Compression.dll", "$fw\System.IO.Compression.FileSystem.dll",
    "$fw\System.Runtime.dll", "$fw\System.Runtime.WindowsRuntime.dll", "$fw\System.Runtime.InteropServices.WindowsRuntime.dll",
    "$fw\System.Numerics.dll", "$fw\System.Numerics.Vectors.dll", "$fw\System.Runtime.Numerics.dll",
    "$env:WINDIR\System32\WinMetadata\Windows.Devices.winmd", "$env:WINDIR\System32\WinMetadata\Windows.Foundation.winmd",
    "$env:WINDIR\System32\WinMetadata\Windows.UI.winmd"
) | ForEach-Object { "/r:$_" }

$cscArgs = @(
    '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001', '/warn:3',
    "/out:$exe", "/win32icon:$ico", "/win32manifest:$(Join-Path $root 'assets\app.manifest')",
    "/resource:$ico,DesktopApp.app.ico"
) + $refs + (Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName })

& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "Echec de la compilation (code $LASTEXITCODE)" }
"OK -> $exe  ($([math]::Round((Get-Item $exe).Length / 1KB)) Ko)"
