using System;
using System.IO;
using System.Text;

namespace nexVM.Hardware
{
    // HardDisk — 8MB sanal HDD. Son sektör (16383) ROM'dur: salt-okunur bilgi sektörü.
    // Düzen (hepsi VM içi):
    //   sektör 0: [0..3] büyü "NXHD" | [4..5] sektör sayısı (16384) | [8..18] label (11, FAT ruhu)
    //            | [510..511] imza 0x55AA (floppy ruhu)
    //   sektör 1..16382: RW veri (16383 yazılabilir sektör)
    //   sektör 16383 (ROM, yazma yok sayılır): [0..7] "NXHDINFO" | [8..18] label (11)
    //            | [19..50] disk adı (32, NUL dolgulu, örn. "HDD0.hdd") | [51] kilit=1
    //            | [52..53] sektör boyu u16 (512) | [54..57] sektör sayısı u32 (16384)
    //            | [58..61] disk boyu u32 (8388608) | [62..65] yazılabilir sektör u32 (16383)
    //            | [66..69] kilitli sektör u32 (16383) | [70..85] model (16, "NEXHD-8M")
    //            | [86..89] fw u32 (1) | [510..511] imza 0x55AA
    // Konuk erişimi portlarla (IO 0x3B-0x3F, ATA ruhu):
    //   0x3B SEC_LO (RW) | 0x3C SEC_HI (RW: 0..63) | 0x3D OFF_LO (RW) | 0x3E OFF_HI (RW: bit0)
    //   0x3F DATA (RW: okuma cursor+1, yazma cursor+1, sektör taşarsa sonrakine, sonda wrap)
    //   0x38 STAT bit6 = HDD takılı | 0x39 CTRL bit2 = flush (dosyaya yaz)
    public sealed class HardDisk
    {
        public const int DiskSize = 8 * 1024 * 1024; // 8MB
        public const int SectorSize = 512;
        public const int SectorCount = DiskSize / SectorSize; // 16384
        public const string Magic = "NXHD";
        // Son sektör ROM: salt-okunur, disk adı + ekstra bilgi burada.
        public const int InfoSector = SectorCount - 1; // 16383
        public const int WritableSectors = SectorCount - 1; // 0..16382
        public const string InfoMagic = "NXHDINFO";
        public const string Model = "NEXHD-8M";
        public const int FwVersion = 1;

        public string Name = "hdd";
        public string Label = "";
        public byte[] Image = new byte[DiskSize];
        public string? FilePath; // oto-flush için (null = RAM-only)

        public HardDisk() { }
        public HardDisk(string name, byte[] image)
        {
            if (image.Length != DiskSize) throw new Exception($"HDD 8MB olmalı ({image.Length})");
            Name = name;
            Image = image;
            ParseHeader();
            EnsureInfoSector(); // eski imajları kilitli bilgi sektörüyle yükselt
        }

        public static HardDisk Format(string label = "", string? path = null, string? diskName = null)
        {
            var h = new HardDisk { Label = (label ?? "").ToUpperInvariant() };
            if (h.Label.Length > 11) h.Label = h.Label[..11];
            h.FilePath = path;
            h.Name = (diskName ?? (path != null ? Path.GetFileName(path) : "hdd")) ?? "hdd";
            Array.Clear(h.Image, 0, h.Image.Length);
            byte[] magic = Encoding.ASCII.GetBytes(Magic);
            Array.Copy(magic, 0, h.Image, 0, 4);
            h.Image[4] = (byte)(SectorCount & 255);
            h.Image[5] = (byte)((SectorCount >> 8) & 255);
            byte[] lab = Encoding.ASCII.GetBytes(h.Label.PadRight(11));
            Array.Copy(lab, 0, h.Image, 8, 11);
            h.Image[510] = 0x55; h.Image[511] = 0xAA;
            h.WriteInfoSector();
            return h;
        }

        private void ParseHeader()
        {
            if (Encoding.ASCII.GetString(Image, 0, 4) != Magic)
                throw new Exception("HDD büyüsü bozuk (NXHD yok)");
            if (Image[510] != 0x55 || Image[511] != 0xAA)
                throw new Exception("HDD imzası bozuk (0x55AA yok)");
            Label = Encoding.ASCII.GetString(Image, 8, 11).Trim('\0', ' ');
        }

        public static bool IsRomSector(int sec)
        {
            sec %= SectorCount; if (sec < 0) sec += SectorCount;
            return sec == InfoSector;
        }

        private int InfoAddr(int off) => InfoSector * SectorSize + off;

        private bool HasInfoSector()
        {
            if (Encoding.ASCII.GetString(Image, InfoAddr(0), 8) != InfoMagic) return false;
            if (Image[InfoAddr(510)] != 0x55 || Image[InfoAddr(511)] != 0xAA) return false;
            return true;
        }

        // Kilitli bilgi sektörünü (disk adı + ekstralar) yazar. Format/yükseltme yolu.
        public void WriteInfoSector()
        {
            int b = InfoSector * SectorSize;
            Array.Clear(Image, b, SectorSize);
            byte[] magic = Encoding.ASCII.GetBytes(InfoMagic);
            Array.Copy(magic, 0, Image, b + 0, 8);
            byte[] lab = Encoding.ASCII.GetBytes((Label ?? "").PadRight(11));
            Array.Copy(lab, 0, Image, b + 8, 11);
            string nm = (Name ?? "hdd").ToUpperInvariant();
            if (nm.Length > 32) nm = nm[..32];
            byte[] dn = Encoding.ASCII.GetBytes(nm.PadRight(32, '\0'));
            Array.Copy(dn, 0, Image, b + 19, 32);
            Image[b + 51] = 1; // kilitli
            Image[b + 52] = (byte)(SectorSize & 255);
            Image[b + 53] = (byte)((SectorSize >> 8) & 255);
            WriteU32(b + 54, SectorCount);
            WriteU32(b + 58, DiskSize);
            WriteU32(b + 62, WritableSectors);
            WriteU32(b + 66, InfoSector);
            byte[] model = Encoding.ASCII.GetBytes(Model.PadRight(16, '\0'));
            Array.Copy(model, 0, Image, b + 70, 16);
            WriteU32(b + 86, FwVersion);
            Image[b + 510] = 0x55; Image[b + 511] = 0xAA;
        }

        private void WriteU32(int addr, int v)
        {
            Image[addr] = (byte)v;
            Image[addr + 1] = (byte)(v >> 8);
            Image[addr + 2] = (byte)(v >> 16);
            Image[addr + 3] = (byte)(v >> 24);
        }

        private void EnsureInfoSector()
        {
            if (HasInfoSector())
            {
                // Adı bilgi sektöründen al (yoksa dosya adı kalır).
                string nm = Encoding.ASCII.GetString(Image, InfoAddr(19), 32).Trim('\0', ' ');
                if (nm.Length > 0) Name = nm;
                string lb = Encoding.ASCII.GetString(Image, InfoAddr(8), 11).Trim('\0', ' ');
                if (lb.Length > 0) Label = lb;
                return;
            }
            WriteInfoSector();
        }

        public int CursorToAddr(int sec, int off)
        {
            sec %= SectorCount; if (sec < 0) sec += SectorCount;
            off %= SectorSize; if (off < 0) off += SectorSize;
            return sec * SectorSize + off;
        }

        public byte ReadAt(int sec, int off) => Image[CursorToAddr(sec, off)];

        // Son sektör ROM'dur: yazmalar sessizce yok sayılır (donanım gibi).
        public void WriteAt(int sec, int off, byte v)
        {
            sec %= SectorCount; if (sec < 0) sec += SectorCount;
            if (sec == InfoSector) return;
            off %= SectorSize; if (off < 0) off += SectorSize;
            Image[sec * SectorSize + off] = v;
        }

        public void ReadSector(int sec, byte[] dst, int dstOff = 0)
        {
            Array.Copy(Image, CursorToAddr(sec, 0), dst, dstOff, SectorSize);
        }

        public void WriteSector(int sec, byte[] src, int srcOff = 0)
        {
            sec %= SectorCount; if (sec < 0) sec += SectorCount;
            if (sec == InfoSector) return; // ROM: yazma yok
            Array.Copy(src, srcOff, Image, sec * SectorSize, SectorSize);
        }

        public void Flush()
        {
            if (FilePath == null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(FilePath)) ?? ".");
            File.WriteAllBytes(FilePath, Image);
        }

        public void SaveFile(string path)
        {
            FilePath = path;
            Flush();
        }

        public static HardDisk LoadFile(string path)
        {
            byte[] b = File.ReadAllBytes(path);
            var h = new HardDisk(Path.GetFileName(path), b) { FilePath = path };
            return h;
        }
    }
}
