param([string]$Floppy, [string]$Out)
$d = [IO.File]::ReadAllBytes($Floppy)
$load = [int]$d[512] -bor ([int]$d[513] -shl 8)
$entry = [int]$d[514] -bor ([int]$d[515] -shl 8)
$len = [int]$d[516] -bor ([int]$d[517] -shl 8) -bor ([int]$d[518] -shl 16) -bor ([int]$d[519] -shl 24)
if ($load -ne 0x4000) { throw "kernel load mismatch" }
if ($len -le 0 -or $len -gt 3840) { throw "kernel len range (Vortex cekirdek)" }
$img = $d[532..(532 + $len - 1)]
$csv = ($img | ForEach-Object { "$_" }) -join ", "
$lo = $len -band 255; $hi = ($len -shr 8) -band 255
@"
 // auto-generated (build_vos.bat) - do not edit
byte k_len_lo = $lo;
byte k_len_hi = $hi;
word k_entry = $entry;
byte kimg[$len] = $csv;
"@ | Out-File -LiteralPath $Out -Encoding ascii -NoNewline
Write-Host "kernel.inc: len=$len load=0x4000 entry=0x$($entry.ToString('X4'))"
