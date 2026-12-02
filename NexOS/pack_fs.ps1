param([string]$TtyFloppy, [string]$TreeDir, [string]$FontInc, [string]$KernelFloppy, [string]$Out)
# NexFS imajını kurar: tablo (sektör 5) + dosya verileri (sektör 6+).
# Girdi: TTY floppysi + System.bin ağacı + font.inc + kernel floppysi.
function U16([byte[]]$d, [int]$o) { return [int]$d[$o] -bor ([int]$d[$o+1] -shl 8) }
function U32([byte[]]$d, [int]$o) { return [int]$d[$o] -bor ([int]$d[$o+1] -shl 8) -bor ([int]$d[$o+2] -shl 16) -bor ([int]$d[$o+3] -shl 24) }

$tb = [IO.File]::ReadAllBytes($TtyFloppy)
$tload = U16 $tb 512; $tentry = U16 $tb 514; $tlen = U32 $tb 516
if ($tload -ne 0x7000) { throw "tty load 0x{0:X4} != 0x7000" -f $tload }
if ($tlen -le 0 -or $tlen -gt 16384) { throw "tty len $tlen (1..16384 olmali, Vortex kabuk)" }
$tty = $tb[532..(532 + $tlen - 1)]

$kb = [IO.File]::ReadAllBytes($KernelFloppy)
$klen = U32 $kb 516
if ($klen -le 0) { throw "kernel len bos" }

$fl = Get-Content -LiteralPath $FontInc -Raw
if ($fl -notmatch "=\s*([0-9,\s]+);") { throw "font.inc parse edilemedi" }
$font = @($Matches[1] -split "," | ForEach-Object { [byte]$_.Trim() })
if ($font.Count -ne 512) { throw "font $($font.Count) bayt (512 olmali)" }

$files = @()
$files += [pscustomobject]@{ Name = "SYSTEM/TTY.BIN"; Data = [byte[]]$tty; Entry = $tentry }
$files += [pscustomobject]@{ Name = "SYSTEM/FONT.BIN"; Data = [byte[]]$font; Entry = 0 }
foreach ($sub in @("SYSTEM", "USER")) {
  $dir = Join-Path $TreeDir $sub
  if (!(Test-Path -LiteralPath $dir)) { continue }
  foreach ($f in Get-ChildItem -LiteralPath $dir -File | Sort-Object Name) {
    $nm = ($sub + "/" + $f.Name).ToUpperInvariant()
    if ($nm.Length -gt 20) { throw "ad cok uzun: $nm" }
    $data = [IO.File]::ReadAllBytes($f.FullName)
    if ($data.Length -eq 0 -or $data.Length -gt 4096) { throw "dosya boyutu kotu: $($f.Name) ($($data.Length))" }
    $files += [pscustomobject]@{ Name = $nm; Data = $data; Entry = 0 }
  }
}
if ($files.Count -gt 16) { throw "dosya cok: $($files.Count) (en fazla 16)" }

$tab = New-Object byte[] 512
$sec = 10 # Vortex duzeni: cekirdek buyuk (sektor 1+), NEXFS super 8 / tablo 9 / veri 10+
$data = New-Object System.Collections.Generic.List[byte]
foreach ($f in $files) {
  $i = $files.IndexOf($f)
  $o = $i * 32
  $nb = [Text.Encoding]::ASCII.GetBytes($f.Name)
  [Array]::Copy($nb, 0, $tab, $o, $nb.Length)
  $tab[$o+20] = [byte]($sec -band 255); $tab[$o+21] = [byte](($sec -shr 8) -band 255)
  $n = $f.Data.Length
  $tab[$o+22] = [byte]($n -band 255); $tab[$o+23] = [byte](($n -shr 8) -band 255)
  $tab[$o+24] = [byte]($f.Entry -band 255); $tab[$o+25] = [byte](($f.Entry -shr 8) -band 255)
  $tab[$o+26] = 1
  $data.AddRange([byte[]]$f.Data)
  $sec += [int][Math]::Ceiling($n / 512.0)
}
$total = $klen + $data.Count
$sb = New-Object Text.StringBuilder
[void]$sb.AppendLine("// otomatik uretildi (pack_fs.ps1) - elle degistirme")
[void]$sb.AppendLine("byte fs_n = $($files.Count);")
[void]$sb.AppendLine("var fs_total = $total;")
[void]$sb.AppendLine("byte fs_tab[512] = " + (($tab | ForEach-Object { "$_" }) -join ", ") + ";")
[void]$sb.AppendLine("byte fs_data[$($data.Count)] = " + (($data.ToArray() | ForEach-Object { "$_" }) -join ", ") + ";")
[IO.File]::WriteAllText($Out, $sb.ToString(), [Text.Encoding]::ASCII)
Write-Host "fs: $($files.Count) dosya, veri $($data.Count) bayt, toplam $total (sektor 10..$($sec-1))"
