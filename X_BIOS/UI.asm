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

// ---- BOOT screen (empty for now) ----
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
  MOV R2, 12
  CALL txt_goto
  MOV R1, t_soon
  CALL txt_puts
  SETC 1
  MOV R1, 16
  MOV R2, 120
  MOV R3, 300
  CALL hline
  MOV R1, 16
  MOV R2, 180
  MOV R3, 300
  CALL hline
  MOV R1, 16
  MOV R2, 120
  MOV R3, 60
  CALL vline
  MOV R1, 315
  MOV R2, 120
  MOV R3, 60
  CALL vline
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
