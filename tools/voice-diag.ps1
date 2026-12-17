# Read-only diagnostic: inspect the last dictation WAV and run whisper-cli on it to see why no text comes out.
$ErrorActionPreference = 'Continue'
$root  = Join-Path $env:APPDATA 'Desktop App\voice'
$cli   = Get-ChildItem -Path (Join-Path $root 'bin') -Filter whisper-cli.exe -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $cli) { $cli = Get-ChildItem -Path (Join-Path $root 'bin') -Filter main.exe -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1 }
$model = Join-Path $root 'models\ggml-base.bin'
$wav   = Join-Path $env:TEMP 'dapp_voice.wav'

"=== PATHS ==="
"CLI   : $(if($cli){$cli.FullName}else{'INTROUVABLE'})"
"MODEL : exists=$(Test-Path $model) size=$((Get-Item $model -ErrorAction SilentlyContinue).Length)"
"WAV   : $wav"
"        exists=$(Test-Path $wav) size=$((Get-Item $wav -ErrorAction SilentlyContinue).Length)"
if (Test-Path $wav) { "        modified=$((Get-Item $wav).LastWriteTime)" }

"=== WAV HEADER ==="
if (Test-Path $wav) {
  $b = [IO.File]::ReadAllBytes($wav)
  if ($b.Length -ge 44) {
    $fmt = [BitConverter]::ToUInt16($b,20)
    $ch  = [BitConverter]::ToUInt16($b,22)
    $sr  = [BitConverter]::ToUInt32($b,24)
    $bps = [BitConverter]::ToUInt16($b,34)
    "fmt=$fmt (1=PCM)  channels=$ch  samplerate=$sr  bitspersample=$bps  dataBytes=$($b.Length-44)"
    if ($sr -gt 0 -and $ch -gt 0 -and $bps -gt 0) {
      $secs = ($b.Length - 44) / ([double]$sr * $ch * ($bps/8))
      "duration approx = {0:N2}s" -f $secs
    }
    if ($sr -ne 16000 -or $ch -ne 1 -or $bps -ne 16) { ">> FORMAT NON CONFORME (whisper.cpp exige 16000 Hz / mono / 16 bits)" }
    else { ">> format conforme 16 kHz mono 16 bits" }
  } else { "fichier trop court pour un en-tete WAV" }
} else { "pas de WAV (aucune dictee recente ?)" }

"=== WHISPER-CLI ==="
if ($cli -and (Test-Path $model) -and (Test-Path $wav)) {
  $out = Join-Path $env:TEMP 'dapp_voice_diag'
  Remove-Item "$out.txt" -ErrorAction SilentlyContinue
  $res = & $cli.FullName -m $model -f $wav -l auto -nt -otxt -of $out 2>&1 | Out-String
  "exit=$LASTEXITCODE"
  "--- sortie (stdout+stderr, 1800 c max) ---"
  $res.Substring(0, [Math]::Min(1800, $res.Length))
  "--- .txt produit ---"
  if (Test-Path "$out.txt") { "TXT=[" + ((Get-Content "$out.txt" -Raw)) + "]" } else { "AUCUN .txt produit" }
} else { "whisper non lance (cli/model/wav manquant)" }
"=== FIN ==="
