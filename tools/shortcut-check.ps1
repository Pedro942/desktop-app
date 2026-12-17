# Vérifie où pointent les raccourcis Desktop App (bureau, barre des tâches, menu démarrer)
# et quelle copie de l'app est installée. Lecture seule, hors sandbox.
$ErrorActionPreference = 'SilentlyContinue'
$dev = Join-Path (Split-Path $PSScriptRoot -Parent) 'DesktopApp.exe'
$ws  = New-Object -ComObject WScript.Shell

function Show-Lnk($lnk) {
    $sc = $ws.CreateShortcut($lnk.FullName)
    $tgt = $sc.TargetPath
    $bt = if ($tgt -and (Test-Path $tgt)) { (Get-Item $tgt).LastWriteTime.ToString('yyyy-MM-dd HH:mm') } else { 'cible absente' }
    Write-Host ("  {0}" -f $lnk.Name)
    Write-Host ("     -> {0}" -f $tgt)
    Write-Host ("     cible modifiée : {0}" -f $bt)
}

function Scan($label, $dir) {
    Write-Host "`n=== $label ===" -ForegroundColor Cyan
    Write-Host "($dir)"
    if (-not (Test-Path $dir)) { Write-Host "  (dossier absent)"; return }
    $found = $false
    Get-ChildItem $dir -Recurse -Filter '*.lnk' -ErrorAction SilentlyContinue | ForEach-Object {
        $t = $ws.CreateShortcut($_.FullName).TargetPath
        if (($t -and ($t -match 'DesktopApp')) -or ($_.Name -match 'Desktop App|DesktopApp')) { Show-Lnk $_; $found = $true }
    }
    if (-not $found) { Write-Host "  (aucun raccourci Desktop App ici)" }
}

Write-Host "BUILD DEV (référence) : $dev" -ForegroundColor Green
Write-Host ("  modifié : {0}" -f (Get-Item $dev).LastWriteTime.ToString('yyyy-MM-dd HH:mm'))

Scan 'BUREAU (utilisateur)'        ([Environment]::GetFolderPath('Desktop'))
Scan 'BUREAU (public)'             ([Environment]::GetFolderPath('CommonDesktopDirectory'))
Scan 'BARRE DES TÂCHES (épinglé)' (Join-Path $env:APPDATA 'Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar')
Scan 'MENU DÉMARRER (utilisateur)' ([Environment]::GetFolderPath('Programs'))
Scan 'MENU DÉMARRER (tous)'        ([Environment]::GetFolderPath('CommonPrograms'))

Write-Host "`n=== COPIE INSTALLÉE (Squirrel) ===" -ForegroundColor Cyan
foreach ($base in @((Join-Path $env:LOCALAPPDATA 'DesktopApp'), (Join-Path $env:LOCALAPPDATA 'Desktop App'))) {
    if (Test-Path $base) {
        Write-Host "Trouvée : $base"
        Get-ChildItem $base -Filter 'DesktopApp.exe' -Recurse -ErrorAction SilentlyContinue | ForEach-Object {
            Write-Host ("  {0}  (modifié {1})" -f $_.FullName, $_.LastWriteTime.ToString('yyyy-MM-dd HH:mm'))
        }
    } else { Write-Host "Absente : $base" }
}
