// X_BIOS/UI.asm — setup screens (guest asmbelly).
// Top: horizontal black-to-red gradient (right black, left red), pure putpixel math.
// Background: cream-gray. No bars — numeric data only. Two tabs, arrows switch.

// matematiksel yatay gradyan: idx = (599-x)*16/600, SETCR ile 16 kademeli kırmızı
// R4 = satır, R1 = sütun sayacı (plot_xy yalnız R0 bozar)
func ui_header:
  CALL pal_red
  MOV R4, 0
hh_y:
  CMP R4, 48
  JNC hh_e
  MOV R1, 0
hh_x:
  CMP R1, 600
  JNC hh_nx
  MOV R0, 599
  SUB R0, R1
  MUL R0, 16
  DIV R0, 600
  SETCR R0
  MOV R2, R4
  CALL plot_xy
  INC R1
  JMP hh_x
hh_nx:
  INC R4
  JMP hh_y
hh_e:
  CALL pal_ega
  RET

// tab underline: black on cream (active tab)
func ui_tabs:
  LOAD R0, [tab_state]
  CMP R0, 0
  JNZ ut_b
  SETC 0
  MOV R1, 16
  MOV R2, 66
  MOV R3, 96
  CALL hline
  RET
ut_b:
  SETC 0
  MOV R1, 128
  MOV R2, 66
  MOV R3, 48
  CALL hline
  RET

// ---- SYSTEMINFO screen (cream, numeric only) ----
func ui_sysinfo:
  CLS 0xEF1A
  CALL ui_header
  CALL ui_tabs
  // text layer
  MOV R0, 1
  OUT 0x1D, R0
  MOV R1, 15
  OUT 0x1C, R1
  MOV R1, 2
  MOV R2, 1
  CALL txt_goto
  MOV R1, t_title
  CALL txt_puts
  MOV R1, 0
  OUT 0x1C, R1
  MOV R1, 2
  MOV R2, 7
  CALL txt_goto
  MOV R1, t_tab1
  CALL txt_puts
  MOV R1, 16
  MOV R2, 7
  CALL txt_goto
  MOV R1, t_tab2
  CALL txt_puts
  MOV R1, 1
  CALL txt_attr
  MOV R1, 2
  MOV R2, 9
  CALL txt_goto
  MOV R1, t_sys
  CALL txt_puts
  MOV R1, 0
  CALL txt_attr
  MOV R1, 2
  MOV R2, 11
  CALL txt_goto
  MOV R1, l_cpu
  CALL txt_puts
  MOV R1, v_cpu
  CALL txt_puts
  MOV R1, 2
  MOV R2, 12
  CALL txt_goto
  MOV R1, l_model
  CALL txt_puts
  CALL sys_model
  MOV R1, R0
  CALL print_u16
  MOV R1, 2
  MOV R2, 13
  CALL txt_goto
  MOV R1, l_speed
  CALL txt_puts
  CALL sys_hz
  PUSH R0
  MOV R0, R1
  SHL R0, 8
  POP R1
  ADD R0, R1
  MOV R1, R0
  CALL print_u16
  MOV R1, u_khz
  CALL txt_puts
  MOV R1, 2
  MOV R2, 14
  CALL txt_goto
  MOV R1, l_ratio
  CALL txt_puts
  CALL sys_hz
  PUSH R0
  MOV R0, R1
  SHL R0, 8
  POP R1
  ADD R0, R1
  MOV R1, R0
  DIV R1, 10
  CALL print_u16
  MOV R1, u_pct
  CALL txt_puts
  MOV R1, 2
  MOV R2, 15
  CALL txt_goto
  MOV R1, l_ram
  CALL txt_puts
  MOV R1, v_ram
  CALL txt_puts
  MOV R1, 2
  MOV R2, 16
  CALL txt_goto
  MOV R1, l_vram
  CALL txt_puts
  MOV R1, v_vram
  CALL txt_puts
  MOV R1, 2
  MOV R2, 17
  CALL txt_goto
  MOV R1, l_used
  CALL txt_puts
  CALL sys_vrampct
  MOV R1, R0
  PUSH R0
  CALL print_u16
  MOV R1, u_pct
  CALL txt_puts
  MOV R1, 2
  MOV R2, 18
  CALL txt_goto
  MOV R1, l_free
  CALL txt_puts
  POP R0
  MOV R1, 100
  SUB R1, R0
  CALL print_u16
  MOV R1, u_pct
  CALL txt_puts
  MOV R1, 2
  MOV R2, 19
  CALL txt_goto
  MOV R1, l_kare
  CALL txt_puts
  CALL sys_frame
  MOV R1, R0
  CALL print_u16
  MOV R1, 8
  CALL txt_attr
  MOV R1, 2
  MOV R2, 40
  CALL txt_goto
  MOV R1, t_keys
  CALL txt_puts
  MOV R0, 2
  OUT 0x1D, R0
  RET

// R5 = slot -> etiketi yazar (büyü bozuksa NO OS)
func slot_describe:
  CALL slot_rewind
  CALL slot_read
  CMP R0, 78
  JNZ sd_no
  CALL slot_read
  CMP R0, 88
  JNZ sd_no
  CALL slot_read
  CMP R0, 70
  JNZ sd_no
  CALL slot_read
  CMP R0, 49
  JNZ sd_no
  CALL slot_read
  CALL slot_read
  CALL slot_read
  CALL slot_read
  MOV R6, 11
sd_l:
  CMP R6, 0
  JZ sd_e
  CALL slot_read
  OUT 0x1B, R0
  DEC R6
  JMP sd_l
sd_e:
  RET
sd_no:
  MOV R1, s_noos
  CALL txt_puts
  RET

func sel_up:
  LOAD R0, [boot_sel]
  CMP R0, 0
  JNZ su_d
  MOV R0, 3
  STORE [boot_sel], R0
  RET
su_d:
  DEC R0
  STORE [boot_sel], R0
  RET

func sel_down:
  LOAD R0, [boot_sel]
  CMP R0, 3
  JNZ sd_i
  MOV R0, 0
  STORE [boot_sel], R0
  RET
sd_i:
  INC R0
  STORE [boot_sel], R0
  RET

// seçili floppy'yi zincirle başlatır (başarısızsa sessizce döner)
func boot_selected:
  LOAD R0, [boot_sel]
  ADD R0, 2
  MOV R5, R0
  CALL floppy_boot
  CMP R0, 1
  JNZ bs_e
  JMPR R1
bs_e:
  RET

// ---- BOOT screen: lists attached floppies, chain-boots the selected one ----
func ui_boot:
  CLS 0xEF1A
  CALL ui_header
  CALL ui_tabs
  MOV R0, 1
  OUT 0x1D, R0
  MOV R1, 15
  OUT 0x1C, R1
  MOV R1, 2
  MOV R2, 1
  CALL txt_goto
  MOV R1, t_title
  CALL txt_puts
  MOV R1, 0
  OUT 0x1C, R1
  MOV R1, 2
  MOV R2, 7
  CALL txt_goto
  MOV R1, t_tab1
  CALL txt_puts
  MOV R1, 16
  MOV R2, 7
  CALL txt_goto
  MOV R1, t_tab2
  CALL txt_puts
  MOV R1, 1
  CALL txt_attr
  MOV R1, 2
  MOV R2, 9
  CALL txt_goto
  MOV R1, t_boot
  CALL txt_puts
  MOV R1, 0
  CALL txt_attr
  MOV R1, 2
  MOV R2, 11
  CALL txt_goto
  LOAD R0, [boot_sel]
  CMP R0, 0
  JNZ ub_n0
  MOV R1, 62
  CALL txt_char
  JMP ub_y0
ub_n0:
  MOV R1, 32
  CALL txt_char
ub_y0:
  MOV R1, s_s2
  CALL txt_puts
  IN R0, 0x38
  TEST R0, 4
  JZ ub_e2
  MOV R5, 2
  CALL slot_describe
  JMP ub_x2
ub_e2:
  MOV R1, s_empty
  CALL txt_puts
ub_x2:
  MOV R1, 2
  MOV R2, 12
  CALL txt_goto
  LOAD R0, [boot_sel]
  CMP R0, 1
  JNZ ub_n1
  MOV R1, 62
  CALL txt_char
  JMP ub_y1
ub_n1:
  MOV R1, 32
  CALL txt_char
ub_y1:
  MOV R1, s_s3
  CALL txt_puts
  IN R0, 0x38
  TEST R0, 8
  JZ ub_e3
  MOV R5, 3
  CALL slot_describe
  JMP ub_x3
ub_e3:
  MOV R1, s_empty
  CALL txt_puts
ub_x3:
  MOV R1, 2
  MOV R2, 13
  CALL txt_goto
  LOAD R0, [boot_sel]
  CMP R0, 2
  JNZ ub_n4
  MOV R1, 62
  CALL txt_char
  JMP ub_y4
ub_n4:
  MOV R1, 32
  CALL txt_char
ub_y4:
  MOV R1, s_s4
  CALL txt_puts
  IN R0, 0x38
  TEST R0, 16
  JZ ub_e4
  MOV R5, 4
  CALL slot_describe
  JMP ub_x4
ub_e4:
  MOV R1, s_empty
  CALL txt_puts
ub_x4:
  MOV R1, 2
  MOV R2, 14
  CALL txt_goto
  LOAD R0, [boot_sel]
  CMP R0, 3
  JNZ ub_n5
  MOV R1, 62
  CALL txt_char
  JMP ub_y5
ub_n5:
  MOV R1, 32
  CALL txt_char
ub_y5:
  MOV R1, s_s5
  CALL txt_puts
  IN R0, 0x38
  TEST R0, 32
  JZ ub_e5
  MOV R5, 5
  CALL slot_describe
  JMP ub_x5
ub_e5:
  MOV R1, s_empty
  CALL txt_puts
ub_x5:
  MOV R1, 8
  CALL txt_attr
  MOV R1, 2
  MOV R2, 16
  CALL txt_goto
  MOV R1, t_bootkeys
  CALL txt_puts
  MOV R0, 2
  OUT 0x1D, R0
  RET

func redraw_all:
  LOAD R0, [tab_state]
  CMP R0, 0
  JZ ra_sys
  CALL ui_boot
  RET
ra_sys:
  CALL ui_sysinfo
  RET
