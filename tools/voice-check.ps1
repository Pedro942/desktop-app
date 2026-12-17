# Diagnostic de la dictée vocale — état réel (hors sandbox), lecture seule.
$ErrorActionPreference = 'SilentlyContinue'
$exe = Join-Path (Split-Path $PSScriptRoot -Parent) 'DesktopApp.exe'
$cfgDir = Join-Path $env:APPDATA 'Desktop App'
$cfg = Join-Path $cfgDir 'config.json'
$voice = Join-Path $cfgDir 'voice'

Write-Host "=== PROCESSUS ===" -ForegroundColor Cyan
$p = Get-CimInstance Win32_Process -Filter "Name='DesktopApp.exe'"
if ($p) {
    foreach ($x in $p) {
        $path = $x.ExecutablePath
        $lw = if ($path -and (Test-Path $path)) { (Get-Item $path).LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss') } else { '?' }
        Write-Host ("PID {0}  exe={1}  build={2}" -f $x.ProcessId, $path, $lw)
    }
} else { Write-Host "DesktopApp.exe NON lancé." -ForegroundColor Yellow }
Write-Host ("Build sur disque : {0}" -f (Get-Item $exe).LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss'))

Write-Host "`n=== CONFIG (reel) ===" -ForegroundColor Cyan
Write-Host "chemin: $cfg"
if (Test-Path $cfg) {
    $raw = [IO.File]::ReadAllText($cfg)
    try {
        $j = $raw | ConvertFrom-Json
        Write-Host ("Version       = {0}" -f $j.Version)
        Write-Host ("VoiceEnabled  = {0}" -f $j.VoiceEnabled)
        Write-Host ("VoiceBar      = {0}" -f $j.VoiceBar)
        Write-Host ("VoiceModel    = {0}" -f $j.VoiceModel)
        Write-Host ("VoiceLanguage = {0}" -f $j.VoiceLanguage)
        Write-Host ("VoiceCliPath  = {0}" -f $j.VoiceCliPath)
    } catch { Write-Host "config.json illisible (JSON): $($_.Exception.Message)" -ForegroundColor Yellow }
} else { Write-Host "config.json absent." -ForegroundColor Yellow }

Write-Host "`n=== MOTEUR WHISPER ===" -ForegroundColor Cyan
$cli = Get-ChildItem $voice -Recurse -Filter 'whisper-cli.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $cli) { $cli = Get-ChildItem $voice -Recurse -Filter 'main.exe' -ErrorAction SilentlyContinue | Select-Object -First 1 }
if ($cli) { Write-Host ("CLI   : {0}" -f $cli.FullName) } else { Write-Host "CLI   : INTROUVABLE" -ForegroundColor Yellow }
$models = Get-ChildItem (Join-Path $voice 'models') -Filter 'ggml-*.bin' -ErrorAction SilentlyContinue
if ($models) { foreach ($m in $models) { Write-Host ("Modele: {0}  ({1} Mo)" -f $m.Name, [math]::Round($m.Length/1MB)) } } else { Write-Host "Modele: AUCUN" -ForegroundColor Yellow }

Write-Host "`n=== VERDICT ===" -ForegroundColor Cyan
$installed = [bool]$cli -and [bool]$models
$enabled = (Test-Path $cfg) -and ($raw -match '"VoiceEnabled"\s*:\s*true')
Write-Host ("Installed (CLI+modele) = {0}" -f $installed)
Write-Host ("VoiceEnabled (config)  = {0}" -f $enabled)
if (-not $installed) { Write-Host ">> Moteur pas installé : ni le raccourci ni la barre ne peuvent s'activer." -ForegroundColor Yellow }
elseif (-not $enabled) { Write-Host ">> Moteur OK mais dictée désactivée : clique 'Activer la dictée'." -ForegroundColor Yellow }
else { Write-Host ">> Moteur installé ET dictée activée : le raccourci + la barre devraient être actifs (sinon bug de l'instance en cours)." -ForegroundColor Green }
