$d = [IO.File]::ReadAllBytes("C:\Users\ogrenci\Sandbox\nexVM-main\nexVM-main\Slots\HDD0.hdd")
function U16([int]$o) { return [int]$d[$o] -bor ([int]$d[$o+1] -shl 8) }
Write-Output ("sihir=" + [Text.Encoding]::ASCII.GetString($d[0..3]) + " imza=" + ("{0:X2} {1:X2}" -f $d[510],$d[511]))
$ln = (U16 516) + ([int]$d[518] -shl 16)
Write-Output ("hdr load=0x{0:X4} entry=0x{1:X4} len={2}" -f (U16 512), (U16 514), $ln)
$tb = 5 * 512
for ($i = 0; $i -lt 16; $i++) {
  $o = $tb + $i * 32
  $nm = [Text.Encoding]::ASCII.GetString($d[$o..($o+19)]).Trim([char]0)
  if ($nm -eq "") { continue }
  $sec = [int]$d[$o+20] -bor ([int]$d[$o+21] -shl 8)
  $len = [int]$d[$o+22] -bor ([int]$d[$o+23] -shl 8)
  $ent = [int]$d[$o+24] -bor ([int]$d[$o+25] -shl 8)
  Write-Output ("dosya[{0}] '{1}' sec={2} len={3} entry=0x{4:X4}" -f $i, $nm, $sec, $len, $ent)
}
