# End-to-end test of the transcription half: synthesize a 16 kHz mono speech WAV, run the installed
# whisper model on it with the app's exact arguments, and print the recognized text.
$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName System.Speech
$wav = Join-Path $env:TEMP 'voice_synth.wav'
Remove-Item $wav -ErrorAction SilentlyContinue
$ss  = New-Object System.Speech.Synthesis.SpeechSynthesizer
$fmt = New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo(16000, [System.Speech.AudioFormat.AudioBitsPerSample]::Sixteen, [System.Speech.AudioFormat.AudioChannel]::Mono)
$ss.SetOutputToWaveFile($wav, $fmt)
$ss.Speak("Hello, this is a dictation test. The quick brown fox jumps over the lazy dog.")
$ss.Dispose()
"WAV synth: exists=$(Test-Path $wav) size=$((Get-Item $wav -ErrorAction SilentlyContinue).Length)"
if (Test-Path $wav) { $b=[IO.File]::ReadAllBytes($wav); "  sr=$([BitConverter]::ToUInt32($b,24)) ch=$([BitConverter]::ToUInt16($b,22)) bps=$([BitConverter]::ToUInt16($b,34))" }

$root  = Join-Path $env:APPDATA 'Desktop App\voice'
$cli   = Get-ChildItem -Path (Join-Path $root 'bin') -Filter whisper-cli.exe -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
$model = Get-ChildItem -Path (Join-Path $root 'models') -Filter 'ggml-*.bin' -ErrorAction SilentlyContinue | Where-Object { $_.Length -gt 1000000 } | Select-Object -First 1
"CLI   : $(if($cli){$cli.FullName}else{'INTROUVABLE'})"
"MODEL : $(if($model){$model.Name}else{'AUCUN'})"
if ($cli -and $model -and (Test-Path $wav)) {
  $out = Join-Path $env:TEMP 'voice_synth_out'
  Remove-Item "$out.txt" -ErrorAction SilentlyContinue
  $t0 = Get-Date
  $res = & $cli.FullName -m $model.FullName -f $wav -l auto -nt -otxt -of $out 2>&1 | Out-String
  $dur = ((Get-Date) - $t0).TotalSeconds
  "exit=$LASTEXITCODE  duree={0:N1}s" -f $dur
  "--- .txt ---"
  if (Test-Path "$out.txt") { "TXT=[" + ((Get-Content "$out.txt" -Raw).Trim()) + "]" } else { "AUCUN .txt" }
}
"=== FIN ==="
