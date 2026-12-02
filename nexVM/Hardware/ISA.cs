using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace nexVM.Hardware
{
    // Gerçek makine kodu: her komut bellekte ham byte dizisidir, CPU okuyup çözer.
    // Kodlar (hex): sabit boylu formatlar, 6502/x86 ruhu.
    //   1B: NOP RET RTI HLT CLI SEI | SHDR(yalın)
    //   2B: INC DEC NOT POP PUSHr | MODE SETC PLOT | op+reg
    //   2B: MOV/ADD/../CMP/TEST reg,reg | LDX/STX reg,reg (yazmaç-dolaylı [Rptr]) | op+(dst<<4|src)
    //   3B: JMP/JZ/JNZ/JC/JNC/JE/JNE/JGT/JLT/JGE/JLE/CALL | SHL SHR IN OUT | SHDU | SHDR adres | op+...
    //   4B: MOV/ADD/../CMP reg,imm16 | LOAD STORE LDR STR | PUSHimm | PIX PAL | CLSrenk
    //
    // Bellek haritası (16-bit adres, von Neumann: kod da veri de aynı bellekte):
    //   0x0000-0x1FFF  düşük 8KB RAM çipi (RAM.cs: zero-page, stack sayfası, değişken)
    //   0x0200-...     program yükleme adresi (varsayılan, 6502/Apple usulü)
    //   0xFE00-0xFEFF  MMIO: GPU portlarının bellek aynası (STORE ile piksel çizilir!)
    //   0xFFFC-0xFFFD  RESET vektörü | 0xFFFE-0xFFFF IRQ vektörü
    //
    // Portlar (IN/OUT, x86 usulü):
    //   0x00 FRAMElo 0x01 FRAMEhi (RO) | 0x02 VBLANK (RO) | 0x03 IRQSTAT (RO)
    //   0x04 GPUSTAT bit0=busy bit1=done (RO) | 0x05 DONEACK (WO)
    //   0x10 MODE (RW) | 0x11 ACTIVE COLOR (RW)
    //   0x12 PLOTXlo 0x13 PLOTXhi 0x14 PLOTYlo 0x15 PLOTYhi (WO, hi yazımı tetikler)
    //   0x16 PALIDX 0x17 PALLO 0x18 PALHI (WO, hi yazımı işler)
    //   0x19 TXCOL 0x1A TXROW (RW) | 0x1B TCHAR (WO, 10=yeni satır) | 0x1C TATTR (RW)
    //   0x1D TCMD (WO: 1=temizle 2=VRAM'a bas) | 0x1E TSTAT (RO=1)
    //   0x20 RAMKB 0x21 VRAMKBlo 0x22 VRAMKBhi 0x23 VRAMPCT 0x24 CPUMODEL 0x25/0x26 HZKHZ 0x27 --- (RO)
    //   INCLUDE "dosya.asm": çok dosyalı guest derleme (X_BIOS altyapısı)
    public enum Opcode : byte
    {
        NOP = 0x00,
        MOV = 0x01,
        ADD = 0x02,
        SUB = 0x03,
        MUL = 0x04,
        DIV = 0x05,
        MOD = 0x06,
        AND = 0x07,
        OR = 0x08,
        XOR = 0x09,
        CMP = 0x0A,
        INC = 0x0B,
        DEC = 0x0C,
        NOT = 0x0D,
        SHL = 0x0E,
        SHR = 0x0F,
        PUSH = 0x10,
        POP = 0x11,
        JMP = 0x12,
        JZ = 0x13,
        JNZ = 0x14,
        JC = 0x15,
        JNC = 0x16,
        CALL = 0x17,
        RET = 0x18,
        LOAD = 0x19,
        STORE = 0x1A,
        LDR = 0x1B,
        STR = 0x1C,
        HLT = 0x1D,
        MODE = 0x1E,
        SETC = 0x1F,
        PLOT = 0x20,
        PIX = 0x21,
        CLS = 0x22,
        PAL = 0x23,
        SHDR = 0x24,
        SHDU = 0x25,
        CLI = 0x26,
        SEI = 0x27,
        RTI = 0x28,
        IN = 0x29,
        OUT = 0x2A,
        TEST = 0x2B,
        JE = 0x2C,
        JNE = 0x2D,
        JGT = 0x2E,
        JLT = 0x2F,
        JGE = 0x30,
        JLE = 0x31,
        LDX = 0x32,
        STX = 0x33,
        SETCR = 0x34,
        JMPR = 0x35
    }

    public readonly struct Instruction
    {
        public readonly Opcode Op;
        public readonly byte Dst;
        public readonly byte Src;
        public readonly ushort Imm;
        public readonly bool UseImm;

        public Instruction(Opcode op, byte dst = 0, byte src = 0, ushort imm = 0, bool useImm = false)
        {
            Op = op;
            Dst = dst;
            Src = src;
            Imm = imm;
            UseImm = useImm;
        }

        public override string ToString()
            => UseImm ? $"{Op} R{Dst}, {Imm}" : $"{Op} R{Dst}, R{Src}";
    }

    public sealed class AsmProgram
    {
        public byte[] Image = Array.Empty<byte>(); // kod + gömülü SHADER blobları (NUL-bitişik)
        public int LoadAddress = 0x0200;
        public int EntryPoint = 0x0200;
        public Dictionary<string, int> Labels = new(StringComparer.OrdinalIgnoreCase);
    }

    public static class ISA
    {
        // Syntax (basit, düz mantık, case-insensitive, `;` yorum, virgül opsiyonel):
        //   MOV R1, 10 / ADD R1, R2 / JMP etiket / LOAD R1, [100] / STORE [100], R1
        //   LDR R1, [100] (düşük 8KB) / IN R0, 0x02 / OUT 0x11, R1 / CLI / SEI / RTI
        //   MODE 0x13 / SETC 1 / PLOT R1, R2 / PIX R1, R2, 0xFFFF / CLS [renk]
        //   PAL 1, 0xFD20 / SHDR kup / SHDR / SHDU 0, R7
        //   ORG 0x300 (yük adresi) / DB 1, 2, 0xFF, "Hi", 0 (ham byte)
        //   SHADER kup ... END (GPU programı, instruction değildir; SHDR isimle çağırır)

        public static AsmProgram Assemble(string source, int loadAddress = 0x0200)
        {
            // C-şekeri: RETURN [v] -> MOV R0, v + RET (dönüş değeri R0'da).
            // Seviye korunur: ekstra opcode yok, iki ham komut.
            source = ExpandReturn(source);
            // 1) SHADER bloklarını ayıkla (GPU programı, instruction değil).
            var shaderSrc = new List<string>();
            var shaderIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var code = new List<string>();
            string? capName = null;
            var cap = new List<string>();

            foreach (var raw in source.Split('\n'))
            {
                string t = raw.Split(';')[0].Trim();
                string first = FirstToken(t);
                if (capName == null && first == "shader")
                {
                    capName = t[(t.IndexOf(' ') + 1)..].Trim();
                    if (capName.Length == 0) throw new Exception("SHADER adı yok");
                    cap.Clear();
                    continue;
                }
                if (capName != null && first == "end")
                {
                    shaderIndex[capName] = shaderSrc.Count;
                    shaderSrc.Add("SHADER " + capName + "\n" + string.Join('\n', cap) + "\nEND");
                    capName = null;
                    continue;
                }
                if (capName != null) { cap.Add(raw); continue; }
                code.Add(raw);
            }
            if (capName != null) throw new Exception($"SHADER bloğu kapanmadı: {capName}");

            // 2) Geçiş 1: boyutlar + labellar.
            var labels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var lines = new List<(string Op, string[] Args, string Raw, int Pc, int Size)>();
            int pc = loadAddress & 0xFFFF;
            int end = pc;

            void SetLabel(string name)
            {
                if (labels.ContainsKey(name))
                    throw new Exception($"Etiket tekrar tanimlandi: {name}");
                labels[name] = pc;
            }

            void LabelHere(string rest)
            {
                // "etiket:" veya "etiket: komut" formu
                int colon = rest.IndexOf(':');
                if (colon > 0 && !rest.Contains('['))
                {
                    string maybe = rest[..colon].Trim();
                    if (maybe.Length > 0 && !maybe.Contains(' ') && !maybe.Contains('\t'))
                    {
                        SetLabel(maybe);
                        rest = rest[(colon + 1)..].Trim();
                    }
                }
                if (rest.Length == 0) return;
                if (rest.EndsWith(':'))
                {
                    string name = rest[..^1].Trim();
                    if (name.Length > 0) SetLabel(name);
                    return;
                }
                int sp = rest.IndexOfAny(new[] { ' ', '\t' });
                string op = (sp < 0 ? rest : rest[..sp]).ToUpperInvariant();
                string arg = sp < 0 ? "" : rest[(sp + 1)..].Trim().Replace(",", " ");
                string[] args = arg.Length == 0 ? Array.Empty<string>()
                    : arg.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);

                if (op == "ORG") { pc = Val(args, labels, rest) & 0xFFFF; return; }
                if (op == "DB") { int n = DbSize(arg); lines.Add((op, args, arg, pc, n)); pc = (pc + n) & 0xFFFF; end = Math.Max(end, pc); return; }

                int size = SizeOf(op, args);
                lines.Add((op, args, arg, pc, size));
                pc = (pc + size) & 0xFFFF;
                end = Math.Max(end, pc);
            }

            foreach (var raw in code)
                LabelHere(raw.Split(';')[0].Trim());

            // 3) SHADER blob adresleri (koddan sonra, NUL-bitişik).
            var blobAddr = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var blobBytes = new List<byte[]>();
            var ordered = new List<(string Name, string Src)>();
            var byIdx = new string[shaderSrc.Count];
            foreach (var kv in shaderIndex) byIdx[kv.Value] = kv.Key;
            for (int i = 0; i < shaderSrc.Count; i++) ordered.Add((byIdx[i], shaderSrc[i]));
            foreach (var (name, ssrc) in ordered)
            {
                blobAddr[name] = end;
                byte[] b = Encoding.ASCII.GetBytes(ssrc + "\0");
                blobBytes.Add(b);
                end += b.Length;
            }
            if (end > 0xFE00) throw new Exception("Program çok büyük (MMIO ile çakışır)");

            // 4) Geçiş 2: kodla + uzunluk doğrula.
            var img = new List<byte>();
            foreach (var (op, args, raw, at, size) in lines)
            {
                if (op == "DB") { img.AddRange(DbEncode(raw, labels)); continue; }
                byte[] b = Encode(op, args, labels, blobAddr, at);
                if (b.Length != size) throw new Exception($"Boyut uyuşmazlığı: {op}");
                img.AddRange(b);
            }
            foreach (var b in blobBytes) img.AddRange(b);

            var prog = new AsmProgram
            {
                Image = img.ToArray(),
                LoadAddress = loadAddress,
                Labels = labels
            };
            if (labels.TryGetValue("main", out int m)) prog.EntryPoint = m;
            else if (labels.TryGetValue("_start", out int s_)) prog.EntryPoint = s_;
            else if (labels.TryGetValue("start", out int s2)) prog.EntryPoint = s2;
            else prog.EntryPoint = loadAddress;
            return prog;
        }

        private static string FirstToken(string t)
        {
            if (t.Length == 0) return "";
            int sp = t.IndexOfAny(new[] { ' ', '\t' });
            return (sp < 0 ? t : t[..sp]).ToLowerInvariant();
        }

        // Çok dosyalı derleme: INCLUDE "diger.asm" satırları (büyük/küçük duyarsız)
        // dosya içeriğiyle yer değiştirir (özyinelemeli, döngü korumalı).
        // X_BIOS gibi modüler guest projelerinin evrensel altyapısıdır.
        public static AsmProgram AssembleFile(string path, int loadAddress = 0x0200)
        {
            string full = Path.GetFullPath(path);
            string src = File.ReadAllText(full);
            src = ExpandIncludes(src, Path.GetDirectoryName(full) ?? ".", new HashSet<string>(StringComparer.OrdinalIgnoreCase) { full }, 0);
            return Assemble(src, loadAddress);
        }

        private static string ExpandIncludes(string src, string baseDir, HashSet<string> stack, int depth)
        {
            if (depth > 16) throw new Exception("INCLUDE derinliği aşıldı (döngü?)");
            var sb = new StringBuilder();
            foreach (var raw in src.Split('\n'))
            {
                string t = raw.Split(';')[0].Trim();
                string first = FirstToken(t);
                if (first == "include")
                {
                    int q1 = t.IndexOf('"');
                    int q2 = t.LastIndexOf('"');
                    if (q1 < 0 || q2 <= q1) throw new Exception($"INCLUDE \"dosya\" bekleniyordu: {raw.Trim()}");
                    string inc = t[(q1 + 1)..q2];
                    string full = Path.GetFullPath(Path.Combine(baseDir, inc));
                    if (!File.Exists(full)) throw new Exception($"INCLUDE bulunamadı: {full}");
                    if (!stack.Add(full)) throw new Exception($"INCLUDE döngüsü: {full}");
                    string inner = File.ReadAllText(full);
                    sb.AppendLine(ExpandIncludes(inner, Path.GetDirectoryName(full) ?? ".", stack, depth + 1));
                    stack.Remove(full);
                    continue;
                }
                sb.AppendLine(raw);
            }
            return sb.ToString();
        }

        // RETURN [v] -> MOV R0, v + RET. "etiket: RETURN v" formunu da açar.
        private static string ExpandReturn(string source)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var raw in source.Split('\n'))
            {
                string noComment = raw.Split(';')[0];
                string t = noComment.Trim();
                string prefix = "";
                string body = t;
                int colon = t.IndexOf(':');
                // "etiket: ..." — ancak "[...]" bellek formu değilse
                if (colon > 0 && !t.Contains('['))
                {
                    string maybe = t[..colon].Trim();
                    if (maybe.Length > 0 && !maybe.Contains(' ') && !maybe.Contains('\t'))
                    {
                        prefix = maybe + ": ";
                        body = t[(colon + 1)..].Trim();
                    }
                }
                if (body.Equals("RETURN", StringComparison.OrdinalIgnoreCase))
                {
                    sb.AppendLine(prefix + "RET");
                    continue;
                }
                if (body.StartsWith("RETURN ", StringComparison.OrdinalIgnoreCase)
                    || body.StartsWith("RETURN\t", StringComparison.OrdinalIgnoreCase))
                {
                    string v = body[6..].Trim();
                    sb.AppendLine(prefix + $"MOV R0, {v}");
                    sb.AppendLine("RET");
                    continue;
                }
                if (body.StartsWith("RET ", StringComparison.OrdinalIgnoreCase)
                    || body.StartsWith("RET\t", StringComparison.OrdinalIgnoreCase))
                {
                    string v = body[3..].Trim();
                    if (v.Length > 0)
                    {
                        sb.AppendLine(prefix + $"MOV R0, {v}");
                        sb.AppendLine("RET");
                        continue;
                    }
                }
                sb.AppendLine(raw);
            }
            return sb.ToString();
        }

        private static int DbSize(string arg)
        {
            int n = 0, i = 0;
            while (i < arg.Length)
            {
                while (i < arg.Length && (char.IsWhiteSpace(arg[i]) || arg[i] == ',')) i++;
                if (i >= arg.Length) break;
                if (arg[i] == '"')
                {
                    i++;
                    while (i < arg.Length && arg[i] != '"') { n++; i++; }
                    if (i < arg.Length) i++;
                }
                else
                {
                    while (i < arg.Length && arg[i] != ',' && !char.IsWhiteSpace(arg[i])) i++;
                    n++;
                }
            }
            return n;
        }

        private static byte[] DbEncode(string arg, Dictionary<string, int> labels)
        {
            var b = new List<byte>();
            int i = 0;
            while (i < arg.Length)
            {
                while (i < arg.Length && (char.IsWhiteSpace(arg[i]) || arg[i] == ',')) i++;
                if (i >= arg.Length) break;
                if (arg[i] == '"')
                {
                    i++;
                    while (i < arg.Length && arg[i] != '"') b.Add((byte)arg[i++]);
                    if (i < arg.Length) i++;
                }
                else
                {
                    int s = i;
                    while (i < arg.Length && arg[i] != ',' && !char.IsWhiteSpace(arg[i])) i++;
                    b.Add((byte)(Val(new[] { arg[s..i] }, labels, "DB") & 0xFF));
                }
            }
            return b.ToArray();
        }

        // ---- operand yardımcıları ----

        private static bool IsReg(string s)
        {
            s = s.Trim();
            return s.Length >= 2 && (s[0] == 'R' || s[0] == 'r')
                && int.TryParse(s[1..], out int r) && r is >= 0 and < 16;
        }

        private static byte Reg(string s)
        {
            s = s.Trim();
            if (IsReg(s)) return byte.Parse(s[1..]);
            throw new Exception($"Register bekleniyordu: {s}");
        }

        private static ushort Imm(string s)
        {
            s = s.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return Convert.ToUInt16(s[2..], 16);
            if (s.StartsWith("0b", StringComparison.OrdinalIgnoreCase)) return Convert.ToUInt16(s[2..], 2);
            return ushort.Parse(s);
        }

        private static ushort Val(string[] a, Dictionary<string, int> labels, string ctx)
        {
            if (a.Length == 0) throw new Exception($"{ctx}: değer yok");
            string s = a[0].Trim();
            if (labels.TryGetValue(s, out int v)) return (ushort)v;
            return Imm(s);
        }

        private static ushort ValOrLabel(string s, Dictionary<string, int> labels)
        {
            s = s.Trim();
            if (!IsReg(s) && labels.TryGetValue(s, out int v)) return (ushort)v;
            return Imm(s);
        }

        private static ushort MemAddr(string s, Dictionary<string, int> labels)
            => ValOrLabel(s.Trim().Trim('[', ']'), labels);

        // ---- boyut (geçiş 1) ----

        private static int SizeOf(string op, string[] a)
        {
            bool rr(string[] x) => x.Length > 1 && IsReg(x[1]);
            return op switch
            {
                "NOP" or "RET" or "RTI" or "HLT" or "CLI" or "SEI" => 1,
                "INC" or "DEC" or "NOT" or "POP" or "MODE" or "SETC" or "PLOT" or "SETCR" or "JMPR" => 2,
                "MOV" or "ADD" or "SUB" or "MUL" or "DIV" or "MOD"
                or "AND" or "OR" or "XOR" or "CMP" or "TEST" => rr(a) ? 2 : 4,
                "LDX" or "STX" => 2,
                "PUSH" => (a.Length > 0 && IsReg(a[0])) ? 2 : 4,
                "SHL" or "SHR" or "JMP" or "JZ" or "JNZ" or "JC" or "JNC"
                or "JE" or "JNE" or "JGT" or "JLT" or "JGE" or "JLE"
                or "CALL" or "IN" or "OUT" or "SHDU" => 3,
                "LOAD" or "STORE" or "LDR" or "STR" or "PIX" or "PAL" => 4,
                "CLS" => a.Length == 0 ? 1 : 3,
                "SHDR" => a.Length == 0 ? 1 : 3,
                _ => throw new Exception($"Bilinmeyen komut: {op}")
            };
        }

        // ---- kodla (geçiş 2) ----

        private static void W16(List<byte> b, ushort v) { b.Add((byte)v); b.Add((byte)(v >> 8)); }

        private static byte[] Encode(string op, string[] a, Dictionary<string, int> labels,
            Dictionary<string, int> blobs, int at)
        {
            var b = new List<byte>();
            byte RR(string d, string s) => (byte)((Reg(d) << 4) | Reg(s));

            switch (op)
            {
                case "NOP": b.Add(0x00); break;
                case "MOV": case "ADD": case "SUB": case "MUL": case "DIV":
                case "MOD": case "AND": case "OR": case "XOR": case "CMP": case "TEST":
                {
                    Opcode base_ = op switch
                    {
                        "MOV" => Opcode.MOV, "ADD" => Opcode.ADD, "SUB" => Opcode.SUB,
                        "MUL" => Opcode.MUL, "DIV" => Opcode.DIV, "MOD" => Opcode.MOD,
                        "AND" => Opcode.AND, "OR" => Opcode.OR, "XOR" => Opcode.XOR,
                        "TEST" => Opcode.TEST,
                        _ => Opcode.CMP
                    };
                    if (a.Length > 1 && IsReg(a[1])) { b.Add((byte)base_); b.Add(RR(a[0], a[1])); }
                    else { b.Add((byte)((byte)base_ + 0x80)); b.Add(Reg(a[0])); W16(b, ValOrLabel(a[1], labels)); }
                    break;
                }
                case "INC": b.Add(0x0B); b.Add(Reg(a[0])); break;
                case "DEC": b.Add(0x0C); b.Add(Reg(a[0])); break;
                case "NOT": b.Add(0x0D); b.Add(Reg(a[0])); break;
                case "SHL": b.Add(0x0E); b.Add(Reg(a[0])); b.Add((byte)(Val(a.Skip(1).ToArray(), labels, op) & 0xFF)); break;
                case "SHR": b.Add(0x0F); b.Add(Reg(a[0])); b.Add((byte)(Val(a.Skip(1).ToArray(), labels, op) & 0xFF)); break;
                case "PUSH":
                    if (a.Length > 0 && IsReg(a[0])) { b.Add(0x10); b.Add(Reg(a[0])); }
                    else { b.Add(0x90); b.Add(0); W16(b, Val(a, labels, op)); }
                    break;
                case "POP": b.Add(0x11); b.Add(Reg(a[0])); break;
                case "JMP": b.Add(0x12); W16(b, ValOrLabel(a[0], labels)); break;
                case "JZ": b.Add(0x13); W16(b, ValOrLabel(a[0], labels)); break;
                case "JNZ": b.Add(0x14); W16(b, ValOrLabel(a[0], labels)); break;
                case "JC": b.Add(0x15); W16(b, ValOrLabel(a[0], labels)); break;
                case "JNC": b.Add(0x16); W16(b, ValOrLabel(a[0], labels)); break;
                case "JE": b.Add(0x2C); W16(b, ValOrLabel(a[0], labels)); break;
                case "JNE": b.Add(0x2D); W16(b, ValOrLabel(a[0], labels)); break;
                case "JGT": b.Add(0x2E); W16(b, ValOrLabel(a[0], labels)); break;
                case "JLT": b.Add(0x2F); W16(b, ValOrLabel(a[0], labels)); break;
                case "JGE": b.Add(0x30); W16(b, ValOrLabel(a[0], labels)); break;
                case "JLE": b.Add(0x31); W16(b, ValOrLabel(a[0], labels)); break;
                case "CALL": b.Add(0x17); W16(b, ValOrLabel(a[0], labels)); break;
                case "RET": b.Add(0x18); break;
                case "LOAD": b.Add(0x19); b.Add(Reg(a[0])); W16(b, MemAddr(a[1], labels)); break;
                case "STORE": b.Add(0x1A); b.Add(Reg(a[1])); W16(b, MemAddr(a[0], labels)); break;
                case "LDR": b.Add(0x1B); b.Add(Reg(a[0])); W16(b, MemAddr(a[1], labels)); break;
                case "STR": b.Add(0x1C); b.Add(Reg(a[1])); W16(b, MemAddr(a[0], labels)); break;
                case "HLT": b.Add(0x1D); break;
                case "MODE": b.Add(0x1E); b.Add((byte)(Val(a, labels, op) & 0xFF)); break;
                case "SETC": b.Add(0x1F); b.Add((byte)(Val(a, labels, op) & 0xFF)); break;
                case "PLOT": b.Add(0x20); b.Add(RR(a[0], a[1])); break;
                case "PIX": b.Add(0x21); b.Add(RR(a[0], a[1])); W16(b, ValOrLabel(a[2], labels)); break;
                case "CLS":
                    if (a.Length == 0) b.Add(0x22);
                    else { b.Add(0xA2); W16(b, ValOrLabel(a[0], labels)); }
                    break;
                case "PAL": b.Add(0x23); b.Add((byte)(Val(new[] { a[0] }, labels, op) & 0xFF)); W16(b, ValOrLabel(a[1], labels)); break;
                case "SHDR":
                    if (a.Length == 0) b.Add(0x24);
                    else
                    {
                        if (!blobs.TryGetValue(a[0], out int addr)) throw new Exception($"Bilinmeyen shader: {a[0]}");
                        b.Add(0xA4); W16(b, (ushort)addr);
                    }
                    break;
                case "SHDU": b.Add(0x25); b.Add((byte)(Val(new[] { a[0] }, labels, op) & 0xFF)); b.Add(Reg(a[1])); break;
                case "CLI": b.Add(0x26); break;
                case "SEI": b.Add(0x27); break;
                case "RTI": b.Add(0x28); break;
                case "IN": b.Add(0x29); b.Add(Reg(a[0])); b.Add((byte)(Val(new[] { a[1] }, labels, op) & 0xFF)); break;
                case "OUT": b.Add(0x2A); b.Add(Reg(a[1])); b.Add((byte)(Val(new[] { a[0] }, labels, op) & 0xFF)); break;
                case "LDX": b.Add(0x32); b.Add(RR(a[0], a[1])); break; // LDX Rdst, Rptr: Rdst = [Rptr]
                case "STX": b.Add(0x33); b.Add(RR(a[0], a[1])); break; // STX Rptr, Rsrc: [Rptr] = Rsrc
                case "SETCR": b.Add(0x34); b.Add(Reg(a[0])); break; // SETCR Rr: kalem = Rr & 15 (dinamik renk)
                case "JMPR": b.Add(0x35); b.Add(Reg(a[0])); break; // JMPR Rr: PC = Rr (dolaylı atlama, bootloader)
                default: throw new Exception($"Bilinmeyen komut: {op} (0x{at:X4})");
            }
            return b.ToArray();
        }

        // ---- çöz (CPU fetch) ----

        public static (Instruction Ins, int Size) Decode(byte[] mem, int pc)
        {
            pc &= 0xFFFF;
            byte B(int i) => mem[(pc + i) & 0xFFFF];
            ushort W(int i) => (ushort)(B(i) | (B(i + 1) << 8));

            byte op = B(0);
            bool immForm = (op & 0x80) != 0;
            byte base_ = (byte)(op & 0x7F);

            // imm16'lı ALU formu: 0x80+taban
            if (immForm)
            {
                Opcode m = base_ switch
                {
                    0x01 => Opcode.MOV, 0x02 => Opcode.ADD, 0x03 => Opcode.SUB,
                    0x04 => Opcode.MUL, 0x05 => Opcode.DIV, 0x06 => Opcode.MOD,
                    0x07 => Opcode.AND, 0x08 => Opcode.OR, 0x09 => Opcode.XOR,
                    0x0A => Opcode.CMP, 0x2B => Opcode.TEST, 0x10 => Opcode.PUSH, 0x22 => Opcode.CLS,
                    0x24 => Opcode.SHDR, _ => throw new Exception($"Bozuk opcode: 0x{op:X2}")
                };
                if (m == Opcode.PUSH) return (new Instruction(m, 0, 0, W(2), true), 4);
                if (m == Opcode.CLS) return (new Instruction(m, 0, 0, W(1), true), 3);
                if (m == Opcode.SHDR) return (new Instruction(m, 0, 0, W(1), true), 3);
                return (new Instruction(m, (byte)(B(1) & 15), 0, W(2), true), 4);
            }

            switch ((Opcode)op)
            {
                case Opcode.NOP: return (new Instruction(Opcode.NOP), 1);
                case Opcode.MOV: case Opcode.ADD: case Opcode.SUB: case Opcode.MUL:
                case Opcode.DIV: case Opcode.MOD: case Opcode.AND: case Opcode.OR:
                case Opcode.XOR: case Opcode.CMP: case Opcode.TEST:
                    return (new Instruction((Opcode)op, (byte)(B(1) >> 4), (byte)(B(1) & 15)), 2);
                case Opcode.INC: case Opcode.DEC: case Opcode.NOT: case Opcode.POP: case Opcode.SETCR: case Opcode.JMPR:
                    return (new Instruction((Opcode)op, (byte)(B(1) & 15)), 2);
                case Opcode.LDX: case Opcode.STX:
                    return (new Instruction((Opcode)op, (byte)(B(1) >> 4), (byte)(B(1) & 15)), 2);
                case Opcode.SHL: case Opcode.SHR:
                    return (new Instruction((Opcode)op, (byte)(B(1) & 15), 0, B(2), true), 3);
                case Opcode.PUSH:
                    return (new Instruction(Opcode.PUSH, (byte)(B(1) & 15)), 2);
                case Opcode.JMP: case Opcode.JZ: case Opcode.JNZ: case Opcode.JC:
                case Opcode.JNC: case Opcode.CALL:
                case Opcode.JE: case Opcode.JNE: case Opcode.JGT:
                case Opcode.JLT: case Opcode.JGE: case Opcode.JLE:
                    return (new Instruction((Opcode)op, 0, 0, W(1), true), 3);
                case Opcode.RET: return (new Instruction(Opcode.RET), 1);
                case Opcode.LOAD: case Opcode.STORE: case Opcode.LDR: case Opcode.STR:
                    return (new Instruction((Opcode)op, (byte)(B(1) & 15), 0, W(2), true), 4);
                case Opcode.HLT: return (new Instruction(Opcode.HLT), 1);
                case Opcode.MODE: case Opcode.SETC:
                    return (new Instruction((Opcode)op, 0, 0, B(1), true), 2);
                case Opcode.PLOT:
                    return (new Instruction(Opcode.PLOT, (byte)(B(1) >> 4), (byte)(B(1) & 15)), 2);
                case Opcode.PIX:
                    return (new Instruction(Opcode.PIX, (byte)(B(1) >> 4), (byte)(B(1) & 15), W(2), true), 4);
                case Opcode.CLS: return (new Instruction(Opcode.CLS), 1);
                case Opcode.PAL:
                    return (new Instruction(Opcode.PAL, B(1), 0, W(2), true), 4);
                case Opcode.SHDR: return (new Instruction(Opcode.SHDR), 1);
                case Opcode.SHDU:
                    return (new Instruction(Opcode.SHDU, B(1), B(2)), 3);
                case Opcode.CLI: return (new Instruction(Opcode.CLI), 1);
                case Opcode.SEI: return (new Instruction(Opcode.SEI), 1);
                case Opcode.RTI: return (new Instruction(Opcode.RTI), 1);
                case Opcode.IN:
                    return (new Instruction(Opcode.IN, (byte)(B(1) & 15), 0, B(2), true), 3);
                case Opcode.OUT:
                    return (new Instruction(Opcode.OUT, (byte)(B(1) & 15), 0, B(2), true), 3);
                default: throw new Exception($"Bozuk opcode: 0x{op:X2}");
            }
        }

        // ---- cycle maliyeti (HZ = cycle/sn) ----

        public static int Cycles(Opcode op) => op switch
        {
            Opcode.MUL or Opcode.DIV => 12,
            Opcode.CALL => 6,
            Opcode.RET or Opcode.RTI => 5,
            Opcode.LOAD or Opcode.STORE => 5,
            Opcode.LDR or Opcode.STR => 4,
            Opcode.LDX or Opcode.STX => 4,
            Opcode.PUSH or Opcode.POP or Opcode.IN or Opcode.OUT => 4,
            Opcode.JMP or Opcode.CALL => 3,
            Opcode.JZ or Opcode.JNZ or Opcode.JC or Opcode.JNC
            or Opcode.JE or Opcode.JNE or Opcode.JGT
            or Opcode.JLT or Opcode.JGE or Opcode.JLE => 3,
            Opcode.PIX or Opcode.PLOT => 12,
            Opcode.PAL => 8,
            Opcode.MODE => 50,
            Opcode.CLS => 200,
            Opcode.SHDR => 8,
            Opcode.HLT or Opcode.NOP or Opcode.CLI or Opcode.SEI or Opcode.SETC or Opcode.SHDU or Opcode.SETCR or Opcode.JMPR => 1,
            _ => 2
        };

        // ---- .nxb binary formatı: "NXB1" + yük u16 + giriş u16 + uzunluk u32 + imaj ----

        public static byte[] SaveBinary(AsmProgram p)
        {
            var b = new List<byte>();
            b.AddRange(Encoding.ASCII.GetBytes("NXB1"));
            b.Add((byte)p.LoadAddress); b.Add((byte)(p.LoadAddress >> 8));
            b.Add((byte)p.EntryPoint); b.Add((byte)(p.EntryPoint >> 8));
            int n = p.Image.Length;
            b.Add((byte)n); b.Add((byte)(n >> 8)); b.Add((byte)(n >> 16)); b.Add((byte)(n >> 24));
            b.AddRange(p.Image);
            return b.ToArray();
        }

        public static (byte[] Image, int Load, int Entry) ParseBinary(byte[] nxb)
        {
            if (nxb.Length < 12 || Encoding.ASCII.GetString(nxb, 0, 4) != "NXB1")
                throw new Exception("nxb bozuk (büyü)");
            int load = nxb[4] | (nxb[5] << 8);
            int entry = nxb[6] | (nxb[7] << 8);
            int len = nxb[8] | (nxb[9] << 8) | (nxb[10] << 16) | (nxb[11] << 24);
            if (len < 0 || nxb.Length < 12 + len) throw new Exception("nxb bozuk (uzunluk)");
            var img = new byte[len];
            Array.Copy(nxb, 12, img, 0, len);
            return (img, load, entry);
        }
    }
}
