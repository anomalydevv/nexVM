// X_BIOS/abi.inc — evrensel BIOS altyapısı: herkes bunu INCLUDE eder.
// Sürücüler (drivers.asm), arayüz (UI.asm), veri (data.asm) ve giriş
// (bios_main.asmb) bu sözleşmeyle konuşur. C# YOK, tamamı guest asmbelly.
//
// ÇAĞRMA KURALI (C ruhu, seviye korunur):
//   CALL ad          ; girerken R1-R4 = argüman, çıkınca R0 = dönüş
//   R0-R7            ; serbest (çağrılan bozabilir, çağıran PUSH ile korur)
//   R8-R13           ; korunur (rutin dokunmaz)
//   R14-R15          ; asmbelly if/while iç scratch'i, elde değer tutulmaz
//
// PAYLAŞILAN HAFIZA (zero-page, düşük RAM çipinde):
//   tab_state        ; u8: 0 = SYSTEMINFO, 1 = BOOT
//   kbd_last         ; u8: son okunan klavye baytı
//   boot_sel         ; u8: BOOT listesinde seçili satır (0..boot_n-1)
//   boot_sel_prev    ; u8: önceki seçim (imleç silme için)
//   boot_n           ; u8: boot edilebilir cihaz sayısı (0..5)
//   boot_d0..d4      ; u8: cihaz kodu (2..5 = floppy slot, 6 = HDD)
//
// PORT TABLOSU (donanım, değişmez):
//   metin: 0x19 COL 0x1A ROW (RW) | 0x1B CHAR (WO, 10 = yeni satır)
//          0x1C ATTR (RW, 0-15) | 0x1D CMD (WO: 1 = temizle, 2 = VRAM'a bas)
//   bilgi: 0x20 RAMKB | 0x21/0x22 VRAMKB lo/hi | 0x23 VRAMPCT
//          0x24 CPUMODEL | 0x25/0x26 HZKHZ lo/hi
//   klavye: 0x30 DATA (RO, FIFO) | 0x31 STAT (RO: 1 = veri var)
//           tuşlar: '1' (0x31) SYSINFO | '2' (0x32) BOOT
//                   sol ok (0x4B) SYSINFO | sağ ok (0x4D) BOOT
//                   yukarı (0x48) / aşağı (0x50) BOOT seçimi | gir (0x0D) başlat
//   disket: 0x34-0x37 SLOT2-5 DATA (RO, cursor ilerler) | 0x38 STAT (bitmask)
//           0x3A SELSLOT (RW: yazınca seçer + cursoru başa sarar)
//   hdd: 0x3B SEC_LO 0x3C SEC_HI 0x3D OFF_LO 0x3E OFF_HI (RW) | 0x3F DATA (RW)
//        0x38 STAT bit6 = HDD takılı
//   reboot: 0x64 WO (0xFE yazınca makine resetlenir + BIOS açılır)
//   fare: 0x32 DATA | 0x33 STAT
//
// SABİT DİZELER (BIOS anakartı tanır, değişmezler data.asm'de):
//   RAM 65536 BAYT, VRAM 1048576 BAYT, CPU NEX-1 16-BIT
// CANLI DEĞERLER (porttan okunur): VRAMPCT, HZKHZ, KARE, MODEL, KBD

var tab_state = 0;
var kbd_last = 0;
var boot_sel = 0;
var boot_sel_prev = 0;
var boot_n = 0;
var boot_d0 = 0;
var boot_d1 = 0;
var boot_d2 = 0;
var boot_d3 = 0;
var boot_d4 = 0;

// BOOT AKISI (OS bagimsiz, guest cizer):
//   _start -> boot_splash (logo + 3sn sayac) -> DEL (0x53) basilirsa SETUP,
//   yoksa otomatik HDD boot; basarisizsa kirmizi hata + SETUP.
//   Zincir-yukleme hedefi [progLoad, progLoad+len) once sifirlanir, R2-R15
//   sifirlanir (R0=durum, R1=giris korunur), sonra JMPR. Gercek tam sifirlama
//   icin func reboot (OUT 0x64, 0xFE -> host PowerOn) kullanilir.
// TUS EK: DEL (0x53) = SETUP'a gir (splash + hata ekrani).
//
// SERI LOG (host --debug ile konsola basilir, kapaliysa bayt yutulur):
//   0x60 DATA (WO: bayt gonder) | 0x61 STAT (RO: hep 1 = hazir)
//   func ser_putc (R1=bayt) | func ser_puts (R1=NUL dize, LF ekler)
