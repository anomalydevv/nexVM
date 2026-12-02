using System;
using System.Collections.Generic;
using System.Globalization;

namespace nexVM.Hardware
{
    // NDSL-mini: NGP-1 "Dalga" shader dili. Normal shader dilinden bile basit:
    // her satır TEK işlem, parantez ve öncelik yok.
    //   SHADER kup
    //   a = x + y        ; kopya: dst = a
    //   a = a * 0.05     ; dört işlem: dst = a op b   (+ - * / %)
    //   a = sin a        ; fonksiyon: dst = f a       (sin cos abs floor sqrt)
    //   d = min a, b     ; iki argümanlı: dst = min|max a, b
    //   R = 255 * v
    //   END
    // Değişkenler: x y t(Frame) w h u0..u15 (CPU'nun SHDU ile yazdığı uniformlar).
    // R G B atanmak zorunda. Piksel başına paralel koşar.
    // Hız için derleyici AST'yi düz bytecode'a çevirir (sanal çağrı yok, tek switch).
    public abstract class ShaderExpr
    {
        public abstract float Eval(float[] s, float x, float y, float t, float w, float h, float[] u);
    }

    public sealed class ShaderConst : ShaderExpr
    {
        internal readonly float V;
        public ShaderConst(float v) => V = v;
        public override float Eval(float[] s, float x, float y, float t, float w, float h, float[] u) => V;
    }

    public sealed class ShaderVar : ShaderExpr
    {
        internal readonly int Kind; // 0=x 1=y 2=t 3=w 4=h 5..=u0..
        public ShaderVar(int kind) => Kind = kind;
        public override float Eval(float[] s, float x, float y, float t, float w, float h, float[] u)
            => Kind switch { 0 => x, 1 => y, 2 => t, 3 => w, 4 => h, _ => u[Kind - 5] };
    }

    public sealed class ShaderSlot : ShaderExpr
    {
        internal readonly int Idx;
        public ShaderSlot(int i) => Idx = i;
        public override float Eval(float[] s, float x, float y, float t, float w, float h, float[] u) => s[Idx];
    }

    public sealed class ShaderBin : ShaderExpr
    {
        internal readonly ShaderExpr L, R;
        internal readonly char Op;
        public ShaderBin(ShaderExpr a, char op, ShaderExpr b) { L = a; Op = op; R = b; }
        public override float Eval(float[] s, float x, float y, float t, float w, float h, float[] u)
        {
            float a = L.Eval(s, x, y, t, w, h, u), b = R.Eval(s, x, y, t, w, h, u);
            return Op switch
            {
                '+' => a + b,
                '-' => a - b,
                '*' => a * b,
                '/' => b == 0 ? (a >= 0 ? 1e30f : -1e30f) : a / b,
                _ => b == 0 ? 0 : a % b,
            };
        }
    }

    public sealed class ShaderFunc : ShaderExpr
    {
        internal readonly string Name;
        internal readonly ShaderExpr[] Args;
        public ShaderFunc(string name, ShaderExpr[] args) { Name = name; Args = args; }
        public override float Eval(float[] s, float x, float y, float t, float w, float h, float[] u)
        {
            float a = Args[0].Eval(s, x, y, t, w, h, u);
            return Name switch
            {
                "sin" => MathF.Sin(a),
                "cos" => MathF.Cos(a),
                "abs" => MathF.Abs(a),
                "floor" => MathF.Floor(a),
                "sqrt" => a < 0 ? 0 : MathF.Sqrt(a),
                "min" => MathF.Min(a, Args[1].Eval(s, x, y, t, w, h, u)),
                _ => MathF.Max(a, Args[1].Eval(s, x, y, t, w, h, u)),
            };
        }
    }

    internal enum SOp : byte { Const, Var, Slot, Add, Sub, Mul, Div, Mod, Sin, Cos, Abs, Floor, Sqrt, Min, Max, Store }

    internal struct SInstr
    {
        public SOp Op;
        public int A;
        public int B;
        public float C;
    }

    public sealed class ShaderProgram
    {
        public string Name = "adsiz";
        internal readonly List<(int Slot, ShaderExpr Node)> Lines = new();
        internal int SlotCount, SlotR, SlotG, SlotB;
        internal List<SInstr> Flat = new();
        internal int Total;
    }

    public static class ShaderCompiler
    {
        private static readonly HashSet<string> Funcs = new(StringComparer.Ordinal) { "sin", "cos", "abs", "floor", "sqrt", "min", "max" };

        private static bool IsBuiltin(string n)
        {
            if (n is "x" or "y" or "t" or "w" or "h") return true;
            if (n.Length is 2 or 3 && n[0] == 'u' && int.TryParse(n[1..], out int i)) return i is >= 0 and < 16;
            return Funcs.Contains(n);
        }

        private static ShaderExpr Operand(string tok, Dictionary<string, int> slots)
        {
            if (tok.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return new ShaderConst(Convert.ToUInt16(tok[2..], 16));
            if (float.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out float v))
                return new ShaderConst(v);
            string n = tok.ToLowerInvariant();
            return n switch
            {
                "x" => new ShaderVar(0),
                "y" => new ShaderVar(1),
                "t" => new ShaderVar(2),
                "w" => new ShaderVar(3),
                "h" => new ShaderVar(4),
                _ when n.Length is 2 or 3 && n[0] == 'u' && int.TryParse(n[1..], out int i) && i is >= 0 and < 16
                    => new ShaderVar(5 + i),
                _ when slots.TryGetValue(n, out int s) => new ShaderSlot(s),
                _ => throw new Exception($"Bilinmeyen değer: {tok}"),
            };
        }

        public static ShaderProgram Compile(string src)
        {
            var prog = new ShaderProgram();
            var slots = new Dictionary<string, int>(StringComparer.Ordinal);
            int count = 0;
            bool open = false;

            int SlotOf(string name)
            {
                if (!slots.TryGetValue(name, out int s)) { s = count++; slots[name] = s; }
                return s;
            }

            foreach (var raw in src.Split('\n'))
            {
                string line = raw.Split(';')[0].Trim();
                if (line.Length == 0) continue;
                string low = line.ToLowerInvariant();

                if (low.StartsWith("shader")) { prog.Name = line.Length > 6 ? line[6..].Trim() : "adsiz"; open = true; continue; }
                if (low == "end") { open = false; continue; }
                if (!open) throw new Exception($"SHADER bloğu dışında satır: {line}");

                var tk = line.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries);
                if (tk.Length < 3 || tk[1] != "=") throw new Exception($"Şekil: dst = a | a op b | f a : {line}");
                string dst = tk[0].ToLowerInvariant();
                if (IsBuiltin(dst)) throw new Exception($"Rezerve isim: {tk[0]}");

                ShaderExpr node;
                if (tk.Length == 3)
                {
                    node = Operand(tk[2], slots);
                }
                else if (tk.Length == 4 && Funcs.Contains(tk[2].ToLowerInvariant())
                         && tk[2].ToLowerInvariant() != "min" && tk[2].ToLowerInvariant() != "max")
                {
                    node = new ShaderFunc(tk[2].ToLowerInvariant(), new[] { Operand(tk[3], slots) });
                }
                else if (tk.Length == 5 && (tk[2].ToLowerInvariant() == "min" || tk[2].ToLowerInvariant() == "max"))
                {
                    node = new ShaderFunc(tk[2].ToLowerInvariant(), new[] { Operand(tk[3], slots), Operand(tk[4], slots) });
                }
                else if (tk.Length == 5 && tk[3].Length == 1 && "+-*/%".Contains(tk[3][0]))
                {
                    node = new ShaderBin(Operand(tk[2], slots), tk[3][0], Operand(tk[4], slots));
                }
                else throw new Exception($"Şekil: dst = a | a op b | f a : {line}");

                prog.Lines.Add((SlotOf(dst), node));
            }

            if (!slots.TryGetValue("r", out prog.SlotR) ||
                !slots.TryGetValue("g", out prog.SlotG) ||
                !slots.TryGetValue("b", out prog.SlotB))
                throw new Exception("Shader R G B atamak zorunda");
            prog.SlotCount = count;
            prog.Flat = Flatten(prog);
            prog.Total = prog.SlotCount + prog.Flat.Count;
            return prog;
        }

        private static List<SInstr> Flatten(ShaderProgram prog)
        {
            var f = new List<SInstr>();
            int At() => prog.SlotCount + f.Count;

            int Emit(ShaderExpr e)
            {
                switch (e)
                {
                    case ShaderConst c:
                    {
                        int d = At();
                        f.Add(new SInstr { Op = SOp.Const, C = c.V });
                        return d;
                    }
                    case ShaderVar v:
                    {
                        int d = At();
                        f.Add(new SInstr { Op = SOp.Var, A = v.Kind });
                        return d;
                    }
                    case ShaderSlot s:
                    {
                        int d = At();
                        f.Add(new SInstr { Op = SOp.Slot, A = s.Idx });
                        return d;
                    }
                    case ShaderBin b:
                    {
                        int a = Emit(b.L), bb = Emit(b.R);
                        int d = At();
                        SOp op = b.Op switch { '+' => SOp.Add, '-' => SOp.Sub, '*' => SOp.Mul, '/' => SOp.Div, _ => SOp.Mod };
                        f.Add(new SInstr { Op = op, A = a, B = bb });
                        return d;
                    }
                    case ShaderFunc fn:
                    {
                        int a = Emit(fn.Args[0]);
                        int bb = fn.Args.Length > 1 ? Emit(fn.Args[1]) : 0;
                        int d = At();
                        SOp op = fn.Name switch
                        {
                            "sin" => SOp.Sin, "cos" => SOp.Cos, "abs" => SOp.Abs,
                            "floor" => SOp.Floor, "sqrt" => SOp.Sqrt,
                            "min" => SOp.Min, _ => SOp.Max
                        };
                        f.Add(new SInstr { Op = op, A = a, B = bb });
                        return d;
                    }
                    default: throw new Exception("shader düğümü");
                }
            }

            foreach (var (slot, node) in prog.Lines)
            {
                int t = Emit(node);
                f.Add(new SInstr { Op = SOp.Store, A = t, B = slot });
            }
            return f;
        }
    }
}
