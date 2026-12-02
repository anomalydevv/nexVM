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
  LOAD R0, [boot_n]
  CMP R0, 0
  JZ su_e
  LOAD R0, [boot_sel]
  CMP R0, 0
  JNZ su_d
  LOAD R0, [boot_n]
  DEC R0
  STORE [boot_sel], R0
  RET
su_d:
  DEC R0
  STORE [boot_sel], R0
su_e:
  RET

func sel_down:
  LOAD R0, [boot_n]
  CMP R0, 0
  JZ sdd_e
  LOAD R1, [boot_sel]
  INC R1
  CMP R1, R0
  JNC sdd_w
  MOV R0, R1
  STORE [boot_sel], R0
  RET
sdd_w:
  MOV R0, 0
  STORE [boot_sel], R0
sdd_e:
  RET

// secili boot cihazini baslatir (2..5 = floppy slot, 6 = HDD)
func boot_selected:
  LOAD R0, [boot_n]
  CMP R0, 0
  JZ bs_e
  LOAD R1, [boot_sel]
  CALL boot_getdev
  CMP R5, 6
  JZ bs_hdd
  CALL floppy_boot
  CMP R0, 1
  JNZ bs_e
  JMP chain_go
bs_hdd:
  CALL hdd_boot
  CMP R0, 1
  JNZ bs_e
  JMP chain_go
bs_e:
  RET

// Zincir-yukleme girisi: hedef imaj temiz RAM'e serildi (wipe boot
// icinde yapildi). R2-R15 sifirlanir (R0=durum, R1=giris korunur),
// ekran temizlenir, hedefe atlanir. Donus yok.
func chain_go:
  PUSH R1
  PUSH R0
  MOV R1, s_chain
  CALL ser_puts
  CALL txt_clear
  CLS
  POP R0
  POP R1
  MOV R2, 0
  MOV R3, 0
  MOV R4, 0
  MOV R5, 0
  MOV R6, 0
  MOV R7, 0
  MOV R8, 0
  MOV R9, 0
  MOV R10, 0
  MOV R11, 0
  MOV R12, 0
  MOV R13, 0
  MOV R14, 0
  MOV R15, 0
  JMPR R1

// NexVM acilis logosu (OS bagimsiz, guest cizer): kirmizi gradyan amblem
// + beyaz baslik. Giris: yok. Bozar: R0-R4.
func ui_splash:
  CLS
  CALL pal_red
  MOV R4, 8
sl_y:
  CMP R4, 48
  JNC sl_e
  MOV R1, 270
sl_x:
  CMP R1, 330
  JNC sl_nx
  MOV R0, R1
  SUB R0, 270
  MUL R0, 16
  DIV R0, 60
  SETCR R0
  MOV R2, R4
  CALL plot_xy
  INC R1
  JMP sl_x
sl_nx:
  INC R4
  JMP sl_y
sl_e:
  CALL pal_ega
  SETC 15
  MOV R1, 268
  MOV R2, 6
  MOV R3, 64
  CALL hline
  MOV R1, 268
  MOV R2, 50
  MOV R3, 64
  CALL hline
  MOV R1, 268
  MOV R2, 6
  MOV R3, 44
  CALL vline
  MOV R1, 332
  MOV R2, 6
  MOV R3, 44
  CALL vline
  MOV R0, 1
  OUT 0x1D, R0
  MOV R1, 15
  OUT 0x1C, R1
  MOV R1, 35
  MOV R2, 8
  CALL txt_goto
  MOV R1, t_logo
  CALL txt_puts
  MOV R1, 7
  OUT 0x1C, R1
  MOV R1, 29
  MOV R2, 10
  CALL txt_goto
  MOV R1, t_logosub
  CALL txt_puts
  MOV R1, 28
  MOV R2, 12
  CALL txt_goto
  MOV R1, s_del
  CALL txt_puts
  MOV R1, 29
  MOV R2, 14
  CALL txt_goto
  MOV R1, s_bootin
  CALL txt_puts
  MOV R0, 2
  OUT 0x1D, R0
  RET

// Acilis beklemesi: logo + 3sn (180 kare) sayac. DEL (0x53) -> R0=1 (SETUP),
// sure dolarsa -> R0=0 (otomatik HDD boot). Bozar: R0-R7.
func boot_splash:
  CALL ui_splash
  MOV R1, s_splash
  CALL ser_puts
  IN R0, 0x00
  IN R1, 0x01
  SHL R1, 8
  ADD R0, R1
  MOV R6, R0
  MOV R7, 99
bs_loop:
  CALL kbd_has
  CMP R0, 0
  JZ bs_time
  CALL kbd_get
  CMP R0, 0x53
  JZ bs_setup
  JMP bs_time
bs_time:
  IN R0, 0x00
  IN R1, 0x01
  SHL R1, 8
  ADD R0, R1
  MOV R2, R0
  SUB R2, R6
  CMP R2, 180
  JNC bs_boot
  MOV R3, R2
  DIV R3, 60
  MOV R4, 3
  SUB R4, R3
  CMP R4, R7
  JZ bs_loop
  MOV R7, R4
  MOV R1, 44
  MOV R2, 14
  CALL txt_goto
  MOV R1, R4
  ADD R1, 48
  CALL txt_char
  MOV R0, 2
  OUT 0x1D, R0
  JMP bs_loop
bs_boot:
  MOV R1, s_tmo
  CALL ser_puts
  MOV R0, 0
  RET
bs_setup:
  PUSH R0
  MOV R1, s_key
  CALL ser_puts
  POP R0
  MOV R0, 1
  RET

// Boot hatasi: sol ustte kirmizi Ingilizce mesaj, herhangi bir tusa
// basilana kadar bekler. Giris: yok. Bozar: R0-R2.
func boot_error:
  CLS
  MOV R0, 1
  OUT 0x1D, R0
  MOV R1, 12
  OUT 0x1C, R1
  MOV R1, 0
  MOV R2, 0
  CALL txt_goto
  MOV R1, e_hddfail
  CALL txt_puts
  MOV R1, 0
  MOV R2, 1
  CALL txt_goto
  MOV R1, e_anykey
  CALL txt_puts
  MOV R0, 2
  OUT 0x1D, R0
be_w:
  CALL kbd_has
  CMP R0, 0
  JZ be_w
  CALL kbd_get
  RET

// ---- BOOT cihazi listesi: R5 = kod -> listeye ekler (2..5 floppy, 6 HDD) ----
func boot_add:
  LOAD R0, [boot_n]
  CMP R0, 5
  JNC ba_e
  CMP R0, 0
  JNZ ba_1
  STORE [boot_d0], R5
  JMP ba_i
ba_1:
  CMP R0, 1
  JNZ ba_2
  STORE [boot_d1], R5
  JMP ba_i
ba_2:
  CMP R0, 2
  JNZ ba_3
  STORE [boot_d2], R5
  JMP ba_i
ba_3:
  CMP R0, 3
  JNZ ba_4
  STORE [boot_d3], R5
  JMP ba_i
ba_4:
  STORE [boot_d4], R5
ba_i:
  LOAD R0, [boot_n]
  INC R0
  STORE [boot_n], R0
ba_e:
  RET

// R1 = sira -> R5 = cihaz kodu
func boot_getdev:
  CMP R1, 0
  JNZ bg_1
  LOAD R0, [boot_d0]
  MOV R5, R0
  RET
bg_1:
  CMP R1, 1
  JNZ bg_2
  LOAD R0, [boot_d1]
  MOV R5, R0
  RET
bg_2:
  CMP R1, 2
  JNZ bg_3
  LOAD R0, [boot_d2]
  MOV R5, R0
  RET
bg_3:
  CMP R1, 3
  JNZ bg_4
  LOAD R0, [boot_d3]
  MOV R5, R0
  RET
bg_4:
  LOAD R0, [boot_d4]
  MOV R5, R0
  RET

// takili + boot edilebilir cihazlari tara, listeyi kur, secimi kirp
func boot_list_refresh:
  MOV R0, 0
  STORE [boot_n], R0
  IN R0, 0x38
  TEST R0, 4
  JZ bl_s3
  MOV R5, 2
  CALL floppy_bootable
  CMP R0, 0
  JZ bl_s3
  MOV R5, 2
  CALL boot_add
bl_s3:
  IN R0, 0x38
  TEST R0, 8
  JZ bl_s4
  MOV R5, 3
  CALL floppy_bootable
  CMP R0, 0
  JZ bl_s4
  MOV R5, 3
  CALL boot_add
bl_s4:
  IN R0, 0x38
  TEST R0, 16
  JZ bl_s5
  MOV R5, 4
  CALL floppy_bootable
  CMP R0, 0
  JZ bl_s5
  MOV R5, 4
  CALL boot_add
bl_s5:
  IN R0, 0x38
  TEST R0, 32
  JZ bl_hdd
  MOV R5, 5
  CALL floppy_bootable
  CMP R0, 0
  JZ bl_hdd
  MOV R5, 5
  CALL boot_add
bl_hdd:
  CALL hdd_bootable
  CMP R0, 0
  JZ bl_e
  MOV R5, 6
  CALL boot_add
bl_e:
  LOAD R0, [boot_n]
  CMP R0, 0
  JZ bl_z
  LOAD R1, [boot_sel]
  CMP R1, R0
  JC bl_ok
  MOV R1, 0
  STORE [boot_sel], R1
  STORE [boot_sel_prev], R1
  RET
bl_z:
  MOV R1, 0
  STORE [boot_sel], R1
  STORE [boot_sel_prev], R1
  RET
bl_ok:
  LOAD R0, [boot_sel]
  STORE [boot_sel_prev], R0
  RET

// ---- BOOT screen: sadece boot edilebilir diskler (floppy takiliysa + HDD) ----
func ui_boot:
  CALL boot_list_refresh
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
  LOAD R0, [boot_n]
  CMP R0, 0
  JNZ ub_has
  MOV R1, 2
  MOV R2, 11
  CALL txt_goto
  MOV R1, s_noboot
  CALL txt_puts
  JMP ub_f
ub_has:
  LOAD R0, [boot_n]
  CMP R0, 1
  JC ub_x0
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
  MOV R1, 0
  CALL boot_getdev
  CMP R5, 6
  JZ ub_h0
  MOV R1, s_fd
  CALL txt_puts
  CALL slot_describe
  JMP ub_x0
ub_h0:
  MOV R1, s_hdd
  CALL txt_puts
  CALL hdd_describe
ub_x0:
  LOAD R0, [boot_n]
  CMP R0, 2
  JC ub_x1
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
  MOV R1, 1
  CALL boot_getdev
  CMP R5, 6
  JZ ub_h1
  MOV R1, s_fd
  CALL txt_puts
  CALL slot_describe
  JMP ub_x1
ub_h1:
  MOV R1, s_hdd
  CALL txt_puts
  CALL hdd_describe
ub_x1:
  LOAD R0, [boot_n]
  CMP R0, 3
  JC ub_x2
  MOV R1, 2
  MOV R2, 13
  CALL txt_goto
  LOAD R0, [boot_sel]
  CMP R0, 2
  JNZ ub_n2
  MOV R1, 62
  CALL txt_char
  JMP ub_y2
ub_n2:
  MOV R1, 32
  CALL txt_char
ub_y2:
  MOV R1, 2
  CALL boot_getdev
  CMP R5, 6
  JZ ub_h2
  MOV R1, s_fd
  CALL txt_puts
  CALL slot_describe
  JMP ub_x2
ub_h2:
  MOV R1, s_hdd
  CALL txt_puts
  CALL hdd_describe
ub_x2:
  LOAD R0, [boot_n]
  CMP R0, 4
  JC ub_x3
  MOV R1, 2
  MOV R2, 14
  CALL txt_goto
  LOAD R0, [boot_sel]
  CMP R0, 3
  JNZ ub_n3
  MOV R1, 62
  CALL txt_char
  JMP ub_y3
ub_n3:
  MOV R1, 32
  CALL txt_char
ub_y3:
  MOV R1, 3
  CALL boot_getdev
  CMP R5, 6
  JZ ub_h3
  MOV R1, s_fd
  CALL txt_puts
  CALL slot_describe
  JMP ub_x3
ub_h3:
  MOV R1, s_hdd
  CALL txt_puts
  CALL hdd_describe
ub_x3:
  LOAD R0, [boot_n]
  CMP R0, 5
  JC ub_f
  MOV R1, 2
  MOV R2, 15
  CALL txt_goto
  LOAD R0, [boot_sel]
  CMP R0, 4
  JNZ ub_n4
  MOV R1, 62
  CALL txt_char
  JMP ub_y4
ub_n4:
  MOV R1, 32
  CALL txt_char
ub_y4:
  MOV R1, 4
  CALL boot_getdev
  CMP R5, 6
  JZ ub_h4
  MOV R1, s_fd
  CALL txt_puts
  CALL slot_describe
  JMP ub_f
ub_h4:
  MOV R1, s_hdd
  CALL txt_puts
  CALL hdd_describe
ub_f:
  MOV R1, 8
  CALL txt_attr
  MOV R1, 2
  MOV R2, 17
  CALL txt_goto
  MOV R1, t_bootkeys
  CALL txt_puts
  MOV R0, 2
  OUT 0x1D, R0
  LOAD R0, [boot_sel]
  STORE [boot_sel_prev], R0
  RET

// tek hucre sil: R1 = metin satiri (11..14), sutun 2 (x=16..23) 8x8 krem ile kapat
// eski '>' VRAM pikselini siler, baslik gradyanina dokunmaz
func boot_wipe_cell:
  MOV R6, R1
  MUL R6, 8
  PAL 14, 0xEF1A
  SETC 14
  MOV R3, 0
bwc_y:
  CMP R3, 8
  JNC bwc_e
  MOV R4, 0
bwc_x:
  CMP R4, 8
  JNC bwc_nx
  MOV R1, 16
  ADD R1, R4
  MOV R2, R6
  ADD R2, R3
  CALL plot_xy
  INC R4
  JMP bwc_x
bwc_nx:
  INC R3
  JMP bwc_y
bwc_e:
  PAL 14, 0xFFEA
  SETC 0
  RET

// yalnizca imlec guncelle: CLS yok, header yok, flicker yok
// eski konumu kremle sil + metin tamponunda space yap, yeniye '>' yaz + tek render
func boot_cursor_update:
  LOAD R0, [boot_sel]
  LOAD R1, [boot_sel_prev]
  CMP R0, R1
  JZ bcu_e
  PUSH R0
  MOV R1, R1
  ADD R1, 11
  CALL boot_wipe_cell
  POP R5
  MOV R1, 0
  CALL txt_attr
  LOAD R1, [boot_sel_prev]
  ADD R1, 11
  MOV R2, R1
  MOV R1, 2
  CALL txt_goto
  MOV R1, 32
  CALL txt_char
  MOV R1, 2
  MOV R2, 11
  ADD R2, R5
  CALL txt_goto
  MOV R1, 62
  CALL txt_char
  MOV R0, 2
  OUT 0x1D, R0
  STORE [boot_sel_prev], R5
bcu_e:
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
