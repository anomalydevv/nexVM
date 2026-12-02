// NexOS/fslib.asm — NexFS okuma (guest asmbelly, bağımsız, UI bağımsız).
// Düzen: sektör 4 süperblok ("NEXFS1"), sektör 5 tablo (16x32B:
// ad[20] NUL-dolgulu + start u16 + boy u16 + entry u16 + bayrak + dolgu).
// Tablo RAM 0x9000'e okunur. R0-R7 serbest (çağıran korur).

func fs_seek:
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

func fs_read:
  IN R0, 0x3F
  RET

// R1=ad (NUL-bitişik) -> R0=1 + R1=start R2=boy R3=giriş / R0=0
func fs_find:
  PUSH R1
  MOV R1, 5
  MOV R2, 0
  CALL fs_seek
  MOV R2, 0x9000
  MOV R7, 512
fsf_rd:
  CMP R7, 0
  JZ fsf_scan
  CALL fs_read
  STX R2, R0
  INC R2
  DEC R7
  JMP fsf_rd
fsf_scan:
  POP R1
  MOV R7, 0
fsf_e:
  CMP R7, 16
  JNC fsf_no
  MOV R4, 0x9000
  MOV R0, R7
  MUL R0, 32
  ADD R4, R0
  MOV R5, R1
  MOV R6, 0
fsf_c:
  CMP R6, 20
  JNC fsf_yes
  LDX R0, R5
  CMP R0, 0
  JNZ fsf_nz
  LDX R0, R4
  CMP R0, 0
  JNZ fsf_next
  JMP fsf_yes
fsf_nz:
  LDX R0, R4
  PUSH R0
  LDX R0, R5
  POP R2
  CMP R0, R2
  JNZ fsf_next
  INC R4
  INC R5
  INC R6
  JMP fsf_c
fsf_next:
  INC R7
  JMP fsf_e
fsf_yes:
  MOV R0, R7
  MUL R0, 32
  ADD R0, 0x9000
  ADD R0, 20
  LDX R1, R0
  INC R0
  LDX R2, R0
  SHL R2, 8
  ADD R1, R2
  INC R0
  LDX R2, R0
  INC R0
  LDX R3, R0
  SHL R3, 8
  ADD R2, R3
  INC R0
  LDX R3, R0
  INC R0
  LDX R4, R0
  SHL R4, 8
  ADD R3, R4
  MOV R0, 1
  RET
fsf_no:
  MOV R0, 0
  RET

// R1=sektör R6=boy R4=hedef -> imajı RAM'e serer
func fs_load:
  PUSH R6
  PUSH R4
  MOV R2, 0
  CALL fs_seek
  POP R4
  POP R6
fsf_lp:
  CMP R6, 0
  JZ fsf_e2
  CALL fs_read
  STX R4, R0
  INC R4
  DEC R6
  JMP fsf_lp
fsf_e2:
  RET
