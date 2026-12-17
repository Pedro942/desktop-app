# =====================================================================
#  Desktop App - signature de code
#  Signe DesktopApp.exe et l'installeur avec un certificat cree et
#  approuve sur CETTE machine. A lancer une fois (ou apres chaque build).
#
#  Droits administrateur requis : ajouter le certificat aux magasins de
#  confiance de la machine (Root + TrustedPublisher) est une decision de
#  securite -> le script s'auto-eleve et une invite UAC s'affiche.
#
#  Lancement :  powershell -ExecutionPolicy Bypass -File ".\tools\sign.ps1"
# =====================================================================
$ErrorActionPreference = 'Stop'

# --- auto-elevation (UAC) ---
$id = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not ([Security.Principal.WindowsPrincipal]$id).IsInRole([Security.Principal.WindowsBuiltinRole]::Administrator)) {
    Write-Host "Elevation requise - une invite UAC va s'afficher. Cliquez sur Oui." -ForegroundColor Yellow
    Start-Process powershell -Verb RunAs -ArgumentList '-NoProfile','-ExecutionPolicy','Bypass','-File',"`"$PSCommandPath`""
    return
}

$root     = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$exe      = Join-Path $root 'DesktopApp.exe'
$setup    = Join-Path $root 'dist\Desktop App Setup.exe'
$subject  = 'CN=Desktop App, O=Desktop App'
$signtool = 'C:\Program Files (x86)\Windows Kits\10\bin\10.0.19041.0\x64\signtool.exe'
if (-not (Test-Path $signtool)) {
    $signtool = (Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin' -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match '\\x64\\' } | Select-Object -First 1 -ExpandProperty FullName)
}
if (-not $signtool) { throw "signtool.exe introuvable (Windows SDK)." }

Write-Host "`n[1/5] Fermeture de Desktop App (pour deverrouiller l'exe)..." -ForegroundColor Cyan
if (Test-Path $exe) { try { & $exe --quit } catch {} }
$dl = (Get-Date).AddSeconds(8)
while ((Get-Process DesktopApp -ErrorAction SilentlyContinue) -and (Get-Date) -lt $dl) { Start-Sleep -Milliseconds 200 }

Write-Host "[2/5] Certificat de signature de code..." -ForegroundColor Cyan
$cert = Get-ChildItem Cert:\LocalMachine\My | Where-Object { $_.Subject -eq $subject } | Select-Object -First 1
if (-not $cert) {
    $cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject $subject -KeyAlgorithm RSA -KeyLength 2048 `
        -HashAlgorithm SHA256 -KeyUsage DigitalSignature -FriendlyName 'Desktop App Code Signing' `
        -NotAfter (Get-Date).AddYears(5) -CertStoreLocation Cert:\LocalMachine\My -KeyExportPolicy Exportable
    Write-Host "      cree      : $($cert.Thumbprint)"
} else {
    Write-Host "      reutilise : $($cert.Thumbprint)"
}

Write-Host "[3/5] Approbation sur cette machine (Root + TrustedPublisher)..." -ForegroundColor Cyan
$cer = Join-Path $env:TEMP 'desktopapp-codesign.cer'
Export-Certificate -Cert $cert -FilePath $cer | Out-Null
foreach ($store in 'Root', 'TrustedPublisher') {
    $loc = "Cert:\LocalMachine\$store"
    if (-not (Get-ChildItem $loc -ErrorAction SilentlyContinue | Where-Object { $_.Thumbprint -eq $cert.Thumbprint })) {
        Import-Certificate -FilePath $cer -CertStoreLocation $loc | Out-Null
        Write-Host "      ajoute a   $store"
    } else {
        Write-Host "      deja dans  $store"
    }
}

function Sign-File($path) {
    & $signtool sign /sm /sha1 $cert.Thumbprint /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 /d 'Desktop App' $path
    if ($LASTEXITCODE -ne 0) {
        Write-Host "      (horodatage indisponible - signature sans horodatage)" -ForegroundColor Yellow
        & $signtool sign /sm /sha1 $cert.Thumbprint /fd SHA256 /d 'Desktop App' $path
    }
}

Write-Host "[4/5] Signature de l'exe, (re)construction et signature de l'installeur..." -ForegroundColor Cyan
Sign-File $exe
& (Join-Path $root 'build-installer.ps1')
Sign-File $setup

Write-Host "[5/5] Verification :" -ForegroundColor Cyan
foreach ($p in @($exe, $setup)) {
    $s = Get-AuthenticodeSignature $p
    $ts = if ($s.TimeStamperCertificate) { 'horodate' } else { 'sans horodatage' }
    Write-Host ("      {0,-24} Status={1}  ({2})" -f ([IO.Path]::GetFileName($p)), $s.Status, $ts)
}

# Relance l'app en session utilisateur (non eleve) via l'Explorateur.
try {
    $sw = [activator]::CreateInstance([type]::GetTypeFromCLSID('9BA05972-F6A8-11CF-A442-00A0C90A8F39'))
    $h = 0; $d = $sw.FindWindowSW(0, $null, 8, [ref]$h, 1)
    $d.Document.Application.ShellExecute($exe, '--background', $root, 'open', 1)
    Write-Host "`nDesktop App relance." -ForegroundColor Green
} catch {
    Write-Host "`nRelancez Desktop App (double-clic sur le raccourci)." -ForegroundColor Yellow
}

Write-Host "`nTermine - DesktopApp.exe et l'installeur sont signes." -ForegroundColor Green
Read-Host "Appuyez sur Entree pour fermer"
