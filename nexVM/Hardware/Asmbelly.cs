using System;
using System.Collections.Generic;
using System.Text;

namespace nexVM.Hardware
{
    // Asmbelly — C benzeri ön-yüz, seviye korunur: makine kodu hâlâ ham byte,
    // CPU hâlâ fetch+decode yapar. Bu sınıf SADECE metin üretir (şeker), runtime yok.
    //
    // C'den gelenler (düşük seviye korunarak):
    //   string msg = "Hi";      | char* msg = "Hi";   -> msg: DB "Hi", 0  (NUL, C gibi)
    //   var x = 10;             | int x = 10; | byte x = 5; | word x = 0x1234;
    //                           | int buf[16];              -> DB rezervi (sıfırla)
    //   func topla:             | endfunc
    //   return R1;              | return 5; | return; | ret  -> MOV R0, v + RET (C: R0=retval)
    //   if (R0 == 5 && R1 != 0) { ... } else { ... }
    //   while (R0 < 10 || R1 == 0) { ... }
    //   Mantıksal: && || ! == != < > <= >=  (TEK satırda & | ^ ~ << >> de yazılır)
    //   Yeni komutlar (ISA'ya eklendi, ham opcode): TEST JE JNE JGT JLT JGE JLE
    //   reboot               ; gercek donanim rebootu (OUT 0x64, 0xFE, donus yok)
    //
    // Örnek:
    //   string msg = "A";
    //   func main:
    //     LOAD R0, [msg]
    //     if (R0 == 65 && R1 != 0) {
    //       MOV R0, 1
    //     } else {
    //       MOV R0, 0
    //     }
    //     return R0;
    public static class Asmbelly
    {
        private sealed class Block
        {
            public string Kind; // "if" | "while"
            public int Id;
            public string EndLabel = "";
            public string ElseLabel = "";
            public string TopLabel = "";
            public bool HasElse;
            public Block(string k, int id) { Kind = k; Id = id; }
        }

        public static string Compile(string src)
        {
            var outer = new List<string>();
            var decls = new List<string>(); // string/var DB'leri sona eklenir (kodla karışmaz)
            var blockStack = new Stack<Block>();
            int bid = 0;

            string[] rawLines = src.Split('\n');
            foreach (var raw0 in rawLines)
            {
                string line = StripComment(raw0).Trim();
                if (line.Length == 0) continue;

                // trailing ';' C-terminatörü tolere et (ISA'da zaten yorum başı, zararsız)
                line = line.TrimEnd();
                if (line.EndsWith(";")) line = line[..^1].Trim();
                if (line.Length == 0) continue;

                string low = line.ToLowerInvariant();

                // ---- string / char* ----
                if (low.StartsWith("string ") || low.StartsWith("char* ") || low.StartsWith("char *"))
                {
                    decls.Add(CompileStringDecl(line));
                    continue;
                }
                // ---- var/int/word/byte (+dizi) ----
                if (low.StartsWith("var ") || low.StartsWith("int ") || low.StartsWith("word ")
                    || low.StartsWith("byte ") || low.StartsWith("char "))
                {
                    // "char x" tekil char (byte) — "char*" yukarıda yakalandı
                    decls.Add(CompileVarDecl(line));
                    continue;
                }
                // ---- func / endfunc ----
                if (low.StartsWith("func "))
                {
                    string name = line[4..].Trim().TrimEnd(':').Trim();
                    outer.Add(name + ":");
                    continue;
                }
                if (low is "endfunc" or "endfunc:" or "end")
                {
                    continue; // kullanıcı RET/return yazar; blok kapatma yok
                }
                // ---- return ----
                if (low is "return" or "ret" || low.StartsWith("return ") || low.StartsWith("return\t")
                    || low.StartsWith("ret ") || low == "return;" || low == "ret;")
                {
                    outer.Add(CompileReturn(line));
                    continue;
                }
                // ---- reboot (gercek donanim reseti: OUT 0x64, 0xFE) ----
                if (low is "reboot")
                {
                    outer.Add("MOV R15, 0xFE");
                    outer.Add("OUT 0x64, R15");
                    continue;
                }
                // ---- if (...) { ----
                if (low.StartsWith("if "))
                {
                    string cond = ExtractParen(line);
                    var b = new Block("if", bid++);
                    b.EndLabel = $"__if_end_{b.Id}";
                    b.ElseLabel = $"__if_else_{b.Id}";
                    blockStack.Push(b);
                    foreach (var l in CompileCondJump(cond, b.ElseLabel, false))
                        outer.Add(l);
                    continue;
                }
                // ---- while (...) { ----
                if (low.StartsWith("while "))
                {
                    string cond = ExtractParen(line);
                    var b = new Block("while", bid++);
                    b.TopLabel = $"__wh_top_{b.Id}";
                    b.EndLabel = $"__wh_end_{b.Id}";
                    blockStack.Push(b);
                    outer.Add(b.TopLabel + ":");
                    foreach (var l in CompileCondJump(cond, b.EndLabel, false))
                        outer.Add(l);
                    continue;
                }
                // ---- } else { / } else / else { / else ----
                if (low.StartsWith("}"))
                {
                    string rest = line[1..].Trim().TrimEnd('{').Trim();
                    if (rest.StartsWith("else"))
                    {
                        if (blockStack.Count == 0) throw new Exception("else eşleşmedi");
                        var b = blockStack.Peek();
                        if (b.Kind != "if") throw new Exception("else sadece if ile");
                        outer.Add($"JMP {b.EndLabel}");
                        outer.Add(b.ElseLabel + ":");
                        b.HasElse = true;
                    }
                    else
                    {
                        // blok kapat
                        if (blockStack.Count == 0) throw new Exception("} eşleşmedi");
                        var b = blockStack.Pop();
                        if (b.Kind == "if")
                            outer.Add((b.HasElse ? b.EndLabel : b.ElseLabel) + ":");
                        else
                        {
                            outer.Add($"JMP {b.TopLabel}");
                            outer.Add(b.EndLabel + ":");
                        }
                    }
                    // "} else {" satırında else'den sonra { vardı, tükettik.
                    continue;
                }
                if (low is "else" or "else {")
                {
                    if (blockStack.Count == 0) throw new Exception("else eşleşmedi");
                    var b = blockStack.Peek();
                    outer.Add($"JMP {b.EndLabel}");
                    outer.Add(b.ElseLabel + ":");
                    b.HasElse = true;
                    continue;
                }
                if (low is "{") continue;
                if (low is "}") // tek kapanış (yukarıdaki }-else zaten yakalar ama güvence)
                {
                    if (blockStack.Count == 0) throw new Exception("} eşleşmedi");
                    var b = blockStack.Pop();
                    if (b.Kind == "if")
                        outer.Add((b.HasElse ? b.EndLabel : b.ElseLabel) + ":");
                    else
                    {
                        outer.Add($"JMP {b.TopLabel}");
                        outer.Add(b.EndLabel + ":");
                    }
                    continue;
                }

                // ---- düz ISA satırı: mantıksal takma adları genişlet ----
                outer.Add(ExpandAliases(line));
            }

            if (blockStack.Count > 0) throw new Exception("kapanmamış if/while bloğu");

            var sb = new StringBuilder();
            foreach (var l in outer) sb.AppendLine(l);
            if (decls.Count > 0)
            {
                sb.AppendLine("JMP __asmb_end");
                foreach (var d in decls) sb.AppendLine(d);
                sb.AppendLine("__asmb_end:");
            }
            return sb.ToString();
        }

        public static AsmProgram Assemble(string asmbellySrc, int loadAddress = 0x0200)
            => ISA.Assemble(Compile(asmbellySrc), loadAddress);

        // Çok dosyalı guest derleme: INCLUDE satırları ana dile ait sayılır,
        // önce dosyalar birleşir, sonra C-şekeri çözülür, en son ham ISA'ya inilir.
        public static AsmProgram AssembleFile(string path, int loadAddress = 0x0200)
        {
            string full = System.IO.Path.GetFullPath(path);
            string src = System.IO.File.ReadAllText(full);
            string dir = System.IO.Path.GetDirectoryName(full) ?? ".";
            var sb = new StringBuilder();
            var stack = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { full };
            ExpandIncludesInto(src, dir, stack, 0, sb);
            return Assemble(sb.ToString(), loadAddress);
        }

        private static void ExpandIncludesInto(string src, string baseDir, HashSet<string> stack, int depth, StringBuilder sb)
        {
            if (depth > 16) throw new Exception("INCLUDE derinliği aşıldı (döngü?)");
            foreach (var raw in src.Split('\n'))
            {
                string t = raw.Split(';')[0].Trim();
                if (FirstWord(t).ToLowerInvariant() == "include")
                {
                    int q1 = t.IndexOf('"');
                    int q2 = t.LastIndexOf('"');
                    if (q1 < 0 || q2 <= q1) throw new Exception($"INCLUDE \"dosya\" bekleniyordu: {t}");
                    string full = System.IO.Path.GetFullPath(System.IO.Path.Combine(baseDir, t[(q1 + 1)..q2]));
                    if (!System.IO.File.Exists(full)) throw new Exception($"INCLUDE bulunamadı: {full}");
                    if (!stack.Add(full)) throw new Exception($"INCLUDE döngüsü: {full}");
                    ExpandIncludesInto(System.IO.File.ReadAllText(full), System.IO.Path.GetDirectoryName(full) ?? ".", stack, depth + 1, sb);
                    stack.Remove(full);
                    continue;
                }
                sb.AppendLine(raw);
            }
        }

        // ---- decl derleyiciler ----

        private static string CompileStringDecl(string line)
        {
            // string msg = "Hi";  |  char* msg = "Hi";
            int eq = line.IndexOf('=');
            if (eq < 0) throw new Exception($"Şekil: string ad = \"...\" : {line}");
            string left = line[..eq].Trim();
            string right = line[(eq + 1)..].Trim();
            string name = left.Split(new[] { ' ', '\t', '*' }, StringSplitOptions.RemoveEmptyEntries)[^1];
            if (!IsIdent(name)) throw new Exception($"Değişken adı: {name}");
            string inner = Unquote(right);
            return $"{name}: DB \"{Escape(inner)}\", 0";
        }

        private static string CompileVarDecl(string line)
        {
            // var x = 10; | int x = 10; | byte b = 5; | word w = 0x1234; | int buf[16]; | int buf[4] = 1,2,3,4;
            int eq = line.IndexOf('=');
            string left = (eq < 0 ? line : line[..eq]).Trim();
            string right = eq < 0 ? "" : line[(eq + 1)..].Trim();
            var parts = left.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) throw new Exception($"Şekil: var ad = değer : {line}");
            string namePart = parts[^1]; // ad veya ad[N]
            string name = namePart;
            int arrN = -1;
            int br = namePart.IndexOf('[');
            if (br >= 0)
            {
                name = namePart[..br];
                string n = namePart[(br + 1)..].TrimEnd(']');
                arrN = int.Parse(n.Trim());
            }
            if (!IsIdent(name)) throw new Exception($"Değişken adı: {name}");
            string kind = parts[0].ToLowerInvariant();

            if (arrN >= 0)
            {
                if (right.Length == 0)
                    return $"{name}: DB " + string.Join(", ", Zeros(arrN));
                var vals = right.Split(new[] { ',', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                var bytes = new List<string>();
                foreach (var v in vals) bytes.Add(v.Trim());
                while (bytes.Count < arrN) bytes.Add("0");
                return $"{name}: DB " + string.Join(", ", bytes);
            }
            if (right.Length == 0) return $"{name}: DB 0, 0";
            right = right.Trim();
            // word/int/var = 2 byte little-endian (DB lo, hi olarak aç)
            if (kind is "var" or "int" or "word")
            {
                // sabit sayıysa lo/hi'ye böl, değilse 2 baytlık yer tut + yama notu
                // basitlik: sayı değilse DB 0,0 + MOV ile runtime init gerekir — burada DB + ayrı init satırı üretemeyiz,
                // o yüzden etiketi word gibi kullan: kullanıcı LOAD ile okur.
                if (TryParseNum(right, out int v))
                    return $"{name}: DB {v & 255}, {(v >> 8) & 255}";
                return $"{name}: DB 0, 0";
            }
            return $"{name}: DB {right}";
        }

        private static string CompileReturn(string line)
        {
            // return R1 | return 5 | return | ret
            string t = line.Trim();
            if (t.EndsWith(";")) t = t[..^1];
            var tk = t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (tk.Length <= 1) return "RET";
            string v = tk[1].Trim();
            if (v is "" or ";") return "RET";
            // C kuralı: dönüş R0'da. Seviye korunur: MOV + RET (ekstra opcode yok).
            return $"MOV R0, {v}\nRET";
        }

        // ---- koşul -> atlama ----

        private static List<string> CompileCondJump(string cond, string falseLabel, bool _unused)
        {
            // OR-grupları: a || b  (her biri && listesi)
            var orGroups = SplitTop(cond, "||");
            var outs = new List<string>();
            if (orGroups.Count > 1)
            {
                string okLabel = $"__or_ok_{falseLabel}";
                foreach (var g in orGroups)
                {
                    string andOk = NextTmp(okLabel);
                    foreach (var l in CompileAndChain(g, andOk, inverting: false, needOkJump: true))
                        outs.Add(l);
                    // bu grup tutmadıysa sonrakini dene (düşme) — CompileAndChain false'ta düşer
                }
                outs.Add($"JMP {falseLabel}");
                outs.Add(okLabel + ":");
                return outs;
            }
            return CompileAndChain(cond, falseLabel, inverting: true, needOkJump: false);
        }

        private static int _tmp;
        private static string NextTmp(string baseL) => baseL + $"_{_tmp++}";

        private static List<string> CompileAndChain(string cond, string label, bool inverting, bool needOkJump)
        {
            // inverting=true: koşul SAĞLANMAZSA label'a zıpla (if/while girişi).
            // needOkJump=true: koşul SAĞLANIRSA label'a zıpla (|| grubu).
            var outs = new List<string>();
            var atoms = SplitTop(cond, "&&");
            foreach (var atom0 in atoms)
            {
                string atom = atom0.Trim();
                if (atom.StartsWith("(") && atom.EndsWith(")"))
                    atom = atom[1..^1].Trim();
                string jmp = CompileAtom(atom, label, inverting, needOkJump);
                outs.Add(jmp);
            }
            return outs;
        }

        private static string CompileAtom(string atom, string label, bool inverting, bool needOkJump)
        {
            // tekil: !X | A == B | A != B | A > B | A < B | A >= B | A <= B | A (nonzero)
            atom = atom.Trim();
            if (atom.StartsWith("!"))
            {
                string x = atom[1..].Trim().Trim('(', ')', ' ');
                // !X: X==0 ise true. inverting ile birleştir:
                // if-girişi (inverting): !X sağlanmazsa zıpla = X!=0 ise zıpla => JNZ
                // or-grubu (needOkJump): !X sağlanırsa zıpla = X==0 ise zıpla => JZ
                string setup = CmpZero(x);
                return needOkJump ? $"{setup}\nJZ {label}" : $"{setup}\nJNZ {label}";
            }
            string[] ops = { "==", "!=", ">=", "<=", ">", "<" };
            foreach (var op in ops)
            {
                int i = IndexOfOp(atom, op);
                if (i < 0) continue;
                string a = atom[..i].Trim();
                string b = atom[(i + op.Length)..].Trim();
                string setup = CmpAB(a, b);
                string j = op switch
                {
                    "==" => needOkJump ? $"JZ {label}" : $"JNZ {label}",
                    "!=" => needOkJump ? $"JNZ {label}" : $"JZ {label}",
                    ">" => needOkJump ? $"JGT {label}" : $"JLE {label}",
                    "<" => needOkJump ? $"JLT {label}" : $"JGE {label}",
                    ">=" => needOkJump ? $"JGE {label}" : $"JLT {label}",
                    _ => needOkJump ? $"JLE {label}" : $"JGT {label}", // "<="
                };
                return $"{setup}\n{j}";
            }
            // yalın: nonzero ise true
            string s = CmpZero(atom);
            return needOkJump ? $"{s}\nJNZ {label}" : $"{s}\nJZ {label}";
        }

        private static string CmpZero(string x)
        {
            x = x.Trim();
            if (IsReg(x)) return $"CMP {x}, 0";
            if (TryParseNum(x, out int v)) return $"CMP R15, R15\nPUSH {v}\nPOP R15\nCMP R15, 0";
            // bellek etiketi: LOAD ile R15'e al
            return $"LOAD R15, [{x}]\nCMP R15, 0";
        }

        private static string CmpAB(string a, string b)
        {
            a = a.Trim(); b = b.Trim();
            string la = LoadInto("R14", a);
            string lb = LoadInto("R15", b);
            var sb = new StringBuilder();
            if (la.Length > 0) sb.AppendLine(la);
            if (lb.Length > 0) sb.AppendLine(lb);
            string ra = IsReg(a) ? a : "R14";
            string rb = IsReg(b) ? b : (IsReg(a) ? b : "R15");
            // b sayı ve a reg ise doğrudan: CMP R, imm
            if (IsReg(a) && !IsReg(b) && TryParseNum(b, out _)) rb = b;
            else if (!IsReg(a) && IsReg(b)) { ra = "R14"; rb = b; }
            sb.Append($"CMP {ra}, {rb}");
            return sb.ToString();
        }

        private static string LoadInto(string reg, string operand)
        {
            operand = operand.Trim();
            if (IsReg(operand) || TryParseNum(operand, out _)) return "";
            return $"LOAD {reg}, [{operand}]";
        }

        // ---- yardımcılar ----

        private static string ExpandAliases(string line)
        {
            // C yazımı -> ISA: && || JE JNE vs zaten opcode; burada sadece metinsel şeker:
            // "RETURN" büyük harf, "TEST" zaten var. Ekstra: "==" tek başına yazıldıysa CMP'ye çevirme
            // (koşullar zaten çözüldü). Düz satırı aynen geçir, sadece RETURN büyük harfi normalize et.
            string t = line.Trim();
            string first = FirstWord(t).ToUpperInvariant();
            if (first is "RETURN" or "RET")
            {
                var tk = t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (tk.Length <= 1) return "RET";
                return $"MOV R0, {tk[1]}\nRET";
            }
            return line;
        }

        private static string ExtractParen(string line)
        {
            int s = line.IndexOf('(');
            if (s < 0) throw new Exception($"if/while (...) bekleniyordu: {line}");
            int depth = 0, e = -1;
            for (int i = s; i < line.Length; i++)
            {
                if (line[i] == '(') depth++;
                else if (line[i] == ')') { depth--; if (depth == 0) { e = i; break; } }
            }
            if (e < 0) throw new Exception($"kapanmamış parantez: {line}");
            return line[(s + 1)..e].Trim();
        }

        private static List<string> SplitTop(string s, string sep)
        {
            var parts = new List<string>();
            int depth = 0, start = 0;
            bool inStr = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '"' && (i == 0 || s[i - 1] != '\\')) inStr = !inStr;
                if (inStr) continue;
                if (c == '(') depth++;
                else if (c == ')') depth--;
                else if (depth == 0 && i + sep.Length <= s.Length && s.AsSpan(i, sep.Length).SequenceEqual(sep.AsSpan()))
                {
                    parts.Add(s[start..i]);
                    i += sep.Length - 1;
                    start = i + 1;
                }
            }
            parts.Add(s[start..]);
            return parts;
        }

        private static int IndexOfOp(string s, string op)
        {
            bool inStr = false;
            for (int i = 0; i + op.Length <= s.Length; i++)
            {
                if (s[i] == '"') inStr = !inStr;
                if (inStr) continue;
                if (i + op.Length <= s.Length && s.AsSpan(i, op.Length).SequenceEqual(op.AsSpan()))
                {
                    // "==" içinde "=" tekil yakalamasın diye çağrı sırası önemli (uzun önce)
                    return i;
                }
            }
            return -1;
        }

        private static string StripComment(string raw)
        {
            // "//" yorum + ";" yorum (ancak "..." içi değil)
            bool inStr = false;
            for (int i = 0; i < raw.Length; i++)
            {
                if (raw[i] == '"' && (i == 0 || raw[i - 1] != '\\')) inStr = !inStr;
                if (inStr) continue;
                if (raw[i] == '/' && i + 1 < raw.Length && raw[i + 1] == '/')
                    return raw[..i];
                if (raw[i] == ';')
                {
                    // C-terminatörü mü yorum mu? Satırda '"' yoksa ve öncesinde
                    // komut varsa terminatör say — ISA zaten ';' sonrasını atar, burada kesmek güvenli.
                    // String içini yukarıda koruduk.
                    return raw[..i];
                }
            }
            return raw;
        }

        private static string FirstWord(string t)
        {
            t = t.Trim();
            int i = t.IndexOfAny(new[] { ' ', '\t' });
            return i < 0 ? t : t[..i];
        }

        private static bool IsReg(string s)
        {
            s = s.Trim();
            return s.Length >= 2 && (s[0] is 'R' or 'r') && int.TryParse(s[1..], out int r) && r is >= 0 and < 16;
        }

        private static bool IsIdent(string s)
        {
            if (s.Length == 0 || !(char.IsLetter(s[0]) || s[0] == '_')) return false;
            foreach (char c in s) if (!(char.IsLetterOrDigit(c) || c == '_')) return false;
            return true;
        }

        private static bool TryParseNum(string s, out int v)
        {
            s = s.Trim();
            try
            {
                if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) { v = Convert.ToInt32(s[2..], 16); return true; }
                if (s.StartsWith("0b", StringComparison.OrdinalIgnoreCase)) { v = Convert.ToInt32(s[2..], 2); return true; }
                return int.TryParse(s, out v);
            }
            catch { v = 0; return false; }
        }

        private static string Unquote(string r)
        {
            r = r.Trim().TrimEnd(';').Trim();
            if (r.Length >= 2 && r[0] == '"' && r[^1] == '"') return r[1..^1];
            throw new Exception($"String bekleniyordu: {r}");
        }

        private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        private static IEnumerable<string> Zeros(int n) { for (int i = 0; i < n; i++) yield return "0"; }
    }
}
