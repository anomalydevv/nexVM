using System;
using System.Collections.Generic;
using System.Text;

namespace nexVM.Hardware
{
    // VortexScript (.vos) — C-benzeri güvenli ön-yüz, hedef: ham ISA metni.
    // Kural: bu sınıf SADECE metin üretir (şeker derleyici), runtime yok.
    // Çıktı ISA.Assemble ile makine koduna iner, SetupMedia --vos ile
    // floppy'e yazılır. Önizleme: SetupMedia --dump-vos prog.vos
    //
    // Tipler: byte (u8) | word/int (u16). Hepsi işaretsiz; taşma sarmalar
    // (VM kuralı), sessiz tanımsız davranış YOK.
    //   byte x = 5; | word y; | int z = 0x1234; | char c = 'A';
    //   byte buf[16]; | word tab[4] = {1, 2, 3}; | string msg = "Hi\n";
    //   func topla(a, b) { return a + b; }
    //   func main() {
    //     word t = 0;
    //     for (i = 0; i < 10; i = i + 1) { t = t + i; }
    //     if (t == 45) { outp(0x1B, 65); }
    //     return t;
    //   }
    //
    // Güvenlik (derleme HATASI verir, sessiz kesme yok):
    //   - byte'a sığmayan sabit, word'e sığmayan sabit, boyutu < 1 dizi
    //   - sabit dizi indeksi aralık dışı; değişken indeks [0, N-1] kelepçeli
    //   - sabite bölme/mod alma, 16+ sabit kaydırma
    //   - bilinmeyen ad, argüman sayısı uyuşmazlığı, 4'ten çok argüman
    //   - port OUT/IN'de port sayısı sabit olmalı (ham opcode kuralı)
    //   - işaretçi yok (char* reddedilir), func main zorunlu
    //   - etiket çakışması derleyici tarafından yakalanır (ISA kuralı)
    // Çalışma-anı kuralları (VM'den gelir, belgelenir):
    //   - sıfıra bölme/mod: hedef yazmaç DEĞİŞMEZ (tuzak yok)
    //   - değişken kaydırma sayacı &31 ile maskelenir
    //   - u16 -> byte atamada alt 8 bit alınır (tanımlı sarma)
    // Kaçış kapağı (güvensiz, uzman işi): asm "OUT 0x1D, R0";
    public static class Vortex
    {
        public static string Compile(string source)
            => new Compiler(ExpandIncludes(source, ".", new HashSet<string>(StringComparer.OrdinalIgnoreCase), 0)).Run();
        public static string CompileFile(string path)
        {
            string full = System.IO.Path.GetFullPath(path);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { full };
            string expanded = ExpandIncludes(System.IO.File.ReadAllText(full), System.IO.Path.GetDirectoryName(full) ?? ".", seen, 0);
            return new Compiler(expanded).Run();
        }

        // Modüler derleme: satır bazında `include "dosya.vos";` (noktalı virgül şart
        // değil, büyük/küçük harf duyarsız). Her dosya derleme birimine bir kez gömülür
        // (elmas include güvenli), derinlik <= 16, yol içeren dosyaya göre çözülür.
        // Yorum satırındaki include işletilmez. `include` artık ayrılmış sözcüktür.
        private static string ExpandIncludes(string src, string baseDir, HashSet<string> seen, int depth)
        {
            if (depth > 16) throw new Exception("Vortex: include derinliği aşıldı (döngü?)");
            var sb = new StringBuilder();
            foreach (var raw in src.Split('\n'))
            {
                string code = raw.Trim();
                int ci = code.IndexOf("//", StringComparison.Ordinal);
                if (ci >= 0) code = code[..ci].Trim();
                if (code.StartsWith("include", StringComparison.OrdinalIgnoreCase) &&
                    (code.Length == 7 || char.IsWhiteSpace(code[7])))
                {
                    string rest = code[7..].Trim();
                    if (rest.EndsWith(";")) rest = rest[..^1].Trim();
                    if (rest.Length > 1 && rest.StartsWith("\"") && rest.EndsWith("\""))
                    {
                        string rel = rest[1..^1];
                        string full = System.IO.Path.GetFullPath(System.IO.Path.Combine(baseDir, rel));
                        if (!System.IO.File.Exists(full)) throw new Exception($"Vortex: include bulunamadı: {full}");
                        sb.AppendLine($"// include {rel}");
                        if (seen.Add(full))
                            sb.Append(ExpandIncludes(System.IO.File.ReadAllText(full), System.IO.Path.GetDirectoryName(full) ?? ".", seen, depth + 1));
                        continue;
                    }
                    throw new Exception($"Vortex: include \"dosya\" bekleniyordu: {raw.Trim()}");
                }
                sb.AppendLine(raw);
            }
            return sb.ToString();
        }

        // ---------- sözlük ----------

        private enum TK { Ident, Num, Str, Chr, Sym, Op2, Eof }

        private sealed class Tok
        {
            public TK Kind; public string Text; public int Value;
            public Tok(TK k, string t, int v = 0) { Kind = k; Text = t; Value = v; }
        }

        private static List<Tok> Lex(string src)
        {
            var out_ = new List<Tok>();
            int i = 0;
            while (i < src.Length)
            {
                char c = src[i];
                if (c == '/' && i + 1 < src.Length && src[i + 1] == '/')
                { while (i < src.Length && src[i] != '\n') i++; continue; }
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (char.IsLetter(c) || c == '_')
                {
                    int s = i;
                    while (i < src.Length && (char.IsLetterOrDigit(src[i]) || src[i] == '_')) i++;
                    out_.Add(new Tok(TK.Ident, src[s..i]));
                    continue;
                }
                if (char.IsDigit(c))
                {
                    int s = i, v;
                    if (c == '0' && i + 1 < src.Length && (src[i + 1] == 'x' || src[i + 1] == 'X'))
                    { i += 2; s = i; while (i < src.Length && Uri.IsHexDigit(src[i])) i++; v = Convert.ToInt32(src[s..i], 16); }
                    else if (c == '0' && i + 1 < src.Length && (src[i + 1] == 'b' || src[i + 1] == 'B'))
                    { i += 2; s = i; while (i < src.Length && (src[i] == '0' || src[i] == '1')) i++; v = Convert.ToInt32(src[s..i], 2); }
                    else
                    { while (i < src.Length && char.IsDigit(src[i])) i++; v = int.Parse(src[s..i]); }
                    if (v is < 0 or > 65535) throw new Exception($"Vortex: sayı aralık dışı: {v}");
                    out_.Add(new Tok(TK.Num, src[s..i], v));
                    continue;
                }
                if (c == '"')
                {
                    var sb = new StringBuilder(); i++;
                    while (i < src.Length && src[i] != '"')
                    {
                        if (src[i] == '\\' && i + 1 < src.Length) sb.Append((char)Esc(src, ref i));
                        else sb.Append(src[i++]);
                    }
                    if (i >= src.Length) throw new Exception("Vortex: kapanmamış string");
                    i++;
                    out_.Add(new Tok(TK.Str, sb.ToString()));
                    continue;
                }
                if (c == '\'')
                {
                    i++; int v;
                    if (i < src.Length && src[i] == '\\') v = Esc(src, ref i);
                    else
                    {
                        if (i >= src.Length) throw new Exception("Vortex: kapanmamış char");
                        v = src[i++];
                    }
                    if (i >= src.Length || src[i] != '\'') throw new Exception("Vortex: char tek bayt olmalı");
                    i++;
                    if (v > 255) throw new Exception("Vortex: char 0..255 olmalı");
                    out_.Add(new Tok(TK.Chr, ((char)v).ToString(), v));
                    continue;
                }
                string two = i + 1 < src.Length ? src.Substring(i, 2) : "";
                if (two is "==" or "!=" or "<=" or ">=" or "&&" or "||" or "<<" or ">>")
                { out_.Add(new Tok(TK.Op2, two)); i += 2; continue; }
                if ("+-*/%&|^~!<>=\"(){}[];,".IndexOf(c) >= 0)
                { out_.Add(new Tok(TK.Sym, c.ToString())); i++; continue; }
                throw new Exception($"Vortex: tanınmayan karakter '{c}'");
            }
            out_.Add(new Tok(TK.Eof, ""));
            return out_;
        }

        private static int Esc(string src, ref int i)
        {
            i++; // '\\' geç
            if (i >= src.Length) throw new Exception("Vortex: yarım escape");
            char c = src[i++];
            return c switch
            {
                'n' => 10, 't' => 9, 'r' => 13, '0' => 0,
                '"' => '"', '\'' => '\'', '\\' => '\\',
                'x' or 'X' => ParseHex2(src, ref i),
                _ => throw new Exception($"Vortex: bilinmeyen escape '\\{c}'"),
            };
        }

        private static int ParseHex2(string src, ref int i)
        {
            if (i + 1 >= src.Length || !Uri.IsHexDigit(src[i]) || !Uri.IsHexDigit(src[i + 1]))
                throw new Exception("Vortex: \\xHH bekleniyordu");
            int v = Convert.ToInt32(src.Substring(i, 2), 16);
            i += 2;
            return v;
        }

        // ---------- derleyici ----------

        private enum VK { Byte, Word, Str }

        private sealed class Var
        {
            public string Name = "", Label = "";
            public VK Kind; public int Len; public bool IsArray;
        }

        private sealed class Func
        {
            public string Name = "";
            public List<string> Params = new();
        }

        private sealed class Compiler
        {
            private readonly List<Tok> _t;
            private int _p;
            private List<string> _code = new();
            private readonly List<string> _decl = new();
            private readonly Dictionary<string, Var> _vars = new(StringComparer.Ordinal);
            private readonly Dictionary<string, Func> _funcs = new(StringComparer.Ordinal);
            private readonly Dictionary<string, int> _params = new(StringComparer.Ordinal);
            private readonly HashSet<string> _labels = new(StringComparer.OrdinalIgnoreCase);
            private string _curFunc = "";
            private int _lbl;

            public Compiler(string src) { _t = Lex(src); }

            public string Run()
            {
                Pass1();
                if (!_funcs.ContainsKey("main"))
                    throw new Exception("Vortex: func main() zorunlu (giriş noktası)");
                while (!At(TK.Eof)) TopLevel();
                var sb = new StringBuilder();
                foreach (var l in _code) sb.AppendLine(l);
                sb.AppendLine("JMP __vx_end");
                foreach (var l in _decl) sb.AppendLine(l);
                sb.AppendLine("__vx_end:");
                sb.AppendLine("HLT");
                return sb.ToString();
            }

            private void Pass1()
            {
                int p = _p;
                while (!At(TK.Eof))
                {
                    if (Peek("func")) { ParseFuncSig(); continue; }
                    if (IsType(PeekText())) { SkipDecl(); continue; }
                    throw new Exception($"Vortex: üst düzeyde func/var bekleniyordu: '{PeekText()}'");
                }
                _p = p;
            }

            private void ParseFuncSig()
            {
                Expect("func");
                string name = ExpectIdent();
                if (_funcs.ContainsKey(name)) throw new Exception($"Vortex: func tekrar: {name}");
                var f = new Func { Name = name };
                Expect("(");
                if (!Peek(")"))
                    while (true)
                    {
                        f.Params.Add(ExpectIdent());
                        if (Peek(",")) { Next(); continue; }
                        break;
                    }
                Expect(")");
                if (f.Params.Count > 4) throw new Exception($"Vortex: en çok 4 parametre: {name}");
                _funcs[name] = f;
                SkipBlock();
            }

            private void SkipDecl()
            {
                string kind = Next().Text;
                string name = ExpectIdent();
                if (kind == "string") { Expect("="); ExpectStr(); Expect(";"); }
                else if (Peek("["))
                {
                    Next(); int n = ExpectNum(); Expect("]");
                    if (n < 1) throw new Exception("Vortex: dizi boyu >= 1 olmalı");
                    if (Peek("=")) { Next(); SkipBalancedToSemi(); Expect(";"); }
                    else Expect(";");
                }
                else
                {
                    if (Peek("=")) { Next(); SkipBalancedToSemi(); Expect(";"); }
                    else Expect(";");
                }
                if (_vars.ContainsKey(name)) throw new Exception($"Vortex: değişken tekrar: {name}");
                _vars[name] = new Var { Name = name };
            }

            // ';' ye kadar atla (parantez derinliği + token bilinciyle; ';' tüketilmez)
            private void SkipBalancedToSemi()
            {
                int depth = 0;
                while (!At(TK.Eof))
                {
                    var k = Cur().Kind;
                    if (k is TK.Ident or TK.Num or TK.Chr or TK.Str) { Next(); continue; }
                    string t = PeekText();
                    if (t is "(" or "[") { depth++; Next(); continue; }
                    if (t is ")" or "]") { depth--; Next(); continue; }
                    if (t == ";" && depth == 0) return;
                    Next();
                }
                throw new Exception("Vortex: ';' bekleniyor");
            }

            private void SkipBlock()
            {
                Expect("{");
                int d = 1;
                while (d > 0)
                {
                    if (At(TK.Eof)) throw new Exception("Vortex: kapanmamış {");
                    if (Peek("{")) d++;
                    if (Peek("}")) d--;
                    Next();
                }
            }

            private void TopLevel()
            {
                if (Peek("func")) { ParseFunc(); return; }
                ParseVarDecl();
            }

            private void ParseVarDecl()
            {
                string kind = Next().Text;
                string name = ExpectIdent();
                // Üst-düzey adlar 1. geçişte toplanır (sıra bağımsız);
                // fonksiyon-içi yereller ilk görüldükleri yerde açılır.
                if (!_vars.TryGetValue(name, out var v))
                {
                    v = new Var { Name = name };
                    _vars[name] = v;
                }
                if (v.Label != "") throw new Exception($"Vortex: değişken tekrar: {name}");
                v.Label = "vx_" + name;
                CheckDupLabel(v.Label);

                if (kind == "string")
                {
                    Expect("="); string s = ExpectStr(); Expect(";");
                    v.Kind = VK.Str; v.Len = s.Length + 1; v.IsArray = true;
                    _decl.Add($"{v.Label}: DB \"{EscapeDb(s)}\", 0");
                    return;
                }
                if (Peek("["))
                {
                    Next(); int n = ExpectNum(); Expect("]");
                    if (n < 1) throw new Exception("Vortex: dizi boyu >= 1 olmalı");
                    if (kind is not ("byte" or "word" or "int" or "var" or "char"))
                        throw new Exception($"Vortex: dizi türü byte/word olmalı: {kind}");
                    // İlk değer listesi: {1,2,3} süslü ya da çıplak 1,2,3 (üretici script uyumu).
                    List<int>? init = null;
                    if (Peek("="))
                    {
                        Next();
                        bool braced = Peek("{");
                        if (braced) Next();
                        init = new List<int> { ExpectNum() };
                        while (Peek(",")) { Next(); init.Add(ExpectNum()); }
                        if (braced) Expect("}");
                        if (init.Count > n) throw new Exception($"Vortex: ilk değer çok: {name}");
                    }
                    Expect(";");
                    bool isWordArr = kind is "word" or "int" or "var";
                    if (isWordArr && n > 32767) throw new Exception($"Vortex: word dizi en çok 32767 eleman: {name}");
                    v.Kind = isWordArr ? VK.Word : VK.Byte; v.Len = n; v.IsArray = true;
                    var b = new List<string>();
                    for (int i = 0; i < n; i++)
                    {
                        int val = (init != null && i < init.Count) ? init[i] : 0;
                        CheckRange(kind, val, name);
                        if (isWordArr) { b.Add((val & 255).ToString()); b.Add(((val >> 8) & 255).ToString()); }
                        else b.Add(val.ToString());
                    }
                    _decl.Add($"{v.Label}: DB " + string.Join(", ", b));
                    return;
                }
                bool word = kind is "word" or "int" or "var";
                if (kind is "byte" or "char") v.Kind = VK.Byte;
                else if (word) v.Kind = VK.Word;
                else throw new Exception($"Vortex: tür byte|word|int|char|string olmalı: {kind}");
                v.Len = 1; v.IsArray = false;
                bool hasInit = Peek("=");
                if (hasInit) Next();
                bool isConst = hasInit && PeekNextIsConstScalar();
                if (_curFunc == "" && hasInit && !isConst)
                    throw new Exception($"Vortex: üst düzey ilk değer sabit olmalı (C kuralı): {name}");
                if (isConst)
                {
                    int init0 = ExpectConstScalar();
                    Expect(";");
                    CheckRange(kind, init0, name);
                    if (_curFunc == "")
                    {
                        _decl.Add(word ? $"{v.Label}: DB {init0 & 255}, {(init0 >> 8) & 255}" : $"{v.Label}: DB {init0}");
                        return;
                    }
                    // Yerel sabit ilk değer: C kuralı — bildirim her geçildiğinde
                    // runtime'da yazılır (fonksiyon 2. kez çağrılınca da tazelenir).
                    _decl.Add(word ? $"{v.Label}: DB 0, 0" : $"{v.Label}: DB 0");
                    Emit($"MOV R15, {init0}");
                    StoreScalar(name);
                    return;
                }
                _decl.Add(word ? $"{v.Label}: DB 0, 0" : $"{v.Label}: DB 0");
                if (hasInit)
                {
                    Expr();
                    Expect(";");
                    StoreScalar(name);
                    return;
                }
                Expect(";");
            }

            private void CheckDupLabel(string s)
            {
                if (!_labels.Add(s)) throw new Exception($"Vortex: etiket tekrar: {s}");
            }

            private static void CheckRange(string kind, int v, string ctx)
            {
                int max = (kind is "byte" or "char") ? 255 : 65535;
                if (v < 0 || v > max) throw new Exception($"Vortex: {ctx} değeri {kind} aralığını aşıyor: {v}");
            }

            private static string EscapeDb(string s)
                => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

            private void ParseFunc()
            {
                Expect("func");
                string name = ExpectIdent();
                Expect("(");
                var pars = new List<string>();
                if (!Peek(")"))
                    while (true)
                    {
                        string pn = ExpectIdent();
                        if (pars.Contains(pn)) throw new Exception($"Vortex: parametre tekrar: {pn}");
                        pars.Add(pn);
                        if (Peek(",")) { Next(); continue; }
                        break;
                    }
                Expect(")");
                if (!_funcs.TryGetValue(name, out var sig) || sig.Params.Count != pars.Count)
                    throw new Exception($"Vortex: iç tutarsızlık (1. geçiş): {name}");
                for (int i = 0; i < pars.Count; i++) sig.Params[i] = pars[i];
                if (name == "main" && pars.Count != 0)
                    throw new Exception("Vortex: main parametresiz olmalı");
                Emit(name + ":");
                CheckDupLabel(name);
                _params.Clear();
                for (int i = 0; i < pars.Count; i++) _params[pars[i]] = 1 + i;
                _curFunc = name;
                Expect("{");
                while (!Peek("}"))
                {
                    if (At(TK.Eof)) throw new Exception($"Vortex: {name} kapanmamış");
                    Statement();
                }
                Expect("}");
                _params.Clear();
                _curFunc = "";
                if (name == "main") Emit("HLT");
                else Emit("RET");
            }

            // ---- deyimler ----

            private void Statement()
            {
                if (Peek("{")) { Next(); while (!Peek("}")) Statement(); Expect("}"); return; }
                if (Peek("if")) { ParseIf(); return; }
                if (Peek("while")) { ParseWhile(); return; }
                if (Peek("for")) { ParseFor(); return; }
                if (Peek("return"))
                {
                    Next();
                    if (!Peek(";")) { Expr(); Emit("MOV R0, R15"); }
                    Expect(";");
                    Emit(_curFunc == "main" ? "HLT" : "RET");
                    return;
                }
                if (Peek("asm")) { Next(); string line = ExpectStr(); Emit(line); Expect(";"); return; }
                if (Peek("outp")) { Next(); Expect("("); int port = ExpectPort(); Expect(","); Expr(); Expect(")"); Expect(";"); Emit("MOV R0, R15"); Emit($"OUT {port}, R0"); return; }
                if (Peek("halt")) { Next(); Expect("("); Expect(")"); Expect(";"); Emit("HLT"); return; }
                if (Peek("reboot")) { Next(); Expect("("); Expect(")"); Expect(";"); Emit("reboot"); return; }
                if (Peek("inp")) throw new Exception("Vortex: inp() değer döndürür, atamada kullanın: x = inp(0x30)");
                if (IsType(PeekText()) && Peek2IsIdent())
                {
                    int save = _p;
                    Next(); Next();
                    bool isDecl = Peek(";") || Peek("=") || Peek("[");
                    _p = save;
                    if (isDecl) { ParseVarDecl(); return; }
                }
                if (PeekIs(TK.Ident))
                {
                    string id = PeekText();
                    if (LookaheadIs("(", 1)) { Next(); int n = CallArgs(); CheckCall(id, n); Expect(";"); return; }
                    if (LookaheadIs("+", 1) && LookaheadIs("+", 2)) { Next(); Next(); Next(); Expect(";"); LoadVar(id); Emit("INC R15"); StoreScalar(id); return; }
                    if (LookaheadIs("-", 1) && LookaheadIs("-", 2)) { Next(); Next(); Next(); Expect(";"); LoadVar(id); Emit("DEC R15"); StoreScalar(id); return; }
                    AssignTail();
                    Expect(";");
                    return;
                }
                throw new Exception($"Vortex: deyim bekleniyordu: '{PeekText()}'");
            }

            // id TÜKETİLMEDİ varsayılır: "id = e" | "id[i] = e"
            private void AssignTail()
            {
                string id = ExpectIdent();
                if (Peek("["))
                {
                    Next();
                    var arr = GetVar(id);
                    if (!arr.IsArray) throw new Exception($"Vortex: {id} dizi değil");
                    if (PeekIs(TK.Num) && PeekNum() >= arr.Len)
                        throw new Exception($"Vortex: {id}[{PeekNum()}] aralık dışı (boy {arr.Len})");
                    Expr();
                    ClampIndex(arr);
                    Emit($"MOV R14, {arr.Label}");
                    Emit("ADD R14, R15");
                    Emit("PUSH R14");
                    Expect("]"); Expect("=");
                    Expr();
                    Emit("POP R14");
                    StoreIndexed(arr);
                    return;
                }
                Expect("=");
                Expr();
                StoreScalar(id);
            }

            // id TÜKETİLDİ, sırada '(' var. Argümanları yığına basar, sayıyı döndürür.
            private int CallArgs()
            {
                Expect("(");
                int n = 0;
                if (!Peek(")"))
                    while (true)
                    {
                        Expr();
                        Emit("PUSH R15");
                        n++;
                        if (n > 4) throw new Exception("Vortex: en çok 4 argüman");
                        if (Peek(",")) { Next(); continue; }
                        break;
                    }
                Expect(")");
                for (int i = n; i >= 1; i--) Emit($"POP R{i}");
                return n;
            }

            private void CheckCall(string id, int n)
            {
                if (!_funcs.TryGetValue(id, out var f)) throw new Exception($"Vortex: bilinmeyen func: {id}");
                if (f.Params.Count != n) throw new Exception($"Vortex: {id} {f.Params.Count} argüman ister ({n} verildi)");
                Emit($"CALL {id}");
            }

            private void ParseIf()
            {
                Expect("if"); Expect("(");
                string lElse = NewLbl(), lEnd = NewLbl();
                JumpFalse(lElse);
                Expect(")");
                BlockOrStmt();
                if (Peek("else")) { Next(); Emit($"JMP {lEnd}"); Emit(lElse + ":"); BlockOrStmt(); Emit(lEnd + ":"); }
                else Emit(lElse + ":");
            }

            private void ParseWhile()
            {
                Expect("while"); Expect("(");
                string lTop = NewLbl(), lEnd = NewLbl();
                Emit(lTop + ":");
                JumpFalse(lEnd);
                Expect(")");
                BlockOrStmt();
                Emit($"JMP {lTop}");
                Emit(lEnd + ":");
            }

            private void ParseFor()
            {
                Expect("for"); Expect("(");
                if (!Peek(";")) AssignTail();
                Expect(";");
                string lTop = NewLbl(), lEnd = NewLbl();
                Emit(lTop + ":");
                if (!Peek(";")) JumpFalse(lEnd);
                Expect(";");
                // artış gövdeden SONRA çalışır (C sırası): ayrı listeye üret, sonra ekle
                List<string> saved = _code;
                _code = new List<string>();
                if (!Peek(")"))
                {
                    if (PeekIs(TK.Ident) && LookaheadIs("+", 1) && LookaheadIs("+", 2))
                    {
                        string id = Next().Text; Next(); Next();
                        LoadVar(id);
                        Emit("INC R15");
                        StoreScalar(id);
                    }
                    else if (PeekIs(TK.Ident) && LookaheadIs("-", 1) && LookaheadIs("-", 2))
                    {
                        string id = Next().Text; Next(); Next();
                        LoadVar(id);
                        Emit("DEC R15");
                        StoreScalar(id);
                    }
                    else AssignTail();
                }
                List<string> incr = _code;
                _code = saved;
                Expect(")");
                BlockOrStmt();
                foreach (var l in incr) Emit(l);
                Emit($"JMP {lTop}");
                Emit(lEnd + ":");
            }

            private void BlockOrStmt()
            {
                Statement();
            }

            // ---- koşullar: ifade 0/1 üretir (kısa devreli), JZ ile dallan ----
            private void JumpFalse(string falseLbl)
            {
                Expr();
                Emit("CMP R15, 0");
                Emit($"JZ {falseLbl}");
            }

            // ---- ifadeler (sonuç R15) ----

            private void Expr() => Or();

            private void Or()
            {
                And();
                while (Peek("||"))
                {
                    Next();
                    string lT = NewLbl(), lE = NewLbl();
                    Emit("CMP R15, 0");
                    Emit($"JNZ {lT}");
                    Emit("PUSH R15");
                    And();
                    Emit("CMP R15, 0");
                    Emit("POP R14");
                    Emit($"JNZ {lT}");
                    Emit("MOV R15, 0");
                    Emit($"JMP {lE}");
                    Emit(lT + ":");
                    Emit("MOV R15, 1");
                    Emit(lE + ":");
                }
            }

            private void And()
            {
                BitOr();
                while (Peek("&&"))
                {
                    Next();
                    string lF = NewLbl(), lE = NewLbl();
                    Emit("CMP R15, 0");
                    Emit($"JZ {lF}");
                    Emit("PUSH R15");
                    BitOr();
                    Emit("CMP R15, 0");
                    Emit("POP R14");
                    Emit($"JZ {lF}");
                    Emit("MOV R15, 1");
                    Emit($"JMP {lE}");
                    Emit(lF + ":");
                    Emit("MOV R15, 0");
                    Emit(lE + ":");
                }
            }

            private void BitOr()
            {
                BitXor();
                while (Peek("|")) { Next(); Emit("PUSH R15"); BitXor(); Emit("MOV R14, R15"); Emit("POP R15"); Emit("OR R15, R14"); }
            }

            private void BitXor()
            {
                BitAnd();
                while (Peek("^")) { Next(); Emit("PUSH R15"); BitAnd(); Emit("MOV R14, R15"); Emit("POP R15"); Emit("XOR R15, R14"); }
            }

            private void BitAnd()
            {
                Equality();
                while (Peek("&")) { Next(); Emit("PUSH R15"); Equality(); Emit("MOV R14, R15"); Emit("POP R15"); Emit("AND R15, R14"); }
            }

            private void Equality()
            {
                Relation();
                while (Peek("==") || Peek("!="))
                {
                    string op = Next().Text;
                    Emit("PUSH R15");
                    Relation();
                    Emit("MOV R14, R15");
                    Emit("POP R15");
                    Emit("CMP R15, R14");
                    string l1 = NewLbl(), l2 = NewLbl();
                    Emit(op == "==" ? $"JZ {l1}" : $"JNZ {l1}");
                    Emit("MOV R15, 0");
                    Emit($"JMP {l2}");
                    Emit(l1 + ":");
                    Emit("MOV R15, 1");
                    Emit(l2 + ":");
                }
            }

            private void Relation()
            {
                Shift();
                while (Peek("<") || Peek(">") || Peek("<=") || Peek(">="))
                {
                    string op = Next().Text;
                    Emit("PUSH R15");
                    Shift();
                    Emit("MOV R14, R15");
                    Emit("POP R15");
                    Emit("CMP R15, R14");
                    string l1 = NewLbl(), l2 = NewLbl();
                    if (op == "<") Emit($"JC {l1}");
                    else if (op == ">=") Emit($"JNC {l1}");
                    else if (op == "<=") { Emit($"JC {l1}"); Emit($"JZ {l1}"); }
                    else { string sk = NewLbl(); Emit($"JC {sk}"); Emit($"JNZ {l1}"); Emit(sk + ":"); }
                    Emit("MOV R15, 0");
                    Emit($"JMP {l2}");
                    Emit(l1 + ":");
                    Emit("MOV R15, 1");
                    Emit(l2 + ":");
                }
            }

            private void Shift()
            {
                Add();
                while (Peek("<<") || Peek(">>"))
                {
                    string op = Next().Text;
                    if (PeekIs(TK.Num))
                    {
                        int n = Next().Value;
                        if (n >= 16) throw new Exception($"Vortex: sabit kaydırma 0..15 olmalı: {n}");
                        Emit(op == "<<" ? $"SHL R15, {n}" : $"SHR R15, {n}");
                        continue;
                    }
                    // değişken sayaç: döngü + &31 maskesi (VM kuralı)
                    Emit("PUSH R15");
                    Add();
                    Emit("MOV R14, R15");
                    Emit("POP R15");
                    Emit("AND R14, 31");
                    string lT = NewLbl(), lE = NewLbl();
                    Emit(lT + ":");
                    Emit("CMP R14, 0");
                    Emit($"JZ {lE}");
                    Emit(op == "<<" ? "SHL R15, 1" : "SHR R15, 1");
                    Emit("DEC R14");
                    Emit($"JMP {lT}");
                    Emit(lE + ":");
                }
            }

            private void Add()
            {
                Mul();
                while (Peek("+") || Peek("-"))
                {
                    string op = Next().Text;
                    Emit("PUSH R15");
                    Mul();
                    Emit("MOV R14, R15");
                    Emit("POP R15");
                    Emit(op == "+" ? "ADD R15, R14" : "SUB R15, R14");
                }
            }

            private void Mul()
            {
                Unary();
                while (Peek("*") || Peek("/") || Peek("%"))
                {
                    string op = Next().Text;
                    if ((op is "/" or "%") && PeekIs(TK.Num) && PeekNum() == 0)
                        throw new Exception("Vortex: sıfıra bölme/mod");
                    Emit("PUSH R15");
                    Unary();
                    Emit("MOV R14, R15");
                    Emit("POP R15");
                    Emit(op == "*" ? "MUL R15, R14" : op == "/" ? "DIV R15, R14" : "MOD R15, R14");
                }
            }

            private void Unary()
            {
                if (Peek("!")) { Next(); Unary(); Emit("CMP R15, 0"); string l1 = NewLbl(), l2 = NewLbl(); Emit($"JZ {l1}"); Emit("MOV R15, 0"); Emit($"JMP {l2}"); Emit(l1 + ":"); Emit("MOV R15, 1"); Emit(l2 + ":"); return; }
                if (Peek("-")) { Next(); Unary(); Emit("MOV R14, 0"); Emit("SUB R14, R15"); Emit("MOV R15, R14"); return; }
                if (Peek("~")) { Next(); Unary(); Emit("NOT R15"); return; }
                Primary();
            }

            private void Primary()
            {
                if (PeekIs(TK.Num)) { int v = Next().Value; Emit($"MOV R15, {v}"); return; }
                if (PeekIs(TK.Chr)) { int v = Next().Value; Emit($"MOV R15, {v}"); return; }
                if (Peek("(")) { Next(); Expr(); Expect(")"); return; }
                if (Peek("addr"))
                {
                    // addr(değişken): değişkenin mutlak adresini üretir (string/arabek
                    // adresi taşımak için; örn. g_puts(addr(msg))). Parametreye uygulanamaz.
                    Next(); Expect("(");
                    string aid = ExpectIdent();
                    Expect(")");
                    if (_params.ContainsKey(aid))
                        throw new Exception($"Vortex: addr() parametreye uygulanamaz: {aid}");
                    if (!_vars.ContainsKey(aid))
                        throw new Exception($"Vortex: bilinmeyen değişken: {aid}");
                    Emit($"MOV R15, vx_{aid}");
                    return;
                }
                if (Peek("inp"))
                {
                    Next(); Expect("("); int port = ExpectPort(); Expect(")");
                    Emit($"IN R0, {port}");
                    Emit("MOV R15, R0");
                    return;
                }
                if (PeekIs(TK.Ident))
                {
                    string id = PeekText();
                    if (LookaheadIs("(", 1))
                    {
                        Next(); int n = CallArgs(); CheckCall(id, n);
                        Emit("MOV R15, R0");
                        return;
                    }
                    Next();
                    if (Peek("["))
                    {
                        Next();
                        var arr = GetVar(id);
                        if (!arr.IsArray) throw new Exception($"Vortex: {id} dizi değil");
                        if (PeekIs(TK.Num) && PeekNum() >= arr.Len)
                            throw new Exception($"Vortex: {id}[{PeekNum()}] aralık dışı (boy {arr.Len})");
                        Expr();
                        ClampIndex(arr);
                        Emit($"MOV R14, {arr.Label}");
                        Emit("ADD R14, R15");
                        LoadIndexed(arr);
                        Expect("]");
                        return;
                    }
                    LoadVar(id);
                    return;
                }
                throw new Exception($"Vortex: ifade bekleniyordu: '{PeekText()}'");
            }

            private void ClampIndex(Var arr)
            {
                // R15'teki indeks [0, Len-1] aralığına kelepçelenir;
                // word dizide bayt ofsetine çevrilir (*2).
                Emit($"CMP R15, {arr.Len}");
                string ok = NewLbl();
                Emit($"JC {ok}");
                Emit($"MOV R15, {arr.Len - 1}");
                Emit(ok + ":");
                if (arr.Kind == VK.Word) Emit("MUL R15, 2");
            }

            private void LoadIndexed(Var arr)
            {
                // R14 = bayt adresi (çağıran kurar), sonuç R15
                if (arr.Kind == VK.Word)
                {
                    Emit("LDX R0, R14");
                    Emit("INC R14");
                    Emit("LDX R1, R14");
                    Emit("SHL R1, 8");
                    Emit("ADD R0, R1");
                    Emit("MOV R15, R0");
                }
                else Emit("LDX R15, R14");
            }

            private void StoreIndexed(Var arr)
            {
                // R14 = bayt adresi, R15 = değer
                if (arr.Kind == VK.Word)
                {
                    Emit("STX R14, R15");
                    Emit("MOV R0, R15");
                    Emit("SHR R0, 8");
                    Emit("INC R14");
                    Emit("STX R14, R0");
                }
                else Emit("STX R14, R15");
            }

            private Var GetVar(string id)
            {
                if (_params.ContainsKey(id))
                    throw new Exception($"Vortex: parametre bellek erişimiyle kullanılamaz: {id}");
                if (!_vars.TryGetValue(id, out var v) || v.Label == "")
                    throw new Exception($"Vortex: bilinmeyen değişken: {id}");
                return v;
            }

            private void LoadVar(string id)
            {
                if (_params.TryGetValue(id, out int r))
                {
                    Emit($"MOV R15, R{r}");
                    return;
                }
                var v = GetVar(id);
                if (v.IsArray) throw new Exception($"Vortex: dizi indeksiz okunamaz: {id}");
                Emit($"MOV R14, {v.Label}");
                if (v.Kind == VK.Word)
                {
                    Emit("LDX R0, R14");
                    Emit("INC R14");
                    Emit("LDX R1, R14");
                    Emit("SHL R1, 8");
                    Emit("ADD R0, R1");
                    Emit("MOV R15, R0");
                }
                else Emit("LDX R15, R14");
            }

            private void StoreScalar(string id)
            {
                // R15'teki değer hedefe yazılır (dizi için indeksli yol kullanılır).
                // byte daraltma donanımla olur (STX alt 8 bit yazar) — tanımlı.
                if (_params.TryGetValue(id, out int r))
                {
                    Emit($"MOV R{r}, R15");
                    return;
                }
                var v = GetVar(id);
                if (v.IsArray) throw new Exception($"Vortex: diziye indeksle yazın: {id}[i] = ...");
                if (v.Kind == VK.Str) throw new Exception($"Vortex: string'e bütün halde atanamaz");
                Emit($"MOV R14, {v.Label}");
                if (v.Kind == VK.Word)
                {
                    Emit("STX R14, R15");
                    Emit("MOV R0, R15");
                    Emit("SHR R0, 8");
                    Emit("INC R14");
                    Emit("STX R14, R0");
                }
                else Emit("STX R14, R15");
            }

            // ---- küçük yardımcılar ----

            private string NewLbl() => $"__vx_{_lbl++}";
            private void Emit(string s) => _code.Add(s);

            private Tok Cur() => _t[_p];
            private string PeekText() => Cur().Text;
            private bool At(TK k) => Cur().Kind == k;
            private bool Peek(string s) => Cur().Text == s;
            private bool PeekIs(TK k) => Cur().Kind == k;
            private bool Peek2IsIdent() => _p + 1 < _t.Count && _t[_p + 1].Kind == TK.Ident;
            private bool LookaheadIs(string s, int off) => _p + off < _t.Count && _t[_p + off].Text == s;
            private int PeekNum() => Cur().Value;
            private Tok Next() => _t[_p++];
            private void Expect(string s)
            {
                if (!Peek(s)) throw new Exception($"Vortex: '{s}' bekleniyordu, '{PeekText()}' bulundu");
                Next();
            }
            private string ExpectIdent()
            {
                if (!PeekIs(TK.Ident)) throw new Exception($"Vortex: ad bekleniyordu: '{PeekText()}'");
                return Next().Text;
            }
            private int ExpectNum()
            {
                if (!PeekIs(TK.Num)) throw new Exception($"Vortex: sayı bekleniyordu: '{PeekText()}'");
                return Next().Value;
            }
            private string ExpectStr()
            {
                if (!PeekIs(TK.Str)) throw new Exception($"Vortex: string bekleniyordu: '{PeekText()}'");
                return Next().Text;
            }
            private int ExpectConstScalar()
            {
                if (PeekIs(TK.Num)) return Next().Value;
                if (PeekIs(TK.Chr)) return Next().Value;
                throw new Exception($"Vortex: sabit sayı bekleniyordu: '{PeekText()}'");
            }

            // Sıradaki sabit mi: Num/Chr ve ardından ';' mi?
            private bool PeekNextIsConstScalar()
                => (PeekIs(TK.Num) || PeekIs(TK.Chr)) && LookaheadIs(";", 1);
            private int ExpectPort()
            {
                int p = ExpectConstScalar();
                if (p is < 0 or > 255) throw new Exception($"Vortex: port 0..255 olmalı: {p}");
                return p;
            }

            private static bool IsType(string s) => s is "byte" or "word" or "int" or "var" or "char" or "string";
        }
    }
}
