// NexOS/System.bin/TTY.asm — NexOS kabuğu v1.0 (guest asmbelly, bağımsız).
// Çekirdek bunu HDD'den 0x7000'e yükleyip atlar. Font RAM 0x6000'de hazır.
// Komutlar: HELP LS DIR CD CAT TYPE ECHO CLEAR CLS VER REBOOT.

CALL t_main
HLT

INCLUDE "../gfxlib.asm"
INCLUDE "../fslib.asm"
INCLUDE "../util.asm"

func t_main:
  MODE 0x13
  CLS 0x0000
  PAL 0, 0x0000
  PAL 15, 0xFFFF
  SETC 15
  CALL t_banner
t_prompt:
  MOV R1, t_ps1
  CALL g_puts
  MOV R0, 0
  STORE [t_n], R0
  CALL t_cur_on
t_in:
  CALL t_blink_tick
  IN R0, 0x31
  CMP R0, 0
  JZ t_in
  IN R0, 0x30
  CMP R0, 97
  JC t_nocase
  CMP R0, 123
  JNC t_nocase
  SUB R0, 32
t_nocase:
  PUSH R0
  CALL t_cur_hide
  POP R0
  CMP R0, 27
  JZ t_esc
  CMP R0, 8
  JZ t_bs
  CMP R0, 13
  JZ t_enter
  LOAD R1, [t_n]
  CMP R1, 63
  JNC t_in
  PUSH R0
  CALL g_putc
  POP R0
  LOAD R1, [t_n]
  MOV R2, t_line
  ADD R2, R1
  STX R2, R0
  INC R1
  STORE [t_n], R1
  CALL t_cur_on
  JMP t_in
t_esc:
  CALL g_clear
  CALL t_banner
  JMP t_prompt
t_bs:
  LOAD R0, [t_n]
  CMP R0, 0
  JZ t_in
  DEC R0
  STORE [t_n], R0
  LOAD R0, [g_cx]
  DEC R0
  STORE [g_cx], R0
  CALL g_wipe_cell
  CALL t_cur_on
  JMP t_in
t_enter:
  LOAD R0, [t_n]
  MOV R1, t_line
  ADD R1, R0
  MOV R0, 0
  STX R1, R0
  CALL t_nl
  CALL t_run
  JMP t_prompt

func t_banner:
  MOV R1, 2
  MOV R2, 2
  CALL g_goto
  MOV R1, t_b1
  CALL g_puts
  MOV R1, 2
  MOV R2, 3
  CALL g_goto
  MOV R1, t_b2
  CALL g_puts
  RET

func t_nl:
  MOV R0, 0
  STORE [g_cx], R0
  LOAD R0, [g_cy]
  INC R0
  CMP R0, 49
  JC t_nl_s
  CLS 0x0000
  SETC 15
  MOV R0, 0
  STORE [t_blink], R0
  STORE [t_vf], R0
  STORE [t_vprev], R0
t_nl_s:
  STORE [g_cy], R0
  RET

// yanıp sönen _ imleci (VBLANK nabzı: 30 karede bir aç/kapa)
func t_cur_show:
  SETC 15
  LOAD R0, [g_cx]
  MUL R0, 8
  MOV R5, R0
  LOAD R0, [g_cy]
  MUL R0, 8
  ADD R0, 6
  MOV R6, R0
  MOV R4, 0
tcs_x:
  CMP R4, 8
  JNC tcs_e
  MOV R1, R5
  ADD R1, R4
  MOV R2, R6
  PLOT R1, R2
  INC R4
  JMP tcs_x
tcs_e:
  RET

func t_cur_hide:
  SETC 0
  LOAD R0, [g_cx]
  MUL R0, 8
  MOV R5, R0
  LOAD R0, [g_cy]
  MUL R0, 8
  ADD R0, 6
  MOV R6, R0
  MOV R4, 0
tch_x:
  CMP R4, 8
  JNC tch_e
  MOV R1, R5
  ADD R1, R4
  MOV R2, R6
  PLOT R1, R2
  INC R4
  JMP tch_x
tch_e:
  SETC 15
  RET

func t_cur_on:
  MOV R0, 1
  STORE [t_blink], R0
  MOV R0, 0
  STORE [t_vf], R0
  STORE [t_vprev], R0
  CALL t_cur_show
  RET

func t_blink_tick:
  IN R0, 0x02
  LOAD R1, [t_vprev]
  CMP R0, R1
  JNZ t_blt_ch
  RET
t_blt_ch:
  STORE [t_vprev], R0
  CMP R0, 0
  JZ t_blt_e
  LOAD R0, [t_vf]
  INC R0
  CMP R0, 30
  JC t_blt_s
  MOV R0, 0
t_blt_s:
  STORE [t_vf], R0
  CMP R0, 0
  JNZ t_blt_e
  LOAD R0, [t_blink]
  CMP R0, 0
  JNZ t_blt_off
  MOV R0, 1
  STORE [t_blink], R0
  CALL t_cur_show
  RET
t_blt_off:
  MOV R0, 0
  STORE [t_blink], R0
  CALL t_cur_hide
t_blt_e:
  RET

// R1=s1 R2=s2 -> R0=1 eşit / 0 farklı
func t_streq:
t_seq:
  LDX R0, R1
  LDX R3, R2
  CMP R0, R3
  JNZ t_sne
  CMP R0, 0
  JZ t_seqe
  INC R1
  INC R2
  JMP t_seq
t_seqe:
  MOV R0, 1
  RET
t_sne:
  MOV R0, 0
  RET

// -> R1 = ilk NUL'dan sonrası (argüman)
func t_argaddr:
  MOV R1, t_line
t_aa:
  LDX R0, R1
  CMP R0, 0
  JZ t_aa_e
  INC R1
  JMP t_aa
t_aa_e:
  INC R1
  RET

// R1=girdi -> R1=tam yol (t_path ya da girdi)
func t_resolve:
  PUSH R1
  MOV R2, R1
t_rs:
  LDX R0, R2
  CMP R0, 0
  JZ t_rs_no
  CMP R0, 47
  JZ t_rs_yes
  INC R2
  JMP t_rs
t_rs_yes:
  POP R1
  RET
t_rs_no:
  POP R1
  LOAD R0, [t_cwd]
  CMP R0, 1
  JNZ t_rs_u
  MOV R2, t_p_sys
  JMP t_rs_cp
t_rs_u:
  CMP R0, 2
  JNZ t_rs_root
  MOV R2, t_p_usr
  JMP t_rs_cp
t_rs_root:
  RET
t_rs_cp:
  MOV R3, t_path
t_rs_c1:
  LDX R0, R2
  CMP R0, 0
  JZ t_rs_c2
  STX R3, R0
  INC R2
  INC R3
  JMP t_rs_c1
t_rs_c2:
  LDX R0, R1
  CMP R0, 0
  JZ t_rs_ce
  STX R3, R0
  INC R1
  INC R3
  JMP t_rs_c2
t_rs_ce:
  MOV R0, 0
  STX R3, R0
  MOV R1, t_path
  RET

// komut çalıştır (t_line NUL-bitişik)
func t_run:
  MOV R1, t_line
  LDX R0, R1
  CMP R0, 0
  JZ t_run_e
t_sp:
  LDX R0, R1
  CMP R0, 0
  JZ t_go
  CMP R0, 32
  JNZ t_spnx
  MOV R0, 0
  STX R1, R0
  JMP t_go
t_spnx:
  INC R1
  JMP t_sp
t_go:
  MOV R1, t_line
  MOV R2, t_w_help
  CALL t_streq
  CMP R0, 1
  JZ t_c_help
  MOV R1, t_line
  MOV R2, t_w_ls
  CALL t_streq
  CMP R0, 1
  JZ t_c_ls
  MOV R1, t_line
  MOV R2, t_c_dir
  CALL t_streq
  CMP R0, 1
  JZ t_c_ls
  MOV R1, t_line
  MOV R2, t_w_cd
  CALL t_streq
  CMP R0, 1
  JZ t_c_cd
  MOV R1, t_line
  MOV R2, t_w_cat
  CALL t_streq
  CMP R0, 1
  JZ t_c_cat
  MOV R1, t_line
  MOV R2, t_c_type
  CALL t_streq
  CMP R0, 1
  JZ t_c_cat
  MOV R1, t_line
  MOV R2, t_w_echo
  CALL t_streq
  CMP R0, 1
  JZ t_c_echo
  MOV R1, t_line
  MOV R2, t_w_clear
  CALL t_streq
  CMP R0, 1
  JZ t_c_clear
  MOV R1, t_line
  MOV R2, t_c_cls
  CALL t_streq
  CMP R0, 1
  JZ t_c_clear
  MOV R1, t_line
  MOV R2, t_w_ver
  CALL t_streq
  CMP R0, 1
  JZ t_c_ver
  MOV R1, t_line
  MOV R2, t_w_reboot
  CALL t_streq
  CMP R0, 1
  JZ t_c_reboot
  MOV R1, t_unk
  CALL g_puts
  MOV R1, t_line
  CALL g_puts
  CALL t_nl
t_run_e:
  RET

func t_c_help:
  MOV R1, t_h1
  CALL g_puts
  CALL t_nl
  MOV R1, t_h2
  CALL g_puts
  CALL t_nl
  MOV R1, t_h3
  CALL g_puts
  CALL t_nl
  MOV R1, t_h4
  CALL g_puts
  CALL t_nl
  MOV R1, t_h5
  CALL g_puts
  CALL t_nl
  MOV R1, t_h6
  CALL g_puts
  CALL t_nl
  MOV R1, t_h7
  CALL g_puts
  CALL t_nl
  RET

func t_c_ver:
  MOV R1, t_v1
  CALL g_puts
  CALL t_nl
  MOV R1, t_v2
  CALL g_puts
  CALL t_nl
  RET

func t_c_echo:
  CALL t_argaddr
  MOV R2, R1
t_ec:
  LDX R0, R2
  CMP R0, 0
  JZ t_ec_e
  CALL g_putc
  INC R2
  JMP t_ec
t_ec_e:
  CALL t_nl
  RET

func t_c_clear:
  CALL g_clear
  RET

func t_c_reboot:
  MOV R0, 254
  OUT 0x64, R0
  HLT

func t_c_cd:
  CALL t_argaddr
  PUSH R1
  MOV R2, t_d_sys
  CALL t_streq
  POP R1
  CMP R0, 1
  JNZ t_cd_u
  MOV R0, 1
  STORE [t_cwd], R0
  RET
t_cd_u:
  PUSH R1
  MOV R2, t_d_usr
  CALL t_streq
  POP R1
  CMP R0, 1
  JNZ t_cd_r
  MOV R0, 2
  STORE [t_cwd], R0
  RET
t_cd_r:
  PUSH R1
  MOV R2, t_d_up
  CALL t_streq
  POP R1
  CMP R0, 1
  JZ t_cd_home
  PUSH R1
  MOV R2, t_d_root
  CALL t_streq
  POP R1
  CMP R0, 1
  JNZ t_cd_no
t_cd_home:
  MOV R0, 0
  STORE [t_cwd], R0
  RET
t_cd_no:
  MOV R1, t_nodir
  CALL g_puts
  CALL t_nl
  RET

// R0: 0=tümü 1=SYSTEM 2=USER
func t_c_ls:
  CALL t_argaddr
  LDX R0, R1
  CMP R0, 0
  JNZ ls_hasarg
  LOAD R0, [t_cwd]
  CMP R0, 0
  JZ ls_cwdall
  CMP R0, 1
  JZ ls_cwdsys
  MOV R0, 2
  STORE [t_filt], R0
  JMP t_ls_walk
ls_cwdsys:
  MOV R0, 1
  STORE [t_filt], R0
  JMP t_ls_walk
ls_cwdall:
  MOV R0, 0
  STORE [t_filt], R0
  JMP t_ls_walk
ls_hasarg:
  PUSH R1
  MOV R2, t_d_sys
  CALL t_streq
  POP R1
  CMP R0, 1
  JNZ t_ls_u
  MOV R0, 1
  STORE [t_filt], R0
  JMP t_ls_walk
t_ls_u:
  PUSH R1
  MOV R2, t_d_usr
  CALL t_streq
  POP R1
  CMP R0, 1
  JNZ t_ls_a
  MOV R0, 2
  STORE [t_filt], R0
  JMP t_ls_walk
t_ls_a:
  LDX R0, R1
  CMP R0, 0
  JZ t_ls_all
  MOV R1, t_nodir
  CALL g_puts
  CALL t_nl
  RET
t_ls_all:
  MOV R0, 0
  STORE [t_filt], R0
t_ls_walk:
  MOV R1, 5
  MOV R2, 0
  CALL fs_seek
  MOV R2, 0x9000
  MOV R7, 512
t_lw_rd:
  CMP R7, 0
  JZ t_lw_go
  CALL fs_read
  STX R2, R0
  INC R2
  DEC R7
  JMP t_lw_rd
t_lw_go:
  MOV R7, 0
t_lw_e:
  CMP R7, 16
  JNC t_lw_x
  CALL u_entry_addr
  PUSH R4
  LDX R1, R4
  CMP R1, 0
  JZ t_lw_next
  POP R4
  PUSH R4
  LOAD R0, [t_filt]
  CMP R0, 0
  JZ t_lw_show
  CMP R0, 1
  JNZ t_lw_fu
  MOV R1, t_p_sys
  MOV R2, 7
  JMP t_lw_pf
t_lw_fu:
  MOV R1, t_p_usr
  MOV R2, 5
t_lw_pf:
  MOV R5, 0
t_lw_pc:
  CMP R5, R2
  JNC t_lw_dir
  MOV R0, R4
  ADD R0, R5
  LDX R0, R0
  MOV R6, R0
  MOV R0, R1
  ADD R0, R5
  LDX R0, R0
  CMP R0, R6
  JNZ t_lw_next
  INC R5
  JMP t_lw_pc
t_lw_dir:
  MOV R0, R4
  ADD R0, R5
t_lw_sl:
  LDX R6, R0
  CMP R6, 0
  JZ t_lw_show
  CMP R6, 47
  JZ t_lw_next
  INC R0
  JMP t_lw_sl
t_lw_show:
  PUSH R7
  MOV R5, 22
  CALL u_entry_u16
  PUSH R1
  MOV R1, R4
  CALL g_puts
  MOV R0, 32
  CALL g_putc
  POP R1
  CALL g_print_u16
  MOV R0, 66
  CALL g_putc
  CALL t_nl
  POP R7
  JMP t_lw_next
t_lw_next:
  POP R0
  INC R7
  JMP t_lw_e
t_lw_x:
  RET

func t_c_cat:
  CALL t_argaddr
  MOV R2, R1
  LDX R0, R2
  CMP R0, 0
  JZ t_cat_u
  CALL t_resolve
  CALL fs_find
  CMP R0, 1
  JNZ t_cat_nf
  MOV R6, R2
  MOV R4, 0x8000
  CALL fs_load
  MOV R3, 0
  MOV R2, 0x8000
t_cat_l:
  CMP R3, R6
  JNC t_cat_e
  LDX R0, R2
  CMP R0, 10
  JZ t_cat_nl
  CMP R0, 13
  JZ t_cat_nx
  PUSH R6
  CALL g_putc
  POP R6
  JMP t_cat_nx
t_cat_nl:
  CALL t_nl
t_cat_nx:
  INC R2
  INC R3
  JMP t_cat_l
t_cat_e:
  CALL t_nl
  RET
t_cat_u:
  MOV R1, t_usage
  CALL g_puts
  CALL t_nl
  RET
t_cat_nf:
  MOV R1, t_nofile
  CALL g_puts
  CALL t_nl
  RET

var t_n = 0;
var t_cwd = 0;
var t_filt = 0;
var t_blink = 0;
var t_vf = 0;
var t_vprev = 0;
byte t_line[64];
byte t_path[24];

string t_ps1 = "NEXOS-# ";
string t_b1 = "NEXOS 1.0 TTY";
string t_b2 = "TYPE HELP FOR COMMANDS";
string t_h1 = "COMMANDS:";
string t_h2 = "HELP LS DIR CD CAT TYPE ECHO CLEAR CLS VER REBOOT";
string t_h3 = "LS (SYSTEM|USER) - LIST FILES";
string t_h4 = "CD SYSTEM|USER|.. - CHANGE DIR";
string t_h5 = "CAT FILE - SHOW FILE";
string t_h6 = "ECHO TEXT - PRINT TEXT";
string t_h7 = "CLEAR - CLEAR, VER - VERSION, REBOOT - RESTART";
string t_v1 = "NEXOS 1.0";
string t_v2 = "NEXFS 1.0";
string t_unk = "UNKNOWN COMMAND: ";
string t_nofile = "FILE NOT FOUND";
string t_nodir = "NO SUCH DIR";
string t_usage = "USAGE: CAT FILE";
string t_p_sys = "SYSTEM/";
string t_p_usr = "USER/";
string t_d_sys = "SYSTEM";
string t_d_usr = "USER";
string t_d_up = "..";
string t_d_root = "/";
string t_w_help = "HELP";
string t_w_ls = "LS";
string t_c_dir = "DIR";
string t_w_cd = "CD";
string t_w_cat = "CAT";
string t_c_type = "TYPE";
string t_w_echo = "ECHO";
string t_w_clear = "CLEAR";
string t_c_cls = "CLS";
string t_w_ver = "VER";
string t_w_reboot = "REBOOT";
