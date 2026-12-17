# Test MCI waveaudio capture recipes to find which one saves a valid 16 kHz mono WAV. Records ~1.2 s of (silent) audio.
Add-Type -Namespace Win -Name Mci -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("winmm.dll", CharSet=System.Runtime.InteropServices.CharSet.Auto)]
public static extern int mciSendString(string cmd, System.Text.StringBuilder ret, int cbRet, System.IntPtr hwnd);
[System.Runtime.InteropServices.DllImport("winmm.dll", CharSet=System.Runtime.InteropServices.CharSet.Auto)]
public static extern int mciGetErrorString(int err, System.Text.StringBuilder buf, int sz);
'@
function M($c) {
  $sb = New-Object System.Text.StringBuilder 512
  $rc = [Win.Mci]::mciSendString($c, $sb, 512, [IntPtr]::Zero)
  $e  = New-Object System.Text.StringBuilder 256
  [void][Win.Mci]::mciGetErrorString($rc, $e, 256)
  "{0,4}  {1,-62}  {2}" -f $rc, $c, $e.ToString()
}
function Hdr($wav) {
  if (Test-Path $wav) {
    $b = [IO.File]::ReadAllBytes($wav)
    if ($b.Length -ge 44) { "   -> exists size=$($b.Length)  sr=$([BitConverter]::ToUInt32($b,24)) ch=$([BitConverter]::ToUInt16($b,22)) bps=$([BitConverter]::ToUInt16($b,34))" }
    else { "   -> fichier trop court ($($b.Length) o)" }
  } else { "   -> AUCUN fichier" }
}

$w1 = Join-Path $env:TEMP 'mci_a.wav'; Remove-Item $w1 -ErrorAction SilentlyContinue
"=== A : recette actuelle (un seul set, alignment/bytespersec) ==="
M "close t"
M "open new type waveaudio alias t"
M "set t time format ms bitspersample 16 channels 1 samplespersec 16000 alignment 2 bytespersec 32000"
M "record t"
Start-Sleep -Milliseconds 1200
M "stop t"
M ("save t `"" + $w1 + "`"")
M "close t"
Hdr $w1

$w2 = Join-Path $env:TEMP 'mci_b.wav'; Remove-Item $w2 -ErrorAction SilentlyContinue
"=== B : set en commandes separees ==="
M "close u"
M "open new type waveaudio alias u"
M "set u channels 1"
M "set u samplespersec 16000"
M "set u bitspersample 16"
M "set u bytespersec 32000"
M "set u alignment 2"
M "record u"
Start-Sleep -Milliseconds 1200
M "stop u"
M ("save u `"" + $w2 + "`"")
M "close u"
Hdr $w2

$w3 = Join-Path $env:TEMP 'mci_c.wav'; Remove-Item $w3 -ErrorAction SilentlyContinue
"=== C : sans set (format par defaut) ==="
M "close v"
M "open new type waveaudio alias v"
M "record v"
Start-Sleep -Milliseconds 1200
M "stop v"
M ("save v `"" + $w3 + "`"")
M "close v"
Hdr $w3
"=== FIN ==="
