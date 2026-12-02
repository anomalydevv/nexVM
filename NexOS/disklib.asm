// NexOS/disklib.asm — disk G/Ç (guest asmbelly, BIOS'suz; kurulum medyası için).
// HDD portları: 0x3B SEC_LO 0x3C SEC_HI 0x3D OFF_LO 0x3E OFF_HI | 0x3F DATA (RW, otomatik ilerler)
// Slotlar: 0x34-0x37 DATA (RO) | 0x38 STAT | 0x3A SELSLOT (WO: seç+başa sar)

// ---- HDD ----
func d_hdd_seek:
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

func d_hdd_read:
  IN R0, 0x3F
  RET

// R5 = bayt -> HDD'ye yazar (imleç ilerler)
func d_hdd_write:
  OUT 0x3F, R5
  RET

func d_hdd_present:
  IN R0, 0x38
  TEST R0, 64
  JZ dhp_no
  MOV R0, 1
  RET
dhp_no:
  MOV R0, 0
  RET

// HDD etiketini yazar (11 harf, bayt 8..18)
func d_hdd_label:
  MOV R1, 0
  MOV R2, 8
  CALL d_hdd_seek
  MOV R6, 11
dhl_l:
  CMP R6, 0
  JZ dhl_e
  CALL d_hdd_read
  OUT 0x1B, R0
  DEC R6
  JMP dhl_l
dhl_e:
  RET

// HDD sektör 0'ı formatlar: NXHD + NEXOS etiketi + 0x55AA
func d_hdd_format:
  MOV R1, 0
  MOV R2, 0
  CALL d_hdd_seek
  MOV R5, 78
  CALL d_hdd_write
  MOV R5, 88
  CALL d_hdd_write
  MOV R5, 72
  CALL d_hdd_write
  MOV R5, 68
  CALL d_hdd_write
  MOV R5, 0
  CALL d_hdd_write
  MOV R5, 64
  CALL d_hdd_write
  MOV R5, 0
  CALL d_hdd_write
  CALL d_hdd_write
  MOV R5, 78
  CALL d_hdd_write
  MOV R5, 69
  CALL d_hdd_write
  MOV R5, 88
  CALL d_hdd_write
  MOV R5, 79
  CALL d_hdd_write
  MOV R5, 83
  CALL d_hdd_write
  MOV R5, 32
  CALL d_hdd_write
  CALL d_hdd_write
  CALL d_hdd_write
  CALL d_hdd_write
  CALL d_hdd_write
  CALL d_hdd_write
  MOV R7, 491
dhf_z:
  CMP R7, 0
  JZ dhf_e
  MOV R5, 0
  CALL d_hdd_write
  DEC R7
  JMP dhf_z
dhf_e:
  MOV R5, 85
  CALL d_hdd_write
  MOV R5, 170
  CALL d_hdd_write
  RET

// Birim başlığı @ bayt 512: R3=yükleme R4=giriş R6=uzunluk
func d_hdd_write_hdr:
  MOV R1, 1
  MOV R2, 0
  CALL d_hdd_seek
  MOV R0, R3
  AND R0, 255
  MOV R5, R0
  CALL d_hdd_write
  MOV R0, R3
  SHR R0, 8
  MOV R5, R0
  CALL d_hdd_write
  MOV R0, R4
  AND R0, 255
  MOV R5, R0
  CALL d_hdd_write
  MOV R0, R4
  SHR R0, 8
  MOV R5, R0
  CALL d_hdd_write
  MOV R0, R6
  AND R0, 255
  MOV R5, R0
  CALL d_hdd_write
  MOV R0, R6
  SHR R0, 8
  MOV R5, R0
  CALL d_hdd_write
  MOV R7, 14
dhh_z:
  CMP R7, 0
  JZ dhh_e
  MOV R5, 0
  CALL d_hdd_write
  DEC R7
  JMP dhh_z
dhh_e:
  RET

// R1=sektör R2=ofset R4=kaynak R6=uzunluk -> HDD'ye yazar
func d_hdd_write_img:
  CALL d_hdd_seek
  MOV R7, 0
dwi_l:
  CMP R7, R6
  JNC dwi_e
  LDX R0, R4
  MOV R5, R0
  CALL d_hdd_write
  INC R4
  INC R7
  JMP dwi_l
dwi_e:
  RET

// R1=sektör R2=ofset R4=kaynak R6=uzunluk -> geri okuyup karşılaştırır, R0=1/0
func d_hdd_verify:
  CALL d_hdd_seek
  MOV R7, 0
dhv_l:
  CMP R7, R6
  JNC dhv_ok
  LDX R0, R4
  PUSH R0
  CALL d_hdd_read
  POP R1
  CMP R0, R1
  JNZ dhv_no
  INC R4
  INC R7
  JMP dhv_l
dhv_ok:
  MOV R0, 1
  RET
dhv_no:
  MOV R0, 0
  RET

// HDD chain-boot: başlığı okur, imajı RAM'e serer -> R0=1 R1=giriş / R0=0
func d_hdd_load:
  MOV R1, 0
  MOV R2, 0
  CALL d_hdd_seek
  CALL d_hdd_read
  CMP R0, 78
  JNZ dhl_f
  CALL d_hdd_read
  CMP R0, 88
  JNZ dhl_f
  CALL d_hdd_read
  CMP R0, 72
  JNZ dhl_f
  CALL d_hdd_read
  CMP R0, 68
  JNZ dhl_f
  MOV R6, 508
dhl_sk:
  CMP R6, 0
  JZ dhl_hd
  CALL d_hdd_read
  DEC R6
  JMP dhl_sk
dhl_hd:
  CALL d_hdd_read
  MOV R6, R0
  CALL d_hdd_read
  MOV R2, R0
  SHL R2, 8
  ADD R6, R2
  CALL d_hdd_read
  MOV R3, R0
  CALL d_hdd_read
  MOV R2, R0
  SHL R2, 8
  ADD R3, R2
  CALL d_hdd_read
  MOV R7, R0
  CALL d_hdd_read
  MOV R2, R0
  SHL R2, 8
  ADD R7, R2
  CALL d_hdd_read
  CMP R0, 0
  JNZ dhl_f
  CALL d_hdd_read
  CMP R0, 0
  JNZ dhl_f
  MOV R2, 12
dhl_s2:
  CMP R2, 0
  JZ dhl_cp
  CALL d_hdd_read
  DEC R2
  JMP dhl_s2
dhl_cp:
  CMP R7, 0
  JZ dhl_f
dhl_lp:
  CMP R7, 0
  JZ dhl_ok
  CALL d_hdd_read
  STX R6, R0
  INC R6
  DEC R7
  JMP dhl_lp
dhl_ok:
  MOV R1, R3
  MOV R0, 1
  RET
dhl_f:
  MOV R0, 0
  RET

// ---- floppy slotları ----
// R5 = slot (2..5) -> R0 = bayt
func d_slot_read:
  CMP R5, 2
  JNZ dsr_3
  IN R0, 0x34
  RET
dsr_3:
  CMP R5, 3
  JNZ dsr_4
  IN R0, 0x35
  RET
dsr_4:
  CMP R5, 4
  JNZ dsr_5
  IN R0, 0x36
  RET
dsr_5:
  IN R0, 0x37
  RET

func d_slot_rewind:
  MOV R0, R5
  OUT 0x3A, R0
  RET

// R5 = slot -> R0 = 1 takılı / 0 boş
func d_slot_present:
  IN R0, 0x38
  CMP R5, 2
  JNZ dsp_3
  TEST R0, 4
  JNZ dsp_y
  MOV R0, 0
  RET
dsp_3:
  CMP R5, 3
  JNZ dsp_4
  TEST R0, 8
  JNZ dsp_y
  MOV R0, 0
  RET
dsp_4:
  CMP R5, 4
  JNZ dsp_5
  TEST R0, 16
  JNZ dsp_y
  MOV R0, 0
  RET
dsp_5:
  TEST R0, 32
  JNZ dsp_y
  MOV R0, 0
  RET
dsp_y:
  MOV R0, 1
  RET

// R5 = slot -> etiket yazar (NXF1 yoksa BOS)
func d_slot_label:
  CALL d_slot_rewind
  CALL d_slot_read
  CMP R0, 78
  JNZ dsl_no
  CALL d_slot_read
  CMP R0, 88
  JNZ dsl_no
  CALL d_slot_read
  CMP R0, 70
  JNZ dsl_no
  CALL d_slot_read
  CMP R0, 49
  JNZ dsl_no
  CALL d_slot_read
  CALL d_slot_read
  CALL d_slot_read
  CALL d_slot_read
  MOV R6, 11
dsl_l:
  CMP R6, 0
  JZ dsl_e
  CALL d_slot_read
  OUT 0x1B, R0
  DEC R6
  JMP dsl_l
dsl_e:
  RET
dsl_no:
  MOV R1, t_bos
  CALL ui_puts
  RET
