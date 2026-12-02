// NexOS/gfxlib.asm — piksel metin kitaplığı (guest asmbelly, bağımsız).
// Font RAM 0x6000'dedir (çekirdek diskten yükler, TTY hazır bulur).
// R1=sütun R2=satır, imleç g_cx/g_cy'de tutulur.
// g_putc R2/R3'ü korur; diğer rutinler R0-R7'yi bozabilir (çağıran korur).

var g_cx = 0;
var g_cy = 0;

// R1=sütun R2=satır
func g_goto:
  STORE [g_cx], R1
  STORE [g_cy], R2
  RET

func g_home:
  MOV R0, 0
  STORE [g_cx], R0
  STORE [g_cy], R0
  RET

func g_clear:
  CLS 0x0000
  SETC 15
  CALL g_home
  RET

// R1 = NUL-bitişik dize adresi
func g_puts:
  MOV R2, R1
g_pl:
  LDX R0, R2
  CMP R0, 0
  JZ g_pe
  CALL g_putc
  INC R2
  JMP g_pl
g_pe:
  RET

// R0 = karakter -> 8x8 glifi pikselle çizer, imleci ilerletir (R2/R3 korunur)
func g_putc:
  PUSH R2
  PUSH R3
  CMP R0, 32
  JC gpc_q
  CMP R0, 96
  JNC gpc_q
  JMP gpc_go
gpc_q:
  MOV R0, 63
gpc_go:
  SUB R0, 32
  MUL R0, 8
  ADD R0, 0x6000
  MOV R7, R0
  LOAD R0, [g_cx]
  MUL R0, 8
  MOV R5, R0
  LOAD R0, [g_cy]
  MUL R0, 8
  MOV R6, R0
  MOV R3, 0
gpc_y:
  CMP R3, 8
  JNC gpc_e
  LDX R0, R7
  MOV R4, 0
gpc_x:
  CMP R4, 8
  JNC gpc_nx
  TEST R0, 128
  JZ gpc_sk
  MOV R1, R5
  ADD R1, R4
  MOV R2, R6
  ADD R2, R3
  PLOT R1, R2
gpc_sk:
  SHL R0, 1
  INC R4
  JMP gpc_x
gpc_nx:
  INC R7
  INC R3
  JMP gpc_y
gpc_e:
  LOAD R0, [g_cx]
  INC R0
  CMP R0, 75
  JC gpc_cx
  MOV R0, 0
  STORE [g_cx], R0
  LOAD R0, [g_cy]
  INC R0
  CMP R0, 49
  JC gpc_cy
  MOV R0, 0
gpc_cy:
  STORE [g_cy], R0
  POP R3
  POP R2
  RET
gpc_cx:
  STORE [g_cx], R0
  POP R3
  POP R2
  RET

// imleçteki hücreyi siyaha boyar (backspace için)
func g_wipe_cell:
  LOAD R0, [g_cx]
  MUL R0, 8
  MOV R5, R0
  LOAD R0, [g_cy]
  MUL R0, 8
  MOV R6, R0
  SETC 0
  MOV R3, 0
gwc_y:
  CMP R3, 8
  JNC gwc_e
  MOV R4, 0
gwc_x:
  CMP R4, 8
  JNC gwc_nx
  MOV R1, R5
  ADD R1, R4
  MOV R2, R6
  ADD R2, R3
  PLOT R1, R2
  INC R4
  JMP gwc_x
gwc_nx:
  INC R3
  JMP gwc_y
gwc_e:
  SETC 15
  RET

// ondalık yazı (R1 = u16)
func g_print_u16:
  PUSH R4
  PUSH R5
  PUSH R6
  PUSH R7
  MOV R0, R1
  MOV R3, 0
  MOV R4, 10000
  CALL g_pu16d
  MOV R4, 1000
  CALL g_pu16d
  MOV R4, 100
  CALL g_pu16d
  MOV R4, 10
  CALL g_pu16d
  ADD R0, 48
  CALL g_putc
  POP R7
  POP R6
  POP R5
  POP R4
  RET

g_pu16d:
  MOV R1, 0
g_pu16s:
  CMP R0, R4
  JC g_pu16w
  SUB R0, R4
  INC R1
  JMP g_pu16s
g_pu16w:
  CMP R1, 0
  JNZ g_pu16p
  CMP R3, 0
  JZ g_pu16z
g_pu16p:
  MOV R3, 1
  PUSH R0
  PUSH R4
  MOV R0, R1
  ADD R0, 48
  CALL g_putc
  POP R4
  POP R0
g_pu16z:
  RET
