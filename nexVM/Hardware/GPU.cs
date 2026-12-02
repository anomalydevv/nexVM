using System;

namespace nexVM.Hardware
{
    public class GPU
    {
        public const string ModelName = "NGP-1";
        public const string Codename = "Dalga";
        public const int VramSize = 1024 * 1024; // 1 MB
        public readonly byte[] VRAM = new byte[VramSize];

        public int Width;
        public int Height;
        public readonly object Sync = new();

        // Gerçek bilgisayar usulü durum: video modu + aktif kalem + 16 renk palet (EGA gibi)
        public int Mode = 0x13; // 0x13 grafik, 0x03 text
        public bool GraphicsMode => Mode == 0x13;
        public byte ActiveColor;

        // Port/MMIO latch'leri + GPU hat durumu (render hattıyla paylaşılır, volatile).
        public byte LatchXLo, LatchYLo, PalIdx, PalLo;
        public int LatchX, LatchY;
        public volatile bool VBlank, Busy, Pending, Done;
        public Action? OnShaderDone;

        public void SetMode(byte m) { Mode = m; Clear(); }

        // Hesaplama + görsel ortak alanı: CPU SHDU ile yazar, shader u0..u15 ile okur
        public readonly float[] Uniforms = new float[16];
        public int Frame; // her goruntulenen karede bir artar (Monitor + headless), shader'daki t
        private ShaderProgram? _shader;

        // ---- metin katmanı (VGA metin kipi ruhu, donanım font ROM'lu) ----
        // Guest OUT portlarıyla yazar (0x19-0x1D), TCMD=2 ile VRAM'a basılır.
        // Arka plan saydamdır: grafik üstüne (başlık, sekme, SystemInfo) yazılır.
        public const int TextCols = 75; // 600/8
        public const int TextRows = 50; // 400/8
        public readonly byte[] TextChars = new byte[TextCols * TextRows];
        public readonly byte[] TextAttrs = new byte[TextCols * TextRows];
        public int CursorCol;
        public int CursorRow;
        public byte TextAttr = 15;
        private readonly byte[,] _pal = new byte[16, 3]
        {
            { 0, 0, 0 },       // 0 siyah
            { 0, 0, 170 },     // 1 mavi
            { 0, 170, 0 },     // 2 yeşil
            { 0, 170, 170 },   // 3 camgöbeği
            { 170, 0, 0 },     // 4 kırmızı
            { 170, 0, 170 },   // 5 mor
            { 170, 85, 0 },    // 6 kahve
            { 170, 170, 170 }, // 7 açık gri
            { 85, 85, 85 },    // 8 koyu gri
            { 85, 85, 255 },   // 9 açık mavi
            { 85, 255, 85 },   // 10 açık yeşil
            { 85, 255, 255 },  // 11 açık camgöbeği
            { 255, 85, 85 },   // 12 açık kırmızı
            { 255, 85, 255 },  // 13 açık mor
            { 255, 255, 85 },  // 14 sarı
            { 255, 255, 255 }, // 15 beyaz
        };

        public GPU(int width = 600, int height = 400)
        {
            Width = width;
            Height = height;
        }

        public int FrameBytes => Width * Height * 3;

        public void Clear(byte r = 0, byte g = 0, byte b = 0)
        {
            lock (Sync)
            {
                for (int i = 0; i < FrameBytes; i += 3)
                {
                    VRAM[i] = r;
                    VRAM[i + 1] = g;
                    VRAM[i + 2] = b;
                }
            }
        }

        public void PutPixel(int x, int y, byte r, byte g, byte b)
        {
            if ((uint)x >= (uint)Width || (uint)y >= (uint)Height) return;
            int o = (y * Width + x) * 3;
            lock (Sync)
            {
                VRAM[o] = r;
                VRAM[o + 1] = g;
                VRAM[o + 2] = b;
            }
        }

        // pos = y * Width + x, rgb = 0xRRGGBB
        public void PutPixel(int pos, uint rgb)
        {
            int x = pos % Width;
            int y = pos / Width;
            PutPixel(x, y, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        }

        public void PutPixel(int x, int y, uint rgb)
            => PutPixel(x, y, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

        // Paletli çizim (BIOS AH=0Ch gibi): idx 0-15, çizim anında paletten RGB'ye çevrilir
        public void PutPixelIndexed(int x, int y, byte idx)
        {
            idx &= 15;
            PutPixel(x, y, _pal[idx, 0], _pal[idx, 1], _pal[idx, 2]);
        }

        // Palet yaz (VGA 0x3C8/0x3C9 gibi): renk RGB565 verilir
        public void SetPalette(byte idx, ushort rgb565)
        {
            idx &= 15;
            lock (Sync)
            {
                _pal[idx, 0] = (byte)(((rgb565 >> 11) & 31) * 255 / 31);
                _pal[idx, 1] = (byte)(((rgb565 >> 5) & 63) * 255 / 63);
                _pal[idx, 2] = (byte)((rgb565 & 31) * 255 / 31);
            }
        }

        // VRAM'dan RGBA texture buffer'ına kopyala (Raylib UpdateTexture için)
        public void CopyToRgba(byte[] dst)
        {
            lock (Sync)
            {
                int p = 0;
                for (int i = 0; i < FrameBytes; i += 3, p += 4)
                {
                    dst[p] = VRAM[i];
                    dst[p + 1] = VRAM[i + 1];
                    dst[p + 2] = VRAM[i + 2];
                    dst[p + 3] = 255;
                }
            }
        }

        // NDSL shader'ı sanal çekirdeklerde koşturur: her satır bloğu bir çekirdekte,
        // her çekirdek bytecode'u kendi sanal yazmaçlarıyla yorumlar (SIMD ruhu).
        // SHDR sırasında CPU PutPixel çağırmamalı (kilit yok, bilerek hızlı).
        public void LoadShader(string src) => _shader = ShaderCompiler.Compile(src);

        public void RunShader()
        {
            var sh = _shader;
            if (sh == null) return;
            int W = Width, H = Height;
            float t = Frame, w = W, h = H;
            float[] u = new float[16];
            Array.Copy(Uniforms, u, 16);
            var flat = sh.Flat;
            int bs = sh.SlotCount, rS = sh.SlotR, gS = sh.SlotG, bS = sh.SlotB;

            System.Threading.Tasks.Parallel.For(0, H, yy =>
            {
                float[] s = new float[sh.Total];
                for (int xx = 0; xx < W; xx++)
                {
                    for (int k = 0; k < flat.Count; k++)
                    {
                        var it = flat[k];
                        int d = bs + k;
                        switch (it.Op)
                        {
                            case SOp.Const: s[d] = it.C; break;
                            case SOp.Var: s[d] = it.A switch { 0 => xx, 1 => yy, 2 => t, 3 => w, 4 => h, _ => u[it.A - 5] }; break;
                            case SOp.Slot: s[d] = s[it.A]; break;
                            case SOp.Add: s[d] = s[it.A] + s[it.B]; break;
                            case SOp.Sub: s[d] = s[it.A] - s[it.B]; break;
                            case SOp.Mul: s[d] = s[it.A] * s[it.B]; break;
                            case SOp.Div: { float b = s[it.B]; s[d] = b == 0 ? (s[it.A] >= 0 ? 1e30f : -1e30f) : s[it.A] / b; break; }
                            case SOp.Mod: { float b = s[it.B]; s[d] = b == 0 ? 0 : s[it.A] % b; break; }
                            case SOp.Sin: s[d] = MathF.Sin(s[it.A]); break;
                            case SOp.Cos: s[d] = MathF.Cos(s[it.A]); break;
                            case SOp.Abs: s[d] = MathF.Abs(s[it.A]); break;
                            case SOp.Floor: s[d] = MathF.Floor(s[it.A]); break;
                            case SOp.Sqrt: { float a = s[it.A]; s[d] = a < 0 ? 0 : MathF.Sqrt(a); break; }
                            case SOp.Min: s[d] = MathF.Min(s[it.A], s[it.B]); break;
                            case SOp.Max: s[d] = MathF.Max(s[it.A], s[it.B]); break;
                            default: s[it.B] = s[it.A]; break; // Store
                        }
                    }
                    int o = (yy * W + xx) * 3;
                    VRAM[o] = Clamp(s[rS]);
                    VRAM[o + 1] = Clamp(s[gS]);
                    VRAM[o + 2] = Clamp(s[bS]);
                }
            });
        }

        private static byte Clamp(float v) => (byte)Math.Clamp((int)v, 0, 255);

        // ---- metin katmanı API (CPU portlarından sürülür, host okuması yok) ----

        public void TextClear()
        {
            Array.Clear(TextChars);
            Array.Clear(TextAttrs);
            CursorCol = 0;
            CursorRow = 0;
        }

        public void TextPut(byte ch)
        {
            if (ch == 10) { CursorCol = 0; CursorRow++; }
            else if (ch == 13) { CursorCol = 0; }
            else if (ch == 8) { if (CursorCol > 0) CursorCol--; }
            else
            {
                if ((uint)CursorRow >= (uint)TextRows) TextScroll();
                if ((uint)CursorRow < (uint)TextRows && (uint)CursorCol < (uint)TextCols)
                {
                    int i = CursorRow * TextCols + CursorCol;
                    TextChars[i] = ch;
                    TextAttrs[i] = TextAttr;
                }
                CursorCol++;
                if (CursorCol >= TextCols) { CursorCol = 0; CursorRow++; }
                if (CursorRow >= TextRows) TextScroll();
            }
            if (CursorRow >= TextRows) TextScroll();
        }

        private void TextScroll()
        {
            Array.Copy(TextChars, TextCols, TextChars, 0, TextChars.Length - TextCols);
            Array.Copy(TextAttrs, TextCols, TextAttrs, 0, TextAttrs.Length - TextCols);
            Array.Clear(TextChars, TextChars.Length - TextCols, TextCols);
            Array.Clear(TextAttrs, TextAttrs.Length - TextCols, TextCols);
            CursorRow = TextRows - 1;
            if (CursorCol >= TextCols) CursorCol = 0;
        }

        // TCMD=2: metin tamponunu VRAM üstüne bas (tek seferlik, saydam zemin).
        public void RenderTextOverlay()
        {
            lock (Sync)
            {
                for (int r = 0; r < TextRows; r++)
                    for (int c = 0; c < TextCols; c++)
                    {
                        byte ch = TextChars[r * TextCols + c];
                        if (ch == 0 || ch == 32) continue;
                        if (ch >= 97 && ch <= 122) ch -= 32; // küçük -> büyük
                        if (ch < 32 || ch > 95) ch = 63; // '?'
                        byte attr = (byte)(TextAttrs[r * TextCols + c] & 15);
                        byte pr = _pal[attr, 0], pg = _pal[attr, 1], pb = _pal[attr, 2];
                        int g = (ch - 32) * 8;
                        for (int gr = 0; gr < 8; gr++)
                        {
                            byte bits = Font[g + gr];
                            int y = r * 8 + gr;
                            if ((uint)y >= (uint)Height) break;
                            for (int b = 0; b < 8; b++)
                            {
                                if ((bits & (0x80 >> b)) == 0) continue;
                                int x = c * 8 + b;
                                if ((uint)x >= (uint)Width) break;
                                int o = (y * Width + x) * 3;
                                VRAM[o] = pr;
                                VRAM[o + 1] = pg;
                                VRAM[o + 2] = pb;
                            }
                        }
                    }
            }
        }

        // VRAM doluluk % (BIOS vu barı için; sıfır olmayan pikseller).
        public int VramPct()
        {
            long n = 0;
            lock (Sync)
            {
                for (int i = 0; i < FrameBytes; i += 3)
                    if (VRAM[i] != 0 || VRAM[i + 1] != 0 || VRAM[i + 2] != 0) n++;
            }
            long total = (long)Width * Height;
            return total == 0 ? 0 : (int)(n * 100 / total);
        }

        // Donanım font ROM'u: 8x8, ASCII 0x20-0x5F (VGA ROM yazıtipi ruhu).
        // Kurulum medyası bunu diske sistem dosyası olarak yazar; NexOS
        // çekirdeği fontu HDD'den RAM'e yükleyip kendisi çizer (font OS'nindir).
        public static byte[] GetFontRom() => (byte[])Font.Clone();
        private static readonly byte[] Font = new byte[]
        {
            0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00, // space
            0x18,0x18,0x18,0x18,0x18,0x00,0x18,0x00, // !
            0x6C,0x6C,0x00,0x00,0x00,0x00,0x00,0x00, // "
            0x6C,0x6C,0xFE,0x6C,0xFE,0x6C,0x6C,0x00, // #
            0x18,0x3E,0x60,0x3C,0x06,0x7C,0x18,0x00, // $
            0x62,0x66,0x0C,0x18,0x30,0x66,0x46,0x00, // %
            0x1C,0x36,0x1C,0x38,0x6F,0x66,0x3B,0x00, // &
            0x18,0x18,0x30,0x00,0x00,0x00,0x00,0x00, // '
            0x0E,0x1C,0x30,0x30,0x30,0x1C,0x0E,0x00, // (
            0x70,0x38,0x0C,0x0C,0x0C,0x38,0x70,0x00, // )
            0x00,0x66,0x3C,0xFF,0x3C,0x66,0x00,0x00, // *
            0x00,0x18,0x18,0x7E,0x18,0x18,0x00,0x00, // +
            0x00,0x00,0x00,0x00,0x18,0x18,0x30,0x00, // ,
            0x00,0x00,0x00,0x7E,0x00,0x00,0x00,0x00, // -
            0x00,0x00,0x00,0x00,0x18,0x18,0x00,0x00, // .
            0x02,0x06,0x0C,0x18,0x30,0x60,0x40,0x00, // /
            0x3C,0x66,0x6E,0x76,0x66,0x66,0x3C,0x00, // 0
            0x18,0x18,0x38,0x18,0x18,0x18,0x7E,0x00, // 1
            0x3C,0x66,0x06,0x0C,0x30,0x60,0x7E,0x00, // 2
            0x3C,0x66,0x06,0x1C,0x06,0x66,0x3C,0x00, // 3
            0x0C,0x1C,0x3C,0x6C,0x7E,0x0C,0x0C,0x00, // 4
            0x7E,0x60,0x7C,0x06,0x06,0x66,0x3C,0x00, // 5
            0x1C,0x30,0x60,0x7C,0x66,0x66,0x3C,0x00, // 6
            0x7E,0x66,0x0C,0x18,0x18,0x18,0x18,0x00, // 7
            0x3C,0x66,0x66,0x3C,0x66,0x66,0x3C,0x00, // 8
            0x3C,0x66,0x66,0x3E,0x06,0x0C,0x38,0x00, // 9
            0x00,0x18,0x18,0x00,0x18,0x18,0x00,0x00, // :
            0x00,0x18,0x18,0x00,0x18,0x18,0x30,0x00, // ;
            0x0E,0x1C,0x38,0x70,0x38,0x1C,0x0E,0x00, // <
            0x00,0x00,0x7E,0x00,0x7E,0x00,0x00,0x00, // =
            0x70,0x38,0x1C,0x0E,0x1C,0x38,0x70,0x00, // >
            0x3C,0x66,0x06,0x0C,0x18,0x00,0x18,0x00, // ?
            0x3C,0x66,0x6E,0x6E,0x60,0x62,0x3C,0x00, // @
            0x18,0x3C,0x66,0x66,0x7E,0x66,0x66,0x00, // A
            0x7C,0x66,0x66,0x7C,0x66,0x66,0x7C,0x00, // B
            0x3C,0x66,0x60,0x60,0x60,0x66,0x3C,0x00, // C
            0x78,0x6C,0x66,0x66,0x66,0x6C,0x78,0x00, // D
            0x7E,0x60,0x60,0x78,0x60,0x60,0x7E,0x00, // E
            0x7E,0x60,0x60,0x78,0x60,0x60,0x60,0x00, // F
            0x3C,0x66,0x60,0x6E,0x66,0x66,0x3C,0x00, // G
            0x66,0x66,0x66,0x7E,0x66,0x66,0x66,0x00, // H
            0x3C,0x18,0x18,0x18,0x18,0x18,0x3C,0x00, // I
            0x1E,0x0C,0x0C,0x0C,0x0C,0x6C,0x38,0x00, // J
            0x66,0x6C,0x78,0x70,0x78,0x6C,0x66,0x00, // K
            0x60,0x60,0x60,0x60,0x60,0x60,0x7E,0x00, // L
            0x63,0x77,0x7F,0x6B,0x63,0x63,0x63,0x00, // M
            0x66,0x76,0x7E,0x7E,0x6E,0x66,0x66,0x00, // N
            0x3C,0x66,0x66,0x66,0x66,0x66,0x3C,0x00, // O
            0x7C,0x66,0x66,0x7C,0x60,0x60,0x60,0x00, // P
            0x3C,0x66,0x66,0x66,0x6E,0x6C,0x3A,0x00, // Q
            0x7C,0x66,0x66,0x7C,0x78,0x6C,0x66,0x00, // R
            0x3C,0x66,0x60,0x3C,0x06,0x66,0x3C,0x00, // S
            0x7E,0x18,0x18,0x18,0x18,0x18,0x18,0x00, // T
            0x66,0x66,0x66,0x66,0x66,0x66,0x3C,0x00, // U
            0x66,0x66,0x66,0x66,0x66,0x3C,0x18,0x00, // V
            0x63,0x63,0x63,0x6B,0x7F,0x77,0x63,0x00, // W
            0x66,0x66,0x3C,0x18,0x3C,0x66,0x66,0x00, // X
            0x66,0x66,0x66,0x3C,0x18,0x18,0x18,0x00, // Y
            0x7E,0x06,0x0C,0x18,0x30,0x60,0x7E,0x00, // Z
            0x3C,0x30,0x30,0x30,0x30,0x30,0x3C,0x00, // [
            0x40,0x60,0x30,0x18,0x0C,0x06,0x02,0x00, // backslash
            0x3C,0x0C,0x0C,0x0C,0x0C,0x0C,0x3C,0x00, // ]
            0x18,0x3C,0x66,0x00,0x00,0x00,0x00,0x00, // ^
            0x00,0x00,0x00,0x00,0x00,0x00,0xFF,0x00, // _
        };
    }
}
