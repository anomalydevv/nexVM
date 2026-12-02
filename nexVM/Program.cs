using nexVM.Hardware;
using System.IO;

namespace nexVM
{
    internal class Program
    {
        static bool s_debug; // --debug: guest seri logunu (OUT 0x60) konsola basar
        static void WireSerLog(nexVM.Hardware.IO io)
        {
            if (s_debug) io.SerLog = line => Console.WriteLine("[SER] " + line);
        }

        static int Main(string[] args)
        {
            s_debug = args.Contains("--debug");
            if (args.Contains("--selftest"))
                return SelfTest();
            if (args.Contains("--demo"))
            {
                Demo();
                return 0;
            }
            int bi = Array.IndexOf(args, "--boot");
            if (bi >= 0 && bi + 1 < args.Length)
                return BootFloppy(args[bi + 1]);
            int bb = Array.IndexOf(args, "--bios-headless");
            if (bb >= 0 && bb + 2 < args.Length)
                return BiosHeadless(args[bb + 1], args[bb + 2], bb + 3 < args.Length ? args[bb + 3] : null);
            int br = Array.IndexOf(args, "--bios");
            if (br >= 0 && br + 1 < args.Length)
                return BiosRun(args[br + 1]);
            // Varsayılan açılış: anakart + BIOS (dönen küp artık --demo ile).
            return BiosRun(FindBiosRom());
        }

        // Bios.rom'u bul: önce CWD, sonra exe dizininden yukarı yürür (VS F5 dahil).
        static string FindBiosRom()
        {
            string[] bases = { Environment.CurrentDirectory, AppContext.BaseDirectory };
            foreach (var b in bases)
            {
                string? d = b;
                for (int i = 0; i < 6 && d != null; i++)
                {
                    string c = Path.Combine(d, "X_BIOS", "Bios.rom");
                    if (File.Exists(c)) return c;
                    d = Path.GetDirectoryName(d);
                }
            }
            return Path.Combine("X_BIOS", "Bios.rom");
        }

        // Dosyadaki floppy'den boot (zorunlu 512B kontrolü CPU.BootFloppy'de).
        static int BootFloppy(string path)
        {
            var f = Hardware.FloppyDisk.LoadFile(path);
            var cpu = new CPU(0, traceR1: false) { Gpu = new GPU(600, 400) };
            WireSerLog(cpu.Io);
            cpu.Io.PushKeyBinary("01000001");
            cpu.BootFloppy(f, slot: 3);
            int guard = 0;
            while (!cpu.Halted && guard++ < 10000000) cpu.Step();
            Console.WriteLine($"BOOT {path} Halted={cpu.Halted} PC=0x{cpu.PC:X4} R0={cpu.Registers[0]} R3={cpu.Registers[3]}");
            return cpu.Halted ? 0 : 1;
        }

        // Anakart + BIOS ROM ile açılış (pencereli, VBLANK senkron).
        static int BiosRun(string romPath)
        {
            var mb = new Hardware.MotherBoard(600, 400, 10000000);
            WireSerLog(mb.Cpu.Io);
            mb.InsertBios(new Hardware.ROM("bios", System.IO.File.ReadAllBytes(romPath)));
            AttachFloppies(mb);
            AttachHdds(mb);
            mb.PowerOn();
            var monitor = new Hardware.Monitor(mb.Gpu, windowWidth: 1200, windowHeight: 800, pixelSize: 2);
            monitor.KeyboardFeed = mb.Cpu.Io;
            monitor.VBlankPulse = on =>
            {
                mb.Gpu.VBlank = on;
                if (on) mb.Cpu.IrqPending = true;
            };
            monitor.Start();
            var ct = new Thread(mb.Cpu.Run) { IsBackground = true, Name = "nexVM-BIOS" };
            ct.Start();
            while (monitor.IsRunning)
                Thread.Sleep(100);
            monitor.Stop();
            mb.Hdd?.Flush();
            Console.WriteLine($"BIOS Halted={mb.Cpu.Halted} PC=0x{mb.Cpu.PC:X4} Frame={mb.Gpu.Frame} Cycles={mb.Cpu.TotalCycles}");
            return 0;
        }

        // Slots/*.floppy imajlarını ada göre slotlara takar (SLOT3.testos.floppy -> 3).
        // Ortam takma işlemidir (gerçekte disket sürmek gibi); VM koşarken host okunmaz.
        static void AttachFloppies(Hardware.MotherBoard mb)
        {
            string? dir = null;
            foreach (var b in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
            {
                string? d = b;
                for (int i = 0; i < 6 && d != null; i++)
                {
                    string c = Path.Combine(d, "Slots");
                    if (Directory.Exists(c)) { dir = c; break; }
                    d = Path.GetDirectoryName(d);
                }
                if (dir != null) break;
            }
            if (dir == null) return;
            foreach (var f in Directory.GetFiles(dir, "SLOT*.floppy").OrderBy(x => x))
            {
                string n = Path.GetFileName(f).ToUpperInvariant();
                if (n.Length < 5 || n[4] < '0' || n[4] > '5') continue;
                int slot = n[4] - '0';
                try
                {
                    var fd = Hardware.FloppyDisk.LoadFile(f);
                    if (mb.Slots.GetSlot(slot) != null)
                        Console.WriteLine($"SLOT{slot} dolu, {n} atlandi (once takilan gecerli)");
                    else
                    {
                        mb.AttachDevice(slot, fd);
                        Console.WriteLine($"SLOT{slot}: {n} [{fd.Label}] takildi");
                    }
                }
                catch (Exception e) { Console.WriteLine($"SLOT{slot} {n} bozuk: {e.Message}"); }
            }
        }

        // Slots/*.hdd imajını takar (HDD0.hdd -> ilk bulunan). Yoksa 8MB üretir.
        // VM koşarken host okunmaz; imaj önceden dosyadan yüklenir, çıkışta flush'lanır.
        static void AttachHdds(Hardware.MotherBoard mb)
        {
            string? dir = null;
            foreach (var b in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
            {
                string? d = b;
                for (int i = 0; i < 6 && d != null; i++)
                {
                    string c = Path.Combine(d, "Slots");
                    if (Directory.Exists(c)) { dir = c; break; }
                    d = Path.GetDirectoryName(d);
                }
                if (dir != null) break;
            }
            if (dir == null)
            {
                dir = Path.Combine(Environment.CurrentDirectory, "Slots");
                Directory.CreateDirectory(dir);
            }
            var files = Directory.GetFiles(dir, "*.hdd").OrderBy(x => x).ToArray();
            string path = files.Length > 0 ? files[0] : Path.Combine(dir, "HDD0.hdd");
            try
            {
                Hardware.HardDisk hdd;
                if (File.Exists(path)) hdd = Hardware.HardDisk.LoadFile(path);
                else { hdd = Hardware.HardDisk.Format("NEXHD", path); hdd.Flush(); }
                mb.AttachHdd(hdd);
                Console.WriteLine($"HDD: {Path.GetFileName(path)} [{hdd.Label}] takildi (8MB)");
            }
            catch (Exception e) { Console.WriteLine($"HDD {path} bozuk: {e.Message}"); }
        }

        // Penceresiz BIOS kanıtı: headless koş, metin tamponunu + VRAM'ı dök.
        static int BiosHeadless(string romPath, string stepsStr, string? key)
        {
            if (!long.TryParse(stepsStr, out long steps)) steps = 3000000;
            var mb = new Hardware.MotherBoard(600, 400, 1000000);
            WireSerLog(mb.Cpu.Io);
            mb.InsertBios(new Hardware.ROM("bios", System.IO.File.ReadAllBytes(romPath)));
            AttachFloppies(mb);
            AttachHdds(mb);
            mb.PowerOn();
            // Boşta bekleyen BIOS'a tuş ver (örn. "2" veya "0x4D" = sağ ok):
            // virgülle ayrılmış liste, her öğe ya karakter ya 0x.. baytıdır.
            // "ADIM@tuş" biçimi gecikmeli verir (örn. "5000000@H"): splash
            // gibi erken tüketen ekranlar atlanır, kurulum-sonrası TTY kanıtı için.
            var delayed = new System.Collections.Generic.List<(long, byte)>();
            if (key != null)
            {
                foreach (var tok in key.Split(','))
                {
                    string k = tok.Trim();
                    if (k.Length == 0) continue;
                    long at = 0;
                    int ai = k.IndexOf('@');
                    if (ai >= 0)
                    {
                        if (!long.TryParse(k[..ai], out at)) at = 0;
                        k = k[(ai + 1)..].Trim();
                        if (k.Length == 0) continue;
                    }
                    byte b = k.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                        ? Convert.ToByte(k[2..], 16) : (byte)k[0];
                    if (ai >= 0) delayed.Add((at, b));
                    else mb.Slots.PushKey(b);
                }
                delayed.Sort((x, y) => x.Item1.CompareTo(y.Item1));
            }
            long n = 0;
            int di = 0;
            while (!mb.Cpu.Halted && n++ < steps)
            {
                while (di < delayed.Count && n >= delayed[di].Item1)
                    mb.Slots.PushKey(delayed[di++].Item2);
                mb.Cpu.Step();
                // Penceresizde VBLANK palsi yok: 60Hz kare sayacini burada
                // ilerlet (acilis 3sn sayaci FRAME portunu okur).
                if ((n % 4000) == 0) mb.Gpu.Frame++;
            }
            long vpix = 0;
            for (int i = 0; i < mb.Gpu.FrameBytes; i += 3)
                if (mb.Gpu.VRAM[i] != 0 || mb.Gpu.VRAM[i + 1] != 0 || mb.Gpu.VRAM[i + 2] != 0) vpix++;
            var sb = new System.Text.StringBuilder();
            for (int r = 0; r < Hardware.GPU.TextRows; r++)
            {
                int last = -1;
                for (int c = 0; c < Hardware.GPU.TextCols; c++)
                    if (mb.Gpu.TextChars[r * Hardware.GPU.TextCols + c] != 0) last = c;
                if (last < 0) continue;
                sb.Append('[');
                sb.Append(r.ToString("D2"));
                sb.Append("] ");
                for (int c = 0; c <= last; c++)
                {
                    byte ch = mb.Gpu.TextChars[r * Hardware.GPU.TextCols + c];
                    sb.Append(ch == 0 ? ' ' : (char)ch);
                }
                sb.AppendLine();
            }
            Console.WriteLine($"STEPS={n} HALTED={mb.Cpu.Halted} PC=0x{mb.Cpu.PC:X4} VPIX={vpix}");
            Console.WriteLine($"REG R0={mb.Cpu.Registers[0]} R1={mb.Cpu.Registers[1]} R2={mb.Cpu.Registers[2]} R3={mb.Cpu.Registers[3]} KBDQ={mb.Cpu.Io.KbdCount}");
            Console.WriteLine(sb.ToString());
            mb.Hdd?.Flush();
            return 0;
        }

        static void Demo()
        {
            var gpu = new GPU(600, 400);
            var monitor = new Hardware.Monitor(gpu, windowWidth: 1200, windowHeight: 800, pixelSize: 2);
            var cpu = new CPU(1000000, traceR1: false);
            WireSerLog(cpu.Io);
            cpu.Gpu = gpu;

            // VBLANK palsı: render hattı her frame başında yakar, CPU IRQ hattını görür.
            monitor.VBlankPulse = on =>
            {
                gpu.VBlank = on;
                if (on) cpu.IrqPending = true;
            };

            // NGP-1 "Dalga" ile dönen düz kırmızı küp. Assembly ana döngüyü kurar,
            // GPU'ya SHDR ile iş verir, gerçek makine gibi VBLANK + busy bekler.
            string src = @"
                SHADER kup
                a = t * 0.03
                ca = cos a
                sa = sin a
                b = t * 0.021
                cb = cos b
                sb = sin b
                hw = w * 0.5
                hh = h * 0.5
                dx = x - hw
                dy = hh - y
                dx = dx / 280
                dy = dy / 280
                dz = 1.3
                q3 = dy * cb
                q4 = dz * sb
                q5 = dy * sb
                q6 = dz * cb
                dy = q3 - q4
                dz = q5 + q6
                oy = sb * 4
                oz = cb * -4
                rx = ca * dx
                q1 = sa * dz
                rx = rx - q1
                rz = sa * dx
                q2 = ca * dz
                rz = rz + q2
                ox = oz * sa
                ox = 0 - ox
                oz = oz * ca
                m1x = -1 - ox
                p1x = 1 - ox
                tx1 = m1x / rx
                tx2 = p1x / rx
                tix = min tx1, tx2
                tax = max tx1, tx2
                m1y = -1 - oy
                p1y = 1 - oy
                ty1 = m1y / dy
                ty2 = p1y / dy
                tiy = min ty1, ty2
                tay = max ty1, ty2
                m1z = -1 - oz
                p1z = 1 - oz
                tz1 = m1z / rz
                tz2 = p1z / rz
                tiz = min tz1, tz2
                taz = max tz1, tz2
                tmin = max tix, tiy
                tmin = max tmin, tiz
                tmax = min tax, tay
                tmax = min tmax, taz
                e = tmax - tmin
                e = e * 50
                e = min e, 1
                e = max e, 0
                R = 255 * e
                G = 0
                B = 0
                END

                MODE 0x13
            k:
                IN R0, 4
                AND R0, 1
                JNZ k
                SHDR kup
            vb:
                IN R0, 2
                CMP R0, 0
                JZ vb
                JMP k
            ";

            cpu.LoadAsm(src);

            monitor.Start();
            var ct = new Thread(cpu.Run) { IsBackground = true, Name = "nexVM-CPU" };
            ct.Start();

            while (monitor.IsRunning)
                Thread.Sleep(100);

            monitor.Stop();
            Console.WriteLine($"Halted={cpu.Halted} PC=0x{cpu.PC:X4} Frame={gpu.Frame} Cycles={cpu.TotalCycles}");
        }

        // Penceresiz kanıt: binary fetch, von Neumann (SMC), .nxb turu, MMIO, IRQ.
        static int SelfTest()
        {
            int fails = 0;
            void Check(bool ok, string name)
            {
                Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
                if (!ok) fails++;
            }

            var gpu = new GPU(600, 400);
            var cpu = new CPU(0, traceR1: false);
            cpu.Gpu = gpu;

            string p1 = @"
                MOV R1, 10
                ADD R1, 5
                PUSH R1
                MOV R1, 0
                POP R1
                CALL fn
                JMP after
            fn:
                SUB R1, 5
                RET
            after:
                STORE [0x1000], R1
                LDR R2, [0x1000]
                SETC 2
                MOV R5, 10
                STORE [0xFE12], R5
                MOV R5, 0
                STORE [0xFE13], R5
                MOV R5, 20
                STORE [0xFE14], R5
                MOV R5, 0
                STORE [0xFE15], R5
                MOV R4, 1
            smc:
                ADD R4, 1
                HLT
            ";

            var prog = ISA.Assemble(p1);
            cpu.Load(prog);
            // Kendini değiştiren kod: ADD'nin imm baytını bellekte 1->5 yap (von Neumann kanıtı).
            cpu.Wb(prog.Labels["smc"] + 2, 5);

            int guard = 0;
            while (!cpu.Halted && guard++ < 100000) cpu.Step();
            Check(cpu.Halted, "halt");
            Check(cpu.Registers[1] == 10, $"alu/call/stack R1={cpu.Registers[1]}");
            Check(cpu.Registers[2] == 10, $"load/store/ldr R2={cpu.Registers[2]}");
            Check(cpu.Registers[4] == 6, $"self-modifying-code R4={cpu.Registers[4]}");
            Check(cpu.TotalCycles > 0, $"cycle sayacı ({cpu.TotalCycles})");

            int o = (20 * 600 + 10) * 3; // MMIO STORE ile çizilen piksel
            Check(gpu.VRAM[o] == 0 && gpu.VRAM[o + 1] == 170 && gpu.VRAM[o + 2] == 0,
                $"mmio plot (0,170,0)=({gpu.VRAM[o]},{gpu.VRAM[o + 1]},{gpu.VRAM[o + 2]})");

            // .nxb turu: kaydet -> yeni CPU'ya yükle -> aynı sonuç (SMC yamasız R4=2).
            var nxb = ISA.SaveBinary(prog);
            var cpu2 = new CPU(0, traceR1: false);
            cpu2.Gpu = new GPU(600, 400);
            cpu2.LoadBinary(nxb);
            guard = 0;
            while (!cpu2.Halted && guard++ < 100000) cpu2.Step();
            Check(cpu2.Halted && cpu2.Registers[1] == 10 && cpu2.Registers[4] == 2,
                $"nxb binary turu R1={cpu2.Registers[1]} R4={cpu2.Registers[4]}");

            // IRQ: vektörü kur, CLI aç, pals ver, handler çalışsın, RTI dönsün.
            string p2 = @"
                MOV R7, 0
                CLI
            spin:
                CMP R7, 0
                JZ spin
                HLT
            irqh:
                INC R7
                RTI
            ";
            var prog2 = ISA.Assemble(p2);
            var cpu3 = new CPU(0, traceR1: false);
            cpu3.Load(prog2);
            cpu3.Wb16(0xFFFE, (ushort)prog2.Labels["irqh"]);
            for (int i = 0; i < 4 && !cpu3.Halted; i++) cpu3.Step(); // spin'e gir
            cpu3.IrqPending = true;
            for (int i = 0; i < 3 && !cpu3.Halted; i++) cpu3.Step(); // IRQ + INC + RTI
            guard = 0;
            while (!cpu3.Halted && guard++ < 1000) cpu3.Step();
            Check(cpu3.Halted && cpu3.Registers[7] == 1, $"irq/RTI R7={cpu3.Registers[7]}");
            Check(cpu3.IE, "RTI bayrakları geri yükledi (IE=1)");

            // --- Asmbelly: char*/string + return (R0) ---
            var cpu4 = new CPU(0, traceR1: false);
            cpu4.LoadAsmbelly(@"
                CALL calc
                HLT
                func calc:
                  string msg = ""A"";
                  LOAD R0, [msg]
                  return R0;
            ");
            guard = 0;
            while (!cpu4.Halted && guard++ < 1000) cpu4.Step();
            Check(cpu4.Halted && cpu4.Registers[0] == 65, $"asmbelly string/return R0={cpu4.Registers[0]} (65='A')");

            // --- Asmbelly: if/else + while + mantıksal && < ---
            var cpu5 = new CPU(0, traceR1: false);
            cpu5.LoadAsmbelly(@"
                CALL calc
                HLT
                func calc:
                  MOV R1, 0
                  MOV R2, 5
                  if (R2 == 5 && R1 == 0) {
                    MOV R1, 10
                  } else {
                    MOV R1, 20
                  }
                  while (R1 < 13) {
                    INC R1
                  }
                  return R1;
            ");
            guard = 0;
            while (!cpu5.Halted && guard++ < 2000) cpu5.Step();
            Check(cpu5.Halted && cpu5.Registers[0] == 13, $"asmbelly if/while/&& R0={cpu5.Registers[0]}");

            // --- Mantıksal opcode'lar: TEST JE JNE JGT JLT JGE JLE ---
            var cpu6 = new CPU(0, traceR1: false);
            cpu6.LoadAsm(@"
                MOV R0, 6
                MOV R1, 3
                TEST R0, R1
                JZ fail
                CMP R0, R1
                JGT gt_ok
                JMP fail
            gt_ok:
                CMP R1, R0
                JLT lt_ok
                JMP fail
            lt_ok:
                CMP R0, R0
                JGE ge_ok
                JMP fail
            ge_ok:
                CMP R0, R1
                JNE ne_ok
                JMP fail
            ne_ok:
                CMP R1, R1
                JE eq_ok
                JMP fail
            eq_ok:
                CMP R0, R1
                JLE fail
                MOV R2, 77
                HLT
            fail:
                MOV R2, 0
                HLT
            ");
            guard = 0;
            while (!cpu6.Halted && guard++ < 1000) cpu6.Step();
            Check(cpu6.Halted && cpu6.Registers[2] == 77, $"mantıksal Jcc/TEST R2={cpu6.Registers[2]}");

            // --- IO slotları: SLOT0 klavye binary, SLOT1 mouse (sanal, host yok) ---
            var cpu7 = new CPU(0, traceR1: false);
            cpu7.Io.PushKeyBinary("01000001"); // 'A' = 65
            cpu7.Io.PushMouse(btn: 1, x: 9, y: 3);
            cpu7.LoadAsm(@"
                IN R0, 0x31
                CMP R0, 0
                JZ fail
                IN R0, 0x30
                CMP R0, 65
                JNZ fail
                IN R1, 0x33
                CMP R1, 0
                JZ fail
                IN R2, 0x32
                MOV R3, 1
                HLT
            fail:
                MOV R3, 0
                HLT
            ");
            guard = 0;
            while (!cpu7.Halted && guard++ < 1000) cpu7.Step();
            Check(cpu7.Halted && cpu7.Registers[3] == 1 && cpu7.Registers[0] == 65,
                $"io SLOT0/SLOT1 R0={cpu7.Registers[0]} R3={cpu7.Registers[3]}");

            // --- ROM/Floppy: zorunlu boot + hangi kod nereye ---
            bool bootReddedildi = false;
            try
            {
                var bozuk = FloppyDisk.Format(0x0200, 0x0200, new byte[] { 0x1D }, "");
                bozuk.Image[0] = (byte)'B'; // büyüyü boz
                new CPU(0, traceR1: false).BootFloppy(bozuk);
            }
            catch { bootReddedildi = true; }
            Check(bootReddedildi, "floppy zorunlu boot reddi (bozuk büyü)");

            var progF = Asmbelly.Assemble(@"
                CALL calc
                HLT
                func calc:
                  MOV R0, 42
                  return R0;
            ", 0x0300);
            var flop = FloppyDisk.Format((ushort)progF.LoadAddress, (ushort)progF.EntryPoint, progF.Image, "SHADER s\nR = 1\nG = 2\nB = 3\nEND");
            var cpu8 = new CPU(0, traceR1: false);
            cpu8.BootFloppy(flop, slot: 3);
            Check(cpu8.Io.GetSlot(3) == flop, "floppy SLOT3'e takıldı");
            guard = 0;
            while (!cpu8.Halted && guard++ < 2000) cpu8.Step();
            Check(cpu8.Halted && cpu8.Registers[0] == 42, $"floppy boot R0={cpu8.Registers[0]} (load=0x{progF.LoadAddress:X4})");

            // --- LDX/STX: yazmaç-dolaylı okuma/yazma ---
            var cpu9 = new CPU(0, traceR1: false);
            cpu9.LoadAsm(@"
                MOV R1, 0x0300
                MOV R0, 0xAB
                STX R1, R0
                MOV R0, 0
                LDX R2, R1
                MOV R3, 1
                HLT
            ");
            guard = 0;
            while (!cpu9.Halted && guard++ < 1000) cpu9.Step();
            Check(cpu9.Halted && cpu9.Registers[2] == 0xAB, $"ldx/stx R2=0x{cpu9.Registers[2]:X2}");

            // --- Metin katmanı: yaz + VRAM'a bas ---
            var cpu10 = new CPU(0, traceR1: false) { Gpu = new GPU(600, 400) };
            cpu10.LoadAsm(@"
                MOV R0, 1
                OUT 0x1D, R0
                MOV R1, 4
                SETCR R1
                MOV R0, 65
                OUT 0x1B, R0
                IN R1, 0x19
                MOV R0, 2
                OUT 0x1D, R0
                HLT
            ");
            guard = 0;
            while (!cpu10.Halted && guard++ < 1000) cpu10.Step();
            bool txtOk = cpu10.Halted && cpu10.Registers[1] == 1 && cpu10.Gpu.TextChars[0] == 65 && cpu10.Gpu.ActiveColor == 4;
            long tpix = 0;
            for (int i = 0; i < cpu10.Gpu.FrameBytes; i += 3)
                if (cpu10.Gpu.VRAM[i] != 0 || cpu10.Gpu.VRAM[i + 1] != 0 || cpu10.Gpu.VRAM[i + 2] != 0) tpix++;
            Check(txtOk && tpix > 10, $"metin katmanı cursor={cpu10.Registers[1]} vpix={tpix}");

            // --- SYS portları: RAM/VRAM/model/HZ ---
            var cpu11 = new CPU(1000000, traceR1: false) { Gpu = new GPU(600, 400) };
            cpu11.LoadAsm(@"
                IN R0, 0x20
                IN R1, 0x24
                IN R2, 0x25
                IN R3, 0x26
                HLT
            ");
            guard = 0;
            while (!cpu11.Halted && guard++ < 1000) cpu11.Step();
            Check(cpu11.Halted && cpu11.Registers[0] == 64 && cpu11.Registers[1] == 1
                && (cpu11.Registers[2] | (cpu11.Registers[3] << 8)) == 1000,
                $"sys portları ramkb={cpu11.Registers[0]} model={cpu11.Registers[1]} khz={(cpu11.Registers[2] | (cpu11.Registers[3] << 8))}");

            // --- MotherBoard: BIOS ROM -> RAM gölgeleme + çalıştırma ---
            var mb = new Hardware.MotherBoard(600, 400, 1000000);
            var bprog = Asmbelly.Assemble("CALL calc\nHLT\nfunc calc:\nMOV R0, 7\nreturn R0;\n", 0x0200);
            mb.InsertBios(new Hardware.ROM("bios-test", ISA.SaveBinary(bprog)));
            bool slotOk = mb.Slots.GetSlot(2) != null;
            mb.PowerOn();
            guard = 0;
            while (!mb.Cpu.Halted && guard++ < 2000) mb.Step();
            Check(slotOk && mb.Cpu.Halted && mb.Cpu.Registers[0] == 7, $"anakart boot R0={mb.Cpu.Registers[0]} slot2={slotOk}");

            // --- INCLUDE: çok dosyalı guest derleme ---
            string tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nexvm_inc_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            System.IO.File.WriteAllText(System.IO.Path.Combine(tmpDir, "alt.asmb"), "func alt_rutin:\nMOV R0, 9\nreturn R0;\n");
            System.IO.File.WriteAllText(System.IO.Path.Combine(tmpDir, "ust.asmb"), "CALL alt_rutin\nHLT\nINCLUDE \"alt.asmb\"\n");
            var iprog = Asmbelly.AssembleFile(System.IO.Path.Combine(tmpDir, "ust.asmb"));
            var cpu12 = new CPU(0, traceR1: false);
            cpu12.Load(iprog);
            guard = 0;
            while (!cpu12.Halted && guard++ < 1000) cpu12.Step();
            try { System.IO.Directory.Delete(tmpDir, true); } catch { }
            Check(cpu12.Halted && cpu12.Registers[0] == 9, $"include R0={cpu12.Registers[0]}");

            // --- Asmbelly iç-içe if (BIOS sekme/menü mantığı) ---
            var cpuN = new CPU(0, traceR1: false);
            cpuN.LoadAsmbelly(@"
                CALL t
                HLT
                func t:
                  MOV R0, 80
                  if (R0 == 80) {
                    MOV R1, 1
                    if (R1 == 1) {
                      MOV R0, 7
                    } else {
                    }
                  } else {
                  }
                  return R0;
            ");
            guard = 0;
            while (!cpuN.Halted && guard++ < 1000) cpuN.Step();
            Check(cpuN.Halted && cpuN.Registers[0] == 7, $"ic-ice if R0={cpuN.Registers[0]}");

            // --- JMPR + 0x3A slot seç/sar + floppy etiketi ---
            var cpuJ = new CPU(0, traceR1: false);
            cpuJ.LoadAsm(@"
                MOV R1, hedef
                JMPR R1
                MOV R0, 0
                HLT
            hedef:
                MOV R0, 123
                HLT
            ");
            guard = 0;
            while (!cpuJ.Halted && guard++ < 1000) cpuJ.Step();
            Check(cpuJ.Halted && cpuJ.Registers[0] == 123, $"jmpr R0={cpuJ.Registers[0]}");

            var cpuS = new CPU(0, traceR1: false);
            cpuS.Io.Attach(3, new ROM("t", new byte[] { 0xAA, 0xBB }));
            cpuS.LoadAsm(@"
                IN R0, 0x35
                IN R1, 0x35
                MOV R4, 3
                OUT 0x3A, R4
                IN R2, 0x35
                IN R3, 0x3A
                HLT
            ");
            guard = 0;
            while (!cpuS.Halted && guard++ < 1000) cpuS.Step();
            Check(cpuS.Halted && cpuS.Registers[0] == 0xAA && cpuS.Registers[1] == 0xBB
                && cpuS.Registers[2] == 0xAA && cpuS.Registers[3] == 3,
                $"slotsel R0={cpuS.Registers[0]:X2} R1={cpuS.Registers[1]:X2} R2={cpuS.Registers[2]:X2} R3={cpuS.Registers[3]}");

            var fl = FloppyDisk.Format(0x1000, 0x1000, new byte[] { 0x1D }, "", "TESTOS");
            Check(fl.Label == "TESTOS" && fl.Image[8] == (byte)'T' && fl.Image[13] == (byte)'S' && fl.Image[18] == (byte)' ',
                $"floppy label '{fl.Label}'");

            // --- HDD 8MB: sektör yaz/oku + izolasyon + port cursor + kilitli son sektör (ROM) ---
            var hdd = HardDisk.Format("NEXHD");
            Check(hdd.Image.Length == 8 * 1024 * 1024, $"hdd 8MB ({hdd.Image.Length})");
            hdd.WriteAt(0, 0, 0xAB); hdd.WriteAt(0, 511, 0xCD); hdd.WriteAt(1, 0, 0xEF);
            Check(hdd.ReadAt(0, 0) == 0xAB && hdd.ReadAt(0, 511) == 0xCD && hdd.ReadAt(1, 0) == 0xEF,
                "hdd sektor rw");
            byte romBefore = hdd.ReadAt(HardDisk.InfoSector, 19);
            hdd.WriteAt(HardDisk.InfoSector, 19, (byte)(romBefore ^ 0xFF));
            hdd.WriteSector(HardDisk.InfoSector, new byte[HardDisk.SectorSize]);
            Check(hdd.ReadAt(HardDisk.InfoSector, 19) == romBefore
                && System.Text.Encoding.ASCII.GetString(hdd.Image, (HardDisk.InfoSector * HardDisk.SectorSize), 8) == HardDisk.InfoMagic
                && hdd.ReadAt(HardDisk.InfoSector, 510) == 0x55 && hdd.ReadAt(HardDisk.InfoSector, 511) == 0xAA,
                "hdd son sektor ROM (yazma yok, ad+bilgi korunur)");
            var cpuH = new CPU(0, traceR1: false);
            cpuH.Io.AttachHdd(hdd);
            cpuH.LoadAsm(@"
                MOV R0, 0
                OUT 0x3B, R0
                OUT 0x3C, R0
                OUT 0x3D, R0
                OUT 0x3E, R0
                MOV R0, 0x42
                OUT 0x3F, R0
                MOV R0, 0
                OUT 0x3B, R0
                OUT 0x3C, R0
                OUT 0x3D, R0
                OUT 0x3E, R0
                IN R1, 0x3F
                IN R2, 0x38
                HLT
            ");
            guard = 0;
            while (!cpuH.Halted && guard++ < 1000) cpuH.Step();
            Check(cpuH.Halted && cpuH.Registers[1] == 0x42 && (cpuH.Registers[2] & 64) != 0,
                $"hdd port R1=0x{cpuH.Registers[1]:X2} stat=0x{cpuH.Registers[2]:X2}");

            // --- seri port: guest OUT 0x60 -> host satir logu ---
            var cpuS2 = new CPU(0, traceR1: false);
            string serGot = "";
            cpuS2.Io.SerLog = line => serGot += line + "\n";
            cpuS2.LoadAsm(@"
                MOV R1, 72
                OUT 0x60, R1
                MOV R1, 105
                OUT 0x60, R1
                MOV R1, 10
                OUT 0x60, R1
                HLT
            ");
            guard = 0;
            while (!cpuS2.Halted && guard++ < 1000) cpuS2.Step();
            Check(cpuS2.Halted && serGot == "Hi\n", $"seri port logu '{serGot.Trim()}'");

            // --- VortexScript: güvenli C-benzeri ön-yüz ---
            int VosRun(string src)
            {
                var vp = ISA.Assemble(Vortex.Compile(src), 0x0200);
                var vc = new CPU(0, traceR1: false);
                vc.Load(vp);
                int g = 0;
                while (!vc.Halted && g++ < 20000) vc.Step();
                if (!vc.Halted) throw new Exception("Vortex programı durmadı");
                return vc.Registers[0];
            }
            Check(VosRun(@"
                word total = 0;
                func main() {
                  word i = 0;
                  for (i = 0; i < 10; i = i + 1) { total = total + i; }
                  return total;
                }
            ") == 45, "vortex for-toplam");
            Check(VosRun(@"
                byte buf[4] = {1, 2, 3, 4};
                func main() {
                  word s = buf[0] + buf[1] + buf[2] + buf[3];
                  word q = 99;
                  s = s + buf[q];
                  word k = 3;
                  while (k != 0) { k = k - 1; }
                  return s + k;
                }
            ") == 14, "vortex dizi+kelepçe+while");
            Check(VosRun(@"
                func add(a, b) { return a + b * 2; }
                func main() {
                  word r = add(3, 4);
                  if (r == 11 && 2 + 3 * 4 == 14) { return 7; }
                  return 0;
                }
            ") == 7, "vortex func/operator/if");
            void VosFail(string src, string name)
            {
                bool threw = false;
                try { Vortex.Compile(src); } catch { threw = true; }
                Check(threw, name);
            }
            VosFail("byte x = 300; func main() { return x; }", "vortex red: byte tasma");
            VosFail("byte b[4]; func main() { b[4] = 1; return b[0]; }", "vortex red: sabit OOB");
            VosFail("func f(a) { return a; } func main() { f(1, 2); return 0; }", "vortex red: arguman sayisi");
            VosFail("word w; func main() { w = 1 / 0; return w; }", "vortex red: sifira bolme");
            VosFail("word w; func main() { w = qq; return w; }", "vortex red: bilinmeyen ad");
            VosFail("word t = 1 + 2; func main() { return t; }", "vortex red: ust-duzey sabit degil");

            // --- asmbelly reboot: MOV R15,0xFE + OUT 0x64,R15 ---
            var rprog = Asmbelly.Assemble("reboot\nHLT\n", 0x0200);
            byte[] ri = rprog.Image;
            Check(ri.Length == 8 && ri[0] == 0x81 && ri[1] == 0x0F && ri[2] == 0xFE && ri[3] == 0x00
                && ri[4] == 0x2A && ri[5] == 0x0F && ri[6] == 0x64 && ri[7] == 0x1D,
                "asmbelly reboot (OUT 0x64)");

            Console.WriteLine(fails == 0 ? "SELFTEST OK" : $"SELFTEST {fails} BAŞARISIZ");
            return fails == 0 ? 0 : 1;
        }
    }
}
