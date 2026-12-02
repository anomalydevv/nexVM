# auth/auth.ps1 — sifreli GitHub kasasi. Bu dosyada sifre YOKTUR (plaintext yok).
# Guvenlik modeli:
#   verifier.txt : salt:SHA256(salt+sifre)   -> botlar sifreyi buradan cikaramaz
#   github.dat   : salt:iv:sifreliToken       -> AES-256-CBC, anahtar=SHA256(sifre+salt)
# Token diske acik yazilmaz, ekrana basilmez; yalnizca islem icinde pipe ile kullanilir.
# Kullanim: coz.bat (kurulum/kilit-acma) | sil.bat (temizleme)
param([string]$Mode = "auto")
$ErrorActionPreference = "Stop"
$VerifierFile = Join-Path $PSScriptRoot "verifier.txt"
$DataFile = Join-Path $PSScriptRoot "github.dat"
$RepoRoot = Split-Path $PSScriptRoot -Parent

function H256([string]$s) {
  $b = [System.Text.Encoding]::UTF8.GetBytes($s)
  $h = [System.Security.Cryptography.SHA256]::Create().ComputeHash($b)
  return -join ($h | ForEach-Object { $_.ToString("x2") })
}
function Read-Plain([string]$prompt) {
  $ss = Read-Host -AsSecureString $prompt
  $bstr = [System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($ss)
  try { return [System.Runtime.InteropServices.Marshal]::PtrToStringAuto($bstr) }
  finally { [System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
}
function New-SaltB64 {
  $r = New-Object byte[] 16
  [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($r)
  return [System.Convert]::ToBase64String($r)
}
function Key-Bytes([string]$pw, [string]$salt) {
  return [System.Security.Cryptography.SHA256]::Create().ComputeHash(
    [System.Text.Encoding]::UTF8.GetBytes($pw + $salt))
}

if ($Mode -eq "auto") {
  if (Test-Path $VerifierFile) { $Mode = "unlock" } else { $Mode = "setup" }
}

if ($Mode -eq "setup") {
  if (Test-Path $VerifierFile) { Write-Host "Zaten kurulu. Degistirmek icin once sil.bat."; exit 1 }
  Write-Host "== Ilk kurulum (bu bilgisayarda bir kez) =="
  Write-Host "Tokeni ezberlemen/bir yere yazman GEREKMEZ: simdi bir kez yapistir, kasa saklar."
  Write-Host "Token sayfasi aciliyor (Generate new token (classic), repo yetkili)..."
  try { Start-Process "https://github.com/settings/tokens/new?scopes=repo&description=nexvm-okul" } catch {}
  $p1 = Read-Plain "Yeni sifre"
  $p2 = Read-Plain "Yeni sifre (tekrar)"
  if ($p1 -cne $p2) { Write-Host "Eslesmedi."; exit 1 }
  if ($p1.Length -lt 8) { Write-Host "En az 8 karakter."; exit 1 }
  $t1 = Read-Plain "GitHub token (ghp_...)"
  $t2 = Read-Plain "GitHub token (tekrar)"
  if ($t1 -cne $t2) { Write-Host "Eslesmedi."; exit 1 }
  if ([string]::IsNullOrWhiteSpace($t1)) { Write-Host "Bos token olmaz."; exit 1 }
  $salt = New-SaltB64
  Set-Content -Path $VerifierFile -Value ($salt + ":" + (H256($salt + $p1))) -Encoding Ascii -NoNewline
  $key = Key-Bytes $p1 $salt
  $aes = [System.Security.Cryptography.Aes]::Create()
  $aes.Key = $key; $aes.Mode = "CBC"; $aes.Padding = "PKCS7"; $aes.GenerateIV()
  $pt = [System.Text.Encoding]::UTF8.GetBytes($t1)
  $ct = $aes.CreateEncryptor().TransformFinalBlock($pt, 0, $pt.Length)
  Set-Content -Path $DataFile -Value ($salt + ":" + [System.Convert]::ToBase64String($aes.IV) + ":" + [System.Convert]::ToBase64String($ct)) -Encoding Ascii -NoNewline
  $aes.Dispose()
  $p1 = $null; $p2 = $null; $t1 = $null; $t2 = $null; $key = $null; $pt = $null
  [System.GC]::Collect()
  Write-Host "Kuruldu. Sifre dosyada YOK, sadece ozet + sifreli token var. Commit edip okula tasiyabilirsiniz."
  exit 0
}

if ($Mode -eq "clear") {
  Remove-Item $DataFile -ErrorAction SilentlyContinue
  Remove-Item $VerifierFile -ErrorAction SilentlyContinue
  try { gh auth logout -h github.com 2>$null } catch {}
  try { "url=https://github.com" | git credential reject 2>$null } catch {}
  Write-Host "Temizlendi: sifreli dosyalar silindi, gh/git kalintisi birakilmadi."
  exit 0
}

# ---- unlock ----
if (-not (Test-Path $VerifierFile)) { Write-Host "Kurulum yok. Once coz.bat ile kurun."; exit 1 }
if (-not (Test-Path $DataFile)) { Write-Host "Token dosyasi yok."; exit 1 }
$vf = ((Get-Content $VerifierFile -Raw).Trim()).Split(":")
$salt = $vf[0]; $vh = $vf[1]
$pw = $null
for ($i = 1; $i -le 3; $i++) {
  $pw = Read-Plain "Sifre"
  if ((H256($salt + $pw)) -cne $vh) {
    Write-Host ("Hatali sifre (" + $i + "/3).")
    $pw = $null
    if ($i -ge 3) { exit 1 }
  } else { break }
}
$df = ((Get-Content $DataFile -Raw).Trim()).Split(":")
$iv = [System.Convert]::FromBase64String($df[1])
$ct = [System.Convert]::FromBase64String($df[2])
$key = Key-Bytes $pw $salt
$pw = $null
$aes = [System.Security.Cryptography.Aes]::Create()
$aes.Key = $key; $aes.IV = $iv; $aes.Mode = "CBC"; $aes.Padding = "PKCS7"
$token = [System.Text.Encoding]::UTF8.GetString($aes.CreateDecryptor().TransformFinalBlock($ct, 0, $ct.Length))
$aes.Dispose(); $key = $null; $ct = $null
Write-Host "Kilit acildi."

while ($true) {
  Write-Host ""
  Write-Host "[1] Baglantiyi test et (kullanici adi goster)"
  Write-Host "[2] gh girisi yap (gh kuruluysa)"
  Write-Host "[3] git push (yalnizca bu komut icin token kullanilir)"
  Write-Host "[0] Cikis"
  $c = (Read-Host "Secim").Trim()
  if ($c -eq "1") {
    try {
      $u = Invoke-RestMethod -Headers @{ Authorization = "Bearer $token"; "User-Agent" = "nexvm-coz" } https://api.github.com/user
      Write-Host ("OK, giris: " + $u.login)
    } catch { Write-Host "API hatasi: token gecersiz ya da ag yok." }
  } elseif ($c -eq "2") {
    if (Get-Command gh -ErrorAction SilentlyContinue) {
      $token | gh auth login --with-token
      Write-Host "gh girisi tamam."
    } else { Write-Host "gh kurulu degil (https://cli.github.com)." }
  } elseif ($c -eq "3") {
    Push-Location $RepoRoot
    try {
      # once yetki denetimi: barbosa token uretmek gerekir
      $ru = (git config --get remote.origin.url)
      if ([string]::IsNullOrWhiteSpace($ru)) {
        Write-Host "Bu klasorde git reposu / origin remote yok (git config bos dondu)."
        Write-Host "Once: git init + git remote add origin <adres> (ya da ev PC'deki repoyu klonla)."
        continue
      }
      $ru = $ru.Trim()
      $m = [regex]::Match($ru, "github\.com[:/]([^/]+)/([^/\.]+)")
      if ($m.Success) {
        try {
          $ri = Invoke-RestMethod -Headers @{ Authorization = "Bearer $token"; "User-Agent" = "nexvm-coz" } ("https://api.github.com/repos/" + $m.Groups[1].Value + "/" + $m.Groups[2].Value)
          if (-not $ri.permissions.push) { throw "push yok" }
        } catch {
          Write-Host "Bu token repoya push edemiyor (repo yetkisi eksik)."
          Write-Host "Token sayfasi aciliyor: repo isaretli YENI token uret, sonra sil.bat + coz.bat ile kurulumu yenile."
          try { Start-Process "https://github.com/settings/tokens/new?scopes=repo&description=nexvm-okul" } catch {}
          continue
        }
      }
      $pair = "x-access-token:" + $token
      $b64 = [System.Convert]::ToBase64String([System.Text.Encoding]::UTF8.GetBytes($pair))
      $pair = $null
      git -c http.extraHeader="AUTHORIZATION: Basic $b64" push --set-upstream origin HEAD
      $b64 = $null
    } finally { Pop-Location }
  } elseif ($c -eq "0") { break }
}
$token = $null
[System.GC]::Collect()
Write-Host "Kapatildi (token bellekten silindi)."
