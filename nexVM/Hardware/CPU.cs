using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;

namespace nexVM.Hardware
{
    // Gerçek bilgisayar gibi: tek 64KB adres alanı, kod da veri de bellekte (von Neumann).
    // CPU ham byte okur, Decode eder, cycle sayar. HZ = cycle/sn.
    // Vektörler: 0xFFFC RESET, 0xFFFE IRQ. Stack: 0x0100 sayfası, SP 8-bit (6502 usulü).
    public class CPU
    {
        public int HZ;
        public int BITS = 16;

        public byte[] Mem = new byte[65536]; // birleşik bellek: kod + veri + vektör
        public RAM Ram = new();              // düşük 8KB çip: 0x0000-0x1FFF
        public GPU? Gpu;
        public IO Io = new();                // 6 slotlu sanal IO (klavye/mouse/ROM — host yok)

        public int PC = 0x0200;
        public byte SP = 0xFF;
        public bool Halted = false;

        // Kesme: VBLANK/GPU hattı. CLI açar, SEI kapatır, RTI döner.
        public bool IE = false;
        public volatile bool IrqPending;

        public bool ZeroFlag = false;
        public bool CarryFlag = false;
        public bool SignFlag = false;
        public bool OverflowFlag = false;

        public ushort[] Registers = new ushort[16];
        public long TotalCycles;

        public bool TraceR1 = true;
        public int TraceEvery = 1;
        public bool RanShader;
        private int _loadedShader = -1;
        private readonly byte[] _fetch = new byte[4];

        public CPU(int __HZ__ = 1000000, bool traceR1 = true, int traceEvery = 1)
        {
            HZ = __HZ__;
            TraceR1 = traceR1;
            TraceEvery = traceEvery < 1 ? 1 : traceEvery;
        }

        // ---- bus: okuma/yazma tek kapıdan olur (MMIO + düşük RAM yönlendirmeli) ----

        public byte Rb(int addr)
        {
            addr &= 0xFFFF;
            if (addr < 0x2000) return Ram.Read(addr);
            if (addr >= 0xFE00 && addr < 0xFFFC) return PortRead(addr & 0xFF);
            return Mem[addr];
        }

        public void Wb(int addr, byte v)
        {
            addr &= 0xFFFF;
            if (addr < 0x2000) { Ram.Write(addr, v); return; }
            if (addr >= 0xFE00 && addr < 0xFFFC) { PortWrite(addr & 0xFF, v); return; }
            Mem[addr] = v;
        }

        public ushort Rb16(int addr) => (ushort)(Rb(addr) | (Rb(addr + 1) << 8));
        public void Wb16(int addr, ushort v) { Wb(addr, (byte)v); Wb(addr + 1, (byte)(v >> 8)); }

        // ---- portlar (IN/OUT ve MMIO aynası) ----

        public byte PortRead(int p)
        {
            var g = Gpu;
            int q = p & 0xFF;
            if ((q >= 0x30 && q <= 0x3F) || q == IO.P_SER_DATA || q == IO.P_SER_STAT) return Io.ReadPort(q);
            // Metin katmanı (0x19-0x1E) + sistem bilgisi (0x20-0x27): hepsi sanal donanım.
            if (q is >= 0x19 and <= 0x1E && g != null)
            {
                return q switch
                {
                    0x19 => (byte)g.CursorCol,
                    0x1A => (byte)g.CursorRow,
                    0x1C => g.TextAttr,
                    0x1E => 1,
                    _ => 0, // 0x1B/0x1D yazmaçları okunmaz
                };
            }
            if (q is >= 0x20 and <= 0x27)
            {
                return q switch
                {
                    0x20 => 64,                        // RAM: 64 KB
                    0x21 => 0x00,                      // VRAM KB LO (1024 = 0x0400)
                    0x22 => 0x04,                      // VRAM KB HI
                    0x23 => (byte)(g != null ? g.VramPct() : 0), // VRAM doluluk %
                    0x24 => 1,                         // CPU model: 1 = NEX-1
                    0x25 => (byte)((HZ / 1000) & 255), // HZ KHZ lo
                    0x26 => (byte)(((HZ / 1000) >> 8) & 255), // HZ KHZ hi
                    _ => 0,                            // 0x27 rezerve
                };
            }
            return q switch
            {
                0x00 => (byte)(g != null ? g.Frame : 0),
                0x01 => (byte)(g != null ? g.Frame >> 8 : 0),
                0x02 => (byte)(g != null && g.VBlank ? 1 : 0),
                0x03 => (byte)(IrqPending ? 1 : 0),
                0x04 => (byte)((g != null && g.Busy ? 1 : 0) | (g != null && g.Done ? 2 : 0)),
                0x10 => (byte)(g != null ? g.Mode : 0),
                0x11 => (byte)(g != null ? g.ActiveColor : 0),
                _ => 0
            };
        }

        public void PortWrite(int p, byte v)
        {
            int q = p & 0xFF;
            if ((q >= 0x30 && q <= 0x3F) || q == IO.P_REBOOT || q == IO.P_SER_DATA) { Io.WritePort(q, v); return; }
            var g = Gpu;
            if (q is >= 0x19 and <= 0x1D && g != null)
            {
                switch (q)
                {
                    case 0x19: g.CursorCol = v % GPU.TextCols; break;
                    case 0x1A: g.CursorRow = v % GPU.TextRows; break;
                    case 0x1B: g.TextPut(v); break;
                    case 0x1C: g.TextAttr = (byte)(v & 15); break;
                    case 0x1D:
                        if (v == 1) g.TextClear();
                        else if (v == 2) g.RenderTextOverlay();
                        break;
                }
                return;
            }
            switch (p & 0xFF)
            {
                case 0x05: if (g != null) g.Done = false; break;
                case 0x10: g?.SetMode(v); break;
                case 0x11: if (g != null) g.ActiveColor = (byte)(v & 15); break;
                case 0x12: if (g != null) g.LatchXLo = v; break;
                case 0x13:
                    if (g != null)
                    {
                        g.LatchX = g.LatchXLo | (v << 8);
                    }
                    break;
                case 0x14: if (g != null) g.LatchYLo = v; break;
                case 0x15:
                    if (g != null)
                    {
                        g.LatchY = g.LatchYLo | (v << 8);
                        if (g.GraphicsMode) g.PutPixelIndexed(g.LatchX, g.LatchY, g.ActiveColor);
                    }
                    break;
                case 0x16: if (g != null) g.PalIdx = (byte)(v & 15); break;
                case 0x17: if (g != null) g.PalLo = v; break;
                case 0x18: g?.SetPalette(g.PalIdx, (ushort)(g.PalLo | (v << 8))); break;
            }
        }

        // ---- stack sayfası ----

        private void PushByte(byte b) { Wb(0x0100 + SP, b); SP--; }
        private byte PopByte() { SP++; return Rb(0x0100 + SP); }
        private void Push16(ushort v) { PushByte((byte)(v >> 8)); PushByte((byte)v); }
        private ushort Pop16() { byte lo = PopByte(); byte hi = PopByte(); return (ushort)(lo | (hi << 8)); }

        private byte FlagsByte() => (byte)((ZeroFlag ? 1 : 0) | (CarryFlag ? 2 : 0)
            | (SignFlag ? 4 : 0) | (OverflowFlag ? 8 : 0) | (IE ? 0x80 : 0));

        private void LoadFlags(byte f)
        {
            ZeroFlag = (f & 1) != 0;
            CarryFlag = (f & 2) != 0;
            SignFlag = (f & 4) != 0;
            OverflowFlag = (f & 8) != 0;
            IE = (f & 0x80) != 0;
        }

        // ---- yükleme / sıfırlama ----

        public void Reset()
        {
            PC = Rb16(0xFFFC);
            SP = 0xFF;
            IE = false;
            Halted = false;
            ZeroFlag = CarryFlag = SignFlag = OverflowFlag = false;
            RanShader = false;
            _loadedShader = -1;
            TotalCycles = 0;
            Array.Clear(Registers);
        }

        public void Load(AsmProgram p)
        {
            if (p.LoadAddress < 0 || p.LoadAddress + p.Image.Length > 0xFE00)
                throw new Exception("Program MMIO ile çakışır");
            Array.Clear(Mem);
            Array.Clear(Registers);
            Ram.Clear();
            for (int i = 0; i < p.Image.Length; i++) Wb(p.LoadAddress + i, p.Image[i]);
            Mem[0xFFFC] = (byte)p.EntryPoint;
            Mem[0xFFFD] = (byte)(p.EntryPoint >> 8);
            Mem[0xFFFE] = 0;
            Mem[0xFFFF] = 0;
            Reset();
        }

        public void LoadAsm(string source) => Load(ISA.Assemble(source));

        // Asmbelly (C-benzeri) yükleme: ön-yüzden geçirip kur.
        public void LoadAsmbelly(string asmbellySrc, int loadAddress = 0x0200)
            => Load(Asmbelly.Assemble(asmbellySrc, loadAddress));

        public void LoadBinary(byte[] nxb)
        {
            var (img, load, entry) = ISA.ParseBinary(nxb);
            var p = new AsmProgram { Image = img, LoadAddress = load, EntryPoint = entry };
            Load(p);
        }

        // Floppy boot — ZORUNLU okuma: ilk 512 byte (büyü NXF1 + 0x55AA) doğrulanmadan
        // sistem açılmaz. Hangi kod nereye: başlıktaki progLoad/progEntry kullanılır.
        // Shader floppy'den gelir; host dosyası okunmaz (imaj zaten VM'ye verilmiş olmalı).
        public void BootFloppy(FloppyDisk f, int slot = 3)
        {
            if (f == null) throw new Exception("Floppy takılı değil");
            byte[] must = f.ReadMandatory(); // ilk 512 — zorunlu
            if (must.Length < 512) throw new Exception("Boot sektörü eksik");
            if (must[0] != 'N' || must[1] != 'X' || must[2] != 'F' || must[3] != '1')
                throw new Exception("Floppy büyüsü bozuk (NXF1) — boot reddedildi");
            if (must[510] != 0x55 || must[511] != 0xAA)
                throw new Exception("Boot imzası bozuk (0x55AA) — boot reddedildi");
            Io.Attach(slot, f);
            if (f.ProgImage.Length == 0) throw new Exception("Floppy'de program yok");
            if (f.ProgLoad + f.ProgImage.Length > 0xFE00)
                throw new Exception("Floppy programı MMIO ile çakışır");
            Array.Clear(Mem);
            Array.Clear(Registers);
            Ram.Clear();
            for (int i = 0; i < f.ProgImage.Length; i++) Wb(f.ProgLoad + i, f.ProgImage[i]);
            Mem[0xFFFC] = (byte)f.ProgEntry;
            Mem[0xFFFD] = (byte)(f.ProgEntry >> 8);
            Mem[0xFFFE] = 0;
            Mem[0xFFFF] = 0;
            Reset();
        }

        private ushort Operand(Instruction ins)
            => ins.UseImm ? ins.Imm : Registers[ins.Src];

        private void SetFlags(int result, bool carry)
        {
            ushort r = (ushort)(result & 0xFFFF);
            ZeroFlag = r == 0;
            SignFlag = (r & 0x8000) != 0;
            CarryFlag = carry;
        }

        private static (byte R, byte G, byte B) Rgb565To888(ushort c)
        {
            int r5 = (c >> 11) & 31, g6 = (c >> 5) & 63, b5 = c & 31;
            return ((byte)(r5 * 255 / 31), (byte)(g6 * 255 / 63), (byte)(b5 * 255 / 31));
        }

        private string ReadCString(int addr)
        {
            var b = new List<byte>();
            for (int i = 0; i < 16384; i++)
            {
                byte c = Rb(addr + i);
                if (c == 0) break;
                b.Add(c);
            }
            return Encoding.ASCII.GetString(b.ToArray());
        }

        // ---- çalıştırma ----

        // Senkron reboot: konuk OUT 0x64,0xFE yazınca Io.RebootRequested kurulur.
        // Host (MotherBoard) buraya PowerOn bağlar; işlem TAM komut sınırında,
        // CPU'nun kendi hattında olur — pencereli koşuda thread yarışı olmaz.
        public Action? RebootHandler;

        public int Step()
        {
            if (Halted) return 1;
            if (Io.RebootRequested)
            {
                Io.RebootRequested = false;
                RebootHandler?.Invoke();
                if (Halted) return 1;
            }
            if (IE && IrqPending)
            {
                IrqPending = false;
                PushByte((byte)(PC >> 8));
                PushByte((byte)PC);
                PushByte(FlagsByte());
                IE = false;
                PC = Rb16(0xFFFE);
                TotalCycles += 7;
                return 7;
            }
            _fetch[0] = Rb(PC);
            _fetch[1] = Rb(PC + 1);
            _fetch[2] = Rb(PC + 2);
            _fetch[3] = Rb(PC + 3);
            Instruction ins;
            int size;
            try
            {
                var r = ISA.Decode(_fetch, 0);
                ins = r.Ins; size = r.Size;
            }
            catch (Exception ex)
            {
                // Geçersiz opcode: işlenmeyen thread-crash yerine tanılı halt.
                // (Decode yerel tamponda çözdüğü için kendi mesajındaki adres
                // 0x0000 görünür; gerçek PC'yi burada basarız.)
                Console.Error.WriteLine($"CPU FAULT: {ex.Message} (gerçek PC=0x{PC & 0xFFFF:X4} bayt={_fetch[0]:X2} {_fetch[1]:X2} {_fetch[2]:X2} {_fetch[3]:X2})");
                Halted = true;
                return 1;
            }
            PC = (PC + size) & 0xFFFF;
            int c = Execute(ins);
            TotalCycles += c;
            return c;
        }

        // HZ = cycle/sn: 10ms'lik cycle dilimleri halinde koş, kalanı bekle.
        public void Run() => Run(long.MaxValue, TraceR1, TraceEvery);

        public void Run(long maxSteps, bool traceR1 = true, int traceEvery = 1)
        {
            if (traceEvery < 1) traceEvery = 1;
            if (HZ <= 0)
            {
                long steps = 0;
                while (!Halted && steps < maxSteps)
                {
                    Step();
                    steps++;
                    if (traceR1 && steps % traceEvery == 0)
                        Console.WriteLine($"R1={Registers[1]}");
                }
                return;
            }

            long chunkCycles = Math.Clamp(HZ / 100L, 1000L, 100000L);
            double freq = Stopwatch.Frequency;
            double secPerCycle = 1.0 / HZ;
            long t0 = Stopwatch.GetTimestamp();
            long steps2 = 0;

            while (!Halted && steps2 < maxSteps)
            {
                long budget = TotalCycles + chunkCycles;
                while (!Halted && TotalCycles < budget && steps2 < maxSteps)
                {
                    Step();
                    steps2++;
                    if (traceR1 && steps2 % traceEvery == 0)
                        Console.WriteLine($"R1={Registers[1]}");
                }
                if (Halted || steps2 >= maxSteps) break;

                long target = t0 + (long)(TotalCycles * secPerCycle * freq);
                long now;
                while ((now = Stopwatch.GetTimestamp()) < target)
                {
                    double remainMs = (target - now) * 1000.0 / freq;
                    if (remainMs > 2.0) Thread.Sleep(1);
                    else if (remainMs > 0.5) Thread.Sleep(0);
                    else Thread.SpinWait(200);
                }
            }
        }

        public int Execute(Instruction ins)
        {
            int cycles = ISA.Cycles(ins.Op);
            switch (ins.Op)
            {
                case Opcode.NOP: break;

                case Opcode.MOV:
                    Registers[ins.Dst] = Operand(ins);
                    break;

                case Opcode.ADD:
                {
                    int r = Registers[ins.Dst] + Operand(ins);
                    bool carry = r > 0xFFFF;
                    bool ov = ((Registers[ins.Dst] ^ (ushort)r) & (Operand(ins) ^ (ushort)r) & 0x8000) != 0;
                    Registers[ins.Dst] = (ushort)r;
                    SetFlags(r, carry);
                    OverflowFlag = ov;
                    break;
                }

                case Opcode.SUB:
                case Opcode.CMP:
                {
                    int sub = Registers[ins.Dst] - Operand(ins);
                    bool borrow = Registers[ins.Dst] < Operand(ins);
                    bool ov = ((Registers[ins.Dst] ^ Operand(ins)) & (Registers[ins.Dst] ^ (ushort)sub) & 0x8000) != 0;
                    if (ins.Op == Opcode.SUB) Registers[ins.Dst] = (ushort)sub;
                    SetFlags(sub, borrow);
                    OverflowFlag = ov;
                    break;
                }

                case Opcode.MUL:
                {
                    int r = Registers[ins.Dst] * Operand(ins);
                    Registers[ins.Dst] = (ushort)r;
                    SetFlags(r, r > 0xFFFF);
                    break;
                }

                case Opcode.DIV:
                {
                    ushort d = Operand(ins);
                    if (d == 0) { ZeroFlag = true; CarryFlag = true; break; }
                    Registers[ins.Dst] = (ushort)(Registers[ins.Dst] / d);
                    SetFlags(Registers[ins.Dst], false);
                    break;
                }

                case Opcode.MOD:
                {
                    ushort d = Operand(ins);
                    if (d == 0) { ZeroFlag = true; CarryFlag = true; break; }
                    Registers[ins.Dst] = (ushort)(Registers[ins.Dst] % d);
                    SetFlags(Registers[ins.Dst], false);
                    break;
                }

                case Opcode.INC:
                    Registers[ins.Dst]++;
                    SetFlags(Registers[ins.Dst], Registers[ins.Dst] == 0);
                    break;

                case Opcode.DEC:
                    Registers[ins.Dst]--;
                    SetFlags(Registers[ins.Dst], Registers[ins.Dst] == 0xFFFF);
                    break;

                case Opcode.AND:
                    Registers[ins.Dst] &= Operand(ins);
                    SetFlags(Registers[ins.Dst], false);
                    break;

                case Opcode.OR:
                    Registers[ins.Dst] |= Operand(ins);
                    SetFlags(Registers[ins.Dst], false);
                    break;

                case Opcode.XOR:
                    Registers[ins.Dst] ^= Operand(ins);
                    SetFlags(Registers[ins.Dst], false);
                    break;

                case Opcode.NOT:
                    Registers[ins.Dst] = (ushort)~Registers[ins.Dst];
                    SetFlags(Registers[ins.Dst], false);
                    break;

                case Opcode.TEST:
                {
                    // Mantıksal AND ama yazmaz — sadece bayrak (C'de `if (a & b)` gibi).
                    int r = Registers[ins.Dst] & Operand(ins);
                    SetFlags(r, false);
                    bool ov = false;
                    OverflowFlag = ov;
                    break;
                }

                case Opcode.SHL:
                    Registers[ins.Dst] = (ushort)(Registers[ins.Dst] << (ins.Imm & 31));
                    SetFlags(Registers[ins.Dst], false);
                    break;

                case Opcode.SHR:
                    Registers[ins.Dst] = (ushort)(Registers[ins.Dst] >> (ins.Imm & 31));
                    SetFlags(Registers[ins.Dst], false);
                    break;

                case Opcode.JMP: PC = ins.Imm; break;
                case Opcode.JZ: if (ZeroFlag) { PC = ins.Imm; cycles++; } break;
                case Opcode.JNZ: if (!ZeroFlag) { PC = ins.Imm; cycles++; } break;
                case Opcode.JC: if (CarryFlag) { PC = ins.Imm; cycles++; } break;
                case Opcode.JNC: if (!CarryFlag) { PC = ins.Imm; cycles++; } break;
                case Opcode.JE: if (ZeroFlag) { PC = ins.Imm; cycles++; } break;
                case Opcode.JNE: if (!ZeroFlag) { PC = ins.Imm; cycles++; } break;
                case Opcode.JGT: if (!ZeroFlag && SignFlag == OverflowFlag) { PC = ins.Imm; cycles++; } break;
                case Opcode.JLT: if (SignFlag != OverflowFlag) { PC = ins.Imm; cycles++; } break;
                case Opcode.JGE: if (SignFlag == OverflowFlag) { PC = ins.Imm; cycles++; } break;
                case Opcode.JLE: if (ZeroFlag || SignFlag != OverflowFlag) { PC = ins.Imm; cycles++; } break;

                case Opcode.CALL:
                    Push16((ushort)PC);
                    PC = ins.Imm;
                    break;

                case Opcode.RET:
                    PC = Pop16();
                    break;

                case Opcode.PUSH:
                    Push16(ins.UseImm ? ins.Imm : Registers[ins.Dst]);
                    break;

                case Opcode.POP:
                    Registers[ins.Dst] = Pop16();
                    break;

                case Opcode.LOAD:
                    Registers[ins.Dst] = Rb(ins.Imm);
                    break;

                case Opcode.STORE:
                    Wb(ins.Imm, (byte)(Registers[ins.Dst] & 0xFF));
                    break;

                case Opcode.LDR:
                    Registers[ins.Dst] = Ram.Read(ins.Imm & 0x1FFF);
                    break;

                case Opcode.STR:
                    Ram.Write(ins.Imm & 0x1FFF, (byte)(Registers[ins.Dst] & 0xFF));
                    break;

                case Opcode.LDX:
                    Registers[ins.Dst] = Rb(Registers[ins.Src]);
                    break;

                case Opcode.STX:
                    Wb(Registers[ins.Dst], (byte)(Registers[ins.Src] & 0xFF));
                    break;

                case Opcode.CLI: IE = true; break;
                case Opcode.SEI: IE = false; break;
                case Opcode.RTI:
                {
                    byte f = PopByte();
                    ushort pc = Pop16();
                    LoadFlags(f);
                    PC = pc;
                    break;
                }

                case Opcode.IN:
                    Registers[ins.Dst] = PortRead(ins.Imm & 0xFF);
                    break;

                case Opcode.OUT:
                    PortWrite(ins.Imm & 0xFF, (byte)(Registers[ins.Dst] & 0xFF));
                    break;

                case Opcode.PIX:
                {
                    if (Gpu is not { GraphicsMode: true }) break;
                    var (r, g, b) = Rgb565To888(ins.Imm);
                    Gpu.PutPixel(Registers[ins.Dst], Registers[ins.Src], r, g, b);
                    break;
                }

                case Opcode.MODE:
                    Gpu?.SetMode((byte)ins.Imm);
                    break;

                case Opcode.SETC:
                    if (Gpu != null) Gpu.ActiveColor = (byte)(ins.Imm & 15);
                    break;

                case Opcode.SETCR:
                    if (Gpu != null) Gpu.ActiveColor = (byte)(Registers[ins.Dst] & 15);
                    break;

                case Opcode.JMPR: PC = Registers[ins.Dst]; break;

                case Opcode.PLOT:
                    if (Gpu is not { GraphicsMode: true }) break;
                    Gpu.PutPixelIndexed(Registers[ins.Dst], Registers[ins.Src], Gpu.ActiveColor);
                    break;

                case Opcode.CLS:
                {
                    ushort c = ins.UseImm ? ins.Imm : (ushort)0;
                    var (r, g, b) = Rgb565To888(c);
                    Gpu?.Clear(r, g, b);
                    break;
                }

                case Opcode.PAL:
                    Gpu?.SetPalette(ins.Dst, ins.Imm);
                    break;

                case Opcode.SHDR:
                    RanShader = true;
                    if (Gpu != null)
                    {
                        if (ins.UseImm && ins.Imm != _loadedShader)
                        {
                            Gpu.LoadShader(ReadCString(ins.Imm));
                            _loadedShader = ins.Imm;
                        }
                        Gpu.Pending = true; // GPU kendi hattında asenkron koşturur
                    }
                    break;

                case Opcode.SHDU:
                    if (Gpu != null) Gpu.Uniforms[ins.Dst & 15] = Registers[ins.Src];
                    break;

                case Opcode.HLT: Halted = true; break;
            }
            return cycles;
        }
    }
}
