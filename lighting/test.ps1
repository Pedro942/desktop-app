param([switch]$Live)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$meta = Join-Path $env:WINDIR 'System32\WinMetadata'
$exe = Join-Path $env:TEMP ('DesktopApp-LightingTests-' + [Guid]::NewGuid().ToString('N') + '.exe')
$refs = @(
    "$fw\System.Runtime.dll", "$fw\System.Runtime.WindowsRuntime.dll", "$fw\System.Runtime.InteropServices.WindowsRuntime.dll",
    "$fw\System.Numerics.dll", "$fw\System.Numerics.Vectors.dll", "$fw\System.Runtime.Numerics.dll",
    "$fw\System.Drawing.dll", "$fw\System.Windows.Forms.dll",
    "$meta\Windows.Devices.winmd", "$meta\Windows.Foundation.winmd", "$meta\Windows.UI.winmd"
) | ForEach-Object { "/r:$_" }
try {
    & "$fw\csc.exe" /nologo /target:exe /platform:x64 /optimize+ /codepage:65001 "/out:$exe" @refs "$PSScriptRoot\Tests.cs" "$root\src\ScreenPalette.cs" "$root\src\ScreenLighting.cs"
    if ($LASTEXITCODE) { throw 'Échec de compilation des tests.' }
    if ($Live) { & $exe --live } else { & $exe }
    if ($LASTEXITCODE) { throw 'Échec des tests.' }
} finally {
    if (Test-Path -LiteralPath $exe) { Remove-Item -LiteralPath $exe }
}
