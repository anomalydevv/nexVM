// NexOS/uilib.asm — UIlib: metin + cyan gradyan + panel ilkelleri (guest asmbelly).
// Kural: girerken R1-R4 argüman, çıkarken R0 dönüş, R0-R7 serbest (çağıran korur).

// ---- metin katmanı (R1=col R2=row) ----
func ui_txtgoto:
  OUT 0x19, R1
  OUT 0x1A, R2
  RET

func ui_txtattr:
  OUT 0x1C, R1
  RET

func ui_txtchar:
  OUT 0x1B, R1
  RET

func ui_txtclear:
  MOV R0, 1
  OUT 0x1D, R0
  RET

func ui_txtrender:
  MOV R0, 2
  OUT 0x1D, R0
  RET

// R1 = NUL-bitişik dize adresi (LDX ile bayt bayt)
func ui_puts:
  MOV R2, R1
ui_puts_l:
  LDX R0, R2
  CMP R0, 0
  JZ ui_puts_e
  OUT 0x1B, R0
  INC R2
  JMP ui_puts_l
ui_puts_e:
  RET

// ---- cyan palet: idx 0..15 lacivert -> cyan (G=R7*17, B=128+R7*8) ----
func ui_pal_cyan:
  MOV R7, 0
ui_pc_l:
  CMP R7, 16
  JNC ui_pc_e
  MOV R0, R7
  MUL R0, 17
  MOV R1, R0
  MUL R1, 63
  DIV R1, 255
  MOV R0, R7
  MUL R0, 8
  ADD R0, 128
  MOV R2, R0
  MUL R2, 31
  DIV R2, 255
  MUL R1, 32
  ADD R1, R2
  MOV R0, R7
  OUT 0x16, R0
  MOV R0, R1
  AND R0, 255
  OUT 0x17, R0
  MOV R0, R1
  SHR R0, 8
  OUT 0x18, R0
  INC R7
  JMP ui_pc_l
ui_pc_e:
  RET

// ---- dikey cyan gradyan: tüm ekran, bantlar alt alta (lacivert üst -> cyan alt) ----
func ui_gradient:
  CALL ui_pal_cyan
  MOV R7, 0
ui_g_y:
  CMP R7, 400
  JNC ui_g_e
  MOV R0, R7
  MUL R0, 16
  DIV R0, 400
  SETCR R0
  MOV R6, 0
ui_g_x:
  CMP R6, 600
  JNC ui_g_nx
  PLOT R6, R7
  INC R6
  JMP ui_g_x
ui_g_nx:
  INC R7
  JMP ui_g_y
ui_g_e:
  RET

// ---- dolu dikdörtgen: R1=x R2=y R3=w R4=h (aktif SETC rengi) ----
func ui_fillrect:
  MOV R5, R1
  ADD R5, R3
  MOV R6, R2
  ADD R6, R4
  MOV R3, R1
  MOV R4, R2
ui_fr_y:
  CMP R4, R6
  JNC ui_fr_e
  MOV R3, R1
ui_fr_x:
  CMP R3, R5
  JNC ui_fr_nx
  PLOT R3, R4
  INC R3
  JMP ui_fr_x
ui_fr_nx:
  INC R4
  JMP ui_fr_y
ui_fr_e:
  RET

// ---- ondalık yazı (R1 = u16; R0-R3 bozulur) ----
func ui_print_u16:
  MOV R0, R1
  MOV R3, 0
  MOV R2, 10000
  CALL ui_pu16d
  MOV R2, 1000
  CALL ui_pu16d
  MOV R2, 100
  CALL ui_pu16d
  MOV R2, 10
  CALL ui_pu16d
  ADD R0, 48
  OUT 0x1B, R0
  RET

ui_pu16d:
  MOV R1, 0
ui_pu16s:
  CMP R0, R2
  JC ui_pu16w
  SUB R0, R2
  INC R1
  JMP ui_pu16s
ui_pu16w:
  CMP R1, 0
  JNZ ui_pu16p
  CMP R3, 0
  JZ ui_pu16z
ui_pu16p:
  MOV R3, 1
  PUSH R0
  MOV R0, R1
  ADD R0, 48
  OUT 0x1B, R0
  POP R0
ui_pu16z:
  RET

// ---- metin hücresi sil: R1=sütun R2=satır R3=adet (lacivertle kapatır) ----
func ui_wipe_text:
  SETC 1
  MOV R5, R1
  MUL R5, 8
  MOV R6, R2
  MUL R6, 8
  MOV R4, R3
  MUL R4, 8
  ADD R4, R5
  MOV R3, R6
  ADD R3, 8
  MOV R1, R5
  MOV R2, R6
ui_wt_y:
  CMP R2, R3
  JNC ui_wt_e
  MOV R1, R5
ui_wt_x:
  CMP R1, R4
  JNC ui_wt_nx
  PLOT R1, R2
  INC R1
  JMP ui_wt_x
ui_wt_nx:
  INC R2
  JMP ui_wt_y
ui_wt_e:
  RET

// ---- çerçeve: R1=x R2=y R3=w R4=h (aktif renk, 1px) ----
func ui_border:
  MOV R5, R1
  ADD R5, R3
  MOV R6, R2
  ADD R6, R4
  MOV R7, R1
ui_bd_x:
  CMP R7, R5
  JNC ui_bd_y
  PLOT R7, R2
  MOV R0, R6
  DEC R0
  PLOT R7, R0
  INC R7
  JMP ui_bd_x
ui_bd_y:
  MOV R7, R2
ui_bd_yl:
  CMP R7, R6
  JNC ui_bd_e
  PLOT R1, R7
  MOV R0, R5
  DEC R0
  PLOT R0, R7
  INC R7
  JMP ui_bd_yl
ui_bd_e:
  RET
