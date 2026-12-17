# Read-only: list the whole voice folder with sizes, plus any temp dictation WAVs.
$ErrorActionPreference = 'Continue'
$root = Join-Path $env:APPDATA 'Desktop App\voice'
"ROOT = $root  exists=$(Test-Path $root)"
"=== ARBORESCENCE voice\ ==="
if (Test-Path $root) {
  Get-ChildItem $root -Recurse -File -ErrorAction SilentlyContinue |
    ForEach-Object { "{0,12:N0}  {1}" -f $_.Length, $_.FullName.Substring($root.Length) }
}
"=== MODELS ==="
$md = Join-Path $root 'models'
if (Test-Path $md) {
  Get-ChildItem $md -Force -ErrorAction SilentlyContinue |
    ForEach-Object { "{0,12:N0}  {1}" -f $_.Length, $_.Name }
} else { "pas de dossier models" }
"=== TEMP dapp_voice* ==="
Get-ChildItem $env:TEMP -Filter 'dapp_voice*' -Force -ErrorAction SilentlyContinue |
  ForEach-Object { "{0,12:N0}  {1}  {2}" -f $_.Length, $_.Name, $_.LastWriteTime }
"=== LOG (dernieres lignes voix/transcription) ==="
$log = Join-Path $env:APPDATA 'Desktop App\log.txt'
if (Test-Path $log) {
  Get-Content $log -Tail 40 | Where-Object { $_ -match 'oi[xe]|ranscri|MCI|nject|hisper|odel' }
} else { "pas de log.txt" }
"=== FIN ==="
