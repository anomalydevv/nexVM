using System;
using System.IO;
using System.Text;

namespace nexVM.Hardware
{
    // FloppyDisk : ROM — 1.44MB sanal disket. ROM'dan miras alır.
    // Dosya örneği: Slots/SLOT3.os_setup_media.floppy
    // Düzen (hepsi VM içi, host çalıştırma yok):
    //   [0..511]     BOOT (zorunlu — sistem burayı okumadan açılmaz, büyü "NXF1")
    //   [0..3]       büyü NXF1 | [4..7] progLoad+progEntry | [8..18] volume etiketi (11, FAT ruhu)
    //   [512..515]   progLoad u16 + progEntry u16 (hangi kod nereye yüklenecek)
    //   [516..519]   progLen u32
    //   [520..523]   shaderOff u32 + shaderLen u32  (520..527)
    //   [528..531]   reserved
    //   [532..]      progImage (.nxb Image ham baytları) + NUL + shader ASCII + NUL
    public sealed class FloppyDisk : ROM
    {
        public const int FloppySize = 1474560; // 1.44MB
        public const int BootSize = 512;
        public const string Magic = "NXF1";
        public static string DefaultSlotPath = Path.Combine("Slots", "SLOT3.os_setup_media.floppy");

        public ushort ProgLoad;
        public ushort ProgEntry;
        public string Label = "";
        public byte[] ProgImage = Array.Empty<byte>();
        public string ShaderSrc = "";

        public FloppyDisk() : base("floppy", new byte[FloppySize]) { }
        public FloppyDisk(string name, byte[] image) : base(name, image)
        {
            if (image.Length != FloppySize) throw new Exception($"Floppy 1.44MB olmalı ({image.Length})");
            ParseHeader();
        }

        public override int MandatoryBytes => BootSize;

        public static FloppyDisk Format(ushort progLoad, ushort progEntry, byte[] progImage, string shaderSrc, string label = "")
        {
            var f = new FloppyDisk();
            f.ProgLoad = progLoad;
            f.ProgEntry = progEntry;
            f.ProgImage = progImage ?? Array.Empty<byte>();
            f.ShaderSrc = shaderSrc ?? "";
            f.Label = (label ?? "").ToUpperInvariant();
            if (f.Label.Length > 11) f.Label = f.Label[..11];
            f.Rebuild();
            return f;
        }

        public void Rebuild()
        {
            Array.Clear(Image, 0, Image.Length);
            var boot = Encoding.ASCII.GetBytes(Magic);
            Array.Copy(boot, 0, Image, 0, 4);
            Image[4] = (byte)ProgLoad; Image[5] = (byte)(ProgLoad >> 8);
            Image[6] = (byte)ProgEntry; Image[7] = (byte)(ProgEntry >> 8);
            byte[] lab = Encoding.ASCII.GetBytes(Label.PadRight(11));
            Array.Copy(lab, 0, Image, 8, 11);
            // boot imzası: son 2 byte 0x55 0xAA (gerçek floppy gibi)
            Image[510] = 0x55; Image[511] = 0xAA;

            byte[] sh = Encoding.ASCII.GetBytes(ShaderSrc + "\0");
            int progOff = 532;
            int shOff = progOff + ProgImage.Length + 1;
            if (shOff + sh.Length > FloppySize) throw new Exception("Floppy'ye sığmıyor");

            Image[512] = (byte)ProgLoad; Image[513] = (byte)(ProgLoad >> 8);
            Image[514] = (byte)ProgEntry; Image[515] = (byte)(ProgEntry >> 8);
            int pl = ProgImage.Length;
            Image[516] = (byte)pl; Image[517] = (byte)(pl >> 8);
            Image[518] = (byte)(pl >> 16); Image[519] = (byte)(pl >> 24);
            Image[520] = (byte)shOff; Image[521] = (byte)(shOff >> 8);
            Image[522] = (byte)(shOff >> 16); Image[523] = (byte)(shOff >> 24);
            int sl = sh.Length;
            Image[524] = (byte)sl; Image[525] = (byte)(sl >> 8);
            Image[526] = (byte)(sl >> 16); Image[527] = (byte)(sl >> 24);

            Array.Copy(ProgImage, 0, Image, progOff, ProgImage.Length);
            Image[progOff + ProgImage.Length] = 0;
            Array.Copy(sh, 0, Image, shOff, sh.Length);
            Rewind();
        }

        private void ParseHeader()
        {
            if (Encoding.ASCII.GetString(Image, 0, 4) != Magic)
                throw new Exception("Floppy büyüsü bozuk (NXF1 yok) — zorunlu boot okunamadı");
            if (Image[510] != 0x55 || Image[511] != 0xAA)
                throw new Exception("Boot imzası bozuk (0x55AA yok)");
            ProgLoad = (ushort)(Image[512] | (Image[513] << 8));
            ProgEntry = (ushort)(Image[514] | (Image[515] << 8));
            int pl = Image[516] | (Image[517] << 8) | (Image[518] << 16) | (Image[519] << 24);
            int shOff = Image[520] | (Image[521] << 8) | (Image[522] << 16) | (Image[523] << 24);
            int shLen = Image[524] | (Image[525] << 8) | (Image[526] << 16) | (Image[527] << 24);
            if (pl < 0 || shOff < 0 || shLen < 0 || 532 + pl > FloppySize || shOff + shLen > FloppySize)
                throw new Exception("Floppy başlığı bozuk (uzunluk/offsets)");
            ProgImage = new byte[pl];
            Array.Copy(Image, 532, ProgImage, 0, pl);
            Label = Encoding.ASCII.GetString(Image, 8, 11).Trim('\0', ' ');
            ShaderSrc = Encoding.ASCII.GetString(Image, shOff, Math.Max(0, shLen - 1)).TrimEnd('\0');
        }

        public static FloppyDisk LoadFile(string path)
        {
            byte[] b = File.ReadAllBytes(path);
            string name = Path.GetFileName(path);
            return new FloppyDisk(name, b);
        }

        public void SaveFile(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".");
            File.WriteAllBytes(path, Image);
        }
    }
}
