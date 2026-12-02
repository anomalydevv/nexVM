// X_BIOS/drivers.asm — donanım sürücüleri (guest asmbelly).
// Kural: girerken R1-R4 argüman, çıkarken R0 dönüş, R0-R7 serbest.

// ---- klavye (SLOT0) ----
func kbd_has:
  IN R0, 0x31
  RET

func kbd_get:
  IN R0, 0x30
  RET

// ---- metin katmanı ----
func txt_clear:
  MOV R0, 1
  OUT 0x1D, R0
  RET

func txt_render:
  MOV R0, 2
  OUT 0x1D, R0
  RET

func txt_goto:
  OUT 0x19, R1
  OUT 0x1A, R2
  RET

func txt_attr:
  OUT 0x1C, R1
  RET

func txt_char:
  OUT 0x1B, R1
  RET

func txt_nl:
  MOV R1, 10
  OUT 0x1B, R1
  RET

// R1 = NUL-bitişik dize adresi (LDX ile bayt bayt okur)
func txt_puts:
  MOV R2, R1
tp_l:
  LDX R0, R2
  CMP R0, 0
  JZ tp_e
  OUT 0x1B, R0
  INC R2
  JMP tp_l
tp_e:
  RET

// ---- ondalık yazı (R1 = u16, bölmesiz; 10000/1000/100/10 çıkarma) ----
func print_u16:
  MOV R0, R1
  MOV R3, 0
  MOV R2, 10000
  CALL pu16_d
  MOV R2, 1000
  CALL pu16_d
  MOV R2, 100
  CALL pu16_d
  MOV R2, 10
  CALL pu16_d
  ADD R0, 48
  OUT 0x1B, R0
  RET

pu16_d:
  MOV R1, 0
pu16_s:
  CMP R0, R2
  JC pu16_w
  SUB R0, R2
  INC R1
  JMP pu16_s
pu16_w:
  CMP R1, 0
  JNZ pu16_p
  CMP R3, 0
  JZ pu16_z
pu16_p:
  MOV R3, 1
  PUSH R0
  MOV R0, R1
  ADD R0, 48
  OUT 0x1B, R0
  POP R0
pu16_z:
  RET

// ---- palet: 16 basamaklı kırmızı rampa (yatay gradyan için) ----
func pal_red:
  PAL 0, 0x0000
  PAL 1, 0x1000
  PAL 2, 0x2000
  PAL 3, 0x3000
  PAL 4, 0x4000
  PAL 5, 0x5000
  PAL 6, 0x6000
  PAL 7, 0x7000
  PAL 8, 0x8800
  PAL 9, 0x9800
  PAL 10, 0xA800
  PAL 11, 0xB800
  PAL 12, 0xC800
  PAL 13, 0xD800
  PAL 14, 0xE800
  PAL 15, 0xF800
  RET

// EGA varsayılan paletini geri yükler (kırmızı rampa sonrası metin/grafik için)
func pal_ega:
  PAL 0, 0x0000
  PAL 1, 0x0015
  PAL 2, 0x0540
  PAL 3, 0x0555
  PAL 4, 0xA800
  PAL 5, 0xA815
  PAL 6, 0xAA80
  PAL 7, 0xAD55
  PAL 8, 0x52AA
  PAL 9, 0x52BF
  PAL 10, 0x57EA
  PAL 11, 0x57FF
  PAL 12, 0xFAAA
  PAL 13, 0xFABF
  PAL 14, 0xFFEA
  PAL 15, 0xFFFF
  RET

// ---- sistem bilgisi (RO portlar) ----
func sys_ramkb:
  IN R0, 0x20
  RET

func sys_vrampct:
  IN R0, 0x23
  RET

func sys_hz:
  IN R0, 0x25
  IN R1, 0x26
  RET

func sys_model:
  IN R0, 0x24
  RET

func sys_frame:
  IN R0, 0x00
  RET

// ---- disket sürücü (SLOT2-5, cursor semantikli) ----
// R5 = slot (2..5) -> R0 = byte (yalnız R0 bozulur)
func slot_read:
  CMP R5, 2
  JNZ sr_3
  IN R0, 0x34
  RET
sr_3:
  CMP R5, 3
  JNZ sr_4
  IN R0, 0x35
  RET
sr_4:
  CMP R5, 4
  JNZ sr_5
  IN R0, 0x36
  RET
sr_5:
  IN R0, 0x37
  RET

// R5 = slot -> cursor başa sarılır
func slot_rewind:
  MOV R0, R5
  OUT 0x3A, R0
  RET

// floppy chain-boot: R5 = slot -> R0=1 + R1=entry (ok) / R0=0 (bozuk)
// Başlığı doğrular (NXF1), progLoad/progEntry/progLen okur, imajı RAM'e serer.
func floppy_boot:
  CALL slot_rewind
  CALL slot_read
  CMP R0, 78
  JNZ fb_fail
  CALL slot_read
  CMP R0, 88
  JNZ fb_fail
  CALL slot_read
  CMP R0, 70
  JNZ fb_fail
  CALL slot_read
  CMP R0, 49
  JNZ fb_fail
  MOV R6, 508
fb_sk:
  CMP R6, 0
  JZ fb_hd
  CALL slot_read
  DEC R6
  JMP fb_sk
fb_hd:
  CALL slot_read
  MOV R6, R0
  CALL slot_read
  MOV R2, R0
  SHL R2, 8
  ADD R6, R2
  CALL slot_read
  MOV R3, R0
  CALL slot_read
  MOV R2, R0
  SHL R2, 8
  ADD R3, R2
  CALL slot_read
  MOV R7, R0
  CALL slot_read
  MOV R2, R0
  SHL R2, 8
  ADD R7, R2
  CALL slot_read
  CMP R0, 0
  JNZ fb_fail
  CALL slot_read
  CMP R0, 0
  JNZ fb_fail
  MOV R2, 12
fb_sk2:
  CMP R2, 0
  JZ fb_cp
  CALL slot_read
  DEC R2
  JMP fb_sk2
fb_cp:
  CMP R7, 0
  JZ fb_fail
  MOV R2, __asmb_end
  CMP R6, R2
  JC fb_fail
  MOV R2, R6
  ADD R2, R7
  JC fb_fail
  CMP R2, 0xFE00
  JNC fb_fail
  MOV R0, 0
  MOV R4, R6
  ADD R4, R7
fb_wipe:
  CMP R4, R6
  JZ fb_go
  DEC R4
  STX R4, R0
  JMP fb_wipe
fb_go:
fb_lp:
  CMP R7, 0
  JZ fb_ok
  CALL slot_read
  STX R6, R0
  INC R6
  DEC R7
  JMP fb_lp
fb_ok:
  MOV R1, R3
  MOV R0, 1
  RET
fb_fail:
  MOV R0, 0
  RET

// floppy boot edilebilir mi? R5 = slot -> R0 = 1 (NXF1 var) / 0
func floppy_bootable:
  CALL slot_rewind
  CALL slot_read
  CMP R0, 78
  JNZ fbb_no
  CALL slot_read
  CMP R0, 88
  JNZ fbb_no
  CALL slot_read
  CMP R0, 70
  JNZ fbb_no
  CALL slot_read
  CMP R0, 49
  JNZ fbb_no
  MOV R0, 1
  RET
fbb_no:
  MOV R0, 0
  RET

// ---- HDD (0x3B-0x3F, R1 = sektor 0..16383, R2 = offset 0..511) ----
// hdd_seek: R1/R2 konumlar, yalniz R0 bozar
func hdd_seek:
  MOV R0, R1
  AND R0, 255
  OUT 0x3B, R0
  MOV R0, R1
  SHR R0, 8
  OUT 0x3C, R0
  MOV R0, R2
  AND R0, 255
  OUT 0x3D, R0
  MOV R0, R2
  SHR R0, 8
  OUT 0x3E, R0
  RET

func hdd_read:
  IN R0, 0x3F
  RET

func hdd_present:
  IN R0, 0x38
  TEST R0, 64
  JZ hp_no
  MOV R0, 1
  RET
hp_no:
  MOV R0, 0
  RET

// HDD boot edilebilir mi? (NXHD + 0x55AA) -> R0 = 1/0
func hdd_bootable:
  CALL hdd_present
  CMP R0, 0
  JZ hb_no
  MOV R1, 0
  MOV R2, 0
  CALL hdd_seek
  CALL hdd_read
  CMP R0, 78
  JNZ hb_no
  CALL hdd_read
  CMP R0, 88
  JNZ hb_no
  CALL hdd_read
  CMP R0, 72
  JNZ hb_no
  CALL hdd_read
  CMP R0, 68
  JNZ hb_no
  MOV R1, 0
  MOV R2, 510
  CALL hdd_seek
  CALL hdd_read
  CMP R0, 85
  JNZ hb_no
  CALL hdd_read
  CMP R0, 170
  JNZ hb_no
  MOV R0, 1
  RET
hb_no:
  MOV R0, 0
  RET

// HDD etiketini yazar (11 harf, bayt 8..18)
func hdd_describe:
  MOV R1, 0
  MOV R2, 8
  CALL hdd_seek
  MOV R6, 11
hd_l:
  CMP R6, 0
  JZ hd_e
  CALL hdd_read
  OUT 0x1B, R0
  DEC R6
  JMP hd_l
hd_e:
  RET

// HDD chain-boot (floppy duzeniyle ayni: bayt 512..531 baslik, 532.. imaj)
func hdd_boot:
  MOV R1, 0
  MOV R2, 0
  CALL hdd_seek
  CALL hdd_read
  CMP R0, 78
  JNZ hb_f
  CALL hdd_read
  CMP R0, 88
  JNZ hb_f
  CALL hdd_read
  CMP R0, 72
  JNZ hb_f
  CALL hdd_read
  CMP R0, 68
  JNZ hb_f
  MOV R6, 508
hb_sk:
  CMP R6, 0
  JZ hb_hd
  CALL hdd_read
  DEC R6
  JMP hb_sk
hb_hd:
  CALL hdd_read
  MOV R6, R0
  CALL hdd_read
  MOV R2, R0
  SHL R2, 8
  ADD R6, R2
  CALL hdd_read
  MOV R3, R0
  CALL hdd_read
  MOV R2, R0
  SHL R2, 8
  ADD R3, R2
  CALL hdd_read
  MOV R7, R0
  CALL hdd_read
  MOV R2, R0
  SHL R2, 8
  ADD R7, R2
  CALL hdd_read
  CMP R0, 0
  JNZ hb_f
  CALL hdd_read
  CMP R0, 0
  JNZ hb_f
  MOV R2, 12
hb_sk2:
  CMP R2, 0
  JZ hb_cp
  CALL hdd_read
  DEC R2
  JMP hb_sk2
hb_cp:
  CMP R7, 0
  JZ hb_f
  MOV R2, __asmb_end
  CMP R6, R2
  JC hb_f
  MOV R2, R6
  ADD R2, R7
  JC hb_f
  CMP R2, 0xFE00
  JNC hb_f
  MOV R0, 0
  MOV R4, R6
  ADD R4, R7
hb_wipe:
  CMP R4, R6
  JZ hb_go
  DEC R4
  STX R4, R0
  JMP hb_wipe
hb_go:
hb_lp:
  CMP R7, 0
  JZ hb_ok
  CALL hdd_read
  STX R6, R0
  INC R6
  DEC R7
  JMP hb_lp
hb_ok:
  MOV R1, R3
  MOV R0, 1
  RET
hb_f:
  MOV R0, 0
  RET

// ---- grafik ilkelleri (R1=x R2=y; yalnız R0 bozulur) ----
func plot_xy:
  MOV R0, R1
  AND R0, 255
  OUT 0x12, R0
  MOV R0, R1
  SHR R0, 8
  OUT 0x13, R0
  MOV R0, R2
  AND R0, 255
  OUT 0x14, R0
  MOV R0, R2
  SHR R0, 8
  OUT 0x15, R0
  RET

// yatay çizgi: R1=x R2=y R3=w (R5 serbest sayılır)
func hline:
  MOV R5, R1
  ADD R5, R3
hl_l:
  CMP R1, R5
  JNC hl_e
  CALL plot_xy
  INC R1
  JMP hl_l
hl_e:
  RET

// dikey çizgi: R1=x R2=y R3=h
func vline:
  MOV R5, R2
  ADD R5, R3
vl_l:
  CMP R2, R5
  JNC vl_e
  CALL plot_xy
  INC R2
  JMP vl_l
vl_e:
  RET

// Gercek reboot: 0x64'e 0xFE -> host PowerOn yapar (RAM + yazmaclar
// sifirlanir, BIOS ROM'dan golgelenir, HDD'ye dokunulmaz). Donus yok;
// host dinlemezse HLT'de kalir.
func reboot:
  MOV R15, 0xFE
  OUT 0x64, R15
  HLT
  RET

// Seri log (host --debug ile konsola basar, kapaliysa bayt yutulur).
// 0x60 DATA (WO), 0x61 STAT (RO=1). R1=bayt gonderir.
func ser_putc:
  OUT 0x60, R1
  RET

// R1=NUL-bitisik dize adresi; satir sonuna LF ekler. Bozar: R0, R2.
func ser_puts:
  MOV R2, R1
ser_l:
  LDX R0, R2
  CMP R0, 0
  JZ ser_e
  OUT 0x60, R0
  INC R2
  JMP ser_l
ser_e:
  MOV R0, 10
  OUT 0x60, R0
  RET
