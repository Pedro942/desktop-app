# Compile le programme d'installation autonome (embarque DesktopApp.exe).
# Utilise le compilateur C# de Windows (.NET Framework) - pas de SDK requis.
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fw 'csc.exe'
if (-not (Test-Path $csc)) { throw "Compilateur introuvable : $csc" }

$payload = Join-Path $root 'DesktopApp.exe'
if (-not (Test-Path $payload)) { throw "DesktopApp.exe introuvable - compilez l'app d'abord (build.ps1)." }
$ico = Join-Path $root 'assets\app.ico'
$src = Join-Path $root 'installer\Setup.cs'
$man = Join-Path $root 'installer\setup.manifest'
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
$out = Join-Path $dist 'Desktop App Setup.exe'

$refs = @(
    "$fw\WPF\PresentationFramework.dll", "$fw\WPF\PresentationCore.dll", "$fw\WPF\WindowsBase.dll",
    "$fw\System.Xaml.dll", "$fw\System.dll", "$fw\System.Core.dll", "$fw\System.Xml.dll",
    "$fw\Microsoft.CSharp.dll"
) | ForEach-Object { "/r:$_" }

$cscArgs = @(
    '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001', '/warn:3',
    "/out:$out", "/win32icon:$ico", "/win32manifest:$man",
    "/resource:$payload,payload.exe", "/resource:$ico,app.ico"
) + $refs + @($src)

& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "Echec de la compilation de l'installeur (code $LASTEXITCODE)" }
"OK -> $out  ($([math]::Round((Get-Item $out).Length / 1KB)) Ko)"
