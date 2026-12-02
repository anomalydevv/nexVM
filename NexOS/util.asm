// NexOS/util.asm — güvenli yardımcılar (sınır-kontrollü, yazmaç-dostu).
// Sözleşme: R0 durum (1=ok, 0=hata); listelenen dışında yazmaç bozulmaz
// (içeride PUSH/POP ile korunur). Tablo boyutu: 16 girdi x 32 bayt,
// girdi: ad[20] + start u16 + boy u16 + entry u16 + bayrak.
//
// Ofset-kayma sınıfı hatalara karşı: her tablo erişimi önce aralık
// doğrular (girdi 0..15, adres 0x9000..0x91FF, alan 20/22/24).

// R7 = girdi no -> R4 = girdi adresi (0x9000+R7*32). R0 durum.
// Bozar: R0, R4. Korur: R1-R3, R5-R7.
func u_entry_addr:
  CMP R7, 16
  JNC uea_no
  MOV R4, R7
  MUL R4, 32
  ADD R4, 0x9000
  MOV R0, 1
  RET
uea_no:
  MOV R0, 0
  RET

// R4 = girdi adresi + R5 = alan (20=start, 22=boy, 24=giriş)
//   -> R1 = u16 değer. R0 durum. Bozar: R0, R1. Korur: R2-R7.
func u_entry_u16:
  PUSH R2
  PUSH R4
  CMP R4, 0x9000
  JC ueu_no
  CMP R4, 0x9200
  JNC ueu_no
  CMP R5, 20
  JZ ueu_ok
  CMP R5, 22
  JZ ueu_ok
  CMP R5, 24
  JNZ ueu_no
ueu_ok:
  MOV R0, R4
  ADD R0, R5
  LDX R1, R0
  INC R0
  LDX R2, R0
  SHL R2, 8
  ADD R1, R2
  MOV R0, 1
  POP R4
  POP R2
  RET
ueu_no:
  MOV R0, 0
  MOV R1, 0
  POP R4
  POP R2
  RET


