using System;
using System.Numerics;
using System.Threading;
using Raylib_cs;

namespace nexVM.Hardware
{
    public class Monitor
    {
        public int WindowWidth = 1200;
        public int WindowHeight = 800;
        public int PixelSize = 2;

        public readonly GPU Gpu;
        public int TargetFps = 60;

        // Takılırsa her frame host tuşlarını sanal klavye kuyruğuna iter.
        // VM çekirdeği saf kalır: bu, monitörün sunduğu sanal bir çevre birimidir.
        // Kodlar BIOS scancode'larıdır: sol=0x4B sağ=0x4D yukarı=0x48 aşağı=0x50 gir=0x0D.
        public IO? KeyboardFeed;

        // Her frame başında çağrılır: true = blanking başladı (IRQ hattı buradan sürülür).
        public Action<bool>? VBlankPulse { get; set; }

        private void FeedKeys()
        {
            var io = KeyboardFeed;
            if (io == null) return;
            if (Raylib.IsKeyPressed(KeyboardKey.Left)) io.PushKey(0x4B);
            if (Raylib.IsKeyPressed(KeyboardKey.Right)) io.PushKey(0x4D);
            if (Raylib.IsKeyPressed(KeyboardKey.Up)) io.PushKey(0x48);
            if (Raylib.IsKeyPressed(KeyboardKey.Down)) io.PushKey(0x50);
            if (Raylib.IsKeyPressed(KeyboardKey.Enter)) io.PushKey(0x0D);
            if (Raylib.IsKeyPressed(KeyboardKey.One)) io.PushKey(0x31);
            if (Raylib.IsKeyPressed(KeyboardKey.Two)) io.PushKey(0x32);
        }

        private Thread? _thread;
        private volatile bool _running;

        public bool IsRunning => _running;
        public int Width => Gpu.Width;
        public int Height => Gpu.Height;

        public Monitor(GPU? gpu = null, int windowWidth = 1200, int windowHeight = 800, int pixelSize = 2)
        {
            WindowWidth = windowWidth;
            WindowHeight = windowHeight;
            PixelSize = pixelSize;
            Gpu = gpu ?? new GPU(windowWidth / pixelSize, windowHeight / pixelSize);
        }

        // Gerçek monitör gibi API
        public void PutPixel(int x, int y, byte r, byte g, byte b) => Gpu.PutPixel(x, y, r, g, b);
        public void PutPixel(int pos, uint rgb) => Gpu.PutPixel(pos, rgb);
        public void PutPixel(int x, int y, uint rgb) => Gpu.PutPixel(x, y, rgb);
        public void Clear(byte r = 0, byte g = 0, byte b = 0) => Gpu.Clear(r, g, b);

        // Ana hattı kilitlemez: render thread'de while döngüsü, dönünce geri döner.
        // CPU kendi thread'inde koşar; iki hat VBLANK palsında buluşur (gerçek makine gibi).
        public void Start()
        {
            if (_running) return;
            _running = true;
            _thread = new Thread(Loop) { IsBackground = true, Name = "nexVM-Monitor" };
            _thread.Start();
        }

        public void Stop()
        {
            _running = false;
            _thread?.Join(2000);
            _thread = null;
        }

        private void Loop()
        {
            Raylib.InitWindow(WindowWidth, WindowHeight, $"nexVM {GPU.ModelName} \"{GPU.Codename}\"");
            Raylib.SetTargetFPS(TargetFps);

            var img = Raylib.GenImageColor(Gpu.Width, Gpu.Height, Color.Black);
            var tex = Raylib.LoadTextureFromImage(img);
            Raylib.UnloadImage(img);
            Raylib.SetTextureFilter(tex, TextureFilter.Point);

            byte[] rgba = new byte[Gpu.Width * Gpu.Height * 4];

            while (_running && !Raylib.WindowShouldClose())
            {
                // VBLANK palsı: gerçek CRT gibi her frame başında kısa asserted.
                VBlankPulse?.Invoke(true);
                FeedKeys();
                Thread.Sleep(2);
                VBlankPulse?.Invoke(false);

                // GPU hattı: bekleyen shader varsa koştur (CPU beklemez, asenkron).
                if (Gpu.Pending && !Gpu.Busy)
                {
                    Gpu.Pending = false;
                    Gpu.Busy = true;
                    Gpu.RunShader();
                    Gpu.Busy = false;
                    Gpu.Done = true;
                    Gpu.OnShaderDone?.Invoke();
                }

                Gpu.CopyToRgba(rgba);
                Raylib.UpdateTexture(tex, rgba);

                Raylib.BeginDrawing();
                
                Raylib.DrawTextureEx(tex, Vector2.Zero, 0f, PixelSize, Color.White);
                Raylib.EndDrawing();
            }

            Raylib.UnloadTexture(tex);
            Raylib.CloseWindow();
            _running = false;
        }
    }
}
