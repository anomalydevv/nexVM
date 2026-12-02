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
//   boot_sel         ; u8: BOOT sekmesinde seçili satır (0..3 = SLOT2..5)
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
//   fare: 0x32 DATA | 0x33 STAT
//
// SABİT DİZELER (BIOS anakartı tanır, değişmezler data.asm'de):
//   RAM 65536 BAYT, VRAM 1048576 BAYT, CPU NEX-1 16-BIT
// CANLI DEĞERLER (porttan okunur): VRAMPCT, HZKHZ, KARE, MODEL, KBD

var tab_state = 0;
var kbd_last = 0;
var boot_sel = 0;
