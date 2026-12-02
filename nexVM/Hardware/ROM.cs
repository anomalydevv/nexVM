using System;

namespace nexVM.Hardware
{
    // ROM — salt-okunur bellek cihazı tabanı. IO slotlarına takılır.
    // Gerçek donanım gibi: yazma yok, sadece cursor'lu okuma + rastgele okuma.
    public class ROM
    {
        public string Name = "rom";
        public byte[] Image = Array.Empty<byte>();
        protected int _cursor;

        public int Size => Image.Length;
        public int Cursor => _cursor;

        public ROM() { }
        public ROM(string name, byte[] image)
        {
            Name = name;
            Image = image ?? Array.Empty<byte>();
        }

        public virtual byte Read(int addr)
        {
            if (Image.Length == 0) return 0;
            addr %= Image.Length;
            if (addr < 0) addr += Image.Length;
            return Image[addr];
        }

        // Slot okuma semantiği: her IN bir byte ilerler (donanım FIFO gibi).
        public virtual byte ReadNext()
        {
            if (Image.Length == 0) return 0;
            byte v = Image[_cursor % Image.Length];
            _cursor = (_cursor + 1) % Image.Length;
            return v;
        }

        public virtual void Rewind() => _cursor = 0;
        public virtual void Seek(int addr)
        {
            if (Image.Length == 0) { _cursor = 0; return; }
            _cursor = ((addr % Image.Length) + Image.Length) % Image.Length;
        }

        // Zorunlu okuma bölgesi: sistem boot'ta İLK burayı okumak zorunda.
        // Taban ROM'da ilk 64 byte; Floppy'de ilk 512 (boot sektörü).
        public virtual int MandatoryBytes => Math.Min(64, Image.Length);
        public virtual byte[] ReadMandatory()
        {
            int n = MandatoryBytes;
            var b = new byte[n];
            Array.Copy(Image, 0, b, 0, n);
            return b;
        }
    }
}
